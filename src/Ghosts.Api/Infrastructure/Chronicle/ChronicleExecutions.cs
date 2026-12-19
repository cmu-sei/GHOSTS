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
/// What GHOSTS does with a Chronicle execution record. The first entry GHOSTS hears of one builds a GHOSTS execution
/// from the record, under one thin scenario row for its scenario, made with the scenario's first execution, with a
/// timeline item for each planned event
/// GHOSTS has a confirmed assignment for, and an NPC for each persona and each member of a persona pool. A planned event
/// or assignment added or changed later brings the timeline up to date, and the milestones start, pause, resume and end
/// it through ExecutionService. Every step is safe to repeat, so an entry heard twice changes nothing the second time.
/// Deciding who carries out the record's events is ChronicleMatching's. Nothing is done with a scenario record.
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

        else if (entry.Kind is "persona" or "personaPool" && entry.Part == "world")
        {
            // Someone was added, or a pool grew, after the execution was built.
            var scenario = await Scenarios.FirstAsync(s => s.Id == execution.ScenarioId, ct);
            await SyncNpcsAsync(execution, scenario, await chronicle.GetRecordAsync(record.Id, ct), ct);
            await context.SaveChangesAsync(ct);
        }

        else if (entry.Kind == "realization")
        {
            // The network was built: the NPCs get the machines they sit at.
            Seat(await context.Set<NpcRecord>().Where(n => n.ExecutionId == execution.Id).ToListAsync(ct), await chronicle.GetRecordAsync(record.Id, ct));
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
        await SyncNpcsAsync(execution, scenario, view, ct);

        await context.SaveChangesAsync(ct);
        _log.Info($"Created execution {execution.Id} from Chronicle record '{record.Id}': {execution.TimelineItems.Count} item(s) for GHOSTS");
        return execution;
    }

    /// <summary>
    /// The one scenario row for a Chronicle scenario: executions, permissions, duration and NPC seating hang off a
    /// scenario, so every execution of the same Chronicle scenario shares it. It is made when the first of them is
    /// built, and holds no timeline of its own. An execution can be heard of before its scenario record is, so a name
    /// nobody passed is read from Chronicle, and a row that still got its id for a name is renamed when the name is known.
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
        var cast = new Cast(view.World ?? [], view.Cast, view.PersonaPools);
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
            return new TargetsDto(Npcs: persona.Id != null ? [persona.Id, string.Join(' ', NameWords(persona))] : [string.Join(' ', NameWords(persona))]);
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
    /// The execution's NPCs as the record's World has them now: one for each persona, who is the person the scenario
    /// says (name, job, employer, mail account), and for each pool enough made-up members of the same employer and job
    /// to make its count. Team is the pool's name (or the persona's role), so an event's pool targets reach them. None
    /// gets a military background: the scenario says who these people are. What is there already is left as it is, so
    /// this is run again whenever a persona or pool changes; an NPC is never removed, since it may have acted.
    /// </summary>
    private async Task SyncNpcsAsync(Execution execution, Scenario scenario, ChronicleRecordView view, CancellationToken ct)
    {
        var pools = view.PersonaPools.Where(p => p.Id != null).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var organizations = view.Organizations.Where(o => o.Id != null).GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var services = view.Services.Where(v => v.Id != null).GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
        var existing = execution.Id == 0 ? [] : await context.Set<NpcRecord>().Where(n => n.ExecutionId == execution.Id).ToListAsync(ct);
        var created = new List<NpcRecord>();

        // The domain of the scenario's mail: an account's own when it is a whole address, else the mail service's.
        string MailDomain(PersonaAccount account)
        {
            if (account?.Username?.Split('@') is { Length: 2 } address) return address[1];
            var service = account != null && IsMail(account.ServiceId) ? services[account.ServiceId]
                : services.Values.FirstOrDefault(v => string.Equals(v.ServiceType, "Email", StringComparison.OrdinalIgnoreCase));
            var host = service?.Address?.Trim().TrimEnd('.');
            if (string.IsNullOrEmpty(host)) return null;
            // mail.kbwa.org is the server; the mailboxes are at kbwa.org.
            var labels = host.Split('.');
            return labels.Length > 2 ? string.Join('.', labels[1..]) : host;
        }
        var siteDomain = MailDomain(null);
        bool IsMail(string serviceId) => serviceId != null && services.TryGetValue(serviceId, out var service)
            && string.Equals(service.ServiceType, "Email", StringComparison.OrdinalIgnoreCase);
        // A persona's mailbox, whichever of its accounts is listed first: the one on a mail service, else one that is a whole address.
        PersonaAccount Mailbox(PersonaItem persona) =>
            persona.Accounts.FirstOrDefault(a => IsMail(a.ServiceId)) ?? persona.Accounts.FirstOrDefault(a => a.Username.Contains('@'));

        NpcRecord Generate(string team, string name, string role, string organizationId, PersonaAccount account, string personaId, string poolId)
        {
            var config = new Animator.Models.NpcGenerationConfiguration
            {
                Background = Animator.Models.NpcBackground.Civilian,
                FullName = name,
                JobTitle = role,
                Employer = organizationId != null ? organizations.GetValueOrDefault(organizationId) : null,
                MailUsername = account?.Username?.Split('@')[0],
                Domain = MailDomain(account) ?? siteDomain
            };
            NpcRecord npc;
            // Npc.Generate builds the profile in a static, and records are followed side by side.
            lock (NpcGeneration)
                npc = NpcRecord.TransformToNpc(Npc.Generate(config));
            npc.Id = npc.NpcProfile.Id;
            npc.CreatedUtc = DateTime.UtcNow;
            npc.ScenarioId = scenario.Id;
            npc.Execution = execution;
            npc.Campaign = scenario.Name;
            npc.Enclave = execution.Name;
            npc.Team = team;
            npc.ChroniclePoolId = poolId;
            // A pool member's persona is GHOSTS's own, published to the record after this is saved.
            npc.ChroniclePersonaId = personaId ?? $"ghosts-{poolId}-{npc.Id.ToString("N")[..8]}";
            npc.ChroniclePersonaPublishedAt = personaId != null ? npc.CreatedUtc : null;
            context.Set<NpcRecord>().Add(npc);
            created.Add(npc);
            return npc;
        }

        // The NPCs an earlier GHOSTS made say nothing of whose they are: each is the persona it was named for, or a
        // member of the pool its Team names, so none of them is made a second time.
        foreach (var npc in existing.Where(n => n.ChroniclePersonaId == null))
        {
            var words = new[] { npc.NpcProfile?.Name?.First, npc.NpcProfile?.Name?.Last }.Where(w => !string.IsNullOrEmpty(w));
            var persona = view.Personas.FirstOrDefault(p => p.Id != null && existing.All(n => n.ChroniclePersonaId != p.Id)
                && string.Equals(string.Join(' ', NameWords(p)), string.Join(' ', words), StringComparison.OrdinalIgnoreCase));
            var pool = persona != null
                ? persona.PoolId != null ? pools.GetValueOrDefault(persona.PoolId) : null
                : pools.Values.FirstOrDefault(p => p.Name != null && p.Name == npc.Team);
            if (persona == null && pool == null) continue;
            npc.ChroniclePoolId = pool?.Id;
            npc.ChroniclePersonaId = persona?.Id ?? $"ghosts-{npc.ChroniclePoolId}-{npc.Id.ToString("N")[..8]}";
            npc.ChroniclePersonaPublishedAt = persona != null ? DateTime.UtcNow : null;
        }

        foreach (var persona in view.Personas.Where(p => p.Id != null))
        {
            if (existing.Any(n => n.ChroniclePersonaId == persona.Id)) continue;
            var pool = persona.PoolId != null ? pools.GetValueOrDefault(persona.PoolId) : null;
            Generate(pool?.Name ?? persona.Role, string.Join(' ', NameWords(persona)), persona.Role ?? pool?.Role,
                persona.OrganizationId ?? pool?.OrganizationId, Mailbox(persona), persona.Id, pool?.Id);
        }

        foreach (var pool in pools.Values)
        {
            var filled = existing.Concat(created).Count(n => n.ChroniclePoolId == pool.Id);
            for (var i = filled; i < pool.Count; i++)
                Generate(pool.Name, null, pool.Role, pool.OrganizationId, null, null, pool.Id);
        }

        Seat(existing.Concat(created).ToList(), view);
        if (created.Count == 0) return;
        // People know the people they work with: links are made within an organization, else within a pool, and
        // among those of neither. Someone added later is also linked to one who was there already.
        var personas = view.Personas.Where(p => p.Id != null).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        string Colleagues(NpcRecord n)
        {
            var pool = n.ChroniclePoolId != null ? pools.GetValueOrDefault(n.ChroniclePoolId) : null;
            return personas.GetValueOrDefault(n.ChroniclePersonaId ?? string.Empty)?.OrganizationId ?? pool?.OrganizationId ?? pool?.Id ?? string.Empty;
        }
        foreach (var colleagues in created.GroupBy(Colleagues))
        {
            NpcCohortLinker.Link(context, colleagues.ToList());
            var earlier = existing.Where(n => Colleagues(n) == colleagues.Key).ToList();
            for (var i = 0; earlier.Count > 0 && i < colleagues.Count(); i++)
                NpcCohortLinker.Link(context, [colleagues.ElementAt(i), earlier[i % earlier.Count]]);
        }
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
    /// Gives each NPC without a machine one of the hosts the record says was built with a GHOSTS client (a realization
    /// whose roles name ghosts-client), by the hostname its client reports: one NPC per host, a host built for a pool
    /// to that pool's members first, the scenario's named people before made-up ones. A seat already given is kept.
    /// </summary>
    private static void Seat(List<NpcRecord> npcs, ChronicleRecordView view)
    {
        var taken = npcs.Where(n => n.HostName != null).Select(n => n.HostName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = view.Realizations
            .Where(r => !string.IsNullOrEmpty(r.Identifier("hostname")) && r.Identifier("roles")?.Split(',').Any(x => x.Trim() == "ghosts-client") == true)
            .Select(r => (Hostname: r.Identifier("hostname"), Pool: r.Identifier("pool")))
            .Where(h => !taken.Contains(h.Hostname))
            .GroupBy(h => h.Hostname, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var waiting = npcs.Where(n => n.HostName == null)
            .OrderBy(n => n.ChroniclePersonaId?.StartsWith("ghosts-") == true).ThenBy(n => n.CreatedUtc).ThenBy(n => n.Id).ToList();
        foreach (var own in new[] { true, false })
            foreach (var npc in waiting.Where(n => n.HostName == null))
            {
                var at = free.FindIndex(h => !own || (h.Pool != null && h.Pool == npc.ChroniclePoolId));
                if (at < 0) continue;
                npc.HostName = free[at].Hostname;
                npc.MachineId = null;
                free.RemoveAt(at);
            }
        // Nothing is said before the network is built: no host is known yet, and nobody could be seated.
        if (view.Realizations.Count > 0 && waiting.Count(n => n.HostName == null) is > 0 and var unseated)
            _log.Warn($"{unseated} NPC(s) of '{view.Id}' have no machine: the record names no free host built with a GHOSTS client for them");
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
