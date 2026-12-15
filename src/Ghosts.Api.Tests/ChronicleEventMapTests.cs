// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Chronicle;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Tests;

/// <summary>
/// An execution from Mission Control shows where it came from and how each of its record's planned events maps in
/// GHOSTS: by a workflow, by an NPC action, or not GHOSTS' at all, with the assignment's state and the item's.
/// </summary>
[Collection(GhostsApi.Collection)]
public class ChronicleEventMapTests
{
    private const string RecordId = "harbor-ttx-x1";

    private static readonly JsonObject Record = new()
    {
        ["id"] = RecordId, ["name"] = "First run", ["role"] = "execution", ["seededFrom"] = new JsonArray("harbor-ttx"),
        ["intent"] = new JsonArray(
            Item("""{"kind":"plannedEvent","id":"pe-post","title":"Social media post","phase":"Escalation","offset":"00:40:00"}"""),
            Item("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","phase":"Initial access","offset":"00:10:00"}"""),
            Item("""{"kind":"plannedEvent","id":"pe-browse","title":"Staff browse the news","offset":"00:15:00"}"""),
            Item("""{"kind":"plannedEvent","id":"pe-call","title":"Phone call to the SOC","offset":"00:30:00"}"""),
            Item("""{"kind":"plannedEvent","id":"pe-leak","title":"Leaked memo"}"""),
            Item("""{"kind":"plannedEvent","id":"pe-twist","visibility":"designer","title":"The twist only the designers know","offset":"00:50:00"}"""),
            Item("""{"kind":"plannedEvent","title":"Nobody gave this one an id","offset":"00:05:00"}""")),
        ["asBuilt"] = new JsonArray(
            Item("""{"kind":"assignment","id":"as-ghosts-pe-phish","of":"pe-phish","by":"ghosts","how":"Send email workflow","reference":"ghosts-send-email","state":"confirmed"}"""),
            Item("""{"kind":"assignment","id":"as-ghosts-pe-browse","of":"pe-browse","by":"ghosts","how":"Browse the web","reference":"npc:BrowserFirefox","state":"confirmed"}"""),
            Item("""{"kind":"assignment","id":"as-excon-pe-call","of":"pe-call","by":"excon","state":"confirmed"}"""),
            Item("""{"kind":"assignment","id":"as-ghosts-pe-post","of":"pe-post","by":"ghosts","how":"Social post workflow","reference":"ghosts-social-post","state":"proposed"}"""),
            Item("""{"kind":"assignment","id":"as-ghosts-pe-leak","of":"pe-leak","by":"ghosts","how":"Leak a memo workflow","reference":"ghosts-leak-memo","state":"needsApproval"}""")),
        ["history"] = new JsonArray()
    };

    private static List<ExecutionTimelineItem> Items() =>
    [
        new() { Id = 11, Number = 1, ChroniclePlannedEventId = "pe-phish", Time = "T+10m", Description = "Phishing email", Status = "Completed", WorkflowId = "ghosts-send-email", AutomationKind = "Workflow" },
        new()
        {
            Id = 12, Number = 2, ChroniclePlannedEventId = "pe-browse", Time = "T+15m", Description = "Staff browse the news", Status = "Pending", AutomationKind = "MachineUpdate",
            Extras = ScenarioExtras.Write(new EventExtrasDto(Phase: "Normal work", Execution: new EventExecutionDto(Action: new NpcActionDto(Handler: "BrowserFirefox"))))
        }
    ];

    [Fact]
    public void Each_planned_event_says_how_ghosts_carries_it_out_in_offset_order()
    {
        var view = Record.Deserialize<ChronicleRecordView>(ChronicleWire.Options)!;

        var events = ChronicleEventMap.FromRecord(view, Items());

        // The event with no id is not listed: nothing can be assigned to it, and it must not break the map.
        Assert.Equal(["pe-phish", "pe-browse", "pe-call", "pe-post", "pe-twist", "pe-leak"], events.Select(e => e.PlannedEventId));

        var phish = events[0];
        Assert.Equal((ChronicleEventMap.Workflow, "confirmed", "ghosts-send-email", "T+10m", "Initial access"), (phish.Carrier, phish.State, phish.Reference, phish.Time, phish.Phase));
        Assert.Equal((11, "Completed"), (phish.ItemId, phish.ItemStatus));

        Assert.Equal((ChronicleEventMap.NpcAction, "npc:BrowserFirefox", "Pending"), (events[1].Carrier, events[1].Reference, events[1].ItemStatus));

        // Exercise control's event is not GHOSTS': no state, no item
        Assert.Equal((ChronicleEventMap.NotGhosts, null, null), (events[2].Carrier, events[2].State, events[2].ItemId));

        // Not yet confirmed: a proposed match and a drafted workflow waiting for approval, neither with an item
        Assert.Equal((ChronicleEventMap.Workflow, "proposed", null), (events[3].Carrier, events[3].State, events[3].ItemId));
        Assert.Equal(("needsApproval", null, (string?)null), (events[5].State, events[5].ItemId, events[5].Time));
    }

    [Fact]
    public void Events_with_no_time_ghosts_can_keep_come_after_those_with_one()
    {
        var view = JsonNode.Parse("""
            {"id":"harbor-ttx-x1","name":"First run","intent":[
              {"kind":"plannedEvent","id":"pe-soon","title":"Soon","offset":"soon"},
              {"kind":"plannedEvent","id":"pe-before","title":"Before the start","offset":"-00:05:00"},
              {"kind":"plannedEvent","id":"pe-none","title":"No time"},
              {"kind":"plannedEvent","id":"pe-later","title":"Later","offset":"00:10:00"},
              {"kind":"plannedEvent","id":"pe-start","title":"At the start","offset":"00:00:00"}]}
            """).Deserialize<ChronicleRecordView>(ChronicleWire.Options)!;

        var events = ChronicleEventMap.FromRecord(view, []);

        Assert.Equal(["pe-start", "pe-later", "pe-soon", "pe-before", "pe-none"], events.Select(e => e.PlannedEventId));
        Assert.Equal(["T+0m", "T+10m", null, null, null], events.Select(e => e.Time));
    }

    [Fact]
    public void Without_the_record_the_events_are_those_ghosts_made_items_for()
    {
        var events = ChronicleEventMap.FromItems([.. Items(), new ExecutionTimelineItem { Id = 13, Number = 3, Description = "Made in GHOSTS" }]);

        Assert.Equal(["pe-phish", "pe-browse"], events.Select(e => e.PlannedEventId));
        Assert.Equal((ChronicleEventMap.Workflow, "ghosts-send-email", "confirmed"), (events[0].Carrier, events[0].Reference, events[0].State));
        Assert.Equal((ChronicleEventMap.NpcAction, "npc:BrowserFirefox", "Normal work"), (events[1].Carrier, events[1].Reference, events[1].Phase));
    }

    [Fact]
    public async Task The_executions_api_says_where_an_execution_came_from_and_maps_its_events()
    {
        var chronicle = new FakeChronicle();
        using var api = Api(chronicle, "http://chronicle");
        await Seed(api);
        var client = api.Client();

        var execution = JsonNode.Parse(await client.GetStringAsync("/api/executions/1"))!;
        Assert.Equal((RecordId, "harbor-ttx"), ((string?)execution["chronicleId"], (string?)execution["scenarioChronicleId"]));
        var listed = JsonNode.Parse(await client.GetStringAsync("/api/executions"))!.AsArray();
        Assert.Equal(RecordId, (string?)listed.Single(e => (int)e!["id"]! == 1)!["chronicleId"]);
        Assert.Null((string?)listed.Single(e => (int)e!["id"]! == 2)!["chronicleId"]);
        var item = JsonNode.Parse(await client.GetStringAsync("/api/executions/1/timeline-items"))!.AsArray().Single()!;
        Assert.Equal("pe-phish", (string?)item["chroniclePlannedEventId"]);

        var map = JsonNode.Parse(await client.GetStringAsync("/api/executions/1/chronicle"))!;
        Assert.True((bool)map["recordRead"]!);
        Assert.Equal("harbor-ttx", (string?)map["scenarioChronicleId"]);
        Assert.Equal(6, map["events"]!.AsArray().Count);
        Assert.Equal("notGhosts", (string?)map["events"]![2]!["carrier"]);
        Assert.Contains(chronicle.Paths, p => p == $"/api/chronicles/{RecordId}");

        // An execution made in GHOSTS has no record
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/executions/2/chronicle")).StatusCode);
    }

    [Fact]
    public async Task When_chronicle_cannot_be_read_the_map_comes_from_the_items()
    {
        using var api = Api(new FakeChronicle { Down = true }, "http://chronicle");
        await Seed(api);

        var map = JsonNode.Parse(await api.Client().GetStringAsync("/api/executions/1/chronicle"))!;

        Assert.False((bool)map["recordRead"]!);
        Assert.NotNull((string?)map["error"]);
        Assert.Equal("pe-phish", (string?)map["events"]!.AsArray().Single()!["plannedEventId"]);
    }

    [Fact]
    public async Task Only_a_caller_who_may_run_the_execution_gets_the_records_events_which_ghosts_reads_as_a_designer()
    {
        var chronicle = new FakeChronicle();
        using var api = Api(chronicle, "http://chronicle", new()
        {
            ["Authorization:Mode"] = "Local", ["Authorization:Local:AdminPassword"] = "correct horse battery",
            ["Authorization:ApiKeys:0:Name"] = "participant", ["Authorization:ApiKeys:0:Key"] = "key-participant",
            ["Authorization:ApiKeys:1:Name"] = "deployer", ["Authorization:ApiKeys:1:Key"] = "key-deployer",
            ["Authorization:ApiKeys:2:Name"] = "outsider", ["Authorization:ApiKeys:2:Key"] = "key-outsider"
        });
        await Seed(api);
        await using (var db = api.Db())
        {
            db.ScenarioMemberships.AddRange(
                new ScenarioMembership { ScenarioId = 1, Username = "participant", Role = MembershipRoles.Participant },
                new ScenarioMembership { ScenarioId = 1, Username = "deployer", Role = MembershipRoles.Deployer });
            await db.SaveChangesAsync();
        }
        HttpClient As(string key)
        {
            var client = api.Client();
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", $"key-{key}");
            return client;
        }

        // A participant sees the execution, and the events GHOSTS made items for, but not the designers' plan.
        var participant = As("participant");
        Assert.Equal(HttpStatusCode.OK, (await participant.GetAsync("/api/executions/1")).StatusCode);
        var theirs = await participant.GetStringAsync("/api/executions/1/chronicle");
        Assert.DoesNotContain("pe-twist", theirs);
        Assert.DoesNotContain("The twist only the designers know", theirs);
        var map = JsonNode.Parse(theirs)!;
        Assert.False((bool)map["recordRead"]!);
        Assert.Equal(["pe-phish"], map["events"]!.AsArray().Select(e => (string?)e!["plannedEventId"]));
        Assert.DoesNotContain(chronicle.Paths, p => p == $"/api/chronicles/{RecordId}");

        // A deployer may run it, and gets the record.
        var whole = JsonNode.Parse(await As("deployer").GetStringAsync("/api/executions/1/chronicle"))!;
        Assert.True((bool)whole["recordRead"]!);
        Assert.Contains(whole["events"]!.AsArray(), e => (string?)e!["plannedEventId"] == "pe-twist");

        // Someone with no membership does not learn the execution exists.
        Assert.Equal(HttpStatusCode.NotFound, (await As("outsider").GetAsync("/api/executions/1/chronicle")).StatusCode);
    }

    private static GhostsApi Api(FakeChronicle chronicle, string url, Dictionary<string, string?>? settings = null) => new(settings ?? [], s =>
    {
        s.RemoveAll<ChronicleClient>();
        s.AddScoped(_ => new ChronicleClient(new HttpClient(chronicle), Options.Create(new ChronicleOptions { Url = url })));
        s.Configure<ChronicleOptions>(o => o.Url = url);
    });

    private static async Task Seed(GhostsApi api)
    {
        await using var db = api.Db();
        db.Scenarios.AddRange(
            new Scenario { Id = 1, Name = "Harbor TTX", ChronicleId = "harbor-ttx", PublishedAt = DateTime.UtcNow },
            new Scenario { Id = 2, Name = "Made here", PublishedAt = DateTime.UtcNow });
        db.Executions.AddRange(
            new Execution { Id = 1, ScenarioId = 1, Name = "First run", ChronicleId = RecordId, CreatedAt = DateTime.UtcNow },
            new Execution { Id = 2, ScenarioId = 2, Name = "Local", CreatedAt = DateTime.UtcNow });
        db.ExecutionTimelineItems.Add(new ExecutionTimelineItem
        {
            Id = 11, ExecutionId = 1, Number = 1, ChroniclePlannedEventId = "pe-phish", Time = "T+10m", Description = "Phishing email",
            Status = "Pending", WorkflowId = "ghosts-send-email", AutomationKind = "Workflow"
        });
        await db.SaveChangesAsync();
    }

    private static JsonNode Item(string json) => JsonNode.Parse(json)!;

    /// <summary>Chronicle's record read, faked; or a Chronicle that doesn't answer.</summary>
    private sealed class FakeChronicle : HttpMessageHandler
    {
        public bool Down { get; init; }
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Paths) Paths.Add(request.RequestUri!.AbsolutePath);
            if (Down) throw new HttpRequestException("connection refused");
            var found = request.RequestUri!.AbsolutePath == $"/api/chronicles/{RecordId}";
            return Task.FromResult(new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound)
            {
                Content = new StringContent(found ? Record.ToJsonString() : """{"status":404,"code":"NOT_FOUND"}""", Encoding.UTF8, "application/json")
            });
        }
    }
}
