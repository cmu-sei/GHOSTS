// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;

namespace Ghosts.Api.Tests;

/// <summary>
/// Each shipped workflow has a description beside it, "{workflow}.catalog.json": what it handles, the inputs it takes
/// and what it does. The API embeds them and lists them, and an entry's ref is the webhook path the scheduler finds
/// the workflow by.
/// </summary>
[Collection(GhostsApi.Collection)]
public class WorkflowCatalogTests
{
    private static readonly string Dir = N8nWorkflowTests.WorkflowDir();

    private static List<string> WorkflowFiles() =>
        Directory.GetFiles(Dir, "*.json").Select(Path.GetFileName).Where(f => !f!.EndsWith(".catalog.json")).Order().ToList()!;

    [Fact]
    public void Every_workflow_has_a_catalog_entry_beside_it_and_every_entry_a_workflow()
    {
        var described = Directory.GetFiles(Dir, "*.catalog.json").Select(f => Path.GetFileName(f)[..^".catalog.json".Length] + ".json").Order();
        Assert.Equal(WorkflowFiles(), described);
    }

    [Fact]
    public void The_api_loads_every_entry_with_its_workflow_file()
    {
        var entries = new WorkflowCatalog().Entries;

        Assert.Equal(WorkflowFiles(), entries.Select(e => e.Workflow));
        Assert.All(entries, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Name), e.Workflow);
            Assert.False(string.IsNullOrWhiteSpace(e.Description), e.Workflow);
            Assert.NotNull(e.Handles);
            Assert.NotNull(e.Inputs);
        });
    }

    [Fact]
    public void An_entrys_ref_is_its_workflows_webhook_path_and_a_workflow_without_a_webhook_has_none()
    {
        foreach (var entry in new WorkflowCatalog().Entries)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, entry.Workflow)));
            var webhook = doc.RootElement.GetProperty("nodes").EnumerateArray()
                .Where(n => n.GetProperty("type").GetString() == "n8n-nodes-base.webhook")
                .Select(n => n.GetProperty("parameters").GetProperty("path").GetString())
                .SingleOrDefault();
            Assert.Equal(webhook, entry.Ref);
            if (entry.Ref == null) Assert.Empty(entry.Handles);
        }
    }

    [Theory]
    [InlineData("GHOSTS Send Email.json", "email", "send")]
    [InlineData("GHOSTS Post Chat Message.json", "chat", "post")]
    [InlineData("GHOSTS Post Social Media Event.json", "social", "post")]
    [InlineData("GHOSTS Drop File.json", "document", "drop")]
    [InlineData("GHOSTS Drop File.json", "file", "drop")]
    public void Each_event_workflow_says_which_channel_and_action_it_handles(string workflow, string channel, string action)
    {
        var entry = new WorkflowCatalog().Entries.Single(e => e.Workflow == workflow);
        Assert.Contains(new WorkflowHandle(channel, action), entry.Handles);
    }

    [Theory]
    [InlineData("GHOSTS Send Email.json")]
    [InlineData("GHOSTS Post Chat Message.json")]
    [InlineData("GHOSTS Post Social Media Event.json")]
    [InlineData("GHOSTS Drop File.json")]
    public void Every_input_an_event_workflow_lists_is_one_it_reads(string workflow)
    {
        var entry = new WorkflowCatalog().Entries.Single(e => e.Workflow == workflow);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, workflow)));
        var nodes = doc.RootElement.GetProperty("nodes").GetRawText();

        foreach (var input in entry.Inputs)
        {
            var reads = input.Name == "executionId" ? "query.executionId" : $"event.{input.Name}";
            // plannedEventId is kept for the result: the scheduler sends it, and the workflow passes it through untouched.
            if (input.Name == "plannedEventId") continue;
            Assert.True(nodes.Contains(reads), $"{workflow} lists {input.Name} but never reads {reads}");
        }
    }

    [Theory]
    [InlineData("GHOSTS Send Email.json")]
    [InlineData("GHOSTS Post Chat Message.json")]
    [InlineData("GHOSTS Post Social Media Event.json")]
    [InlineData("GHOSTS Drop File.json")]
    public void Each_event_workflow_answers_when_it_has_finished_so_a_failed_step_is_not_reported_as_carried_out(string workflow)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, workflow)));
        var nodes = doc.RootElement.GetProperty("nodes").EnumerateArray().ToList();
        var webhook = nodes.Single(n => n.GetProperty("type").GetString() == "n8n-nodes-base.webhook");

        // n8n's default, onReceived, answers before any other node runs; lastNode answers with an error when one fails.
        Assert.Equal(Ghosts.Api.Infrastructure.Chronicle.WorkflowDrafts.AnswersWhenFinished, webhook.GetProperty("parameters").GetProperty("responseMode").GetString());
        // And no node swallows its own failure, which would let the last node finish as if nothing went wrong.
        Assert.All(nodes, n =>
        {
            Assert.False(n.TryGetProperty("continueOnFail", out var carriesOn) && carriesOn.GetBoolean(), $"{workflow}: {n.GetProperty("name")}");
            Assert.False(n.TryGetProperty("onError", out var onError) && onError.GetString() != "stopWorkflow", $"{workflow}: {n.GetProperty("name")}");
        });
    }

    [Fact]
    public void An_email_says_it_is_recorded_on_the_npc_because_nothing_delivers_it()
    {
        var entry = new WorkflowCatalog().Entries.Single(e => e.Ref == "ghosts-send-email");
        Assert.Contains("recorded on the NPC, not put in anyone's inbox", entry.Description);
    }

    [Fact]
    public async Task The_catalog_endpoint_lists_the_entries()
    {
        using var api = new GhostsApi([]);
        var response = await api.Client().GetAsync("/api/animations/workflows/catalog");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray();
        Assert.Equal(WorkflowFiles().Count, entries.Count);
        var email = entries.Single(e => (string?)e!["ref"] == "ghosts-send-email")!;
        Assert.Equal("GHOSTS Send Email.json", (string?)email["workflow"]);
        Assert.Equal("email", (string?)email["handles"]![0]!["channel"]);
        Assert.Contains(email["inputs"]!.AsArray(), i => (string?)i!["name"] == "content" && (bool)i["required"]!);
    }

    [Fact]
    public async Task The_catalog_lists_an_approved_draft_and_the_drafts_endpoint_shows_a_pending_one_with_its_workflow()
    {
        using var api = new GhostsApi([]);
        await using (var db = api.Db())
        {
            db.WorkflowDrafts.Add(Draft("ghosts-approved", WorkflowDraft.Approved));
            db.WorkflowDrafts.Add(Draft("ghosts-pending", WorkflowDraft.Pending));
            await db.SaveChangesAsync();
        }

        var catalog = JsonNode.Parse(await api.Client().GetStringAsync("/api/animations/workflows/catalog"))!.AsArray();
        Assert.Equal(WorkflowFiles().Count + 1, catalog.Count);
        Assert.Contains(catalog, e => (string?)e!["ref"] == "ghosts-approved" && e["workflow"] == null);
        Assert.DoesNotContain(catalog, e => (string?)e!["ref"] == "ghosts-pending");

        var drafts = JsonNode.Parse(await api.Client().GetStringAsync("/api/animations/workflows/drafts"))!.AsArray();
        Assert.Equal(2, drafts.Count);
        Assert.All(drafts, d => Assert.Null(d!["workflow"]));
        var pending = drafts.Single(d => (string?)d!["ref"] == "ghosts-pending")!;
        Assert.Equal("Pending", (string?)pending["status"]);
        Assert.Equal("ghosts-pending", (string?)pending["catalog"]!["ref"]);

        var one = JsonNode.Parse(await api.Client().GetStringAsync($"/api/animations/workflows/drafts/{(string)pending["id"]!}"))!;
        Assert.Equal("n8n-nodes-base.webhook", (string?)one["workflow"]!["nodes"]![0]!["type"]);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client().GetAsync($"/api/animations/workflows/drafts/{Guid.NewGuid()}")).StatusCode);
    }

    private static WorkflowDraft Draft(string reference, string status) => new()
    {
        Id = Guid.NewGuid(), ChronicleId = "harbor-ttx", PlannedEventId = "pe-" + reference, Ref = reference, Name = reference, Status = status,
        CreatedAt = DateTime.UtcNow, DecidedAt = status == WorkflowDraft.Approved ? DateTime.UtcNow : null,
        Workflow = """{"name":"REF","nodes":[{"name":"Webhook","type":"n8n-nodes-base.webhook","position":[0,0],"parameters":{"httpMethod":"POST","path":"REF"}}],"connections":{},"settings":{}}""".Replace("REF", reference),
        Catalog = """{"ref":"REF","name":"REF","handles":[{"channel":"phone","action":"call"}],"inputs":[],"description":"A drafted workflow."}""".Replace("REF", reference)
    };
}
