// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NLog;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// Workflows a model drafts for planned events nothing in the catalog fits. A draft is checked and stored, and its
/// assignment needs approval; nothing reaches n8n until a person approves it. Approving imports it into n8n, adds it to
/// the catalog and confirms its assignment; rejecting retracts the assignment.
/// </summary>
public partial class WorkflowDrafts(DbContext context, ChronicleClient chronicle, WorkflowCatalog catalog, N8nClient n8n,
    IAuthoringModel model, IOptions<ScenarioAuthoringOptions> modelOptions)
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    private static readonly JsonSerializerOptions CatalogJson = new(JsonSerializerDefaults.Web);

    private const string Webhook = "n8n-nodes-base.webhook";

    /// <summary>The n8n webhook node's responseMode for "When Last Node Finishes"; its default, onReceived, answers at once.</summary>
    public const string AnswersWhenFinished = "lastNode";

    private const int DraftMaxTokens = 16000;

    private DbSet<WorkflowDraft> Drafts => context.Set<WorkflowDraft>();

    /// <summary>The catalog: the shipped workflows, then those approved from drafts.</summary>
    public async Task<IReadOnlyList<WorkflowCatalogEntry>> CatalogAsync(CancellationToken ct)
    {
        var approved = await Drafts.Where(d => d.Status == WorkflowDraft.Approved).OrderBy(d => d.DecidedAt).Select(d => d.Catalog).ToListAsync(ct);
        return catalog.Entries.Concat(approved.Select(c => JsonSerializer.Deserialize<WorkflowCatalogEntry>(c, CatalogJson) with { Workflow = null })).ToList();
    }

    public Task<List<WorkflowDraft>> ListAsync(CancellationToken ct) => Drafts.OrderByDescending(d => d.CreatedAt).ToListAsync(ct);

    public Task<WorkflowDraft> GetAsync(Guid id, CancellationToken ct) => Drafts.FirstOrDefaultAsync(d => d.Id == id, ct);

    /// <summary>
    /// Has the model draft a workflow and its catalog entry for <paramref name="e"/>, with the shipped event workflows as
    /// examples, and stores it when it passes <see cref="Validate"/>. A draft still waiting for the same event is set
    /// aside (superseded) and this one gets its own id, so approving the one a person looked at cannot approve this one.
    /// The copies of the one set aside are settled when this one's assignment is published (<see cref="SupersedeAsync"/>).
    /// Null when the model failed or its draft did not pass.
    /// </summary>
    public async Task<WorkflowDraft> DraftAsync(ChronicleRecordView view, PlannedEventItem e, CancellationToken ct)
    {
        var waiting = await Drafts.FirstOrDefaultAsync(d => d.ChronicleId == view.Id && d.PlannedEventId == e.Id && d.Status == WorkflowDraft.Pending, ct);
        var waitingId = waiting?.Id;
        var taken = (await CatalogAsync(ct)).Select(c => c.Ref)
            .Concat(await Drafts.Where(d => d.Status != WorkflowDraft.Rejected && d.Status != WorkflowDraft.Superseded && d.Id != waitingId).Select(d => d.Ref).ToListAsync(ct))
            .Where(r => r != null).ToHashSet();

        JsonObject reply;
        try
        {
            reply = await ChronicleMatching.ModelJsonAsync(model, modelOptions.Value.Model, DraftSystem, DraftPrompt(view, e), DraftMaxTokens, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.Warn($"The model could not draft a workflow for '{e.Id}' in '{view.Id}': {ex.Message}");
            return null;
        }

        var errors = Validate(reply, taken);
        if (errors.Count > 0)
        {
            _log.Warn($"The workflow drafted for '{e.Id}' in '{view.Id}' was not kept: {string.Join("; ", errors)}");
            return null;
        }

        var workflow = reply["workflow"]!.AsObject();
        var entry = reply["catalog"]!.AsObject();
        var draft = Drafts.Add(new WorkflowDraft { Id = Guid.NewGuid(), ChronicleId = view.Id, PlannedEventId = e.Id }).Entity;
        if (waiting != null) waiting.Status = WorkflowDraft.Superseded;
        draft.EventTitle = e.Title;
        draft.Fingerprint = ChronicleMatching.Fingerprint(view, e);
        draft.AssignmentId = view.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == e.Id)?.Id ?? $"as-{ChronicleWire.App}-{e.Id}";
        draft.Ref = (string)entry["ref"];
        draft.Name = (string)entry["name"];
        draft.Workflow = new JsonObject
        {
            ["name"] = workflow["name"]!.DeepClone(), ["nodes"] = workflow["nodes"]!.DeepClone(),
            ["connections"] = workflow["connections"]!.DeepClone(), ["settings"] = workflow["settings"]?.DeepClone() ?? new JsonObject()
        }.ToJsonString();
        draft.Catalog = entry.ToJsonString();
        draft.CreatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        _log.Info($"Drafted workflow '{draft.Ref}' for '{e.Id}' in '{view.Id}'; it waits for approval");
        return draft;
    }

    /// <summary>
    /// The records of the executions GHOSTS has built of a Chronicle scenario. A workflow drafted for an event in one
    /// of them is the draft for that event in each of them, so it is approved or rejected once.
    /// </summary>
    public IQueryable<string> RecordsOf(string scenarioChronicleId) =>
        context.Set<Execution>().Where(e => e.ChronicleId != null && scenarioChronicleId != null && e.Scenario.ChronicleId == scenarioChronicleId).Select(e => e.ChronicleId);

    /// <summary>
    /// The status of the last draft of this workflow made for the event, in the record or in another execution of its
    /// scenario; null when there is none.
    /// </summary>
    public Task<string> StatusAsync(string chronicleId, string scenarioChronicleId, string plannedEventId, string reference, CancellationToken ct)
    {
        var executions = RecordsOf(scenarioChronicleId);
        return Drafts.Where(d => (d.ChronicleId == chronicleId || executions.Contains(d.ChronicleId)) && d.PlannedEventId == plannedEventId && d.Ref == reference)
            .OrderByDescending(d => d.CreatedAt).Select(d => d.Status).FirstOrDefaultAsync(ct);
    }

    /// <summary>The draft still waiting that was made for the event as it is now (its fingerprint); null when there is none.</summary>
    public Task<WorkflowDraft> WaitingAsync(string chronicleId, string plannedEventId, string fingerprint, CancellationToken ct) =>
        Drafts.FirstOrDefaultAsync(d => d.ChronicleId == chronicleId && d.PlannedEventId == plannedEventId && d.Fingerprint == fingerprint && d.Status == WorkflowDraft.Pending, ct);

    /// <summary>
    /// Drafts still waiting for an event that something else now carries out, or that is gone, are set aside: every
    /// one but the draft of <paramref name="waitsFor"/>, the workflow the event's assignment waits for now, if any.
    /// Nobody can approve a draft set aside; the assignments that wait for it in the scenario's other executions are
    /// settled by <see cref="SettleCopiesAsync"/>.
    /// </summary>
    public async Task SupersedeAsync(string chronicleId, string plannedEventId, string waitsFor, CancellationToken ct)
    {
        foreach (var draft in await Drafts.Where(d => d.ChronicleId == chronicleId && d.PlannedEventId == plannedEventId && d.Status == WorkflowDraft.Pending && d.Ref != waitsFor).ToListAsync(ct))
            draft.Status = WorkflowDraft.Superseded;
        await context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Settles the copies, in the scenario's other execution records, of the assignments of every draft of the record
    /// that no longer waits (approved, rejected or set aside) and whose copies are not all settled yet. A copy is the
    /// assignment another execution of the scenario published for the same event while it waited for the same draft.
    /// This is where a draft set aside has its copies settled, and where one an approval or a rejection could not
    /// reach is tried again: each time the record is matched, until every execution record was settled
    /// (CopiesSettledAt). After that no other execution record is read for the draft.
    /// </summary>
    public async Task SettleCopiesAsync(string chronicleId, string scenarioChronicleId, CancellationToken ct)
    {
        var unsettled = await Drafts.Where(d => d.ChronicleId == chronicleId && d.Status != WorkflowDraft.Pending && d.CopiesSettledAt == null).ToListAsync(ct);
        if (unsettled.Count == 0 || !await ResolveCopiesAsync(scenarioChronicleId, chronicleId, unsettled.Select(d => d.PlannedEventId).Distinct().ToList(), ct)) return;
        foreach (var draft in unsettled)
            draft.CopiesSettledAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Imports the draft into n8n (once), which adds it to the catalog, and confirms its assignment in its record and
    /// in the copies of it that the scenario's other execution records hold. Approving an approved draft again imports
    /// nothing: it publishes the confirmation again, for when that failed the first time, and settles the copies again.
    /// When the event is no longer what the draft was made for, nothing is published for it (GHOSTS decides it when it
    /// matches the record), and each copy is still settled by <see cref="ResolveCopyAsync"/>, which confirms only a copy
    /// whose event is. AssignmentConfirmedAt says when the confirmation in the draft's own record last got through, and
    /// CopiesSettledAt when the copies were all settled.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such draft.</exception>
    /// <exception cref="InvalidOperationException">It was rejected or superseded, or it is not approved yet and its event has no time GHOSTS can keep or is not as it was drafted for, or n8n isn't configured.</exception>
    public async Task<WorkflowDraft> ApproveAsync(Guid id, string by, CancellationToken ct)
    {
        var draft = await GetAsync(id, ct) ?? throw new KeyNotFoundException($"There is no workflow draft {id}.");
        if (draft.Status is WorkflowDraft.Rejected or WorkflowDraft.Superseded)
            throw new InvalidOperationException($"Workflow draft {id} is {draft.Status.ToLowerInvariant()}; it cannot be approved.");

        var view = await chronicle.GetRecordAsync(draft.ChronicleId, ct);
        var e = view.PlannedEvents.FirstOrDefault(p => p.Id == draft.PlannedEventId);
        var changed = draft.Fingerprint != null && (e == null || ChronicleMatching.Fingerprint(view, e) != draft.Fingerprint);
        if (draft.N8nId == null)
        {
            // A draft waits while its event has no time GHOSTS can keep: the event's assignment says it is not
            // scheduled, and approving must not confirm it.
            if (e?.Unscheduled != null)
                throw new InvalidOperationException($"The event workflow draft {id} is for has no time GHOSTS can keep; give it a time, then approve the draft.");
            // Nor one whose event is gone or changed since, which GHOSTS decides again when it next matches the record.
            if (changed)
                throw new InvalidOperationException($"The event workflow draft {id} is for is not as it was when the draft was made; the draft cannot be approved.");

            draft.N8nId = await n8n.ImportAsync(draft.Workflow, ct);
            draft.Status = WorkflowDraft.Approved;
            draft.DecidedAt = DateTime.UtcNow;
            draft.DecidedBy = by;
            await context.SaveChangesAsync(ct);
            _log.Info($"{by} approved workflow draft '{draft.Ref}'; it is n8n workflow {draft.N8nId}");
        }

        if (e?.Unscheduled == null && !changed)
        {
            var entry = JsonSerializer.Deserialize<WorkflowCatalogEntry>(draft.Catalog, CatalogJson);
            await ChronicleMatching.PublishAsync(chronicle, view, draft.PlannedEventId, Assignment(view, draft),
                new ChronicleMatching.Decision(ChronicleMatching.Confirmed, ChronicleMatching.How(entry), draft.Ref), ct);
            draft.AssignmentConfirmedAt = DateTime.UtcNow;
            await context.SaveChangesAsync(ct);
        }
        // With a copy left unsettled, approving again, or the record's next match, tries it again.
        if (await ResolveCopiesAsync(view.SeededFrom?.FirstOrDefault(), draft.ChronicleId, [draft.PlannedEventId], ct)) draft.CopiesSettledAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return draft;
    }

    /// <summary>
    /// Sets the draft aside and retracts its assignment, in its record and in the copies of it that the scenario's
    /// other execution records hold, so nobody carries the event out until it changes.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no such draft.</exception>
    /// <exception cref="InvalidOperationException">It was approved already.</exception>
    public async Task<WorkflowDraft> RejectAsync(Guid id, string by, CancellationToken ct)
    {
        var draft = await GetAsync(id, ct) ?? throw new KeyNotFoundException($"There is no workflow draft {id}.");
        if (draft.Status == WorkflowDraft.Approved)
            throw new InvalidOperationException($"Workflow draft {id} is approved and in n8n already; it cannot be rejected.");

        if (draft.Status == WorkflowDraft.Pending)
        {
            draft.Status = WorkflowDraft.Rejected;
            draft.DecidedAt = DateTime.UtcNow;
            draft.DecidedBy = by;
            await context.SaveChangesAsync(ct);
            _log.Info($"{by} rejected workflow draft '{draft.Ref}'");
        }

        var view = await chronicle.GetRecordAsync(draft.ChronicleId, ct);
        var assignment = Assignment(view, draft);
        if (assignment is { State: ChronicleMatching.NeedsApproval } && assignment.Reference == draft.Ref)
            await ChronicleMatching.PublishAsync(chronicle, view, draft.PlannedEventId, assignment, null, ct);
        if (!await ResolveCopiesAsync(view.SeededFrom?.FirstOrDefault(), draft.ChronicleId, [draft.PlannedEventId], ct)) return draft;
        draft.CopiesSettledAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return draft;
    }

    /// <summary>
    /// Settles GHOSTS's assignments of the events in the scenario's execution records that are not over, other than
    /// <paramref name="chronicleId"/>, the drafts' own, each by <see cref="ResolveCopyAsync"/>. An execution that took
    /// its decision from another's while a draft waited would otherwise need approval forever. An execution record
    /// GHOSTS has not built yet is reached when it is first matched. Nothing is stored for a copy, so this is safe to
    /// repeat, and to run while the execution record is itself being matched. An execution record that can't be read
    /// or written is passed over, so it does not hold up the rest or the match of the drafts' record. False when one was.
    /// </summary>
    private async Task<bool> ResolveCopiesAsync(string scenarioChronicleId, string chronicleId, IReadOnlyCollection<string> plannedEventIds, CancellationToken ct)
    {
        var all = true;
        var over = new[] { ExecutionStatus.Completed, ExecutionStatus.Failed, ExecutionStatus.Cancelled };
        var records = await context.Set<Execution>()
            .Where(e => e.ChronicleId != null && e.ChronicleId != chronicleId && e.Scenario.ChronicleId == scenarioChronicleId && !over.Contains(e.Status))
            .Select(e => e.ChronicleId).ToListAsync(ct);
        foreach (var record in records)
        {
            try
            {
                var view = await chronicle.GetRecordAsync(record, ct);
                foreach (var copy in view.Assignments.Where(a => a.By == ChronicleWire.App && plannedEventIds.Contains(a.Of)).ToList())
                    await ResolveCopyAsync(view, copy, ct);
            }
            catch (ChronicleException ex) when (ex.Status == 404)
            {
                // the record is gone from Chronicle, so there is no copy to decide
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.Warn($"The copies in '{record}' could not be settled: {ex.Message}; they are settled when it, or the record the draft was made in, is next matched");
                all = false;
            }
        }
        return all;
    }

    /// <summary>
    /// Settles an execution record's assignment that still needs approval by the drafts of the workflow it names that
    /// were made for its event as the event is here, in this record or in another execution of its scenario: it is confirmed when one was
    /// approved, left waiting while one still waits, and retracted when each was rejected or set aside, since nobody can
    /// approve it then. A draft of another record, or one made for the event when it was otherwise (which may have the
    /// same ref), settles nothing here, and an assignment that names no such draft is left alone.
    /// </summary>
    public async Task ResolveCopyAsync(ChronicleRecordView view, AssignmentItem copy, CancellationToken ct)
    {
        if (copy is not { State: ChronicleMatching.NeedsApproval, Reference: not null }) return;
        if (view.PlannedEvents.FirstOrDefault(p => p.Id == copy.Of) is not { } e) return;
        var executions = RecordsOf(view.SeededFrom?.FirstOrDefault());
        var fingerprint = ChronicleMatching.Fingerprint(view, e);
        var named = await Drafts.Where(d => d.Ref == copy.Reference && d.PlannedEventId == copy.Of
                                            && (d.ChronicleId == view.Id || executions.Contains(d.ChronicleId))
                                            && (d.Fingerprint == null || d.Fingerprint == fingerprint)).ToListAsync(ct);
        var approved = named.FirstOrDefault(d => d.Status == WorkflowDraft.Approved);
        if (named.Count == 0 || (approved == null && named.Any(d => d.Status == WorkflowDraft.Pending))) return;

        var decision = approved == null
            ? null
            : new ChronicleMatching.Decision(ChronicleMatching.Confirmed, ChronicleMatching.How(JsonSerializer.Deserialize<WorkflowCatalogEntry>(approved.Catalog, CatalogJson)), approved.Ref);
        await ChronicleMatching.PublishAsync(chronicle, view, copy.Of, copy, decision, ct);
    }

    private static AssignmentItem Assignment(ChronicleRecordView view, WorkflowDraft draft) =>
        view.Assignments.FirstOrDefault(a => a.Id == draft.AssignmentId)
        ?? view.Assignments.FirstOrDefault(a => a.By == ChronicleWire.App && a.Of == draft.PlannedEventId);

    /// <summary>
    /// What is wrong with a model's draft: it must hold a workflow (a name, nodes each with a unique name, a type, a
    /// position and parameters, and connections between nodes it has) started by exactly one POST webhook that answers
    /// when the last node finishes (so a step that fails is reported as the event failing), and a catalog
    /// entry whose ref is that webhook's path, is not taken, and which says what it handles and does.
    /// </summary>
    public static List<string> Validate(JsonObject reply, IReadOnlySet<string> takenRefs)
    {
        var errors = new List<string>();
        if (reply["workflow"] is not JsonObject workflow) { errors.Add("there is no workflow object"); workflow = null; }
        if (reply["catalog"] is not JsonObject entry) { errors.Add("there is no catalog object"); entry = null; }
        if (workflow == null || entry == null) return errors;

        if (!IsText(workflow["name"])) errors.Add("the workflow has no name");
        var names = new HashSet<string>();
        string path = null;
        var webhooks = 0;
        if (workflow["nodes"] is not JsonArray { Count: > 0 } nodes)
        {
            errors.Add("the workflow has no nodes");
            nodes = [];
        }
        foreach (var node in nodes)
        {
            if (node is not JsonObject n || !IsText(n["name"]) || !IsText(n["type"]))
            {
                errors.Add("a node has no name or type");
                continue;
            }
            var name = (string)n["name"];
            if (!names.Add(name)) errors.Add($"two nodes are named '{name}'");
            if (n["parameters"] is not JsonObject) errors.Add($"node '{name}' has no parameters");
            if (n["position"] is not JsonArray { Count: 2 }) errors.Add($"node '{name}' has no position");
            if ((string)n["type"] != Webhook) continue;
            webhooks++;
            path = n["parameters"]?["path"] is { } p && IsText(p) ? (string)p : null;
            if (path == null) errors.Add("the webhook has no path");
            if (!string.Equals(n["parameters"]?["httpMethod"]?.ToString(), "POST", StringComparison.OrdinalIgnoreCase))
                errors.Add("the webhook does not take POST");
            // n8n answers a webhook as soon as it is called unless told otherwise, and GHOSTS takes the answer as the event carried out.
            if (n["parameters"]?["responseMode"]?.ToString() != AnswersWhenFinished)
                errors.Add($"the webhook does not answer when the last node finishes (responseMode {AnswersWhenFinished})");
        }
        if (webhooks != 1) errors.Add($"the workflow has {webhooks} webhooks, not one");

        if (workflow["connections"] is not JsonObject connections)
            errors.Add("the workflow has no connections");
        else
            foreach (var (from, outputs) in connections)
            {
                if (!names.Contains(from)) errors.Add($"a connection leaves '{from}', which is not a node");
                var targets = (outputs?["main"] as JsonArray ?? []).OfType<JsonArray>().SelectMany(o => o).Select(t => t?["node"]?.ToString());
                foreach (var to in targets.Where(t => !names.Contains(t ?? string.Empty)))
                    errors.Add($"a connection goes to '{to}', which is not a node");
            }

        var reference = IsText(entry["ref"]) ? (string)entry["ref"] : null;
        if (reference == null || !Ref().IsMatch(reference)) errors.Add("the catalog entry's ref is not lowercase letters, digits and dashes");
        else if (reference != path) errors.Add($"the catalog entry's ref '{reference}' is not the webhook's path '{path}'");
        else if (takenRefs.Contains(reference)) errors.Add($"the ref '{reference}' is taken");
        if (!IsText(entry["name"])) errors.Add("the catalog entry has no name");
        if (!IsText(entry["description"])) errors.Add("the catalog entry has no description");
        if (entry["handles"] is not JsonArray { Count: > 0 } handles || handles.Any(h => h is not JsonObject || !IsText(h["action"])))
            errors.Add("the catalog entry does not say what it handles");
        if (entry["inputs"] is not JsonArray inputs || inputs.Any(i => i is not JsonObject || !IsText(i["name"])))
            errors.Add("the catalog entry does not list its inputs");
        return errors;
    }

    private static bool IsText(JsonNode node) => node?.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string)node);

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Ref();

    private const string DraftSystem = """
        You write n8n workflows for GHOSTS, which simulates the people (NPCs) of a cyber exercise. A workflow carries out
        one kind of event for an execution's NPCs. It starts with exactly one webhook node (type n8n-nodes-base.webhook,
        httpMethod POST, responseMode lastNode so that a failed step fails the call); GHOSTS calls it with ?executionId=&timelineItemId= in the query string and the event in the
        JSON body: executionId, timelineItemId, timelineItemNumber, description, plannedEventId, title, channel, from,
        to (a list), content, targets and expectedResponse. It reaches GHOSTS's API and the NPCs' services as the example
        workflows do. Answer with one JSON object and nothing else:
        {"workflow": {"name": ..., "nodes": [...], "connections": {...}, "settings": {"executionOrder": "v1"}},
         "catalog": {"ref": "the webhook's path, lowercase words joined by dashes", "name": ..., "handles": [{"channel": ..., "action": ...}],
                     "inputs": [{"name": ..., "required": true or false, "description": ...}], "description": "what it does, in plain words"}}
        """;

    /// <summary>The event, and the shipped workflows an event starts (those with a POST webhook), each with its catalog entry.</summary>
    private string DraftPrompt(ChronicleRecordView view, PlannedEventItem e)
    {
        var examples = new JsonArray();
        foreach (var entry in catalog.Entries.Where(c => c.Ref != null))
        {
            var json = WorkflowCatalog.WorkflowJson(entry.Workflow);
            if (json == null) continue;
            var workflow = JsonNode.Parse(json)!;
            var post = (workflow["nodes"] as JsonArray ?? []).Any(n => (string)n?["type"] == Webhook
                && string.Equals(n?["parameters"]?["httpMethod"]?.ToString(), "POST", StringComparison.OrdinalIgnoreCase));
            if (post) examples.Add(new JsonObject { ["catalog"] = JsonSerializer.SerializeToNode(entry, CatalogJson), ["workflow"] = workflow });
        }

        return new JsonObject
        {
            ["event"] = JsonSerializer.SerializeToNode(e, ChronicleWire.Options),
            ["personas"] = new JsonArray(view.Personas.Select(p => (JsonNode)p.Name).ToArray()),
            ["personaPools"] = new JsonArray(view.PersonaPools.Select(p => (JsonNode)p.Name).ToArray()),
            ["examples"] = examples
        }.ToJsonString();
    }
}
