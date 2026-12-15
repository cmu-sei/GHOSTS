// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Animator;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using NLog;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// What GHOSTS does with a Chronicle record. A scenario record is listed as one thin scenario row, as soon as it is
/// heard of. The first entry GHOSTS hears of an execution record builds a GHOSTS execution from the record, under its
/// scenario's row, with a timeline item for each planned event
/// GHOSTS has a confirmed assignment for, and an NPC for each persona and each member of a persona pool. A planned event
/// or assignment added or changed later brings the timeline up to date, and the milestones start, pause, resume and end
/// it through ExecutionService. Every step is safe to repeat, so an entry heard twice changes nothing the second time.
/// Deciding who carries out a scenario record's events is ChronicleMatching's.
/// </summary>
public class ChronicleExecutions(DbContext context, IExecutionService executions, ChronicleClient chronicle)
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    /// <summary>Items that have not been carried out yet, so a change to their planned event still reaches them.</summary>
    private static readonly string[] NotYetCarriedOut = ["Pending", "Queued"];

    private static readonly ExecutionStatus[] Over = [ExecutionStatus.Completed, ExecutionStatus.Failed, ExecutionStatus.Cancelled];

    /// <summary>What marks an item that GHOSTS stopped because its planned event or assignment went away.</summary>
    public const string WithdrawnBy = "chronicle";

    private static readonly object NpcGeneration = new();

    /// <summary>
    /// Records are followed side by side, and two executions of one Chronicle scenario may be first heard of together.
    /// One API process follows Chronicle, so finding or making the scenario's row one at a time keeps it to one row.
    /// </summary>
    private static readonly SemaphoreSlim ThinScenarios = new(1, 1);

    private DbSet<Execution> Executions => context.Set<Execution>();
    private DbSet<Scenario> Scenarios => context.Set<Scenario>();
    private DbSet<ChronicleCursor> Cursors => context.Set<ChronicleCursor>();

    /// <summary>
    /// The last entry handled on a record; 0 when none has been. A record with no cursor gets one here: the link asks
    /// this, on the one task that follows the record, before the record is matched or an entry of it is handled, so
    /// matching and entry handling, which run side by side, never both make it.
    /// </summary>
    public async Task<long> CursorAsync(string chronicleId, CancellationToken ct)
    {
        var cursor = await Cursors.FindAsync([chronicleId], ct);
        if (cursor != null) return cursor.Sequence;
        Cursors.Add(new ChronicleCursor { ChronicleId = chronicleId, UpdatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync(ct);
        return 0;
    }

    public async Task AdvanceAsync(string chronicleId, long sequence, CancellationToken ct)
    {
        var cursor = await Cursors.FindAsync([chronicleId], ct);
        // The link has made the cursor already (CursorAsync); only a caller that advances a record it does not follow,
        // as a test does, has none.
        if (cursor == null) Cursors.Add(cursor = new ChronicleCursor { ChronicleId = chronicleId });
        cursor.Sequence = Math.Max(cursor.Sequence, sequence);
        cursor.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
    }

    /// <summary>Whether the record's GHOSTS execution is over, so there is nothing more to follow.</summary>
    public Task<bool> FinishedAsync(string chronicleId, CancellationToken ct) =>
        Executions.AnyAsync(e => e.ChronicleId == chronicleId && Over.Contains(e.Status), ct);

    /// <summary>
    /// Lists a scenario record as a GHOSTS scenario, before it has an execution: its thin row, which its executions
    /// will share. An execution record is listed when it is built.
    /// </summary>
    public async Task ListAsync(ChronicleSummary record, CancellationToken ct)
    {
        if (!record.IsExecution) await ThinScenarioAsync(record, record.Name, ct);
    }

    /// <summary>
    /// Handles one entry of <paramref name="record"/>. Returns false when the record needs following no longer: its
    /// execution is over, or it had ended before GHOSTS heard of it. A new thin scenario row is named
    /// <paramref name="scenarioName"/>, the Chronicle scenario's name, or its id when that is null.
    /// </summary>
    public async Task<bool> HandleAsync(ChronicleSummary record, ChronicleEntry entry, string scenarioName, CancellationToken ct)
    {
        if (!record.IsExecution) return true;

        var execution = await Executions.Include(e => e.TimelineItems).FirstOrDefaultAsync(e => e.ChronicleId == record.Id, ct);
        if (execution == null)
        {
            var view = await chronicle.GetRecordAsync(record.Id, ct);
            if (view.Milestones.Any(m => m.Type == "end"))
            {
                _log.Info($"Chronicle execution '{record.Id}' ended before GHOSTS heard of it; nothing to build");
                return false;
            }
            execution = await CreateAsync(record, view, scenarioName, ct);
        }
        else if (entry.Kind is "plannedEvent" or "assignment" && entry.Sequence > execution.ChronicleSequence)
        {
            Reconcile(execution, await chronicle.GetRecordAsync(record.Id, ct), await UnapprovedDraftsAsync(ct));
            await context.SaveChangesAsync(ct);
        }

        if (entry.Kind == "milestone" && entry.Op == "add" && entry.Item is { } item)
            await FollowAsync(execution, item.Deserialize<MilestoneItem>(ChronicleWire.Options), ct);

        return !Over.Contains(execution.Status);
    }

    private async Task<Execution> CreateAsync(ChronicleSummary record, ChronicleRecordView view, string scenarioName, CancellationToken ct)
    {
        var scenario = await ThinScenarioAsync(record, scenarioName, ct);
        var now = DateTime.UtcNow;
        var execution = new Execution
        {
            ScenarioId = scenario.Id,
            Name = string.IsNullOrEmpty(view.Name) ? record.Name : view.Name,
            Description = view.Description ?? string.Empty,
            Status = ExecutionStatus.Created,
            CreatedAt = now,
            ChronicleId = record.Id
        };
        execution.Events.Add(new ExecutionEvent
        {
            Timestamp = now,
            EventType = "Created",
            Description = $"Execution '{execution.Name}' created from Chronicle record '{record.Id}'",
            Data = JsonSerializer.Serialize(new { chronicleId = record.Id, scenarioId = record.ScenarioId }),
            Severity = "Info"
        });
        Executions.Add(execution);
        Reconcile(execution, view, await UnapprovedDraftsAsync(ct));
        AddNpcs(execution, scenario, view);

        await context.SaveChangesAsync(ct);
        _log.Info($"Created execution {execution.Id} from Chronicle record '{record.Id}': {execution.TimelineItems.Count} item(s) for GHOSTS");
        return execution;
    }

    /// <summary>
    /// The one scenario row for a Chronicle scenario: executions, permissions, duration and NPC seating hang off a
    /// scenario, so every execution of the same Chronicle scenario shares it. It holds no timeline of its own. An
    /// execution can be heard of before its scenario record is listed, so a name nobody passed is read from Chronicle,
    /// and a row that still got its id for a name is renamed when the name is known.
    /// </summary>
    private async Task<Scenario> ThinScenarioAsync(ChronicleSummary record, string name, CancellationToken ct)
    {
        var chronicleScenarioId = record.ScenarioId ?? record.Id;
        await ThinScenarios.WaitAsync(ct);
        try
        {
            var scenario = await Scenarios.FirstOrDefaultAsync(s => s.ChronicleId == chronicleScenarioId, ct);
            if (scenario == null)
            {
                if (string.IsNullOrWhiteSpace(name) && record.ScenarioId != null)
                    name = await ScenarioNameAsync(record.ScenarioId, ct);
                var now = DateTime.UtcNow;
                scenario = new Scenario
                {
                    Name = string.IsNullOrWhiteSpace(name) ? chronicleScenarioId : name,
                    Description = $"Executions of the Chronicle scenario '{chronicleScenarioId}'. Its plan is in Chronicle.",
                    Author = "chronicle",
                    CreatedAt = now,
                    UpdatedAt = now,
                    PublishedAt = now,
                    ChronicleId = chronicleScenarioId
                };
                Scenarios.Add(scenario);
            }
            else if (scenario.Name == chronicleScenarioId && !string.IsNullOrWhiteSpace(name) && name != chronicleScenarioId)
            {
                scenario.Name = name;
                scenario.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                return scenario;
            }

            await context.SaveChangesAsync(ct);
            return scenario;
        }
        finally
        {
            ThinScenarios.Release();
        }
    }

    /// <summary>The scenario record's name, from Chronicle; null when it can't be read, which must not stop the execution being built.</summary>
    private async Task<string> ScenarioNameAsync(string chronicleScenarioId, CancellationToken ct)
    {
        try
        {
            return (await chronicle.GetRecordAsync(chronicleScenarioId, ct)).Name;
        }
        catch (ChronicleException ex)
        {
            _log.Info($"The name of Chronicle scenario '{chronicleScenarioId}' could not be read ({ex.Message}); its id is used");
            return null;
        }
    }

    /// <summary>
    /// Brings the execution's items up to the record: an item for each planned event GHOSTS has a confirmed assignment
    /// for, updated while it has not been carried out yet, and withdrawn (Skipped) when its event or assignment is gone.
    /// Events nobody assigned to GHOSTS get no item: they are someone else's to carry out. Nor does one whose assignment
    /// names a drafted workflow nobody has approved, even if a person confirmed the assignment in Mission Control, or
    /// whose assignment only says GHOSTS has not scheduled it, which names nothing to do. Nor
    /// does an event with no id, or one with no offset or an offset before the start: GHOSTS schedules by offset only,
    /// so such an event stays unscheduled rather than happening at the start, whoever confirmed its assignment.
    /// </summary>
    private static void Reconcile(Execution execution, ChronicleRecordView view, IReadOnlySet<string> unapproved)
    {
        var ours = view.OursToCarryOut.Where(a => a.Value.Reference == null || !unapproved.Contains(a.Value.Reference))
            .Where(a => a.Value.How is not (ChronicleMatching.NoTime or ChronicleMatching.BadTime))
            .ToDictionary(a => a.Key, a => a.Value);
        var cast = new Cast(view.World ?? [], view.Personas, view.PersonaPools);
        var assigned = view.PlannedEvents.Where(e => e.Id != null && ours.ContainsKey(e.Id)).ToList();
        foreach (var e in assigned.Where(e => e.Unscheduled != null))
            _log.Info($"'{e.Id}' in '{view.Id}' has no offset GHOSTS can schedule; GHOSTS leaves it unscheduled");
        var events = assigned
            .Where(e => e.Unscheduled == null)
            .OrderBy(e => e.Offset) // a stable sort: events at one time keep the record's order
            .ToList();

        var items = execution.TimelineItems;
        var next = items.Count == 0 ? 1 : items.Max(i => i.Number) + 1;
        var now = DateTime.UtcNow;
        foreach (var e in events)
        {
            var item = items.FirstOrDefault(i => i.ChroniclePlannedEventId == e.Id);
            if (item == null)
            {
                item = new ExecutionTimelineItem { Number = next++, CreatedAt = now };
                items.Add(item);
            }
            else if (!NotYetCarriedOut.Contains(item.Status) && !(item.Status == "Skipped" && item.CompletedBy == WithdrawnBy))
            {
                continue;
            }

            Fill(item, e, ours[e.Id], cast);
        }

        var planned = events.Select(e => e.Id).ToHashSet();
        foreach (var item in items.Where(i => i.ChroniclePlannedEventId != null && !planned.Contains(i.ChroniclePlannedEventId) && NotYetCarriedOut.Contains(i.Status)))
        {
            item.Status = "Skipped";
            item.CompletedBy = WithdrawnBy;
            item.CompletedAt = now;
        }

        execution.ChronicleSequence = Math.Max(execution.ChronicleSequence, view.LastSequence);
    }

    /// <summary>The refs of drafted workflows that are not approved, and so not in n8n; an approved draft's ref is never among them.</summary>
    private async Task<IReadOnlySet<string>> UnapprovedDraftsAsync(CancellationToken ct)
    {
        var drafts = await context.Set<WorkflowDraft>().Select(d => new { d.Ref, d.Status }).ToListAsync(ct);
        var approved = drafts.Where(d => d.Status == WorkflowDraft.Approved).Select(d => d.Ref).ToHashSet();
        return drafts.Where(d => d.Ref != null && !approved.Contains(d.Ref)).Select(d => d.Ref).ToHashSet();
    }

    /// <summary>The record's World, and its personas and pools: who an event's actor is.</summary>
    private record Cast(List<JsonElement> World, List<PersonaItem> Personas, List<PersonaPoolItem> Pools)
    {
        public PersonaItem Persona(string actor) => Personas.FirstOrDefault(p => Same(p.Id, actor) || Same(p.Name, actor));

        public PersonaPoolItem Pool(string actor) => Pools.FirstOrDefault(p => Same(p.Id, actor) || Same(p.Name, actor));

        /// <summary>The name of the World item with this id, such as a service's; null when there is none.</summary>
        public string NameOf(string id) =>
            World.Where(i => ChronicleMatching.Text(i, "id") == id).Select(i => ChronicleMatching.Text(i, "name")).FirstOrDefault();

        private static bool Same(string a, string b) => a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An item from a planned event: its offset, title, phase, expected response and inject in the item's extras (so
    /// the workflow webhook carries them), carried out by the assignment's workflow when it names one, else by the
    /// execution's NPCs (doing the handler an "npc:{HandlerType}" reference names). An inject from a persona names the persona, so a workflow can find the NPC playing it.
    /// An event with influence activity and no inject carries that in the inject's shape. One the NPCs carry out goes
    /// only to the NPCs its actor names, and a browser opens the address it names.
    /// </summary>
    private static void Fill(ExecutionTimelineItem item, PlannedEventItem e, AssignmentItem assignment, Cast cast)
    {
        var reference = string.IsNullOrWhiteSpace(assignment.Reference) ? null : assignment.Reference;
        var handler = reference?.StartsWith(ChronicleMatching.NpcPrefix) == true ? reference[ChronicleMatching.NpcPrefix.Length..] : null;
        var workflow = handler == null ? reference : null;
        var inject = e.Inject == null
            ? InfluenceAsInject(e.Influence, cast)
            : new EventInjectDto(e.Inject.Channel, cast.Persona(e.Inject.From)?.Name ?? e.Inject.From,
                e.Inject.To is { Count: > 0 } ? e.Inject.To : null, e.Inject.Content);
        var targets = workflow == null ? Targets(ChronicleMatching.Text(e.Influence, "actorId") ?? e.Inject?.From, cast) : null;
        var action = handler == null ? null : Action(handler, inject?.Content);

        item.ChroniclePlannedEventId = e.Id;
        item.Time = e.Time;
        item.Description = e.Title ?? e.Id;
        item.Assigned = "Green Cell";
        item.AutomationKind = workflow != null ? "Workflow" : "MachineUpdate";
        item.WorkflowId = workflow;
        item.TriggerKind = TriggerKind.PointInTime;
        item.Status = "Pending";
        item.CompletedAt = null;
        item.CompletedBy = null;
        item.Extras = ScenarioExtras.Write(new EventExtrasDto(Id: e.Id, Title: e.Title, ExpectedResponse: e.ExpectedResponse, Inject: inject, Phase: e.Phase,
            Execution: action == null && targets == null ? null : new EventExecutionDto(Action: action, Targets: targets)));
    }

    /// <summary>
    /// Influence activity as the workflows read an event: its text as the content, its actor (a persona or pool, by
    /// name) as who it is from, and where it happens as the channel: the service's name when it names one, else chat
    /// for a message and social for anything else, as it was matched. Content that is an item (contentId) is not read.
    /// </summary>
    private static EventInjectDto InfluenceAsInject(JsonElement? influence, Cast cast)
    {
        if (influence is not { ValueKind: JsonValueKind.Object }) return null;
        var actor = ChronicleMatching.Text(influence, "actorId");
        var service = ChronicleMatching.Text(influence, "serviceId");
        var channel = service != null
            ? cast.NameOf(service) ?? service
            : string.Equals(ChronicleMatching.Text(influence, "action"), "message", StringComparison.OrdinalIgnoreCase) ? "chat" : "social";
        return new EventInjectDto(channel, cast.Persona(actor)?.Name ?? cast.Pool(actor)?.Name ?? actor, null, ChronicleMatching.Text(influence, "text"));
    }

    /// <summary>
    /// The NPCs that carry out an event: the one playing the persona its actor names, or the members of the pool it
    /// names (their Team is the pool's name). Null, which is every NPC of the execution, when it names neither.
    /// </summary>
    private static TargetsDto Targets(string actor, Cast cast)
    {
        if (cast.Persona(actor) is { } persona)
            return new TargetsDto(Npcs: [string.Join(' ', NameWords(persona))]);
        return cast.Pool(actor) is { Name: not null } pool ? new TargetsDto(Pools: [pool.Name]) : null;
    }

    /// <summary>
    /// What the NPC's client runs. A browser opens the address the event names; with none, and for any other handler,
    /// the handler does what it does when it is given no command.
    /// </summary>
    private static NpcActionDto Action(string handler, string content)
    {
        var address = handler.StartsWith("Browser", StringComparison.Ordinal) ? Address(content) : null;
        return address == null ? new NpcActionDto(Handler: handler) : new NpcActionDto(Handler: handler, Commands: ["browse"], CommandArgs: [address]);
    }

    /// <summary>The first http or https address in the text, or the text itself when it is only a host name, such as news.example.</summary>
    private static string Address(string content)
    {
        var words = (content ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('.', ',', ';', ':', '(', ')', '<', '>', '"', '\'')).ToList();
        var address = words.FirstOrDefault(w => w.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || w.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        if (address != null) return address;
        return words.Count == 1 && words[0].Contains('.') && Uri.TryCreate("http://" + words[0], UriKind.Absolute, out var uri) && uri.Host.Contains('.')
            ? uri.ToString()
            : null;
    }

    /// <summary>A persona's name as its NPC's first and last name, so an event's target names the NPC as the NPC is named.</summary>
    private static string[] NameWords(PersonaItem persona) =>
        (persona.Name ?? persona.Id ?? string.Empty).Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// An NPC for each persona, named as the persona is, and for each member of a pool its personas don't already fill.
    /// Team is the pool's name (or the persona's role), so an event's pool targets reach them.
    /// </summary>
    private void AddNpcs(Execution execution, Scenario scenario, ChronicleRecordView view)
    {
        var pools = view.PersonaPools.Where(p => p.Id != null).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var created = new List<NpcRecord>();

        NpcRecord Generate(string team)
        {
            NpcRecord npc;
            // Npc.Generate builds the profile in a static, and records are followed side by side.
            lock (NpcGeneration)
                npc = NpcRecord.TransformToNpc(Npc.Generate(MilitaryUnits.GetServiceBranch()));
            npc.Id = npc.NpcProfile.Id;
            npc.CreatedUtc = DateTime.UtcNow;
            npc.ScenarioId = scenario.Id;
            npc.Execution = execution;
            npc.Campaign = scenario.Name;
            npc.Enclave = execution.Name;
            npc.Team = team;
            context.Set<NpcRecord>().Add(npc);
            created.Add(npc);
            return npc;
        }

        foreach (var persona in view.Personas)
        {
            var npc = Generate(persona.PoolId != null && pools.TryGetValue(persona.PoolId, out var pool) ? pool.Name : persona.Role);
            var words = NameWords(persona);
            npc.NpcProfile.Name.First = words.ElementAtOrDefault(0);
            npc.NpcProfile.Name.Middle = null;
            npc.NpcProfile.Name.Last = words.ElementAtOrDefault(1);
        }

        foreach (var pool in pools.Values)
        {
            var filled = view.Personas.Count(p => p.PoolId == pool.Id);
            for (var i = filled; i < pool.Count; i++)
                Generate(pool.Name);
        }

        NpcCohortLinker.Link(context, created);
        if (created.Count == 0) return;
        execution.Events.Add(new ExecutionEvent
        {
            Timestamp = DateTime.UtcNow,
            EventType = "UserPoolsGenerated",
            Description = $"Generated {created.Count} NPC(s) from the Chronicle record's {view.Personas.Count} persona(s) and {pools.Count} pool(s)",
            Data = "{}",
            Severity = "Info"
        });
    }

    /// <summary>
    /// A milestone drives the execution through ExecutionService, then its clock is set to the milestone's time, so an
    /// entry heard late doesn't shift the clock. A milestone the execution is already past (heard twice) changes nothing.
    /// </summary>
    private async Task FollowAsync(Execution execution, MilestoneItem milestone, CancellationToken ct)
    {
        if (milestone == null) return;
        var at = milestone.At.UtcDateTime < DateTime.UtcNow ? milestone.At.UtcDateTime : DateTime.UtcNow;

        switch (milestone.Type)
        {
            case "start" when execution.Status == ExecutionStatus.Created:
                await executions.StartAsync(execution.Id, ct);
                execution.StartedAt = at;
                break;
            case "pause" when execution.Status == ExecutionStatus.Running:
                await executions.PauseAsync(execution.Id, ct);
                execution.PausedAt = at;
                break;
            case "resume" when execution.Status == ExecutionStatus.Paused:
                var pausedAt = execution.PausedAt ?? at;
                var pausedBefore = execution.PausedSeconds;
                await executions.StartAsync(execution.Id, ct);
                execution.PausedSeconds = pausedBefore + Math.Max(0, (at - pausedAt).TotalSeconds);
                break;
            case "end" when !Over.Contains(execution.Status):
                await executions.StopAsync(execution.Id, false, ct);
                execution.CompletedAt = at;
                break;
            default:
                return;
        }

        await context.SaveChangesAsync(ct);
        _log.Info($"Execution {execution.Id} followed Chronicle milestone '{milestone.Type}' of '{execution.ChronicleId}'");
    }
}
