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
/// Decides how GHOSTS will carry out an execution record's planned events, and publishes each decision as an
/// assignment by ghosts. A scenario record is left alone: nothing is decided, asked or published for it.
/// Only NPC activity is GHOSTS's: an event whose actor (inject.from, or an influence actor) is a persona or pool of the
/// record. An event from anyone else is left alone. An NPC event's channel and action are matched against the workflow
/// catalog, then against what NPCs do on their machines; a match is confirmed. An event that names no actor is prose,
/// and a model (when one is configured) chooses from the catalog; its choice is proposed. When nothing fits an NPC event,
/// a model drafts a workflow, and the assignment needs approval. An NPC event with no time GHOSTS can keep is not
/// scheduled, and its assignment says so. Each event is decided again only when it changes, and an assignment a person
/// confirmed is never overwritten while GHOSTS can carry the event out. An event that an earlier execution of the same
/// scenario has as it is here is not decided again: GHOSTS's assignment of it there is published here. A decision is
/// stored before it is published and kept, so one Chronicle did not take, or one for an event that lost its time and
/// has it back, is published again as it was, without asking a model again.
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
    /// changed, and retracts GHOSTS's assignments of events that are gone. An event decided in an earlier execution of
    /// the record's scenario, and unchanged since, takes that decision (<see cref="DecidedEarlierAsync"/>). Nothing is
    /// done for a record that is not an execution's. False when an event was left undecided (a model call failed, or
    /// its draft was not kept), to be decided on the record's next change.
    /// </summary>
    public async Task<bool> MatchAsync(ChronicleSummary record, CancellationToken ct)
    {
        if (!record.IsExecution) return true;
        var all = true;
        var earlier = new Dictionary<string, ChronicleRecordView>();
        var view = await chronicle.GetRecordAsync(record.Id, ct);
        var catalog = await drafts.CatalogAsync(ct);
        var matches = context.Set<ChronicleMatch>();
        var known = await matches.Where(m => m.ChronicleId == record.Id).ToListAsync(ct);

        foreach (var e in view.PlannedEvents.Where(e => e.Id != null))
        {
            var fingerprint = Fingerprint(view, e);
            var mine = known.FirstOrDefault(m => m.PlannedEventId == e.Id);
            var current = view.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == e.Id);
            if (mine?.Fingerprint == fingerprint)
            {
                // An assignment that waits for a drafted workflow is settled by what became of the draft, which may be
                // another execution's.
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
                    (decided, decision) = await DecidedBeforeAsync(record, e.Id, mine.Decision == null ? null : JsonSerializer.Deserialize<Decision>(mine.Decision), catalog, ct);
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
                        (decided, decision) = await DecidedEarlierAsync(record, e, fingerprint, catalog, earlier, ct);
                        if (!decided) (decided, decision) = await DecideAsync(view, e, catalog, ct);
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
        await drafts.SettleCopiesAsync(record.Id, record.ScenarioId, ct);
        return all;
    }

    /// <summary>
    /// A person confirmed GHOSTS's proposed assignment of an event in one execution: the same is confirmed in the
    /// scenario's other executions that are not over, so executions made together are not each confirmed by hand.
    /// Only where the event is as it is here (its fingerprint) and GHOSTS's assignment of it there is still only
    /// proposed: it is confirmed as the person confirmed it, with the how and reference they chose. Anything else
    /// there was decided otherwise and is left alone. An execution matched later takes
    /// the confirmation when it is decided (<see cref="DecidedEarlierAsync"/>). What GHOSTS itself publishes is no
    /// person's confirmation, so what this publishes is not spread again. The entry may be an old one, heard when a
    /// record is followed from its start: it is spread only while the assignment still stands in this record as the person
    /// confirmed it, so one retracted or changed since is not. The confirmation is kept as the other execution's decision, so GHOSTS
    /// does not later publish its own proposal over it. Another execution's record that is gone, refuses the entry or
    /// cannot be read is passed over and logged: it must not hold up this record's entries.
    /// </summary>
    public async Task<List<string>> SpreadConfirmationAsync(ChronicleSummary record, ChronicleEntry entry, CancellationToken ct)
    {
        var unpublished = new List<string>();
        if (!record.IsExecution || record.ScenarioId == null) return unpublished;
        if (entry.Kind != "assignment" || entry.Op is not ("add" or "revise") || entry.Item is not { } json) return unpublished;
        if (entry.Author is null or { App: ChronicleWire.App, Via: not "person" }) return unpublished;
        var confirmed = json.Deserialize<AssignmentItem>(ChronicleWire.Options);
        if (confirmed is not { By: ChronicleWire.App, State: Confirmed, Of: not null }) return unpublished;

        var over = new[] { ExecutionStatus.Completed, ExecutionStatus.Failed, ExecutionStatus.Cancelled };
        var others = await context.Set<Execution>()
            .Where(x => x.ChronicleId != null && x.ChronicleId != record.Id && x.Scenario.ChronicleId == record.ScenarioId && !over.Contains(x.Status))
            .Select(x => x.ChronicleId).ToListAsync(ct);
        if (others.Count == 0) return unpublished;

        var view = await chronicle.GetRecordAsync(record.Id, ct);
        if (view.PlannedEvents.FirstOrDefault(p => p.Id == confirmed.Of) is not { } e) return unpublished;
        var now = view.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == confirmed.Of);
        if (now is not { State: Confirmed } || now.How != confirmed.How || now.Reference != confirmed.Reference || ByGhosts(view, now.Id)) return unpublished;
        var fingerprint = Fingerprint(view, e);
        var decision = new Decision(Confirmed, confirmed.How, confirmed.Reference);
        foreach (var id in others)
        {
            try
            {
                var other = await chronicle.GetRecordAsync(id, ct);
                if (other.PlannedEvents.FirstOrDefault(p => p.Id == confirmed.Of) is not { } same || Fingerprint(other, same) != fingerprint) continue;
                var copy = other.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == confirmed.Of);
                // Already confirmed so by GHOSTS: Chronicle took it before and the answer was lost, or what follows failed.
                var taken = copy is { State: Confirmed } && copy.How == decision.How && copy.Reference == decision.Reference && ByGhosts(other, copy.Id);
                if (copy is not { State: Proposed } && !taken) continue;
                if (!taken) await PublishAsync(chronicle, other, confirmed.Of, copy, decision, ct);
                // Kept once Chronicle has it: when the event loses its time and has it back, a later match publishes
                // this, not the proposal it replaced. Not before, so that a confirmation Chronicle did not take is
                // never published by a match after a person there has decided otherwise: the spread itself is made
                // again, and looks at the record as it is then.
                if (await context.Set<ChronicleMatch>().FindAsync([id, confirmed.Of], ct) is { } match)
                {
                    match.DecidedFingerprint = fingerprint;
                    match.Decision = JsonSerializer.Serialize(decision);
                    await context.SaveChangesAsync(ct);
                }
                if (!taken) _log.Info($"'{confirmed.Of}' was confirmed by a person in '{record.Id}'; GHOSTS confirms it in '{id}' too");
            }
            catch (ChronicleException ex) when (ex.Status is >= 400 and < 500 and not (408 or 409 or 429))
            {
                // Gone, or an entry Chronicle will not take however often it is sent: passed over, not tried again.
                _log.Warn($"The confirmation of '{confirmed.Of}' in '{record.Id}' is not carried to '{id}': {ex.Message}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"The confirmation of '{confirmed.Of}' in '{record.Id}' was not carried to '{id}': {ex.Message}; trying again later");
                unpublished.Add(id);
            }
        }
        return unpublished;
    }

    /// <summary>
    /// Clears what GHOSTS left on a scenario record when it still acted on scenarios: its assignments there are
    /// retracted (Chronicle copies a scenario's assignments into every execution made of it), the workflows drafted
    /// for its events and still waiting are set aside (and their events decided afresh in the scenario's executions
    /// that are not over), and the decisions, the cursor and a scenario row with no execution and no members that
    /// GHOSTS kept for it are removed. A scenario record GHOSTS kept nothing for is not
    /// read. Once cleared there is nothing kept, so this is done once; a Chronicle that does not answer, or does not
    /// take a retraction (another writer changed the assignment meanwhile), throws with everything kept, and it is
    /// done when the record is next heard of. True when something was cleared.
    /// </summary>
    public async Task<bool> ClearScenarioAsync(ChronicleSummary record, CancellationToken ct)
    {
        if (record.IsExecution) return false;
        var matches = await context.Set<ChronicleMatch>().Where(m => m.ChronicleId == record.Id).ToListAsync(ct);
        var cursor = await context.Set<ChronicleCursor>().FindAsync([record.Id], ct);
        var waiting = await context.Set<WorkflowDraft>().Where(d => d.ChronicleId == record.Id && d.Status == WorkflowDraft.Pending).ToListAsync(ct);
        var row = await context.Set<Scenario>().FirstOrDefaultAsync(x => x.ChronicleId == record.Id && x.Author == "chronicle"
            && !context.Set<Execution>().Any(e => e.ScenarioId == x.Id) && !context.Set<ScenarioMembership>().Any(m => m.ScenarioId == x.Id), ct);
        if (matches.Count == 0 && cursor == null && waiting.Count == 0 && row == null) return false;

        ChronicleException refused = null;
        try
        {
            var view = await chronicle.GetRecordAsync(record.Id, ct);
            foreach (var assignment in view.Assignments.Where(a => a.By == ChronicleWire.App && a.Of != null).ToList())
            {
                try
                {
                    await PublishAsync(chronicle, view, assignment.Of, assignment, null, ct);
                }
                catch (ChronicleException ex) when (ex.Status is >= 400 and < 500 and not 404)
                {
                    _log.Warn($"GHOSTS's assignment of '{assignment.Of}' stays on scenario record '{record.Id}' for now: {ex.Message}");
                    refused = ex;
                }
            }
        }
        catch (ChronicleException ex) when (ex.Status == 404)
        {
            // the record is gone from Chronicle, and its assignments with it
        }
        // An assignment left there would be copied into every execution made of the scenario: nothing is forgotten
        // until it is gone, so the record is cleared again when it is next heard of.
        if (refused != null) throw refused;

        foreach (var draft in waiting)
            draft.Status = WorkflowDraft.Superseded;
        // An execution that is not over may hold a copy of an assignment that waited for one of those drafts, which
        // nobody can approve now: its event is forgotten there, so the execution's next match decides it afresh.
        var drafted = waiting.Select(d => d.PlannedEventId).Distinct().ToList();
        var over = new[] { ExecutionStatus.Completed, ExecutionStatus.Failed, ExecutionStatus.Cancelled };
        var running = context.Set<Execution>().Where(e => e.ChronicleId != null && e.Scenario.ChronicleId == record.Id && !over.Contains(e.Status)).Select(e => e.ChronicleId);
        context.Set<ChronicleMatch>().RemoveRange(await context.Set<ChronicleMatch>()
            .Where(m => drafted.Contains(m.PlannedEventId) && running.Contains(m.ChronicleId)).ToListAsync(ct));
        context.Set<ChronicleMatch>().RemoveRange(matches);
        if (cursor != null) context.Set<ChronicleCursor>().Remove(cursor);
        if (row != null) context.Set<Scenario>().Remove(row);
        await context.SaveChangesAsync(ct);
        _log.Info($"Cleared what GHOSTS kept for scenario record '{record.Id}': GHOSTS acts on executions only");
        return true;
    }

    /// <summary>
    /// A decision made before for the event as it is now, which is made again with no model asked: Chronicle did not
    /// take it, the event lost its time for a while and has it back, or it was made in an earlier execution of the
    /// scenario. A drafted workflow a person has approved since carries the event out, and one they rejected leaves it
    /// to nobody, as when they decided; one still waiting is waited for, whichever execution of the scenario it was
    /// drafted in. Decided is false when the draft was set aside since, so the event is decided afresh.
    /// </summary>
    private async Task<(bool Decided, Decision Decision)> DecidedBeforeAsync(ChronicleSummary record, string plannedEventId, Decision decision, IReadOnlyList<WorkflowCatalogEntry> catalog, CancellationToken ct)
    {
        if (decision is not { State: NeedsApproval, Reference: not null }) return (true, decision);
        switch (await drafts.StatusAsync(record.Id, record.ScenarioId, plannedEventId, decision.Reference, ct))
        {
            case WorkflowDraft.Pending: return (true, decision);
            case WorkflowDraft.Rejected: return (true, null);
            case WorkflowDraft.Approved when catalog.FirstOrDefault(c => c.Ref == decision.Reference) is { } entry:
                return (true, new Decision(Confirmed, How(entry), entry.Ref));
            default: return (false, null);
        }
    }

    /// <summary>
    /// What GHOSTS decided for the event in an earlier execution of the record's scenario, so that nobody is asked, and
    /// no person has to confirm or approve, the same thing once per execution. It is taken from the execution last
    /// matched that has the event, by its id, as it is here (its fingerprint): the decision is GHOSTS's assignment of
    /// the event as that record has it now, with its state, how and reference, so one a person confirmed there is
    /// confirmed here, and none there is none here. One that waits for a drafted workflow is settled as in
    /// <see cref="DecidedBeforeAsync"/>, so the draft is approved once for every execution. Decided is false when there
    /// is no such execution, or its record is gone or no longer has the event so, and the event is decided afresh.
    /// <paramref name="earlier"/> keeps the records read during one match.
    /// </summary>
    private async Task<(bool Decided, Decision Decision)> DecidedEarlierAsync(ChronicleSummary record, PlannedEventItem e, string fingerprint,
        IReadOnlyList<WorkflowCatalogEntry> catalog, Dictionary<string, ChronicleRecordView> earlier, CancellationToken ct)
    {
        if (record.ScenarioId == null) return (false, null);
        var executions = drafts.RecordsOf(record.ScenarioId);
        var match = await context.Set<ChronicleMatch>()
            .Where(m => m.ChronicleId != record.Id && m.PlannedEventId == e.Id && m.Fingerprint == fingerprint && executions.Contains(m.ChronicleId))
            .OrderByDescending(m => m.MatchedAt).FirstOrDefaultAsync(ct);
        if (match == null) return (false, null);

        if (!earlier.TryGetValue(match.ChronicleId, out var view))
        {
            try
            {
                view = await chronicle.GetRecordAsync(match.ChronicleId, ct);
            }
            catch (ChronicleException ex) when (ex.Status == 404)
            {
                // the record is gone from Chronicle, so nothing is known of its assignments
            }
            earlier[match.ChronicleId] = view;
        }

        if (view?.PlannedEvents.FirstOrDefault(p => p.Id == e.Id) is not { } same || Fingerprint(view, same) != fingerprint) return (false, null);
        var assignment = view.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == e.Id);
        var decided = await DecidedBeforeAsync(record, e.Id, assignment == null ? null : new Decision(assignment.State, assignment.How, assignment.Reference), catalog, ct);
        if (decided.Decided) _log.Info($"'{e.Id}' in '{record.Id}' was decided in '{match.ChronicleId}'; GHOSTS decides the same here");
        return decided;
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
        return view.Cast.Any(p => Same(p.Id) || Same(p.Name)) || view.PersonaPools.Any(p => Same(p.Id) || Same(p.Name));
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
