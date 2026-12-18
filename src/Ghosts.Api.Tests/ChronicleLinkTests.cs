// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.BedrockRuntime.Model;
using Ghosts.Animator.Models;
using Ghosts.Api.Hubs;
using Ghosts.Api.Infrastructure.Chronicle;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Ghosts.Api.Infrastructure.Services.ClientServices;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;

namespace Ghosts.Api.Tests;

/// <summary>
/// GHOSTS follows Chronicle. An execution record becomes a GHOSTS execution under a thin scenario row, with an item for
/// each planned event assigned to GHOSTS; the milestones drive it; what it carries out, and what its NPCs do, is
/// published back; planned events added while it runs are picked up; and an entry heard twice changes nothing.
/// </summary>
// Npc.Generate builds the profile in a static, so tests that generate NPCs cannot run in parallel
[Collection("Npc.Generate")]
public class ChronicleLinkTests
{
    private const string ExecutionId = "harbor-ttx-x1";
    private static readonly ChronicleSummary Scenario = new("harbor-ttx", "Harbor TTX");
    private static readonly ChronicleSummary Record = new(ExecutionId, "First run", "execution", ["harbor-ttx"]);
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeChronicle _chronicle = new();

    public ChronicleLinkTests()
    {
        _chronicle.Record = new JsonObject
        {
            ["id"] = ExecutionId, ["name"] = "First run", ["kind"] = "exercise", ["role"] = "execution",
            ["seededFrom"] = new JsonArray("harbor-ttx"),
            ["world"] = new JsonArray(
                Item("""{"kind":"organization","id":"org-port","name":"Bayport Port Authority"}"""),
                Item("""{"kind":"service","id":"svc-mail","name":"Port mail","serviceType":"Email","address":"mail.bayport.example"}"""),
                Item("""{"kind":"personaPool","id":"pool-office","name":"Office staff","role":"Office worker","count":3,"organizationId":"org-port"}"""),
                Item("""{"kind":"persona","id":"p-harbor-master","name":"Harbor Master","role":"Harbor master","poolId":"pool-office","organizationId":"org-port","origin":"authored","accounts":[{"serviceId":"svc-mail","username":"harbor.master"}]}""")),
            ["intent"] = new JsonArray(
                Item("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","phase":"Initial access","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","to":["office-staff"],"content":"Open the attached schedule."},"expectedResponse":"Staff report it"}"""),
                Item("""{"kind":"plannedEvent","id":"pe-news","title":"Local news report","offset":"00:20:00"}"""),
                Item("""{"kind":"plannedEvent","id":"pe-call","title":"Phone call to the SOC","offset":"00:30:00"}"""),
                Item("""{"kind":"plannedEvent","id":"pe-post","title":"Social media post","offset":"00:40:00"}""")),
            ["asBuilt"] = new JsonArray(
                Assignment("pe-phish", "ghosts", "confirmed", "ghosts-send-email"),
                Assignment("pe-call", "excon", "confirmed"),
                Assignment("pe-post", "ghosts", "proposed", "ghosts-social-post")),
            ["asRun"] = new JsonArray(),
            ["history"] = History(8)
        };
    }

    // ── an execution from a record ────────────────────────────────────────

    [Fact]
    public async Task An_execution_record_becomes_an_execution_under_a_thin_scenario_with_an_item_for_each_event_assigned_to_ghosts()
    {
        await using var context = TestDb.New("chronicle");

        Assert.True(await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default));

        var scenario = Assert.Single(context.Scenarios);
        Assert.Equal("harbor-ttx", scenario.ChronicleId);
        Assert.Equal("Harbor TTX", scenario.Name);
        Assert.NotNull(scenario.PublishedAt);

        var execution = Assert.Single(context.Executions);
        Assert.Equal(ExecutionId, execution.ChronicleId);
        Assert.Equal("First run", execution.Name);
        Assert.Equal(ExecutionStatus.Created, execution.Status);
        Assert.Equal(scenario.Id, execution.ScenarioId);
        Assert.Equal(8, execution.ChronicleSequence);

        // pe-news has no assignment, pe-call is exercise control's, pe-post is only proposed: none is GHOSTS's to do.
        var item = Assert.Single(context.ExecutionTimelineItems);
        Assert.Equal("pe-phish", item.ChroniclePlannedEventId);
        Assert.Equal("T+10m", item.Time);
        Assert.Equal("Phishing email", item.Description);
        Assert.Equal("Workflow", item.AutomationKind);
        Assert.Equal("ghosts-send-email", item.WorkflowId);
        Assert.Equal("Pending", item.Status);

        // The webhook carries the event, sent from the persona by name, so the workflow finds the NPC playing it.
        var extras = ScenarioExtras.Read<EventExtrasDto>(item.Extras);
        Assert.Equal("Initial access", extras.Phase);
        Assert.Equal("Staff report it", extras.ExpectedResponse);
        var body = JsonNode.Parse(ExecutionWorkflowScheduler.WebhookBody(item))!;
        Assert.Equal("pe-phish", (string)body["plannedEventId"]!);
        Assert.Equal("email", (string)body["channel"]!);
        Assert.Equal("Harbor Master", (string)body["from"]!);
        Assert.Equal(["office-staff"], body["to"]!.AsArray().Select(t => (string)t!));
        Assert.Equal("Open the attached schedule.", (string)body["content"]!);

        // The persona and the two others its pool holds.
        var npcs = context.Npcs.ToList();
        Assert.Equal(3, npcs.Count);
        Assert.All(npcs, n => Assert.Equal(execution.Id, n.ExecutionId));
        Assert.All(npcs, n => Assert.Equal("Office staff", n.Team));
        var master = Assert.Single(npcs, n => n.NpcProfile.Name.ToString() == "Harbor Master");

        // Each is who the scenario says: no service branch, unit or rank, and the scenario's employer, job and mail.
        Assert.All(npcs, n =>
        {
            Assert.Null(n.NpcProfile.Rank?.Name);
            Assert.Null(n.NpcProfile.Rank?.Pay);
            Assert.Null(n.NpcProfile.Unit?.Sub);
            Assert.Null(n.NpcProfile.CAC);
            Assert.DoesNotContain(".mil", n.NpcProfile.Email);
            Assert.Equal("Bayport Port Authority", n.NpcProfile.Employment.EmploymentRecords[0].Company);
            Assert.EndsWith("@bayport.example", n.NpcProfile.Email);
            Assert.Equal("bayport.example", n.NpcProfile.Workstation.Domain);
            Assert.Equal("pool-office", n.ChroniclePoolId);
        });
        Assert.Equal("Harbor master", master.NpcProfile.Employment.EmploymentRecords[0].JobTitle);
        Assert.Equal("harbor.master@bayport.example", master.NpcProfile.Email);
        Assert.Equal("harbor.master", master.NpcProfile.Workstation.Username);
        Assert.Equal("p-harbor-master", master.ChroniclePersonaId);
        Assert.NotNull(master.ChroniclePersonaPublishedAt);
        Assert.All(npcs.Where(n => n != master), n =>
        {
            Assert.Equal("Office worker", n.NpcProfile.Employment.EmploymentRecords[0].JobTitle);
            Assert.Equal(n.NpcProfile.Email.Split('@')[0], n.NpcProfile.Workstation.Username);
            Assert.Null(n.ChroniclePersonaPublishedAt);
        });
    }

    [Fact]
    public async Task The_people_ghosts_made_up_for_a_pool_are_published_once_as_generated_personas_that_name_it()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);

        Assert.Equal(2, await Results(context).PublishAsync(default));
        Assert.Equal(0, await Results(context).PublishAsync(default));

        Assert.Equal(2, _chronicle.Posted.Count);
        var made = context.Npcs.AsEnumerable().Where(n => n.ChroniclePersonaId != "p-harbor-master").ToList();
        Assert.All(_chronicle.Posted, posted =>
        {
            Assert.Equal("asBuilt", (string)posted["part"]!);
            Assert.Equal("persona", (string)posted["kind"]!);
            var persona = posted["item"]!;
            var npc = Assert.Single(made, n => n.ChroniclePersonaId == (string)persona["id"]!);
            Assert.Equal(npc.NpcProfile.Name.ToString(), (string)persona["name"]!);
            Assert.Equal("generated", (string)persona["origin"]!);
            Assert.Equal("pool-office", (string)persona["poolId"]!);
            Assert.Equal("Office worker", (string)persona["role"]!);
            Assert.Equal("org-port", (string)persona["organizationId"]!);
            Assert.Equal("svc-mail", (string)persona["accounts"]![0]!["serviceId"]!);
            Assert.Equal(npc.NpcProfile.Email, (string)persona["accounts"]![0]!["username"]!);
        });
    }

    [Fact]
    public async Task A_person_added_and_a_pool_grown_after_the_execution_was_built_get_npcs_and_nobody_is_made_twice()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);

        var world = _chronicle.Record["world"]!.AsArray();
        world.Add(Item("""{"kind":"persona","id":"p-clerk","name":"Billing Clerk","role":"Billing clerk","organizationId":"org-port","origin":"authored"}"""));
        world.Remove(world.Single(i => (string)i!["id"]! == "pool-office"));
        world.Add(Item("""{"kind":"personaPool","id":"pool-office","name":"Office staff","role":"Office worker","count":4,"organizationId":"org-port"}"""));
        await handler.HandleAsync(Record, Entry(9, "world", "persona"), null, default);
        await handler.HandleAsync(Record, Entry(10, "world", "personaPool"), null, default);

        var npcs = context.Npcs.ToList();
        Assert.Equal(5, npcs.Count);
        Assert.Equal(4, npcs.Count(n => n.ChroniclePoolId == "pool-office"));
        var clerk = Assert.Single(npcs, n => n.ChroniclePersonaId == "p-clerk");
        Assert.Equal("Billing Clerk", clerk.NpcProfile.Name.ToString());
        Assert.Equal("Billing clerk", clerk.Team);
        Assert.Null(clerk.ChroniclePoolId);
    }

    [Fact]
    public async Task Npcs_sit_at_the_hosts_built_with_a_ghosts_client_their_pools_first_and_keep_their_seats()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        Assert.All(context.Npcs.ToList(), n => Assert.Null(n.HostName));   // nothing is built yet

        var built = _chronicle.Record["asBuilt"]!.AsArray();
        built.Add(Item("""{"kind":"realization","id":"rz-dc01","of":"host-dc01","deploymentId":"dep-1","identifiers":{"hostname":"x1-dc01","roles":"domain-controller"}}"""));
        built.Add(Item("""{"kind":"realization","id":"rz-ws-1","of":"host-ws","deploymentId":"dep-1","identifiers":{"hostname":"x1-ws-01","roles":"desktop, ghosts-client","pool":"pool-office"}}"""));
        built.Add(Item("""{"kind":"realization","id":"rz-ws-2","of":"host-ws","deploymentId":"dep-1","identifiers":{"hostname":"x1-ws-02","roles":"desktop, ghosts-client","pool":"pool-office"}}"""));
        await handler.HandleAsync(Record, Entry(9, "asBuilt", "realization"), null, default);

        var npcs = context.Npcs.ToList();
        // Two client hosts for three people: the named one is seated first, and nobody sits at the domain controller.
        Assert.Equal(["x1-ws-01", "x1-ws-02"], npcs.Where(n => n.HostName != null).Select(n => n.HostName).Order());
        var master = npcs.Single(n => n.ChroniclePersonaId == "p-harbor-master");
        Assert.Equal("x1-ws-01", master.HostName);

        // A third host built later goes to whoever still waits; the others stay where they are.
        built.Add(Item("""{"kind":"realization","id":"rz-kiosk","of":"host-kiosk","deploymentId":"dep-1","identifiers":{"hostname":"x1-kiosk","roles":"ghosts-client"}}"""));
        await handler.HandleAsync(Record, Entry(10, "asBuilt", "realization"), null, default);

        npcs = context.Npcs.ToList();
        Assert.Equal(["x1-kiosk", "x1-ws-01", "x1-ws-02"], npcs.Select(n => n.HostName).Order());
        Assert.Equal("x1-ws-01", npcs.Single(n => n.ChroniclePersonaId == "p-harbor-master").HostName);
    }

    [Fact]
    public async Task Npcs_an_earlier_ghosts_made_are_taken_for_who_they_are_and_nobody_is_made_again()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        // As the version before this one left them: no word of which persona or pool each is.
        foreach (var npc in context.Npcs)
        {
            npc.ChroniclePersonaId = npc.ChroniclePoolId = null;
            npc.ChroniclePersonaPublishedAt = null;
        }
        await context.SaveChangesAsync();

        await handler.HandleAsync(Record, Entry(9, "world", "persona"), null, default);

        var npcs = context.Npcs.ToList();
        Assert.Equal(3, npcs.Count);
        Assert.All(npcs, n => Assert.Equal("pool-office", n.ChroniclePoolId));
        var master = Assert.Single(npcs, n => n.ChroniclePersonaId == "p-harbor-master");
        Assert.Equal("Harbor Master", master.NpcProfile.Name.ToString());
        Assert.NotNull(master.ChroniclePersonaPublishedAt);
        // The pool's other two are GHOSTS's own people, and are published as such.
        Assert.All(npcs.Where(n => n != master), n => Assert.StartsWith("ghosts-pool-office-", n.ChroniclePersonaId));
        Assert.Equal(2, await Results(context).PublishAsync(default));
    }

    [Fact]
    public async Task A_personas_mailbox_is_its_mail_account_wherever_it_is_listed_and_an_item_ghosts_cannot_read_stops_nothing()
    {
        await using var context = TestDb.New("chronicle");
        var world = _chronicle.Record["world"]!.AsArray();
        world.Add(Item("""{"kind":"service","id":"svc-chat","name":"Port chat","serviceType":"Chat","address":"chat.other.example"}"""));
        world.Add(Item("""{"kind":"service","id":"svc-odd","name":"Odd","address":{"host":"odd.example"}}"""));
        world.Add(Item("""{"kind":"organization","id":"org-odd","name":["not","a","name"]}"""));
        world.Remove(world.Single(i => (string)i!["id"]! == "p-harbor-master"));
        world.Add(Item("""{"kind":"persona","id":"p-harbor-master","name":"Harbor Master","role":"Harbor master","poolId":"pool-office","organizationId":"org-port","accounts":[{"serviceId":"svc-chat","username":"harbor_chat"},"odd",{"serviceId":"svc-mail","username":"harbor.master"}]}"""));
        var built = _chronicle.Record["asBuilt"]!.AsArray();
        built.Add(Item("""{"kind":"realization","id":"rz-ws-1","of":"host-ws","identifiers":{"hostname":"x1-ws-01","roles":"ghosts-client","vlan":20,"tags":["a"]}}"""));
        built.Add(Item("""{"kind":"realization","id":"rz-odd","of":"host-odd","identifiers":"none"}"""));

        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);

        var npcs = context.Npcs.ToList();
        Assert.Equal(3, npcs.Count);
        var master = npcs.Single(n => n.ChroniclePersonaId == "p-harbor-master");
        Assert.Equal("harbor.master@bayport.example", master.NpcProfile.Email);
        Assert.Equal("x1-ws-01", master.HostName);
        Assert.All(npcs, n => Assert.EndsWith("@bayport.example", n.NpcProfile.Email));
        // Results are still published when the record of one execution's personas cannot be read.
        _chronicle.Record["world"] = "not a list";
        Assert.Equal(0, await Results(context).PublishAsync(default));
    }

    [Fact]
    public async Task Executions_of_the_same_scenario_share_its_thin_scenario_row()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default);

        var second = Record with { Id = "harbor-ttx-x2", Name = "Second run" };
        _chronicle.Record["id"] = second.Id;
        await Handler(context).HandleAsync(second, Entry(1, "world", "personaPool", chronicleId: second.Id), Scenario.Name, default);

        Assert.Single(context.Scenarios);
        Assert.Equal(2, context.Executions.Count());
        Assert.Single(context.Executions.Select(e => e.ScenarioId).Distinct());
    }

    [Fact]
    public async Task Executions_first_heard_of_together_still_share_one_thin_scenario_row()
    {
        var database = $"chronicle-{Guid.NewGuid()}";
        _chronicle.AnyRecord = true;
        var records = Enumerable.Range(1, 8).Select(n => Record with { Id = $"harbor-ttx-x{n}", Name = $"Run {n}" }).ToList();
        using var together = new ManualResetEventSlim();

        // Each record is followed on its own task with its own context, as the link follows them.
        var followed = records.Select(record => Task.Run(async () =>
        {
            await using var context = TestDb.Named(database);
            together.Wait();
            await Handler(context).HandleAsync(record, Entry(1, "world", "personaPool", chronicleId: record.Id), Scenario.Name, default);
        })).ToList();
        together.Set();
        await Task.WhenAll(followed);

        await using var after = TestDb.Named(database);
        Assert.Equal("harbor-ttx", Assert.Single(after.Scenarios).ChronicleId);
        Assert.Equal(8, after.Executions.Count());
        Assert.Single(after.Executions.Select(e => e.ScenarioId).Distinct());
    }

    [Fact]
    public async Task A_thin_scenario_made_before_its_record_was_listed_is_named_from_chronicle()
    {
        await using var context = TestDb.New("chronicle");
        _chronicle.ScenarioRecord = new JsonObject { ["id"] = "harbor-ttx", ["name"] = "Harbor TTX", ["role"] = "scenario" };

        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);

        Assert.Equal("Harbor TTX", context.Scenarios.Single().Name);
    }

    [Fact]
    public async Task A_thin_scenario_named_by_its_id_takes_its_name_when_a_later_execution_knows_it()
    {
        await using var context = TestDb.New("chronicle");
        // Chronicle does not give the scenario record here, so the first execution leaves the id as the name.
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        Assert.Equal("harbor-ttx", context.Scenarios.Single().Name);

        var second = Record with { Id = "harbor-ttx-x2", Name = "Second run" };
        _chronicle.Record["id"] = second.Id;
        await Handler(context).HandleAsync(second, Entry(1, "world", "personaPool", chronicleId: second.Id), Scenario.Name, default);

        Assert.Equal("Harbor TTX", Assert.Single(context.Scenarios).Name);
    }

    [Fact]
    public async Task A_planned_event_with_no_id_is_passed_over_and_the_record_is_still_followed()
    {
        await using var context = TestDb.New("chronicle");
        _chronicle.Record["intent"]!.AsArray().Add(Item("""{"kind":"plannedEvent","title":"Nobody gave this one an id","offset":"00:05:00"}"""));
        var handler = Handler(context);

        Assert.True(await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default));
        _chronicle.Record["history"] = History(9);
        Assert.True(await handler.HandleAsync(Record, Entry(9, "intent", "plannedEvent"), Scenario.Name, default));

        Assert.Equal("pe-phish", Assert.Single(context.ExecutionTimelineItems).ChroniclePlannedEventId);
        Assert.Equal(9, context.Executions.Single().ChronicleSequence);
    }

    [Fact]
    public async Task An_event_with_no_offset_is_left_unscheduled_until_it_has_a_time_even_when_its_assignment_is_confirmed()
    {
        await using var context = TestDb.New("chronicle");
        var intent = _chronicle.Record["intent"]!.AsArray();
        // As Mission Control writes an event that follows another: no offset, and the event it waits on.
        intent.Add(Item("""{"kind":"plannedEvent","id":"pe-follow-up","title":"Follow-up email","after":["pe-phish"],"inject":{"channel":"email","from":"p-harbor-master","content":"Did you open it?"}}"""));
        intent.Add(Item("""{"kind":"plannedEvent","id":"pe-if","title":"Reminder","condition":"Nobody has reported the email","inject":{"channel":"email","from":"p-harbor-master","content":"Please report it."}}"""));
        intent.Add(Item("""{"kind":"plannedEvent","id":"pe-opening","title":"Opening email","inject":{"channel":"email","from":"p-harbor-master","content":"Welcome."}}"""));
        foreach (var id in new[] { "pe-follow-up", "pe-if", "pe-opening" })
            _chronicle.Record["asBuilt"]!.AsArray().Add(Assignment(id, "ghosts", "confirmed", "ghosts-send-email"));
        var handler = Handler(context);

        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default);

        // None of the three gets an item, so none can happen at the start.
        Assert.Equal(["pe-phish:T+10m"], context.ExecutionTimelineItems.AsEnumerable().Select(i => $"{i.ChroniclePlannedEventId}:{i.Time}"));

        intent[4] = Item("""{"kind":"plannedEvent","id":"pe-follow-up","title":"Follow-up email","offset":"00:20:00","after":["pe-phish"],"inject":{"channel":"email","from":"p-harbor-master","content":"Did you open it?"}}""");
        _chronicle.Record["history"] = History(9);
        await handler.HandleAsync(Record, Entry(9, "intent", "plannedEvent", op: "revise"), Scenario.Name, default);

        Assert.Equal("T+20m", context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-follow-up").Time);
    }

    [Fact]
    public async Task An_event_whose_offset_becomes_negative_or_goes_is_withdrawn_not_moved_to_the_start()
    {
        await using var context = TestDb.New("chronicle");
        var intent = _chronicle.Record["intent"]!.AsArray();
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default);
        Assert.Equal("Pending", context.ExecutionTimelineItems.Single().Status);

        foreach (var (sequence, offset) in new[] { (9, ""","offset":"-00:05:00" """), (10, "") })
        {
            intent[0] = Item($$"""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email"{{offset}}}""");
            _chronicle.Record["history"] = History(sequence);
            await handler.HandleAsync(Record, Entry(sequence, "intent", "plannedEvent", op: "revise"), Scenario.Name, default);

            var item = context.ExecutionTimelineItems.Single();
            Assert.Equal("Skipped", item.Status);
            Assert.Equal("T+10m", item.Time);
        }
    }

    /// <summary>
    /// Chronicle/offsets.conformance.json is a copy of Ranger's src/chronicle/schema/offsets.conformance.json: how every
    /// app reads an event's offset. Each case goes from a record's JSON to the item GHOSTS schedules. GHOSTS carries an
    /// event out at the whole minute at or before its offset, so an accepted offset reads as exactly its seconds and is
    /// scheduled at those seconds floored to the minute; a refused one gets no item, so it is never read as the start.
    /// </summary>
    [Fact]
    public async Task Offsets_match_the_conformance_file()
    {
        var file = JsonNode.Parse(File.ReadAllText(Path.Join(AppContext.BaseDirectory, "Chronicle", "offsets.conformance.json")))!;
        var accepted = file["accepted"]!.AsArray().Select((c, n) => (Id: $"pe-ok-{n}", Offset: (string)c!["offset"]!, Seconds: (double)c["seconds"]!)).ToList();
        var refused = file["refused"]!.AsArray().Select((c, n) => (Id: $"pe-no-{n}", Offset: (string)c!)).ToList();
        Assert.NotEmpty(accepted);
        Assert.NotEmpty(refused);
        _chronicle.Record["intent"] = new JsonArray(accepted.Select(c => (c.Id, c.Offset)).Concat(refused)
            .Select(c => (JsonNode)new JsonObject { ["kind"] = "plannedEvent", ["id"] = c.Id, ["title"] = c.Offset, ["offset"] = c.Offset }).ToArray());
        _chronicle.Record["asBuilt"] = new JsonArray(accepted.Select(c => c.Id).Concat(refused.Select(c => c.Id))
            .Select(id => Assignment(id, "ghosts", "confirmed", "ghosts-send-email")).ToArray());
        await using var context = TestDb.New("chronicle");

        var view = await Client().GetRecordAsync(ExecutionId, default);
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default);

        var events = view.PlannedEvents.ToDictionary(e => e.Id);
        var items = context.ExecutionTimelineItems.AsEnumerable().ToDictionary(i => i.ChroniclePlannedEventId, i => i.Time);
        foreach (var c in accepted)
        {
            Assert.Null(events[c.Id].Unscheduled);
            Assert.Equal(c.Seconds, events[c.Id].Offset!.Value.TotalSeconds);
            // The whole minute at or before it: an offset with a part of a second, or of a minute, is not the start.
            var minutes = (long)Math.Floor(c.Seconds / 60);
            Assert.Equal($"T+{minutes}m", items[c.Id]);
            Assert.Equal(minutes, ExecutionService.ParseTimeOffsetMinutes(items[c.Id]));
        }
        foreach (var c in refused)
        {
            Assert.Equal(ChronicleMatching.BadTime, events[c.Id].Unscheduled);
            Assert.Null(events[c.Id].Time);
            Assert.DoesNotContain(c.Id, items.Keys);
        }
        Assert.Equal(accepted.Count, items.Count);
    }

    [Fact]
    public async Task A_scenario_record_is_not_acted_on()
    {
        await using var context = TestDb.New("chronicle");

        Assert.True(await Handler(context).HandleAsync(Scenario, Entry(1, "intent", "plannedEvent", chronicleId: Scenario.Id), null, default));

        Assert.Empty(context.Executions);
        Assert.Empty(_chronicle.Requests);
    }

    [Fact]
    public async Task A_scenario_record_gets_no_scenario_row_until_its_first_execution_is_built()
    {
        await using var context = TestDb.New("chronicle");

        await Handler(context).HandleAsync(Scenario, Entry(1, "intent", "plannedEvent", chronicleId: Scenario.Id), null, default);
        Assert.Empty(context.Scenarios);

        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), Scenario.Name, default);
        var scenario = Assert.Single(context.Scenarios);
        Assert.Equal(("harbor-ttx", "Harbor TTX"), (scenario.ChronicleId, scenario.Name));
        Assert.Equal(scenario.Id, Assert.Single(context.Executions).ScenarioId);
    }

    [Fact]
    public async Task A_record_that_ended_before_ghosts_heard_of_it_builds_nothing()
    {
        await using var context = TestDb.New("chronicle");
        _chronicle.Record["asRun"]!.AsArray().Add(Item($$"""{"kind":"milestone","id":"ms-end","type":"end","at":"{{T0:O}}"}"""));

        Assert.False(await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default));

        Assert.Empty(context.Executions);
    }

    // ── an entry twice ───────────────────────────────────────────────────

    [Fact]
    public async Task An_entry_heard_twice_changes_nothing_the_second_time()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        var start = Milestone(9, "start", T0);

        foreach (var entry in new[] { Entry(1, "world", "personaPool"), Entry(1, "world", "personaPool"), start, start })
            await handler.HandleAsync(Record, entry, null, default);

        var execution = Assert.Single(context.Executions);
        Assert.Equal(ExecutionStatus.Running, execution.Status);
        Assert.Single(context.ExecutionTimelineItems);
        Assert.Equal(3, context.Npcs.Count());
        Assert.Single(context.ExecutionEvents, e => e.EventType == "StatusChange");
    }

    [Fact]
    public async Task Entries_the_execution_was_built_from_are_not_fetched_again()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        _chronicle.Requests.Clear();

        for (var sequence = 2; sequence <= 8; sequence++)
            await handler.HandleAsync(Record, Entry(sequence, "intent", "plannedEvent"), null, default);

        Assert.Empty(_chronicle.Requests);
    }

    [Fact]
    public async Task The_cursor_only_moves_forward()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);

        await handler.AdvanceAsync(ExecutionId, 5, default);
        await handler.AdvanceAsync(ExecutionId, 3, default);

        Assert.Equal(5, await handler.CursorAsync(ExecutionId, default));
        Assert.Equal(0, await handler.CursorAsync("another", default));
    }

    // ── milestones ────────────────────────────────────────────────────────

    [Fact]
    public async Task Start_pause_resume_and_end_drive_the_execution_on_the_milestones_clock()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        var execution = context.Executions.Single();

        Assert.True(await handler.HandleAsync(Record, Milestone(9, "start", T0), null, default));
        Assert.Equal(ExecutionStatus.Running, execution.Status);
        Assert.Equal(T0.UtcDateTime, execution.StartedAt);
        Assert.Equal("Queued", context.ExecutionTimelineItems.Single().Status);

        await handler.HandleAsync(Record, Milestone(10, "pause", T0.AddMinutes(5)), null, default);
        Assert.Equal(ExecutionStatus.Paused, execution.Status);
        Assert.Equal(T0.AddMinutes(5).UtcDateTime, execution.PausedAt);

        await handler.HandleAsync(Record, Milestone(11, "resume", T0.AddMinutes(8)), null, default);
        Assert.Equal(ExecutionStatus.Running, execution.Status);
        Assert.Equal(180, execution.PausedSeconds, 3);
        Assert.Equal(7, ExecutionClock.ElapsedMinutes(execution, T0.AddMinutes(10).UtcDateTime), 3);

        Assert.False(await handler.HandleAsync(Record, Milestone(12, "end", T0.AddMinutes(30)), null, default));
        Assert.Equal(ExecutionStatus.Completed, execution.Status);
        Assert.Equal(T0.AddMinutes(30).UtcDateTime, execution.CompletedAt);
        Assert.True(await handler.FinishedAsync(ExecutionId, default));
    }

    [Fact]
    public async Task Ghosts_never_starts_or_ends_one_on_its_own()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        var execution = context.Executions.Single();
        Assert.Equal(ExecutionStatus.Created, execution.Status);

        // Its only item done: an execution made in GHOSTS would complete now; this one waits for its end milestone.
        await Handler(context).HandleAsync(Record, Milestone(9, "start", T0), null, default);
        var item = context.ExecutionTimelineItems.Single();
        await Executions(context).CompleteTimelineItemAsync(execution.Id, item.Id, new CompleteTimelineItemDto("Completed", null, null), default);

        Assert.Equal(ExecutionStatus.Running, execution.Status);
    }

    // ── results ───────────────────────────────────────────────────────────

    [Fact]
    public async Task What_ghosts_carried_out_is_published_once_as_the_as_run_kind_that_fits()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        await PersonasPublished(context);
        var item = context.ExecutionTimelineItems.Single();
        item.Status = "Completed";
        item.CompletedAt = T0.AddMinutes(10).UtcDateTime;
        await context.SaveChangesAsync();
        _chronicle.Requests.Clear();

        Assert.Equal(1, await Results(context).PublishAsync(default));

        var posted = Assert.Single(_chronicle.Posted);
        Assert.Equal(ExecutionId, (string)posted["chronicleId"]!);
        Assert.Equal("asRun", (string)posted["part"]!);
        Assert.Equal("add", (string)posted["op"]!);
        Assert.Equal("injectDelivery", (string)posted["kind"]!);
        Assert.Equal("ghosts", (string)posted["author"]!["app"]!);
        Assert.Equal("app", (string)posted["author"]!["via"]!);
        var result = posted["item"]!;
        Assert.Equal("injectDelivery", (string)result["kind"]!);
        Assert.Equal("ghosts-result-pe-phish", (string)result["id"]!);
        Assert.Equal("pe-phish", (string)result["plannedEventId"]!);
        Assert.Equal(T0.AddMinutes(10), (DateTimeOffset)result["at"]!);
        Assert.Equal(["office-staff"], result["to"]!.AsArray().Select(t => (string)t!));
        Assert.Contains(_chronicle.Requests, r => r.Authorization == "Bearer key-ghosts");

        Assert.Equal(0, await Results(context).PublishAsync(default));
        Assert.Single(_chronicle.Posted);
    }

    [Fact]
    public async Task A_failed_event_is_an_observation_and_a_cyber_event_a_cyber_activity()
    {
        await using var context = TestDb.New("chronicle");
        _chronicle.Record["intent"]!.AsArray().Add(Item("""{"kind":"plannedEvent","id":"pe-scan","title":"Port scan","offset":"00:15:00","cyber":{"class":"Scan"}}"""));
        _chronicle.Record["asBuilt"]!.AsArray().Add(Assignment("pe-scan", "ghosts", "confirmed"));
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        foreach (var item in context.ExecutionTimelineItems)
        {
            item.Status = item.ChroniclePlannedEventId == "pe-phish" ? "Failed" : "Completed";
            item.ResultData = """{"error":"Workflow inactive or webhook not found"}""";
        }
        await context.SaveChangesAsync();

        await Results(context).PublishAsync(default);

        var failed = _chronicle.Posted.Single(p => (string)p["itemId"]! == "ghosts-result-pe-phish")["item"]!;
        Assert.Equal("observation", (string)failed["kind"]!);
        Assert.Equal("ghosts", (string)failed["by"]!);
        Assert.Contains("Workflow inactive", (string)failed["text"]!);
        // About the event, but not naming it by plannedEventId, which Mission Control reads as the event having happened.
        Assert.Null(failed["plannedEventId"]);
        Assert.Equal(["pe-phish"], failed["about"]!.AsArray().Select(a => (string)a!));
        var scan = _chronicle.Posted.Single(p => (string)p["itemId"]! == "ghosts-result-pe-scan")["item"]!;
        Assert.Equal("cyberActivity", (string)scan["kind"]!);
        Assert.Equal("Scan", (string)scan["event"]!["class"]!);
    }

    [Fact]
    public async Task A_result_chronicle_already_holds_is_taken_as_published()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        var item = context.ExecutionTimelineItems.Single();
        item.Status = "Completed";
        await context.SaveChangesAsync();
        _chronicle.Taken.Add("ghosts-result-pe-phish");

        await Results(context).PublishAsync(default);

        Assert.NotNull(item.ChroniclePublishedAt);
    }

    [Fact]
    public async Task A_result_chronicle_refuses_for_good_is_given_up_on_and_does_not_hold_up_the_rest()
    {
        await using var context = TestDb.New("chronicle");
        _chronicle.Record["asBuilt"]!.AsArray().Add(Assignment("pe-news", "ghosts", "confirmed"));
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        await PersonasPublished(context);
        foreach (var item in context.ExecutionTimelineItems)
            item.Status = "Completed";
        await context.SaveChangesAsync();
        _chronicle.Refused.Add("ghosts-result-pe-phish");

        await Results(context).PublishAsync(default);

        Assert.Equal("ghosts-result-pe-news", (string)Assert.Single(_chronicle.Posted)["itemId"]!);
        Assert.All(context.ExecutionTimelineItems, i => Assert.NotNull(i.ChroniclePublishedAt));
    }

    [Fact]
    public async Task Results_wait_while_chronicle_does_not_answer_and_are_published_when_it_does()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        await PersonasPublished(context);
        var item = context.ExecutionTimelineItems.Single();
        item.Status = "Completed";
        await context.SaveChangesAsync();

        _chronicle.Down = true;
        Assert.Equal(0, await Results(context).PublishAsync(default));
        Assert.Null(item.ChroniclePublishedAt);

        _chronicle.Down = false;
        Assert.Equal(1, await Results(context).PublishAsync(default));
        Assert.NotNull(item.ChroniclePublishedAt);
    }

    [Fact]
    public async Task What_the_executions_npcs_did_is_published_as_observations_by_ghosts()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        await Handler(context).HandleAsync(Record, Milestone(9, "start", T0), null, default);
        await PersonasPublished(context);
        var npc = context.Npcs.AsEnumerable().Single(n => n.NpcProfile.Name.ToString() == "Harbor Master");
        context.NpcActivities.Add(new NpcActivity { NpcId = npc.Id, ActivityType = NpcActivity.ActivityTypes.EmailSent, Detail = "Email to office-staff: Phishing email", CreatedUtc = T0.AddMinutes(10).UtcDateTime });
        context.NpcActivities.Add(new NpcActivity { NpcId = Guid.NewGuid(), ActivityType = NpcActivity.ActivityTypes.SocialMediaPost, Detail = "Someone else's", CreatedUtc = T0.UtcDateTime });
        await context.SaveChangesAsync();

        await Results(context).PublishAsync(default);
        await Results(context).PublishAsync(default);

        var observation = Assert.Single(_chronicle.Posted)["item"]!;
        Assert.Equal("observation", (string)observation["kind"]!);
        Assert.Equal("ghosts", (string)observation["by"]!);
        Assert.StartsWith("Harbor Master (EmailSent): Email to office-staff", (string)observation["text"]!);
    }

    // ── events added or changed during the execution ─────────────────────

    [Fact]
    public async Task A_planned_event_added_and_assigned_during_the_execution_becomes_an_item()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        await handler.HandleAsync(Record, Milestone(9, "start", T0), null, default);

        // Added: nobody's yet, so nothing for GHOSTS.
        _chronicle.Record["intent"]!.AsArray().Add(Item("""{"kind":"plannedEvent","id":"pe-chat","title":"Chat message from the harbor master","offset":"00:25:00","inject":{"channel":"chat","to":["soc"],"content":"Call me"}}"""));
        _chronicle.Record["history"] = History(10);
        await handler.HandleAsync(Record, Entry(10, "intent", "plannedEvent"), null, default);
        Assert.Single(context.ExecutionTimelineItems);

        // Assigned to GHOSTS: it becomes an item, numbered after the others, and comes due on the running clock.
        _chronicle.Record["asBuilt"]!.AsArray().Add(Assignment("pe-chat", "ghosts", "confirmed", "ghosts-chat-message"));
        _chronicle.Record["history"] = History(11);
        await handler.HandleAsync(Record, Entry(11, "asBuilt", "assignment"), null, default);

        var added = context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-chat");
        Assert.Equal(2, added.Number);
        Assert.Equal("T+25m", added.Time);
        Assert.Equal("ghosts-chat-message", added.WorkflowId);
        Assert.Equal("Pending", added.Status);
        Assert.Equal(11, context.Executions.Single().ChronicleSequence);
    }

    [Fact]
    public async Task A_changed_event_updates_its_item_until_it_is_carried_out_and_a_withdrawn_assignment_skips_it()
    {
        await using var context = TestDb.New("chronicle");
        var handler = Handler(context);
        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);

        var intent = _chronicle.Record["intent"]!.AsArray();
        intent[0] = Item("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email, second wave","offset":"00:45:00"}""");
        _chronicle.Record["history"] = History(9);
        await handler.HandleAsync(Record, Entry(9, "intent", "plannedEvent", op: "revise"), null, default);

        var item = context.ExecutionTimelineItems.Single();
        Assert.Equal("Phishing email, second wave", item.Description);
        Assert.Equal("T+45m", item.Time);

        _chronicle.Record["asBuilt"]!.AsArray().RemoveAt(0);
        _chronicle.Record["history"] = History(10);
        await handler.HandleAsync(Record, Entry(10, "asBuilt", "assignment", op: "retract"), null, default);

        Assert.Equal("Skipped", item.Status);
        Assert.Equal(ChronicleExecutions.WithdrawnBy, item.CompletedBy);
    }

    [Fact]
    public async Task An_assignment_confirmed_in_mission_control_of_a_draft_nobody_approved_does_not_become_an_item_until_it_is_approved()
    {
        await using var context = TestDb.New("chronicle");
        context.Set<WorkflowDraft>().Add(new WorkflowDraft
        {
            Id = Guid.NewGuid(), ChronicleId = "harbor-ttx", PlannedEventId = "pe-news", Ref = "ghosts-news-report", Name = "News report",
            Workflow = "{}", Catalog = "{}", CreatedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();
        _chronicle.Record["asBuilt"]!.AsArray().Add(Assignment("pe-news", "ghosts", "confirmed", "ghosts-news-report"));
        var handler = Handler(context);

        await handler.HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        Assert.DoesNotContain(context.ExecutionTimelineItems, i => i.ChroniclePlannedEventId == "pe-news");

        context.Set<WorkflowDraft>().Single().Status = WorkflowDraft.Approved;
        await context.SaveChangesAsync();
        _chronicle.Record["history"] = History(9);
        await handler.HandleAsync(Record, Entry(9, "asBuilt", "assignment", op: "revise"), null, default);

        Assert.Equal("ghosts-news-report", context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-news").WorkflowId);
    }

    [Fact]
    public async Task One_from_mission_control_is_not_started_paused_stopped_cancelled_or_deleted_through_ghosts_api()
    {
        await using var context = TestDb.New("chronicle");
        await Handler(context).HandleAsync(Record, Entry(1, "world", "personaPool"), null, default);
        var id = context.Executions.Single().Id;
        var service = new Mock<IExecutionService>(MockBehavior.Strict);
        var controller = new Ghosts.Api.Controllers.Api.ExecutionsController(service.Object, (ApplicationDbContext)context, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Ghosts.Api.Controllers.Api.ExecutionsController>.Instance);

        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>((await controller.StartExecution(id, default)).Result);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>((await controller.PauseExecution(id, default)).Result);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>((await controller.StopExecution(id, false, default)).Result);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>((await controller.CancelExecution(id, default)).Result);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await controller.DeleteExecution(id, default));
        Assert.Equal(ExecutionStatus.Created, context.Executions.Single().Status);

        // Nor is its scenario deleted, which would take the execution with it.
        var scenarios = new Ghosts.Api.Controllers.Api.ScenariosController(new Mock<IScenarioService>(MockBehavior.Strict).Object, null!, null!,
            (ApplicationDbContext)context, Microsoft.Extensions.Logging.Abstractions.NullLogger<Ghosts.Api.Controllers.Api.ScenariosController>.Instance);
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await scenarios.DeleteScenario(context.Scenarios.Single().Id, default));
        Assert.Single(context.Scenarios);
    }

    // ── the link ─────────────────────────────────────────────────────────

    [Fact]
    public async Task With_no_url_the_link_is_off()
    {
        var link = new ChronicleLink(Options.Create(new ChronicleOptions()), Services(new ChronicleOptions()).GetRequiredService<IServiceScopeFactory>());

        await link.StartAsync(default);
        await link.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await link.StopAsync(default);

        Assert.Empty(_chronicle.Requests);
    }

    [Fact]
    public async Task A_stream_is_idle_only_while_it_waits_for_the_next_event_not_while_one_is_handled()
    {
        var path = $"/api/chronicles/{ExecutionId}/entries/stream";
        var first = Sse("entry", EntryJson(1, "world", "personaPool").ToJsonString());
        _chronicle.Streams[path] = first + Sse("entry", EntryJson(2, "world", "persona").ToJsonString());
        // The second event arrives in a read of its own, which a stream already taken as dead would refuse.
        _chronicle.FirstReads[path] = Encoding.UTF8.GetByteCount(first);
        var client = new ChronicleClient(new HttpClient(_chronicle), Options.Create(new ChronicleOptions { Url = "http://chronicle" }))
        {
            StreamIdleTimeout = TimeSpan.FromMilliseconds(400)
        };

        await using var entries = client.EntriesAsync(ExecutionId, 0, default).GetAsyncEnumerator();
        Assert.True(await entries.MoveNextAsync());
        // Handling the first entry takes longer than the stream may be quiet.
        await Task.Delay(TimeSpan.FromMilliseconds(1200));
        Assert.True(await entries.MoveNextAsync());
        Assert.Contains("\"sequence\":2", entries.Current.Data);

        // Nothing more comes: now the stream is quiet, and it is taken as dead.
        await Assert.ThrowsAsync<TimeoutException>(async () => await entries.MoveNextAsync());
    }

    [Fact]
    public async Task The_link_follows_each_execution_records_entries_and_resumes_after_the_last_one_it_handled()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        _chronicle.Streams["/api/chronicles/stream"] =
            Sse("chronicle", JsonSerializer.Serialize(Scenario, ChronicleWire.Options)) + Sse("chronicle", JsonSerializer.Serialize(Record, ChronicleWire.Options)) + Sse("ready", "2");
        _chronicle.Streams[$"/api/chronicles/{Scenario.Id}/entries/stream"] = Sse("entry", EntryJson(1, "intent", "plannedEvent", chronicleId: Scenario.Id).ToJsonString()) + Sse("ready", "1");
        _chronicle.Streams[$"/api/chronicles/{ExecutionId}/entries/stream"] =
            Sse("entry", EntryJson(1, "world", "personaPool").ToJsonString()) + Sse("entry", MilestoneJson(9, "start", T0).ToJsonString()) + Sse("ready", "9");

        await RunLinkUntil(options, database, async () => await TestDb.Named(database).ChronicleCursors.AnyAsync(c => c.ChronicleId == ExecutionId && c.Sequence == 9));

        await using (var context = TestDb.Named(database))
        {
            var execution = Assert.Single(context.Executions);
            Assert.Equal(ExecutionStatus.Running, execution.Status);
            // The scenario record is not followed, read or given a cursor; it only names the execution's scenario row.
            Assert.Equal("Harbor TTX", Assert.Single(context.Scenarios).Name);
            Assert.Equal(ExecutionId, Assert.Single(context.ChronicleCursors).ChronicleId);
        }
        lock (_chronicle.Requests)
            Assert.DoesNotContain(_chronicle.Requests, r => r.Path.StartsWith($"/api/chronicles/{Scenario.Id}/") || r.Path == $"/api/chronicles/{Scenario.Id}");
        var first = _chronicle.Requests.Single(r => r.Path == $"/api/chronicles/{ExecutionId}/entries/stream");
        Assert.Contains("after=0", first.Query);
        Assert.Contains("audience=designer", first.Query);
        Assert.Equal("Bearer key-ghosts", first.Authorization);

        // After a restart it asks for what came after entry 9, and hears entry 9 again harmlessly.
        _chronicle.Requests.Clear();
        await RunLinkUntil(options, database, () => Task.FromResult(_chronicle.Requests.Any(r => r.Path == $"/api/chronicles/{ExecutionId}/entries/stream")));

        Assert.Contains("after=9", _chronicle.Requests.First(r => r.Path == $"/api/chronicles/{ExecutionId}/entries/stream").Query);
        await using (var context = TestDb.Named(database))
            Assert.Single(context.Executions);
    }

    [Fact]
    public async Task The_link_clears_a_scenario_record_ghosts_once_acted_on_and_carries_a_persons_confirmation_to_the_scenarios_other_execution()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        // As an earlier GHOSTS left the scenario: a decision kept for its record, and its assignment on it.
        await using (var seed = TestDb.Named(database))
        {
            seed.ChronicleMatches.Add(new ChronicleMatch { ChronicleId = Scenario.Id, PlannedEventId = "pe-news", Fingerprint = "f", MatchedAt = DateTime.UtcNow });
            await seed.SaveChangesAsync();
        }
        _chronicle.ScenarioRecord = new JsonObject
        {
            ["id"] = Scenario.Id, ["name"] = Scenario.Name, ["role"] = "scenario", ["world"] = new JsonArray(),
            ["intent"] = new JsonArray(Item("""{"kind":"plannedEvent","id":"pe-news","title":"Local news report","offset":"00:20:00"}""")),
            ["asBuilt"] = new JsonArray(Assignment("pe-news", "ghosts", "confirmed", "ghosts-news-report")), ["asRun"] = new JsonArray(), ["history"] = new JsonArray()
        };
        _chronicle.AnyRecord = true;
        _chronicle.OtherRecords = _chronicle.Record.DeepClone().AsObject();
        var second = new ChronicleSummary("harbor-ttx-x2", "Second run", "execution", ["harbor-ttx"]);
        _chronicle.Streams["/api/chronicles/stream"] = string.Concat(new[] { Scenario, Record, second }.Select(r => Sse("chronicle", JsonSerializer.Serialize(r, ChronicleWire.Options)))) + Sse("ready", "3");
        foreach (var id in new[] { ExecutionId, second.Id })
            _chronicle.Streams[$"/api/chronicles/{id}/entries/stream"] = Sse("entry", EntryJson(1, "world", "personaPool", chronicleId: id).ToJsonString()) + Sse("ready", "1");

        var confirmed = false;
        // Matching waits a minute, so what is published is the link's own doing, not a match's.
        await RunLinkUntil(options, database, async () =>
        {
            await using var context = TestDb.Named(database);
            // Both executions are built; then a person confirms, in the first, what GHOSTS proposed for the social post.
            if (!confirmed && await context.Executions.CountAsync() == 2)
            {
                confirmed = true;
                var entry = EntryJson(9, "asBuilt", "assignment", "revise", Assignment("pe-post", "ghosts", "confirmed", "ghosts-social-post"));
                entry["itemId"] = "as-ghosts-pe-post";
                entry["author"] = new JsonObject { ["app"] = "mission-control", ["actor"] = "planner", ["via"] = "person" };
                // The first execution's record has it so; the second's still has the proposal.
                lock (_chronicle.Record)
                {
                    var built = _chronicle.Record["asBuilt"]!.AsArray();
                    built[built.IndexOf(built.Single(a => (string)a!["id"]! == "as-ghosts-pe-post"))] = entry["item"]!.DeepClone();
                    _chronicle.Record["history"]!.AsArray().Add(entry.DeepClone());
                }
                _chronicle.Streams[$"/api/chronicles/{ExecutionId}/entries/stream"] += Sse("entry", entry.ToJsonString());
            }
            bool carried;
            lock (_chronicle.Posted) carried = _chronicle.Posted.ToList().Any(p => (string?)p["chronicleId"] == second.Id && (string?)p["itemId"] == "as-ghosts-pe-post");
            return carried && !await context.ChronicleMatches.AnyAsync(m => m.ChronicleId == Scenario.Id);
        }, TimeSpan.FromMinutes(1));

        var posted = _chronicle.Posted.ToList();
        var carriedTo = posted.Single(p => (string?)p["itemId"] == "as-ghosts-pe-post");
        Assert.Equal((second.Id, "revise", "confirmed", "ghosts-social-post"),
            ((string?)carriedTo["chronicleId"], (string?)carriedTo["op"], (string?)carriedTo["item"]!["state"], (string?)carriedTo["item"]!["reference"]));
        var cleared = posted.Single(p => (string?)p["chronicleId"] == Scenario.Id);
        Assert.Equal(("as-ghosts-pe-news", "retract"), ((string?)cleared["itemId"], (string?)cleared["op"]));
    }

    [Fact]
    public async Task A_record_is_matched_once_its_entries_have_been_quiet_not_at_each_entry()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        _chronicle.Record["asBuilt"] = new JsonArray();
        await Built(database, Record);
        _chronicle.Streams["/api/chronicles/stream"] =
            Sse("chronicle", JsonSerializer.Serialize(Scenario, ChronicleWire.Options)) + Sse("chronicle", JsonSerializer.Serialize(Record, ChronicleWire.Options)) + Sse("ready", "2");
        // The same event written three times over, as a record is written after every edit.
        _chronicle.Streams[$"/api/chronicles/{ExecutionId}/entries/stream"] =
            string.Concat(new[] { 6, 7, 8 }.Select(n => Sse("entry", EntryJson(n, "intent", "plannedEvent", n == 6 ? "add" : "revise").ToJsonString()))) + Sse("ready", "8");
        var settle = TimeSpan.FromMilliseconds(500);
        DateTime? advanced = null;

        await RunLinkUntil(options, database, async () =>
        {
            if (advanced == null && await TestDb.Named(database).ChronicleCursors.AnyAsync(c => c.ChronicleId == ExecutionId && c.Sequence == 8))
            {
                // Every entry is passed, and the record has not been read: matching waits for quiet.
                advanced = DateTime.UtcNow;
                Assert.Empty(_chronicle.Posted);
            }
            return advanced != null && DateTime.UtcNow - advanced > settle * 4;
        }, settle);

        var posted = Assert.Single(_chronicle.Posted);
        Assert.Equal("as-ghosts-pe-phish", (string)posted["itemId"]!);
        lock (_chronicle.Requests)
            Assert.Single(_chronicle.Requests, r => r.Method == "GET" && r.Path == $"/api/chronicles/{ExecutionId}");
        await using var context = TestDb.Named(database);
        Assert.Equal(8, context.ChronicleCursors.Single().MatchedSequence);
    }

    [Fact]
    public async Task A_match_that_keeps_failing_is_tried_again_after_longer_and_longer_waits_up_to_a_cap()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        await FollowExecution(database);
        _chronicle.Refused.Add("as-ghosts-pe-phish");
        var settle = TimeSpan.FromMilliseconds(200);
        var cap = TimeSpan.FromMilliseconds(800);

        await RunLinkUntil(options, database, () => Task.FromResult(RefusedAt("as-ghosts-pe-phish").Count >= 5), settle, cap);

        var at = RefusedAt("as-ghosts-pe-phish");
        Assert.True(at[1] - at[0] >= settle, "The first wait is the settle delay");
        Assert.True(at[2] - at[1] >= settle * 2, "The second wait is twice the first");
        Assert.True(at[3] - at[2] >= cap, "The third wait is twice the second");
        Assert.True(at[4] - at[3] >= cap, "The wait stops growing at the cap");
        Assert.True(at[4] - at[3] < cap * 2, "The wait stops growing at the cap");
        Assert.Empty(_chronicle.Posted);
    }

    [Fact]
    public async Task A_match_that_succeeds_ends_the_wait_its_failures_built_up()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        var stream = await FollowExecution(database);
        _chronicle.Refused.Add("as-ghosts-pe-phish");
        _chronicle.Refused.Add("as-ghosts-pe-late");
        var settle = TimeSpan.FromMilliseconds(200);
        var added = false;

        await RunLinkUntil(options, database, () =>
        {
            // Three failures, so the next wait would be eight times the settle delay; then Chronicle takes the assignment.
            if (RefusedAt("as-ghosts-pe-phish").Count >= 3) lock (_chronicle.Refused) _chronicle.Refused.Remove("as-ghosts-pe-phish");
            // Once it has, an event is added whose assignment Chronicle refuses.
            if (!added && _chronicle.Posted.Count == 1)
            {
                added = true;
                lock (_chronicle.Record)
                    _chronicle.Record["intent"]!.AsArray().Add(Item("""{"kind":"plannedEvent","id":"pe-late","title":"Late email","offset":"00:50:00","inject":{"channel":"email","from":"p-harbor-master","to":["office-staff"],"content":"One more."}}"""));
                _chronicle.Streams[stream] += Sse("entry", EntryJson(9, "intent", "plannedEvent").ToJsonString());
            }
            return Task.FromResult(RefusedAt("as-ghosts-pe-late").Count >= 2);
        }, settle, TimeSpan.FromMinutes(1));

        var at = RefusedAt("as-ghosts-pe-late");
        Assert.True(at[1] - at[0] < settle * 6, $"The wait starts again from the settle delay, but was {(at[1] - at[0]).TotalMilliseconds:F0} ms");
    }

    [Fact]
    public async Task A_model_that_fails_is_not_asked_again_at_every_change_of_the_record()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        var stream = await FollowExecution(database);
        // Prose: an event that names no actor, which a model is asked about.
        _chronicle.Record["intent"] = new JsonArray(Item("""{"kind":"plannedEvent","id":"pe-news","title":"Local news report","offset":"00:20:00"}"""));
        var asked = new List<DateTime>();
        var model = new Mock<IAuthoringModel>();
        model.Setup(m => m.ConverseAsync(It.IsAny<ConverseRequest>(), It.IsAny<CancellationToken>()))
            .Callback(() => { lock (asked) asked.Add(DateTime.UtcNow); })
            .ThrowsAsync(new HttpRequestException("Connection refused"));
        var settle = TimeSpan.FromMilliseconds(100);
        var cap = TimeSpan.FromMilliseconds(800);
        var sequence = 8;
        var written = DateTime.UtcNow;

        await RunLinkUntil(options, database, () =>
        {
            // The record keeps changing, with a pause after each change long enough for it to settle; the event stays as it was.
            if (DateTime.UtcNow - written >= settle * 3)
            {
                written = DateTime.UtcNow;
                _chronicle.Streams[stream] += Sse("entry", EntryJson(++sequence, "world", "persona", "revise").ToJsonString());
            }
            lock (asked) return Task.FromResult(asked.Count >= 7);
        }, settle, cap, model.Object);

        // After a failure the record waits (the settle delay, doubling up to the cap), and a change is tried before the
        // wait is over only once: the model is asked at most twice within any one wait.
        for (var n = 0; n + 2 < asked.Count; n++)
        {
            var wait = TimeSpan.FromTicks(Math.Min(cap.Ticks, settle.Ticks << n));
            Assert.True(asked[n + 2] - asked[n] >= wait, $"The model was asked three times in {(asked[n + 2] - asked[n]).TotalMilliseconds:F0} ms, after failure {n + 1}, when the wait was {wait.TotalMilliseconds:F0} ms");
        }
        Assert.Empty(_chronicle.Posted);
    }

    [Fact]
    public async Task Records_due_together_as_at_startup_are_matched_a_few_at_a_time()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        // Each is an execution of a scenario of its own, so they may be matched side by side.
        var scenarios = Enumerable.Range(1, 12).Select(n => new ChronicleSummary($"execution-{n}", $"Execution {n}", "execution", [$"scenario-{n}"])).ToList();
        _chronicle.Record["intent"] = new JsonArray();
        _chronicle.Record["asBuilt"] = new JsonArray();
        _chronicle.AnyRecord = true;
        _chronicle.ReadDelay = TimeSpan.FromMilliseconds(150);
        _chronicle.Streams["/api/chronicles/stream"] = string.Concat(scenarios.Select(s => Sse("chronicle", JsonSerializer.Serialize(s, ChronicleWire.Options)))) + Sse("ready", "12");
        foreach (var s in scenarios)
            _chronicle.Streams[$"/api/chronicles/{s.Id}/entries/stream"] = Sse("ready", "0");

        // Every record is matched, whatever was heard, when it is first followed.
        await RunLinkUntil(options, database, async () => await TestDb.Named(database).ChronicleCursors.CountAsync(c => c.MatchedSequence == 8) == scenarios.Count,
            TimeSpan.FromMilliseconds(300));

        Assert.InRange(_chronicle.MostReadsAtOnce, 1, 4);
    }

    [Fact]
    public async Task Executions_of_one_scenario_are_matched_one_at_a_time_so_each_finds_what_was_decided_for_the_last()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        var executions = Enumerable.Range(1, 4).Select(n => Record with { Id = $"harbor-ttx-x{n + 1}", Name = $"Run {n + 1}" }).ToList();
        _chronicle.Record["intent"] = new JsonArray();
        _chronicle.Record["asBuilt"] = new JsonArray();
        _chronicle.AnyRecord = true;
        _chronicle.ReadDelay = TimeSpan.FromMilliseconds(150);
        _chronicle.Streams["/api/chronicles/stream"] = string.Concat(executions.Select(e => Sse("chronicle", JsonSerializer.Serialize(e, ChronicleWire.Options)))) + Sse("ready", "4");
        foreach (var e in executions)
            _chronicle.Streams[$"/api/chronicles/{e.Id}/entries/stream"] = Sse("ready", "0");

        await RunLinkUntil(options, database, async () => await TestDb.Named(database).ChronicleCursors.CountAsync(c => c.MatchedSequence == 8) == executions.Count,
            TimeSpan.FromMilliseconds(300));

        Assert.Equal(1, _chronicle.MostReadsAtOnce);
    }

    [Fact]
    public async Task A_record_waiting_for_its_turn_to_be_matched_still_waits_for_quiet_after_an_entry_heard_meanwhile()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        var options = new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" };
        // Each is an execution of a scenario of its own, so they may be matched side by side.
        var scenarios = Enumerable.Range(1, 5).Select(n => new ChronicleSummary($"execution-{n}", $"Execution {n}", "execution", [$"scenario-{n}"])).ToList();
        _chronicle.Record["intent"] = new JsonArray();
        _chronicle.Record["asBuilt"] = new JsonArray();
        _chronicle.AnyRecord = true;
        await Built(database, scenarios.ToArray());
        _chronicle.ReadDelay = TimeSpan.FromMilliseconds(1200);
        _chronicle.Streams["/api/chronicles/stream"] = string.Concat(scenarios.Select(s => Sse("chronicle", JsonSerializer.Serialize(s, ChronicleWire.Options)))) + Sse("ready", "5");
        foreach (var s in scenarios)
            _chronicle.Streams[$"/api/chronicles/{s.Id}/entries/stream"] = Sse("ready", "0");
        var settle = TimeSpan.FromMilliseconds(700);
        string? last = null;
        DateTime written = default;

        List<(string Id, DateTime At)> Reads()
        {
            lock (_chronicle.Reads) return _chronicle.Reads.ToList();
        }

        await RunLinkUntil(options, database, () =>
        {
            var reads = Reads();
            // Four records are being matched, and the fifth waits for its turn; it changes not long before it gets one.
            if (last == null && reads.Count == 4 && DateTime.UtcNow - reads[0].At >= TimeSpan.FromMilliseconds(800))
            {
                last = scenarios.Select(s => s.Id).Single(id => reads.All(r => r.Id != id));
                written = DateTime.UtcNow;
                _chronicle.Streams[$"/api/chronicles/{last}/entries/stream"] += Sse("entry", EntryJson(8, "intent", "plannedEvent", chronicleId: last).ToJsonString());
            }
            return Task.FromResult(reads.Count == 5);
        }, settle);

        var waited = Reads().Single(r => r.Id == last).At - written;
        Assert.True(waited >= settle, $"The record was matched {waited.TotalMilliseconds:F0} ms after it changed, when it must be quiet for {settle.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public async Task A_followed_record_has_its_cursor_before_it_is_matched_or_an_entry_of_it_is_handled()
    {
        var database = $"chronicle-link-{Guid.NewGuid()}";
        await using (var context = TestDb.Named(database))
            Assert.Equal(0, await Handler(context).CursorAsync(ExecutionId, default));

        // So neither matching nor handling an entry makes it, and the two, side by side, cannot both make it.
        await using var other = TestDb.Named(database);
        var cursor = Assert.Single(other.ChronicleCursors);
        Assert.Equal((ExecutionId, 0, 0), (cursor.ChronicleId, cursor.Sequence, cursor.MatchedSequence));
    }

    /// <summary>
    /// Has the link follow the execution record, which GHOSTS has built already and has no assignment in yet, with one
    /// entry heard; gives the path of its entries' stream.
    /// </summary>
    private async Task<string> FollowExecution(string database)
    {
        _chronicle.Record["asBuilt"] = new JsonArray();
        await Built(database, Record);
        _chronicle.Streams["/api/chronicles/stream"] =
            Sse("chronicle", JsonSerializer.Serialize(Scenario, ChronicleWire.Options)) + Sse("chronicle", JsonSerializer.Serialize(Record, ChronicleWire.Options)) + Sse("ready", "2");
        var stream = $"/api/chronicles/{ExecutionId}/entries/stream";
        _chronicle.Streams[stream] = Sse("entry", EntryJson(8, "intent", "plannedEvent").ToJsonString()) + Sse("ready", "8");
        return stream;
    }

    /// <summary>
    /// Has GHOSTS build its executions of the records before the link runs, as it had before a restart, so that the
    /// link's handling of their entries reads no record and takes no time; forgets the requests that took.
    /// </summary>
    private async Task Built(string database, params ChronicleSummary[] records)
    {
        await using (var context = TestDb.Named(database))
            foreach (var record in records)
                await Handler(context).HandleAsync(record, Entry(1, "world", "personaPool", chronicleId: record.Id), Scenario.Name, default);
        lock (_chronicle.Requests) _chronicle.Requests.Clear();
        lock (_chronicle.Reads) _chronicle.Reads.Clear();
    }

    /// <summary>When Chronicle refused an entry for the item, in order.</summary>
    private List<DateTime> RefusedAt(string itemId)
    {
        lock (_chronicle.Refusals) return _chronicle.Refusals.Where(r => r.ItemId == itemId).Select(r => r.At).ToList();
    }

    private async Task RunLinkUntil(ChronicleOptions options, string database, Func<Task<bool>> done, TimeSpan? settle = null, TimeSpan? cap = null, IAuthoringModel? model = null)
    {
        var link = new ChronicleLink(Options.Create(options), Services(options, database, model).GetRequiredService<IServiceScopeFactory>())
        {
            SettleDelay = settle ?? TimeSpan.FromSeconds(5), MaxMatchDelay = cap ?? TimeSpan.FromMinutes(5)
        };
        await link.StartAsync(default);
        try
        {
            var until = DateTime.UtcNow.AddSeconds(15);
            while (!await done())
            {
                Assert.True(DateTime.UtcNow < until, "The link did not get there in time");
                await Task.Delay(50);
            }
        }
        finally
        {
            await link.StopAsync(default);
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private ChronicleClient Client(ChronicleOptions? options = null) =>
        new(new HttpClient(_chronicle), Options.Create(options ?? new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" }));

    private static ExecutionService Executions(DbContext context) =>
        new(context, new Mock<IClientHubService>().Object, new Mock<IHubContext<ExecutionHub>>().Object);

    private ChronicleExecutions Handler(DbContext context) => new(context, Executions(context), Client());

    private ChronicleResults Results(DbContext context) => new(context, Client());

    /// <summary>Publishes the pool members GHOSTS made up, and forgets the posts, for a test that is about what follows.</summary>
    private async Task PersonasPublished(DbContext context)
    {
        await Results(context).PublishAsync(default);
        _chronicle.Posted.Clear();
    }

    private ServiceProvider Services(ChronicleOptions options, string? database = null, IAuthoringModel? model = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => database == null ? TestDb.New("chronicle") : TestDb.Named(database));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
        services.AddScoped<IExecutionService>(sp => Executions(sp.GetRequiredService<DbContext>()));
        services.AddScoped(_ => Client(options));
        services.AddScoped<ChronicleExecutions>();
        services.AddScoped<ChronicleResults>();
        services.AddSingleton<WorkflowCatalog>();
        services.AddScoped(_ => new N8nClient(new HttpClient()));
        services.AddScoped(_ => model ?? new Mock<IAuthoringModel>(MockBehavior.Strict).Object);
        services.AddSingleton(Options.Create(new ScenarioAuthoringOptions { Model = model == null ? string.Empty : "a-model" }));
        services.AddScoped<WorkflowDrafts>();
        services.AddScoped<ChronicleMatching>();
        return services.BuildServiceProvider();
    }

    private static JsonNode Item(string json) => JsonNode.Parse(json)!;

    private static JsonNode Assignment(string of, string by, string state, string? reference = null)
    {
        var item = new JsonObject { ["kind"] = "assignment", ["id"] = $"as-{by}-{of}", ["of"] = of, ["by"] = by, ["state"] = state };
        if (reference != null) item["reference"] = reference;
        return item;
    }

    /// <summary>A history of <paramref name="count"/> entries: only their sequence numbers matter here.</summary>
    private static JsonArray History(int count) => new(Enumerable.Range(1, count).Select(n => (JsonNode)EntryJson(n, "world", "fact")).ToArray());

    private static JsonObject EntryJson(long sequence, string part, string kind, string op = "add", JsonNode? item = null, string chronicleId = ExecutionId)
    {
        var entry = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(), ["chronicleId"] = chronicleId, ["sequence"] = sequence, ["recordedAt"] = T0.ToString("O"),
            ["part"] = part, ["kind"] = kind, ["op"] = op, ["itemId"] = $"{kind}-{sequence}",
            ["author"] = new JsonObject { ["app"] = "mission-control", ["via"] = "app" }
        };
        if (item != null) entry["item"] = item;
        return entry;
    }

    private static ChronicleEntry Entry(long sequence, string part, string kind, string op = "add", string chronicleId = ExecutionId) =>
        EntryJson(sequence, part, kind, op, null, chronicleId).Deserialize<ChronicleEntry>(ChronicleWire.Options)!;

    private static JsonObject MilestoneJson(long sequence, string type, DateTimeOffset at) =>
        EntryJson(sequence, "asRun", "milestone", "add", Item($$"""{"kind":"milestone","id":"ms-{{type}}-{{sequence}}","type":"{{type}}","at":"{{at:O}}"}"""));

    private static ChronicleEntry Milestone(long sequence, string type, DateTimeOffset at) =>
        MilestoneJson(sequence, type, at).Deserialize<ChronicleEntry>(ChronicleWire.Options)!;

    private static string Sse(string type, string data) => $"event: {type}\ndata: {data}\n\n";

    /// <summary>
    /// Chronicle's API, faked: the record as GHOSTS reads it, entries posted (an item id it already holds is
    /// refused with ID_TAKEN), and streams that send their events and then stay open until the caller leaves.
    /// </summary>
    private sealed class FakeChronicle : HttpMessageHandler
    {
        public JsonObject Record { get; set; } = new();
        /// <summary>What each stream sends. More may be added while a stream is open, and is sent then.</summary>
        public ConcurrentDictionary<string, string> Streams { get; } = new();
        public List<(string Method, string Path, string Query, string? Authorization)> Requests { get; } = [];
        public List<JsonNode> Posted { get; } = [];
        public HashSet<string> Taken { get; } = [];

        /// <summary>Item ids whose entries are refused with 422, as an entry breaking a rule is.</summary>
        public HashSet<string> Refused { get; } = [];

        /// <summary>Each entry refused so, and when.</summary>
        public List<(string ItemId, DateTime At)> Refusals { get; } = [];

        /// <summary>While true, nothing answers.</summary>
        public bool Down { get; set; }

        /// <summary>While true, the record is given under whichever id is asked for, as several executions of one scenario.</summary>
        public bool AnyRecord { get; set; }

        /// <summary>What is given under any other id when set, so the other executions' records can differ from <see cref="Record"/>.</summary>
        public JsonObject? OtherRecords { get; set; }

        /// <summary>How long reading a record takes.</summary>
        public TimeSpan ReadDelay { get; set; }

        /// <summary>The most records that were being read at one moment.</summary>
        public int MostReadsAtOnce { get; private set; }

        private int _reads;

        /// <summary>Each record read while any record is given, and when.</summary>
        public List<(string Id, DateTime At)> Reads { get; } = [];

        /// <summary>The scenario record, when Chronicle gives it.</summary>
        public JsonObject? ScenarioRecord { get; set; }

        /// <summary>For a stream, how many bytes its first read gives; the rest come in the next.</summary>
        public Dictionary<string, int> FirstReads { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            lock (Requests) Requests.Add((request.Method.Method, path, request.RequestUri.Query, request.Headers.Authorization?.ToString()));
            if (Down)
                throw new HttpRequestException("Connection refused");

            if (Streams.ContainsKey(path))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new OpenStream(() => Encoding.UTF8.GetBytes(Streams[path]), FirstReads.GetValueOrDefault(path, int.MaxValue))) };

            if (request.Method == HttpMethod.Post && path.EndsWith("/entries"))
            {
                var entry = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                bool refused;
                lock (Refused) refused = Refused.Contains((string)entry["itemId"]!);
                if (refused)
                {
                    lock (Refusals) Refusals.Add(((string)entry["itemId"]!, DateTime.UtcNow));
                    return Json(HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"UNRESOLVED_REFERENCE"}""");
                }
                if (!Taken.Add((string)entry["itemId"]!))
                    return Json(HttpStatusCode.Conflict, """{"status":409,"code":"ID_TAKEN"}""");
                Posted.Add(entry);
                return Json(HttpStatusCode.Created, entry.ToJsonString());
            }

            if (request.Method == HttpMethod.Get && path == $"/api/chronicles/{(string)Record["id"]!}")
                lock (Record) return Json(HttpStatusCode.OK, Record.ToJsonString());

            if (request.Method == HttpMethod.Get && ScenarioRecord != null && path == $"/api/chronicles/{(string)ScenarioRecord["id"]!}")
                return Json(HttpStatusCode.OK, ScenarioRecord.ToJsonString());

            if (request.Method == HttpMethod.Get && AnyRecord)
            {
                lock (Requests) MostReadsAtOnce = Math.Max(MostReadsAtOnce, ++_reads);
                lock (Reads) Reads.Add((path.Split('/').Last(), DateTime.UtcNow));
                try
                {
                    await Task.Delay(ReadDelay, ct);
                }
                finally
                {
                    lock (Requests) _reads--;
                }
                JsonObject copy;
                lock (Record) copy = (OtherRecords ?? Record).DeepClone().AsObject();
                copy["id"] = path.Split('/').Last();
                return Json(HttpStatusCode.OK, copy.ToJsonString());
            }

            return Json(HttpStatusCode.NotFound, """{"status":404,"code":"NOT_FOUND"}""");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    /// <summary>
    /// A response body that sends its bytes and then waits, as a quiet server-sent events stream does. Its first read
    /// gives no more than <paramref name="firstRead"/> bytes, and a read the caller has given up on gives none. Bytes
    /// added to what <paramref name="content"/> gives are sent when they are.
    /// </summary>
    private sealed class OpenStream(Func<byte[]> content, int firstRead = int.MaxValue) : Stream
    {
        private int _position;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var bytes = content();
            while (_position >= bytes.Length)
            {
                await Task.Delay(20, ct);
                bytes = content();
            }
            var count = Math.Min(Math.Min(buffer.Length, bytes.Length - _position), _position == 0 ? firstRead : int.MaxValue);
            bytes.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
