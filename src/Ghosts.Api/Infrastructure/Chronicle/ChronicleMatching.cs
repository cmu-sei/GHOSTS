// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NLog;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// Decides how GHOSTS will carry out a record's planned events, and publishes each decision as an assignment by ghosts.
/// Only NPC activity is GHOSTS's: an event whose actor (inject.from, or an influence actor) is a persona or pool of the
/// record. An event from anyone else is left alone. An NPC event's channel and action are matched against the workflow
/// catalog, then against what NPCs do on their machines; a match is confirmed. An event that names no actor is prose,
/// and a model (when one is configured) chooses from the catalog; its choice is proposed. When nothing fits an NPC event,
/// a model drafts a workflow, and the assignment needs approval. An NPC event with no time GHOSTS can keep is not
/// scheduled, and its assignment says so. Each event is decided again only when it changes, and an assignment a person
/// confirmed is never overwritten while GHOSTS can carry the event out. A decision is stored before it is published and
/// kept, so one Chronicle did not take, or one for an event that lost its time and has it back, is published again as
/// it was, without asking a model again.
/// </summary>
public class ChronicleMatching(DbContext context, ChronicleClient chronicle, WorkflowDrafts drafts,
    IAuthoringModel model, IOptions<ScenarioAuthoringOptions> modelOptions)
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public const string Confirmed = "confirmed";
    public const string Proposed = "proposed";
    public const string NeedsApproval = "needsApproval";

    /// <summary>An assignment's reference for something NPCs do on their machines, rather than a workflow: "npc:{HandlerType}".</summary>
    public const string NpcPrefix = "npc:";

    /// <summary>
    /// An unscheduled event's assignment says one of these as its how, needs approval and has no reference: nothing is
    /// waiting to be approved, and it cannot be confirmed in Mission Control, so it never looks ready. Giving the event
    /// a time settles it.
    /// </summary>
    public const string NoTime = "Not scheduled: this event has no time, and GHOSTS carries out an event only at its time. Give it a time and GHOSTS will schedule it.";
    public const string BadTime = "Refused: this event's time is before the start of the execution or can't be read, so GHOSTS will not carry it out. Give it a time at or after the start.";

    /// <summary>What NPCs do on their machines, by (channel, action).</summary>
    private static readonly Dictionary<(string Channel, string Action), (string Handler, string How)> NpcActions = new()
    {
        [("web", "browse")] = ("BrowserFirefox", "NPCs browse the web")
    };

    /// <summary>The action an event on a channel means when it names none.</summary>
    private static readonly Dictionary<string, string> DefaultActions = new()
    {
        ["email"] = "send", ["chat"] = "post", ["social"] = "post", ["document"] = "drop", ["file"] = "drop", ["web"] = "browse"
    };

    private static readonly Dictionary<string, string> ChannelNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["e-mail"] = "email", ["social media"] = "social"
    };

    /// <summary>A decision: the assignment to publish. Null means GHOSTS does not carry the event out.</summary>
    public record Decision(string State, string How, string Reference);

    private bool ModelConfigured => !string.IsNullOrWhiteSpace(modelOptions.Value.Model);

    /// <summary>
    /// Matches the record's planned events when an entry it has not matched since adds or changes one, or adds or
    /// changes a persona or pool: an event is GHOSTS's when its actor is one, and the actor may be added after the event.
    /// False when an event was left undecided, as from <see cref="MatchAsync"/>.
    /// </summary>
    public async Task<bool> HandleAsync(ChronicleSummary record, ChronicleEntry entry, CancellationToken ct)
    {
        if (!Concerns(entry)) return true;
        var cursor = await context.Set<ChronicleCursor>().FindAsync([record.Id], ct);
        if (cursor != null && entry.Sequence <= cursor.MatchedSequence) return true;
        return await MatchAsync(record, ct);
    }

    /// <summary>Whether the entry may change a decision: one of a planned event, a persona or a pool.</summary>
    public static bool Concerns(ChronicleEntry entry) => entry.Kind is "plannedEvent" or "persona" or "personaPool";

    /// <summary>
    /// Decides every planned event of the record that is new or changed since it was last decided, publishes what
    /// changed, and retracts GHOSTS's assignments of events that are gone. An execution record's events copied from its
    /// scenario, and decided there, are not decided again when their assignments were copied with them. False when an
    /// event was left undecided (a model call failed, or its draft was not kept), to be decided on the record's next change.
    /// </summary>
    public async Task<bool> MatchAsync(ChronicleSummary record, CancellationToken ct)
    {
        var all = true;
        var view = await chronicle.GetRecordAsync(record.Id, ct);
        var catalog = await drafts.CatalogAsync(ct);
        var matches = context.Set<ChronicleMatch>();
        var known = await matches.Where(m => m.ChronicleId == record.Id).ToListAsync(ct);

        foreach (var e in view.PlannedEvents.Where(e => e.Id != null))
        {
            var fingerprint = Fingerprint(view, e);
            var mine = known.FirstOrDefault(m => m.PlannedEventId == e.Id);
            var current = view.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == e.Id);
            // Decided in the scenario and copied with its assignment. One decided there after the copy was made came
            // with no assignment, so it is decided here.
            var copied = mine?.Fingerprint == null && Copied(view, e, fingerprint);
            if (mine?.Fingerprint == fingerprint || copied)
            {
                // A copy is noted here as matched, so it stays so whatever is written to its assignment later.
                if (copied)
                {
                    if (mine == null) matches.Add(mine = new ChronicleMatch { ChronicleId = record.Id, PlannedEventId = e.Id });
                    mine.Fingerprint = fingerprint;
                    mine.DecidedFingerprint = mine.Decision = null;
                    mine.MatchedAt = DateTime.UtcNow;
                    await context.SaveChangesAsync(ct);
                }
                // A copy made while its drafted workflow waited is decided where the draft is; the decision is brought here.
                if (record.ScenarioId != null)
                    await drafts.ResolveCopyAsync(view, current, ct);
                continue;
            }

            // "Not scheduled" or "Refused" that a person confirmed says nothing of how; the event is decided in full.
            if (current != null && current.State == Confirmed && !ByGhosts(view, current.Id) && e.Unscheduled == null && current.How is not (NoTime or BadTime))
            {
                _log.Info($"'{e.Id}' in '{record.Id}' was confirmed by a person; GHOSTS keeps it");
                if (mine != null) mine.DecidedFingerprint = mine.Decision = null;
            }
            else
            {
                Decision decision = null;
                var decided = false;
                if (e.Unscheduled != null)
                {
                    // The last decision in full is kept (mine.Decision), for when the time is back.
                    decision = Unscheduled(view, e, current);
                    decided = true;
                }
                else if (mine != null && mine.DecidedFingerprint == fingerprint)
                {
                    (decided, decision) = await DecidedBeforeAsync(mine, catalog, ct);
                }

                if (!decided)
                {
                    if (await drafts.WaitingAsync(record.Id, e.Id, fingerprint, ct) is { } waiting)
                    {
                        // No decision is kept for the event as it is, but a draft made for it still waits: that is the decision.
                        decision = Drafted(waiting);
                    }
                    else
                    {
                        (decided, decision) = await DecideAsync(view, e, catalog, ct);
                        if (!decided)
                        {
                            all = false;
                            continue;
                        }
                    }

                    // Stored before it is published: the event is not matched until Chronicle has the assignment.
                    if (mine == null) matches.Add(mine = new ChronicleMatch { ChronicleId = record.Id, PlannedEventId = e.Id });
                    mine.DecidedFingerprint = fingerprint;
                    mine.Decision = decision == null ? null : JsonSerializer.Serialize(decision);
                    await context.SaveChangesAsync(ct);
                }

                await PublishAsync(chronicle, view, e.Id, current, decision, ct);
                // An event with no time may get it back, so the draft made for it as it otherwise is (its fingerprint
                // with a time), and the copies of that draft, wait meanwhile. Any other draft of it is set aside.
                var waitsFor = e.Unscheduled == null
                    ? decision is { State: NeedsApproval } ? decision.Reference : null
                    : (await drafts.WaitingAsync(record.Id, e.Id, Fingerprint(view, e with { Offset = TimeSpan.Zero }), ct))?.Ref;
                await drafts.SupersedeAsync(record.Id, e.Id, waitsFor, ct);
            }

            if (mine == null) matches.Add(mine = new ChronicleMatch { ChronicleId = record.Id, PlannedEventId = e.Id });
            mine.Fingerprint = fingerprint;
            mine.MatchedAt = DateTime.UtcNow;
            await context.SaveChangesAsync(ct);
        }

        var planned = view.PlannedEvents.Select(e => e.Id).ToHashSet();
        foreach (var gone in view.Assignments.Where(a => a.By == ChronicleWire.App && !planned.Contains(a.Of) && ByGhosts(view, a.Id)))
        {
            await PublishAsync(chronicle, view, gone.Of, gone, null, ct);
            await drafts.SupersedeAsync(record.Id, gone.Of, null, ct);
        }
        // An event that is gone is forgotten, so one that comes back as it was (a removal undone) is decided again. Its
        // draft is set aside whether or not its assignment reached Chronicle, or is still GHOSTS's to retract.
        var forgotten = known.Where(m => !planned.Contains(m.PlannedEventId)).ToList();
        foreach (var match in forgotten)
            await drafts.SupersedeAsync(record.Id, match.PlannedEventId, null, ct);
        matches.RemoveRange(forgotten);

        // The link makes a record's cursor before it matches the record (ChronicleExecutions.CursorAsync); only a caller
        // that matches one it does not follow, as a test does, has none.
        var cursor = await context.Set<ChronicleCursor>().FindAsync([record.Id], ct);
        if (cursor == null) context.Set<ChronicleCursor>().Add(cursor = new ChronicleCursor { ChronicleId = record.Id, UpdatedAt = DateTime.UtcNow });
        cursor.MatchedSequence = Math.Max(cursor.MatchedSequence, view.LastSequence);
        await context.SaveChangesAsync(ct);
        await drafts.SettleCopiesAsync(record.Id, ct);
        return all;
    }

    /// <summary>
    /// The decision last made in full for the event as it is now, which is made again with no model asked: Chronicle
    /// did not take it, or the event lost its time for a while and has it back. A drafted workflow a person has
    /// approved since carries the event out, and one they rejected leaves it to nobody, as when they decided. Decided
    /// is false when the draft was set aside since, so the event is decided afresh.
    /// </summary>
    private async Task<(bool Decided, Decision Decision)> DecidedBeforeAsync(ChronicleMatch mine, IReadOnlyList<WorkflowCatalogEntry> catalog, CancellationToken ct)
    {
        var decision = mine.Decision == null ? null : JsonSerializer.Deserialize<Decision>(mine.Decision);
        if (decision is not { State: NeedsApproval, Reference: not null }) return (true, decision);
        switch (await drafts.StatusAsync(mine.ChronicleId, mine.PlannedEventId, decision.Reference, ct))
        {
            case WorkflowDraft.Pending: return (true, decision);
            case WorkflowDraft.Rejected: return (true, null);
            case WorkflowDraft.Approved when catalog.FirstOrDefault(c => c.Ref == decision.Reference) is { } entry:
                return (true, new Decision(Confirmed, How(entry), entry.Ref));
            default: return (false, null);
        }
    }

    /// <summary>
    /// How GHOSTS will carry out <paramref name="e"/>, if at all. Decided is false when a model call failed, so the event
    /// is decided again on its next change.
    /// </summary>
    public async Task<(bool Decided, Decision Decision)> DecideAsync(ChronicleRecordView view, PlannedEventItem e, IReadOnlyList<WorkflowCatalogEntry> catalog, CancellationToken ct)
    {
        var influenceAction = Text(e.Influence, "action")?.ToLowerInvariant();
        var actor = Actor(e);

        if (actor == null)
        {
            // Prose, or an event that doesn't say who acts. A cyber event is another app's.
            if (e.Cyber is { ValueKind: JsonValueKind.Object } || !ModelConfigured) return (true, null);
            var choice = await ChooseAsync(view, e, catalog, ct);
            if (choice == null) return (false, null);
            if (!choice.Value.Npc) return (true, null);
            var chosen = catalog.FirstOrDefault(c => c.Ref != null && c.Ref == choice.Value.Ref);
            if (chosen != null) return (true, new Decision(Proposed, How(chosen), chosen.Ref));
            return await DraftAsync(view, e, ct);
        }

        if (!IsNpc(view, actor)) return (true, null);

        var channel = Channel(e.Inject?.Channel) ?? (e.Influence == null ? null : influenceAction == "message" ? "chat" : "social");
        var action = influenceAction is null or "message" ? DefaultActions.GetValueOrDefault(channel ?? string.Empty) : influenceAction;
        var entry = catalog.FirstOrDefault(c => c.Ref != null && (c.Handles ?? []).Any(h =>
            string.Equals(h.Channel, channel, StringComparison.OrdinalIgnoreCase) && string.Equals(h.Action, action, StringComparison.OrdinalIgnoreCase)));
        if (entry != null) return (true, new Decision(Confirmed, How(entry), entry.Ref));
        if (channel != null && action != null && NpcActions.TryGetValue((channel, action), out var npc)) return (true, new Decision(Confirmed, npc.How, NpcPrefix + npc.Handler));

        if (!ModelConfigured) return (true, null);
        return await DraftAsync(view, e, ct);
    }

    /// <summary>
    /// For an event with no time GHOSTS can keep: an assignment that says so, when the event is GHOSTS's, which is when
    /// its actor is a persona or pool, or it names none and GHOSTS has an assignment of it already. No model is asked
    /// about an event that can't be scheduled; it is decided in full when it gets a time.
    /// </summary>
    private static Decision Unscheduled(ChronicleRecordView view, PlannedEventItem e, AssignmentItem current)
    {
        var actor = Actor(e);
        var ours = actor != null ? IsNpc(view, actor) : current != null && e.Cyber is not { ValueKind: JsonValueKind.Object };
        return ours ? new Decision(NeedsApproval, e.Unscheduled, null) : null;
    }

    private async Task<(bool, Decision)> DraftAsync(ChronicleRecordView view, PlannedEventItem e, CancellationToken ct)
    {
        var draft = await drafts.DraftAsync(view, e, ct);
        return draft == null ? (false, null) : (true, Drafted(draft));
    }

    private static Decision Drafted(WorkflowDraft draft) =>
        new(NeedsApproval, $"Draft workflow \"{draft.Name}\", waiting for a person to approve it in GHOSTS", draft.Ref);

    public static string How(WorkflowCatalogEntry entry) => $"{entry.Name} workflow";

    private static bool IsNpc(ChronicleRecordView view, string actor)
    {
        bool Same(string a) => a != null && string.Equals(a.Trim(), actor.Trim(), StringComparison.OrdinalIgnoreCase);
        return view.Personas.Any(p => Same(p.Id) || Same(p.Name)) || view.PersonaPools.Any(p => Same(p.Id) || Same(p.Name));
    }

    private static string Channel(string channel)
    {
        if (string.IsNullOrWhiteSpace(channel)) return null;
        var name = channel.Trim().ToLowerInvariant();
        return ChannelNames.GetValueOrDefault(name, name);
    }

    internal static string Text(JsonElement? element, string property) =>
        element is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    /// <summary>Who an event says acts: its influence actor, else who its inject is from.</summary>
    private static string Actor(PlannedEventItem e) => Text(e.Influence, "actorId") ?? e.Inject?.From;

    /// <summary>
    /// What decides how an event is carried out; its time, phase and objectives don't, but having no time GHOSTS can
    /// keep does. Whether its actor is a persona or pool of the record does, so an event from someone who becomes one
    /// later is decided again. Only an actor who is not one, and only an event that is unscheduled, is marked (a null
    /// is left out), so any other event keeps the fingerprint it had before these were part of it and is not decided
    /// again for nothing.
    /// </summary>
    public static string Fingerprint(ChronicleRecordView view, PlannedEventItem e)
    {
        var actor = Actor(e);
        var actorIsNotNpc = actor != null && !IsNpc(view, actor) ? true : (bool?)null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { e.Title, e.Inject, e.Influence, e.Cyber, e.ExpectedResponse, actorIsNotNpc, unscheduled = e.Unscheduled }, ChronicleWire.Options))));
    }

    /// <summary>
    /// Whether an execution record's event came from its scenario with GHOSTS's assignment of it, and is as it came.
    /// Such an event was decided in the scenario and is not decided here, whatever has become of the scenario or of
    /// the assignment since (one retracted here, as when its draft was rejected or set aside, stays retracted). The
    /// record's own history says so: Chronicle copies the scenario's World, then its events, then its assignments,
    /// each as an add. So the event's add is followed by an add of GHOSTS's assignment of it, and the event as added,
    /// among the personas and pools added before it, has the fingerprint it has now. An assignment GHOSTS added here
    /// itself has a match of its own, and is not asked about.
    /// </summary>
    private static bool Copied(ChronicleRecordView view, PlannedEventItem e, string fingerprint)
    {
        if (!view.IsExecution || view.History == null) return false;
        var came = view.History.Where(h => h.ItemId == e.Id && h.Op == "add" && h.Item != null).OrderBy(h => h.Sequence).LastOrDefault();
        if (came?.Item is not { } item) return false;
        var assigned = view.History.Any(h => h.Sequence > came.Sequence && h.Kind == "assignment" && h.Op == "add"
                                             && Text(h.Item, "of") == e.Id && Text(h.Item, "by") == ChronicleWire.App);
        var world = view.History.Where(h => h.Sequence < came.Sequence && h.Part == "world" && h.Op == "add").Select(h => h.Item).OfType<JsonElement>().ToList();
        return assigned && Fingerprint(view with { World = world }, item.Deserialize<PlannedEventItem>(ChronicleWire.Options)) == fingerprint;
    }

    /// <summary>Whether GHOSTS wrote the item last, so a change of mind may replace it.</summary>
    private static bool ByGhosts(ChronicleRecordView view, string itemId) =>
        LastEntry(view, itemId)?.Author is { App: ChronicleWire.App, Via: not "person" };

    private static ChronicleEntry LastEntry(ChronicleRecordView view, string itemId) =>
        view.History?.Where(h => h.ItemId == itemId).OrderBy(h => h.Sequence).LastOrDefault();

    /// <summary>
    /// Publishes <paramref name="decision"/> for the event into the record: an add when GHOSTS has no assignment of it,
    /// a revise when it has a different one, a retract when the decision is null. Nothing when it is already so.
    /// </summary>
    public static async Task PublishAsync(ChronicleClient chronicle, ChronicleRecordView view, string plannedEventId, AssignmentItem current, Decision decision, CancellationToken ct)
    {
        if (current == null && decision == null) return;
        if (current != null && decision != null && current.State == decision.State && current.How == decision.How && current.Reference == decision.Reference) return;

        var id = current?.Id ?? $"as-{ChronicleWire.App}-{plannedEventId}";
        var op = current == null ? "add" : decision == null ? "retract" : "revise";
        var item = decision == null ? null : new JsonObject
        {
            ["kind"] = "assignment", ["id"] = id, ["of"] = plannedEventId, ["by"] = ChronicleWire.App,
            ["how"] = decision.How, ["reference"] = decision.Reference, ["state"] = decision.State
        };
        var now = DateTimeOffset.UtcNow;
        await chronicle.PublishAsync(view.Id, new
        {
            id = Guid.CreateVersion7(now),
            chronicleId = view.Id,
            recordedAt = now,
            part = "asBuilt",
            kind = "assignment",
            op,
            itemId = id,
            item,
            revises = current == null ? (Guid?)null : LastEntry(view, id)?.Id,
            author = new ChronicleAuthor(ChronicleWire.App),
            reason = decision == null ? "GHOSTS no longer carries this event out."
                : decision.How is NoTime or BadTime ? "GHOSTS has not scheduled this event."
                : $"How GHOSTS will carry this event out ({decision.State})."
        }, ct);
        _log.Info($"Published GHOSTS's assignment of '{plannedEventId}' in '{view.Id}': {op} {decision?.State} {decision?.Reference}");
    }

    /// <summary>The model's choice from the catalog for a prose event; null when the call failed.</summary>
    private async Task<(bool Npc, string Ref)?> ChooseAsync(ChronicleRecordView view, PlannedEventItem e, IReadOnlyList<WorkflowCatalogEntry> catalog, CancellationToken ct)
    {
        const string system = """
            You decide whether GHOSTS carries out one event of an exercise timeline, and how. GHOSTS simulates people (NPCs):
            it carries out what a simulated person does, such as sending an email or a chat message, posting to social media
            or dropping a file, using the n8n workflows in its catalog. Events that real people (participants, exercise
            control) or other apps carry out are not GHOSTS's.
            Answer with one JSON object and nothing else: {"npc": true or false, "ref": "the ref of the catalog workflow that
            carries it out, or null when none fits"}.
            """;
        var prompt = new JsonObject
        {
            ["event"] = JsonSerializer.SerializeToNode(e, ChronicleWire.Options),
            ["personas"] = new JsonArray(view.Personas.Select(p => (JsonNode)p.Name).ToArray()),
            ["personaPools"] = new JsonArray(view.PersonaPools.Select(p => (JsonNode)p.Name).ToArray()),
            ["catalog"] = new JsonArray(catalog.Where(c => c.Ref != null).Select(c => (JsonNode)new JsonObject
            {
                ["ref"] = c.Ref, ["name"] = c.Name, ["description"] = c.Description,
                ["handles"] = JsonSerializer.SerializeToNode(c.Handles, ChronicleWire.Options)
            }).ToArray())
        };

        try
        {
            var reply = await ModelJsonAsync(model, modelOptions.Value.Model, system, prompt.ToJsonString(), 1000, ct);
            return (reply["npc"]?.GetValue<bool>() == true, reply["ref"]?.GetValueKind() == JsonValueKind.String ? reply["ref"]!.GetValue<string>() : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.Warn($"The model could not match '{e.Id}' in '{view.Id}': {ex.Message}");
            return null;
        }
    }

    /// <summary>One call to the model; its reply's first JSON object.</summary>
    public static async Task<JsonObject> ModelJsonAsync(IAuthoringModel model, string modelId, string system, string prompt, int maxTokens, CancellationToken ct)
    {
        var response = await model.ConverseAsync(new ConverseRequest
        {
            ModelId = modelId,
            System = [new SystemContentBlock { Text = system }],
            Messages = [new Message { Role = ConversationRole.User, Content = [new ContentBlock { Text = prompt }] }],
            InferenceConfig = new InferenceConfiguration { MaxTokens = maxTokens }
        }, ct);
        var text = response.Output?.Message?.Content?.FirstOrDefault(b => b.Text != null)?.Text ?? string.Empty;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new FormatException("The model's reply holds no JSON object.");
        return JsonNode.Parse(text[start..(end + 1)])?.AsObject() ?? throw new FormatException("The model's reply is not a JSON object.");
    }
}
