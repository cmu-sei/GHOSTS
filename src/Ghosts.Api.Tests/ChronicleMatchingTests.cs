// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Ghosts.Api.Hubs;
using Ghosts.Api.Infrastructure.Chronicle;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Ghosts.Api.Infrastructure.Services.ClientServices;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace Ghosts.Api.Tests;

/// <summary>
/// GHOSTS decides how it will carry out a scenario's events and publishes each decision as an assignment by ghosts: an
/// NPC event with a channel the catalog handles is confirmed; an event from anyone else is left alone; a prose event is
/// proposed by a model, or left unassigned with none; when nothing fits, a model drafts a workflow that waits for a
/// person's approval before it can run or reach n8n. A changed event is decided again, without a second assignment.
/// </summary>
// Building an execution generates NPCs, and Npc.Generate builds the profile in a static
[Collection("Npc.Generate")]
public class ChronicleMatchingTests
{
    private const string ScenarioId = "harbor-ttx";
    private static readonly ChronicleSummary Scenario = new(ScenarioId, "Harbor TTX");

    private readonly FakeChronicle _chronicle = new();
    private readonly FakeModel _model = new();
    private readonly FakeN8n _n8n = new();

    public ChronicleMatchingTests()
    {
        _chronicle.NewRecord(ScenarioId);
        _chronicle.Add(ScenarioId, "world", """{"kind":"personaPool","id":"pool-office","name":"Office staff","count":3}""");
        _chronicle.Add(ScenarioId, "world", """{"kind":"persona","id":"p-harbor-master","name":"Harbor Master","poolId":"pool-office"}""");
    }

    // ── pass one: structured fields ───────────────────────────────────────

    [Fact]
    public async Task An_npc_event_with_a_channel_the_catalog_handles_is_confirmed_without_the_model()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","to":["soc"],"content":"Open the schedule."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-post","title":"Rumour","offset":"00:10:00","influence":{"action":"post","actorId":"pool-office","text":"The port is closed"}}""");

        await Matching(context).MatchAsync(Scenario, default);

        var phish = Assignment("pe-phish")!;
        Assert.Equal("as-ghosts-pe-phish", (string)phish["id"]!);
        Assert.Equal("ghosts", (string)phish["by"]!);
        Assert.Equal("confirmed", (string)phish["state"]!);
        Assert.Equal("ghosts-send-email", (string)phish["reference"]!);
        Assert.Equal("Send an email workflow", (string)phish["how"]!);
        Assert.Equal("ghosts-social-post", (string)Assignment("pe-post")!["reference"]!);
        Assert.All(_chronicle.Posted, p =>
        {
            Assert.Equal("asBuilt", (string)p["part"]!);
            Assert.Equal("add", (string)p["op"]!);
            Assert.Equal("ghosts", (string)p["author"]!["app"]!);
        });
        Assert.Empty(_model.Requests);
    }

    [Fact]
    public async Task An_npc_event_on_the_web_is_an_npc_action_which_the_execution_sends_to_its_npcs()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-browse","title":"Staff read the news site","offset":"00:10:00","inject":{"channel":"web","from":"Office staff","content":"news.example"}}""");

        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal("npc:BrowserFirefox", (string)Assignment("pe-browse")!["reference"]!);

        var execution = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(execution, Entry(execution.Id, 1, "world", "personaPool"), null, default);

        var item = Assert.Single(context.ExecutionTimelineItems);
        Assert.Equal("MachineUpdate", item.AutomationKind);
        Assert.Null(item.WorkflowId);
        var carriedOut = ScenarioExtras.Read<EventExtrasDto>(item.Extras).Execution;
        Assert.Equal("BrowserFirefox", carriedOut.Action.Handler);
        // The members of the pool it is from open the address it names; nobody else does, and nothing is left to chance.
        Assert.Equal(["browse"], carriedOut.Action.Commands);
        Assert.Equal(["http://news.example/"], carriedOut.Action.CommandArgs);
        Assert.Equal(["Office staff"], carriedOut.Targets.Pools);
        Assert.Null(carriedOut.Targets.Npcs);
    }

    [Fact]
    public async Task An_npc_event_from_one_persona_goes_to_the_npc_playing_it_with_the_address_it_names()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-browse","title":"The harbor master reads the tide tables","offset":"00:10:00","inject":{"channel":"web","from":"p-harbor-master","content":"Open https://tides.example/today, then log out."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-idle","title":"The harbor master browses","offset":"00:10:00","inject":{"channel":"web","from":"p-harbor-master","content":"Whatever catches the eye."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        var execution = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(execution, Entry(execution.Id, 1, "world", "personaPool"), null, default);

        var browse = ScenarioExtras.Read<EventExtrasDto>(context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-browse").Extras).Execution;
        Assert.Equal(["browse"], browse.Action.Commands);
        Assert.Equal(["https://tides.example/today"], browse.Action.CommandArgs);
        Assert.Equal(["Harbor Master"], browse.Targets.Npcs);
        Assert.Null(browse.Targets.Pools);
        // The target is the name the persona's NPC was given.
        Assert.Contains(context.Npcs.AsEnumerable(), n => n.NpcProfile.Name.ToString() == browse.Targets.Npcs.Single());

        // With no address, the browser does what it does by default, still only for that NPC.
        var idle = ScenarioExtras.Read<EventExtrasDto>(context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-idle").Extras).Execution;
        Assert.Null(idle.Action.Commands);
        Assert.Equal(["Harbor Master"], idle.Targets.Npcs);
    }

    [Fact]
    public async Task An_event_with_only_influence_activity_reaches_its_workflow_with_its_actor_text_and_service()
    {
        await using var context = TestDb.New("matching");
        _chronicle.Add(ScenarioId, "world", """{"kind":"service","id":"svc-chirp","name":"x"}""");
        Event("""{"kind":"plannedEvent","id":"pe-post","title":"Rumour","offset":"00:10:00","influence":{"action":"post","actorId":"pool-office","text":"The port is closed"}}""");
        Event("""{"kind":"plannedEvent","id":"pe-chirp","title":"Denial","offset":"00:10:00","influence":{"action":"post","actorId":"p-harbor-master","serviceId":"svc-chirp","text":"The port is open"}}""");
        await Matching(context).MatchAsync(Scenario, default);

        var execution = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(execution, Entry(execution.Id, 1, "world", "personaPool"), null, default);

        var post = context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-post");
        Assert.Equal("ghosts-social-post", post.WorkflowId);
        var body = JsonNode.Parse(ExecutionWorkflowScheduler.WebhookBody(post))!;
        Assert.Equal(("The port is closed", "Office staff", "social"), ((string?)body["content"], (string?)body["from"], (string?)body["channel"]));

        var chirp = JsonNode.Parse(ExecutionWorkflowScheduler.WebhookBody(context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-chirp")))!;
        Assert.Equal(("The port is open", "Harbor Master", "x"), ((string?)chirp["content"], (string?)chirp["from"], (string?)chirp["channel"]));
    }

    [Fact]
    public async Task An_event_from_someone_who_is_not_a_persona_or_pool_is_left_alone()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-call","title":"The SOC lead calls the harbor","offset":"00:10:00","inject":{"channel":"phone","from":"SOC lead","content":"Status?"}}""");
        Event("""{"kind":"plannedEvent","id":"pe-scan","title":"Port scan","offset":"00:10:00","cyber":{"class":"Scan"}}""");

        await Matching(context).MatchAsync(Scenario, default);

        Assert.Empty(_chronicle.Posted);
        Assert.Empty(_model.Requests);
    }

    // ── pass two: a model, for prose ──────────────────────────────────────

    [Fact]
    public async Task A_prose_event_is_proposed_when_a_model_is_configured()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online that the port is closed","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""Here it is: {"npc": true, "ref": "ghosts-social-post"}""");

        await Matching(context).MatchAsync(Scenario, default);

        var assignment = Assignment("pe-rumour")!;
        Assert.Equal("proposed", (string)assignment["state"]!);
        Assert.Equal("ghosts-social-post", (string)assignment["reference"]!);
        var request = Assert.Single(_model.Requests);
        Assert.Equal("test-model", request.ModelId);
        var prompt = request.Messages.Single().Content.Single().Text;
        Assert.Contains("ghosts-send-email", prompt);
        Assert.Contains("Office staff spread a rumour", prompt);
    }

    [Fact]
    public async Task A_prose_event_is_left_unassigned_with_no_model()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");

        await Matching(context, model: "").MatchAsync(Scenario, default);

        Assert.Empty(_chronicle.Posted);
        Assert.Empty(_model.Requests);
    }

    [Fact]
    public async Task A_prose_event_the_model_says_is_not_npc_activity_is_left_alone_and_a_failed_call_is_tried_on_the_next_change()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-brief","title":"The facilitator briefs the players","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": false, "ref": null}""");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Empty(_chronicle.Posted);

        Event("""{"kind":"plannedEvent","id":"pe-other","title":"Something happens","offset":"00:10:00"}""");
        _model.Replies.Enqueue("not json at all");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Empty(_chronicle.Posted);
        Assert.Single(context.ChronicleMatches, m => m.PlannedEventId == "pe-brief");
        Assert.DoesNotContain(context.ChronicleMatches, m => m.PlannedEventId == "pe-other");
    }

    // ── drafting ──────────────────────────────────────────────────────────

    [Fact]
    public async Task A_drafted_workflow_cannot_run_or_reach_n8n_until_a_person_approves_it_and_then_it_does()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master","offset":"00:10:00","inject":{"channel":"phone","from":"Harbor Master","to":["soc"],"content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));

        await Matching(context).MatchAsync(Scenario, default);

        var draft = Assert.Single(context.WorkflowDrafts);
        Assert.Equal(WorkflowDraft.Pending, draft.Status);
        Assert.Equal("ghosts-voicemail", draft.Ref);
        Assert.Equal("pe-voicemail", draft.PlannedEventId);
        var assignment = Assignment("pe-voicemail")!;
        Assert.Equal("needsApproval", (string)assignment["state"]!);
        Assert.Equal("ghosts-voicemail", (string)assignment["reference"]!);
        Assert.Contains("Leave a voicemail", (string)assignment["how"]!);
        // The model was shown the shipped event workflows as examples.
        Assert.Contains("ghosts-send-email", _model.Requests.Single().Messages.Single().Content.Single().Text);

        // Before approval: not in the catalog, not in n8n, and an execution of the scenario gets no item for it.
        Assert.DoesNotContain(await Drafts(context).CatalogAsync(default), c => c.Ref == "ghosts-voicemail");
        Assert.Empty(_n8n.Requests);
        var before = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(before, Entry(before.Id, 1, "world", "personaPool"), null, default);
        Assert.Empty(context.ExecutionTimelineItems);

        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);

        Assert.Equal(WorkflowDraft.Approved, draft.Status);
        Assert.Equal("range-operator", draft.DecidedBy);
        Assert.Equal("wf-1", draft.N8nId);
        var import = _n8n.Requests[0];
        Assert.Equal(("POST", "/api/v1/workflows"), (import.Method, import.Path));
        Assert.Equal(["name", "nodes", "connections", "settings"], JsonNode.Parse(import.Body!)!.AsObject().Select(p => p.Key));
        Assert.Equal("k-n8n", import.Key);
        Assert.Equal(("POST", "/api/v1/workflows/wf-1/activate"), (_n8n.Requests[1].Method, _n8n.Requests[1].Path));
        var confirmed = Assignment("pe-voicemail")!;
        Assert.Equal("confirmed", (string)confirmed["state"]!);
        Assert.Equal("ghosts-voicemail", (string)confirmed["reference"]!);
        Assert.Equal("revise", (string)_chronicle.Posted.Last()["op"]!);
        Assert.Contains(await Drafts(context).CatalogAsync(default), c => c.Ref == "ghosts-voicemail" && c.Workflow == null);

        // After approval, an execution of the scenario carries it out with the new workflow.
        var after = ExecutionRecord("harbor-ttx-x2");
        await Executions(context).HandleAsync(after, Entry(after.Id, 1, "world", "personaPool"), null, default);
        var item = Assert.Single(context.ExecutionTimelineItems, i => i.Execution.ChronicleId == "harbor-ttx-x2");
        Assert.Equal("ghosts-voicemail", item.WorkflowId);

        // Approving again imports nothing more.
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        Assert.Equal(2, _n8n.Requests.Count);
    }

    [Fact]
    public async Task Rejecting_a_draft_retracts_its_assignment_and_it_never_reaches_n8n()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var draft = context.WorkflowDrafts.Single();

        await Drafts(context).RejectAsync(draft.Id, "range-operator", default);

        Assert.Equal(WorkflowDraft.Rejected, draft.Status);
        Assert.Null(Assignment("pe-voicemail"));
        Assert.Equal("retract", (string)_chronicle.Posted.Last()["op"]!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);

        // Unchanged, the event is not drafted again.
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task A_draft_that_does_not_pass_the_checks_is_not_kept_and_the_event_stays_unassigned()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-send-email"));

        await Matching(context).MatchAsync(Scenario, default);

        Assert.Empty(context.WorkflowDrafts);
        Assert.Empty(_chronicle.Posted);
    }

    [Fact]
    public void A_draft_is_checked_for_one_post_webhook_its_ref_connections_and_catalog_entry()
    {
        var taken = new HashSet<string> { "ghosts-send-email" };
        Assert.Empty(WorkflowDrafts.Validate(JsonNode.Parse(Draft("ghosts-voicemail")[Draft("ghosts-voicemail").IndexOf('{')..])!.AsObject(), taken));

        string Broken(Action<JsonObject> breakIt)
        {
            var reply = JsonNode.Parse(Draft("ghosts-voicemail")[Draft("ghosts-voicemail").IndexOf('{')..])!.AsObject();
            breakIt(reply);
            return string.Join("; ", WorkflowDrafts.Validate(reply, taken));
        }

        Assert.Contains("taken", Broken(r => { r["catalog"]!["ref"] = "ghosts-send-email"; r["workflow"]!["nodes"]![0]!["parameters"]!["path"] = "ghosts-send-email"; }));
        Assert.Contains("not the webhook's path", Broken(r => r["catalog"]!["ref"] = "ghosts-other"));
        Assert.Contains("does not take POST", Broken(r => r["workflow"]!["nodes"]![0]!["parameters"]!["httpMethod"] = "GET"));
        // n8n's default answers before the workflow has done anything, which GHOSTS would take as the event carried out.
        Assert.Contains("does not answer when the last node finishes", Broken(r => r["workflow"]!["nodes"]![0]!["parameters"]!.AsObject().Remove("responseMode")));
        Assert.Contains("does not answer when the last node finishes", Broken(r => r["workflow"]!["nodes"]![0]!["parameters"]!["responseMode"] = "onReceived"));
        Assert.Contains("0 webhooks", Broken(r => r["workflow"]!["nodes"]![0]!["type"] = "n8n-nodes-base.code"));
        Assert.Contains("which is not a node", Broken(r => r["workflow"]!["connections"]!["Webhook"]!["main"]![0]![0]!["node"] = "Nowhere"));
        Assert.Contains("does not say what it handles", Broken(r => r["catalog"]!["handles"] = new JsonArray()));
        Assert.Contains("no workflow", Broken(r => r.Remove("workflow")));
    }

    // ── changes ───────────────────────────────────────────────────────────

    [Fact]
    public async Task A_changed_event_is_matched_again_without_a_second_assignment()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        // Unchanged, or only moved in time: nothing is published.
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:30:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Single(_chronicle.Posted);

        // Sent by chat now: the one assignment is revised.
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing message","offset":"00:10:00","inject":{"channel":"chat","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(["add", "revise"], _chronicle.Posted.Select(p => (string)p["op"]!));
        var assignments = _chronicle.Part(ScenarioId, "asBuilt");
        var assignment = Assert.Single(assignments);
        Assert.Equal("ghosts-chat-message", (string)assignment!["reference"]!);
    }

    [Fact]
    public async Task An_entry_triggers_matching_only_for_planned_events_not_matched_since()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        var matching = Matching(context);

        await matching.HandleAsync(Scenario, Entry(ScenarioId, 2, "world", "organization"), default);
        Assert.Empty(_chronicle.Requests);

        await matching.HandleAsync(Scenario, Entry(ScenarioId, 3, "intent", "plannedEvent"), default);
        Assert.Single(_chronicle.Posted);
        Assert.Equal(3, context.ChronicleCursors.Single().MatchedSequence);

        _chronicle.Requests.Clear();
        await matching.HandleAsync(Scenario, Entry(ScenarioId, 3, "intent", "plannedEvent"), default);
        Assert.Empty(_chronicle.Requests);
    }

    [Fact]
    public async Task An_event_whose_actor_becomes_a_persona_later_is_matched_then()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-memo","title":"Memo from the pilot","offset":"00:10:00","inject":{"channel":"email","from":"p-pilot","content":"Fog at the bar."}}""");
        var matching = Matching(context);
        await matching.HandleAsync(Scenario, Entry(ScenarioId, 3, "intent", "plannedEvent"), default);
        Assert.Empty(_chronicle.Posted);

        // Unchanged, and the pilot still nobody's persona: the event is not decided again.
        await matching.MatchAsync(Scenario, default);
        Assert.Empty(_chronicle.Posted);

        _chronicle.Add(ScenarioId, "world", """{"kind":"persona","id":"p-pilot","name":"Harbor Pilot"}""");
        await matching.HandleAsync(Scenario, Entry(ScenarioId, 4, "world", "persona"), default);

        Assert.Equal("ghosts-send-email", (string)Assignment("pe-memo")!["reference"]!);
        Assert.Equal("confirmed", (string)Assignment("pe-memo")!["state"]!);
    }

    [Fact]
    public void An_events_fingerprint_is_as_it_was_unless_its_actor_is_not_a_persona_or_pool_or_it_is_unscheduled()
    {
        var view = new ChronicleRecordView(ScenarioId, ScenarioId, World: [JsonSerializer.SerializeToElement(new { kind = "persona", id = "p-harbor-master", name = "Harbor Master" })]);
        string Was(PlannedEventItem e) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { e.Title, e.Inject, e.Influence, e.Cyber, e.ExpectedResponse }, ChronicleWire.Options))));
        var fromPersona = new PlannedEventItem("pe-1", "Email", Offset: TimeSpan.FromMinutes(10), Inject: new PlannedInject("email", "p-harbor-master", null, "Hello"));
        var prose = new PlannedEventItem("pe-2", "Something happens", Offset: TimeSpan.Zero);
        var fromSomeoneElse = new PlannedEventItem("pe-3", "Email", Offset: TimeSpan.FromMinutes(10), Inject: new PlannedInject("email", "p-pilot", null, "Hello"));

        // Matches stored before the actor was part of the fingerprint stay good, so nothing is decided again for nothing.
        Assert.Equal(Was(fromPersona), ChronicleMatching.Fingerprint(view, fromPersona));
        Assert.Equal(Was(prose), ChronicleMatching.Fingerprint(view, prose));
        Assert.NotEqual(Was(fromSomeoneElse), ChronicleMatching.Fingerprint(view, fromSomeoneElse));
        // Having no time GHOSTS can keep is part of it; which time is not.
        Assert.Equal(ChronicleMatching.Fingerprint(view, fromPersona), ChronicleMatching.Fingerprint(view, fromPersona with { Offset = TimeSpan.FromSeconds(330) }));
        Assert.NotEqual(Was(fromPersona), ChronicleMatching.Fingerprint(view, fromPersona with { Offset = null }));
        Assert.NotEqual(ChronicleMatching.Fingerprint(view, fromPersona with { Offset = null }), ChronicleMatching.Fingerprint(view, fromPersona with { Offset = TimeSpan.FromMinutes(-5) }));
    }

    [Fact]
    public async Task A_draft_made_again_is_a_new_draft_so_the_one_a_person_looked_at_cannot_approve_it()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var looked = context.WorkflowDrafts.Single().Id;

        // The event changes while the first draft is open in someone's browser, and the model drafts another.
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Wire the money today."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail-urgent"));
        await Matching(context).MatchAsync(Scenario, default);

        var waiting = Assert.Single(context.WorkflowDrafts, d => d.Status == WorkflowDraft.Pending);
        Assert.NotEqual(looked, waiting.Id);
        Assert.Equal("ghosts-voicemail-urgent", waiting.Ref);
        Assert.Equal(WorkflowDraft.Superseded, context.WorkflowDrafts.Single(d => d.Id == looked).Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(looked, "range-operator", default));
        Assert.Empty(_n8n.Requests);
        Assert.Equal("needsApproval", (string)Assignment("pe-voicemail")!["state"]!);
    }

    [Fact]
    public async Task Approving_a_draft_reaches_an_execution_record_that_copied_its_assignment_while_it_waited()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:05:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var draft = context.WorkflowDrafts.Single();

        // Mission Control makes two executions while the draft waits. GHOSTS has built the first; the second it has not heard of yet.
        var built = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(built, Entry(built.Id, 1, "world", "personaPool"), null, default);
        await Matching(context).MatchAsync(built, default);
        var unheard = ExecutionRecord("harbor-ttx-x2");
        Assert.Empty(context.ExecutionTimelineItems);

        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);

        // The copy in the execution GHOSTS follows is confirmed, and its next entry makes the item.
        var copy = _chronicle.Part(built.Id, "asBuilt").Single()!;
        Assert.Equal(("confirmed", "ghosts-voicemail"), ((string?)copy["state"], (string?)copy["reference"]));
        Assert.NotNull(draft.AssignmentConfirmedAt);
        await Executions(context).HandleAsync(built, Entry(built.Id, 99, "asBuilt", "assignment"), null, default);
        Assert.Equal("ghosts-voicemail", context.ExecutionTimelineItems.Single().WorkflowId);

        // The other is reached when GHOSTS first matches it.
        Assert.Equal("needsApproval", (string?)_chronicle.Part(unheard.Id, "asBuilt").Single()!["state"]);
        await Matching(context).MatchAsync(unheard, default);
        Assert.Equal("confirmed", (string?)_chronicle.Part(unheard.Id, "asBuilt").Single()!["state"]);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task Rejecting_a_draft_retracts_the_copies_of_its_assignment_in_execution_records_too()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var record = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(record, Entry(record.Id, 1, "world", "personaPool"), null, default);

        await Drafts(context).RejectAsync(context.WorkflowDrafts.Single().Id, "range-operator", default);

        Assert.Empty(_chronicle.Part(ScenarioId, "asBuilt"));
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));

        // Rejected is decided, in the execution record as in the scenario: the event is not drafted again for it.
        await Matching(context).MatchAsync(record, default);
        Assert.Single(_model.Requests);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
    }

    [Fact]
    public async Task An_approval_chronicle_did_not_take_is_not_marked_confirmed_until_approving_again_gets_through()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var draft = context.WorkflowDrafts.Single();

        // n8n takes the workflow, then Chronicle does not take the confirmation.
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Equal(WorkflowDraft.Approved, draft.Status);
        Assert.Null(draft.AssignmentConfirmedAt);
        Assert.Equal("needsApproval", (string)Assignment("pe-voicemail")!["state"]!);

        _chronicle.TakesNoEntries = false;
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        Assert.NotNull(draft.AssignmentConfirmedAt);
        Assert.Equal("confirmed", (string)Assignment("pe-voicemail")!["state"]!);
        Assert.Equal(2, _n8n.Requests.Count);
    }

    [Fact]
    public async Task An_assignment_a_person_confirmed_is_kept_and_the_execution_carries_it_out()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Scenario, default);

        // Proposed: an execution doesn't carry it out.
        var proposed = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(proposed, Entry(proposed.Id, 1, "world", "personaPool"), null, default);
        Assert.Empty(context.ExecutionTimelineItems);

        // A person confirms it, choosing the chat workflow; then the event changes. GHOSTS keeps the person's choice.
        _chronicle.Revise(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-rumour","of":"pe-rumour","by":"ghosts","how":"Chat it","reference":"ghosts-chat-message","state":"confirmed"}""");
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour in chat","offset":"00:10:00"}""");
        var posted = _chronicle.Posted.Count;
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal(posted, _chronicle.Posted.Count);
        Assert.Single(_model.Requests);

        var confirmed = ExecutionRecord("harbor-ttx-x2");
        await Executions(context).HandleAsync(confirmed, Entry(confirmed.Id, 1, "world", "personaPool"), null, default);
        Assert.Equal("ghosts-chat-message", context.ExecutionTimelineItems.Single().WorkflowId);
    }

    [Fact]
    public async Task An_assignment_of_an_event_that_is_gone_is_retracted()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        _chronicle.Retract(ScenarioId, "intent", "pe-phish");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal("retract", (string)_chronicle.Posted.Last()["op"]!);
        Assert.Empty(_chronicle.Part(ScenarioId, "asBuilt"));
    }

    [Fact]
    public async Task In_an_execution_record_copied_events_keep_their_copied_assignments_and_an_added_one_is_matched()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);
        var record = ExecutionRecord("harbor-ttx-x1");
        _chronicle.Add(record.Id, "intent", """{"kind":"plannedEvent","id":"pe-added","title":"Harbor master posts an update","offset":"00:10:00","inject":{"channel":"social","from":"p-harbor-master","content":"All clear."}}""");
        _chronicle.Posted.Clear();

        await Matching(context).MatchAsync(record, default);

        var posted = Assert.Single(_chronicle.Posted);
        Assert.Equal(record.Id, (string)posted["chronicleId"]!);
        Assert.Equal("as-ghosts-pe-added", (string)posted["itemId"]!);
    }

    [Fact]
    public async Task An_execution_record_copied_before_its_scenario_was_matched_gets_its_own_assignment()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        var record = ExecutionRecord("harbor-ttx-x1");
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Posted.Clear();

        await Matching(context).MatchAsync(record, default);

        var posted = Assert.Single(_chronicle.Posted);
        Assert.Equal(record.Id, (string)posted["chronicleId"]!);
        Assert.Equal("as-ghosts-pe-phish", (string)posted["itemId"]!);
        Assert.Equal("confirmed", (string)posted["item"]!["state"]!);
    }

    [Fact]
    public async Task A_copied_event_is_not_decided_again_in_its_execution_record_when_it_is_removed_from_the_scenario()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Scenario, default);
        var record = ExecutionRecord("harbor-ttx-x1");
        await Matching(context).MatchAsync(record, default);

        _chronicle.Retract(ScenarioId, "intent", "pe-rumour");
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Posted.Clear();

        // As after a restart, when every followed record is matched whatever was heard.
        await Matching(context).MatchAsync(record, default);

        Assert.Single(_model.Requests);
        Assert.Empty(_chronicle.Posted);
        Assert.Equal("ghosts-social-post", (string)_chronicle.Part(record.Id, "asBuilt").Single()!["reference"]!);
    }

    [Fact]
    public async Task A_copied_event_removed_from_the_scenario_before_its_execution_record_was_first_matched_is_not_decided_again()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Scenario, default);
        var record = ExecutionRecord("harbor-ttx-x1");

        // The scenario drops the event, and is matched, before GHOSTS first matches the execution record.
        _chronicle.Retract(ScenarioId, "intent", "pe-rumour");
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Posted.Clear();
        await Matching(context).MatchAsync(record, default);

        Assert.Single(_model.Requests);
        Assert.Empty(_chronicle.Posted);
        Assert.Equal("ghosts-social-post", (string)_chronicle.Part(record.Id, "asBuilt").Single()!["reference"]!);

        // Changed in the execution record, it is decided there, as any changed event is.
        _chronicle.Revise(record.Id, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour in chat","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(record, default);
        Assert.Equal("ghosts-chat-message", (string)_chronicle.Part(record.Id, "asBuilt").Single()!["reference"]!);
    }

    [Fact]
    public async Task A_draft_waiting_in_an_execution_record_is_not_settled_by_an_older_rejected_draft_of_the_same_workflow()
    {
        await using var context = TestDb.New("matching");
        var record = ExecutionRecord("harbor-ttx-x1");
        const string voicemail = """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"CONTENT"}}""";
        _chronicle.Add(record.Id, "intent", voicemail.Replace("CONTENT", "Call me back."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(record, default);
        await Drafts(context).RejectAsync(context.WorkflowDrafts.Single().Id, "range-operator", default);

        // The event changes and is drafted again; a rejected draft's ref is free, and the model uses it.
        _chronicle.Revise(record.Id, "intent", voicemail.Replace("CONTENT", "Call me back today."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(record, default);
        await Matching(context).MatchAsync(record, default);

        var assignment = _chronicle.Part(record.Id, "asBuilt").Single()!;
        Assert.Equal(("needsApproval", "ghosts-voicemail"), ((string?)assignment["state"], (string?)assignment["reference"]));
        Assert.Single(context.WorkflowDrafts, d => d.Status == WorkflowDraft.Pending);
    }

    [Fact]
    public async Task A_copy_waiting_for_a_draft_is_retracted_when_the_scenario_sets_the_draft_aside()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var built = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(built, Entry(built.Id, 1, "world", "personaPool"), null, default);
        await Matching(context).MatchAsync(built, default);
        var unheard = ExecutionRecord("harbor-ttx-x2");

        // The scenario drops the event: its draft is set aside, and nobody can approve it any more.
        _chronicle.Retract(ScenarioId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(WorkflowDraft.Superseded, context.WorkflowDrafts.Single().Status);
        Assert.Empty(_chronicle.Part(built.Id, "asBuilt"));

        // An execution record GHOSTS had not heard of is reached when it is first matched. Neither drafts it again.
        await Matching(context).MatchAsync(unheard, default);
        await Matching(context).MatchAsync(built, default);
        Assert.Empty(_chronicle.Part(unheard.Id, "asBuilt"));
        Assert.Empty(_chronicle.Part(built.Id, "asBuilt"));
        Assert.Single(_model.Requests);
    }

    private const string Voicemail = """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"CONTENT"}}""";

    /// <summary>The scenario's voicemail event drafted, and an execution GHOSTS has built and matched holding a copy of its waiting assignment.</summary>
    private async Task<ChronicleSummary> ExecutionWithACopyOfAWaitingDraft(DbContext context, string reference)
    {
        Event(Voicemail.Replace("CONTENT", "Call me back."));
        _model.Replies.Enqueue(Draft(reference));
        await Matching(context).MatchAsync(Scenario, default);
        var record = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(record, Entry(record.Id, 1, "world", "personaPool"), null, default);
        await Matching(context).MatchAsync(record, default);
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
        return record;
    }

    [Fact]
    public async Task A_copy_waiting_for_a_draft_is_retracted_when_the_scenarios_event_is_drafted_again()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");

        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back today."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail-today"));
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal("ghosts-voicemail-today", (string?)Assignment("pe-voicemail")!["reference"]);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        // Nobody decided the draft set aside: it has no decision time for the catalog page to show.
        Assert.Null(context.WorkflowDrafts.Single(d => d.Status == WorkflowDraft.Superseded).DecidedAt);
    }

    [Fact]
    public async Task An_execution_record_that_cannot_be_settled_does_not_hold_up_its_scenarios_match_and_is_settled_later()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");

        // The scenario's event is drafted again and another is added after it, while the execution record can't be read.
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back today."));
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:20:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail-today"));
        _chronicle.Unreadable.Add(record.Id);
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal("ghosts-voicemail-today", (string?)Assignment("pe-voicemail")!["reference"]);
        Assert.Equal("confirmed", (string?)Assignment("pe-phish")!["state"]);
        Assert.All(context.ChronicleMatches.Where(m => m.ChronicleId == ScenarioId), m => Assert.NotNull(m.Fingerprint));
        Assert.Single(_chronicle.Part(record.Id, "asBuilt"));

        // Readable again, its copy is retracted the next time the scenario's event is decided, with nobody asked again
        // about the execution's event.
        _chronicle.Unreadable.Clear();
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back today.").Replace("00:10:00", "00:10:00\",\"expectedResponse\":\"They call back"));
        _model.Replies.Enqueue(Draft("ghosts-voicemail-today"));
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));

        // Something in the catalog carries it out now, which sets the last draft aside; that settled, a later decision
        // of the event has no draft's copies to look for, and reads no execution record.
        const string email = """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"CONTENT"}}""";
        _chronicle.Revise(ScenarioId, "intent", email.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Requests.Clear();
        _chronicle.Revise(ScenarioId, "intent", email.Replace("CONTENT", "Call me back tomorrow."));
        await Matching(context).MatchAsync(Scenario, default);
        Assert.DoesNotContain($"GET /api/chronicles/{record.Id}", _chronicle.Requests);
    }

    [Fact]
    public async Task A_copy_chronicle_did_not_take_the_retraction_of_is_retracted_when_its_execution_record_is_matched()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");

        _chronicle.Retract(ScenarioId, "intent", "pe-voicemail");
        _chronicle.TakesNoEntriesOf.Add(record.Id);
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Single(_chronicle.Part(record.Id, "asBuilt"));
        Assert.Empty(context.ChronicleMatches.Where(m => m.ChronicleId == ScenarioId));

        _chronicle.TakesNoEntriesOf.Clear();
        await Matching(context).MatchAsync(record, default);

        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
    }

    [Fact]
    public async Task A_draft_and_its_copies_wait_while_the_scenarios_event_has_no_time_and_the_draft_is_used_when_the_time_is_back()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();

        // A person clears the time to type another, and pauses.
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(ChronicleMatching.NoTime, (string?)Assignment("pe-voicemail")!["how"]);
        Assert.Equal(WorkflowDraft.Pending, draft.Status);
        // Not approvable meanwhile: its assignment says the event is not scheduled, and stays so.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);
        // The execution's event has its time, and its copy still waits.
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(("needsApproval", "ghosts-voicemail"), ((string?)Assignment("pe-voicemail")!["state"], (string?)Assignment("pe-voicemail")!["reference"]));
        Assert.Equal(draft.Id, context.WorkflowDrafts.Single().Id);
        Assert.Single(_model.Requests);

        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
    }

    [Fact]
    public async Task A_draft_is_set_aside_when_its_event_changes_while_it_has_no_time()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();

        // The time goes, and with it the event becomes exercise control's.
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","inject":{"channel":"phone","from":"Exercise Control","content":"Call me back."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(WorkflowDraft.Superseded, draft.Status);
        Assert.Null(Assignment("pe-voicemail"));
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));

        // With its time back it is still not what the draft was made for, and the draft cannot be approved.
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"Exercise Control","content":"Call me back."}}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);
    }

    [Fact]
    public async Task A_draft_cannot_be_approved_once_its_event_is_not_what_it_was_drafted_for()
    {
        await using var context = TestDb.New("matching");
        Event(Voicemail.Replace("CONTENT", "Call me back."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var draft = context.WorkflowDrafts.Single();

        // The event changes, and a person approves the draft before GHOSTS has matched the record again.
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));

        Assert.Empty(_n8n.Requests);
        Assert.Equal("needsApproval", (string?)Assignment("pe-voicemail")!["state"]);

        // A change of time alone leaves it what the draft was made for.
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("00:10:00", "00:20:00"));
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
    }

    [Fact]
    public async Task A_copy_is_not_confirmed_by_a_later_draft_of_the_same_workflow_made_for_the_changed_event()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var unheard = ExecutionRecord("harbor-ttx-x2");

        // The scenario's event changes, and the model drafts for it under the ref the waiting draft had.
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var again = context.WorkflowDrafts.Single(d => d.Status == WorkflowDraft.Pending);
        await Drafts(context).ApproveAsync(again.Id, "range-operator", default);

        // The scenario's assignment is confirmed; the executions' events are as they were, and nothing was approved for those.
        Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        await Matching(context).MatchAsync(unheard, default);
        Assert.Empty(_chronicle.Part(unheard.Id, "asBuilt"));
        Assert.Equal(2, _model.Requests.Count);
    }

    [Fact]
    public async Task A_copied_event_whose_actor_is_no_longer_a_persona_of_the_execution_record_is_decided_there()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);
        var record = ExecutionRecord("harbor-ttx-x1");
        Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // The persona is taken out of the execution before GHOSTS first matches it: its email is nobody's to simulate.
        _chronicle.Retract(record.Id, "world", "p-harbor-master");
        await Matching(context).MatchAsync(record, default);

        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
    }

    // ── events GHOSTS can't schedule ──────────────────────────────────────

    [Fact]
    public async Task An_npc_event_with_no_time_is_not_confirmed_and_says_so_until_it_gets_a_time()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-follow-up","title":"Follow-up email","after":["pe-phish"],"inject":{"channel":"email","from":"p-harbor-master","content":"Did you open it?"}}""");

        await Matching(context).MatchAsync(Scenario, default);

        foreach (var assignment in new[] { "pe-phish", "pe-follow-up" }.Select(id => Assignment(id)!.AsObject()))
        {
            Assert.Equal("needsApproval", (string)assignment["state"]!);
            Assert.Equal(ChronicleMatching.NoTime, (string)assignment["how"]!);
            Assert.StartsWith("Not scheduled: this event has no time", (string)assignment["how"]!);
            Assert.Null(assignment["reference"]);
        }
        Assert.Empty(_model.Requests);

        // An execution made now gets no item for either, so neither happens at the start.
        var record = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(record, Entry(record.Id, 1, "world", "personaPool"), null, default);
        Assert.Empty(context.ExecutionTimelineItems);

        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:05:30","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        var confirmed = Assignment("pe-phish")!;
        Assert.Equal("confirmed", (string)confirmed["state"]!);
        Assert.Equal("ghosts-send-email", (string)confirmed["reference"]!);
        Assert.Equal("as-ghosts-pe-phish", (string)confirmed["id"]!);
        Assert.Equal("needsApproval", (string)Assignment("pe-follow-up")!["state"]!);
    }

    [Theory]
    [InlineData("-00:05:00")]
    [InlineData("soon")]
    [InlineData("00:00:.")]
    public async Task An_npc_event_with_a_negative_or_unreadable_offset_is_refused_and_says_so(string offset)
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal("confirmed", (string)Assignment("pe-phish")!["state"]!);

        _chronicle.Revise(ScenarioId, "intent", $$$"""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"{{{offset}}}","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        var assignment = Assert.Single(_chronicle.Part(ScenarioId, "asBuilt"))!.AsObject();
        Assert.Equal("needsApproval", (string)assignment["state"]!);
        Assert.Equal(ChronicleMatching.BadTime, (string)assignment["how"]!);
        Assert.StartsWith("Refused: this event's time is before the start of the execution or can't be read", (string)assignment["how"]!);
        Assert.Null(assignment["reference"]);

        var record = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(record, Entry(record.Id, 1, "world", "personaPool"), null, default);
        Assert.Empty(context.ExecutionTimelineItems);
    }

    [Fact]
    public async Task No_model_is_asked_about_an_event_with_no_time_and_someone_elses_is_still_left_alone()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online"}""");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master","inject":{"channel":"phone","from":"Harbor Master","content":"Call me back."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-brief","title":"Briefing","inject":{"channel":"email","from":"Exercise Control","content":"Welcome."}}""");

        await Matching(context).MatchAsync(Scenario, default);

        // Prose is nobody's until a model says so, and nothing is drafted for an event that can't be scheduled.
        Assert.Empty(_model.Requests);
        Assert.Empty(context.WorkflowDrafts);
        Assert.Null(Assignment("pe-rumour"));
        Assert.Null(Assignment("pe-brief"));
        Assert.Equal(ChronicleMatching.NoTime, (string)Assignment("pe-voicemail")!["how"]!);

        // With a time, each is decided in full.
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal("proposed", (string)Assignment("pe-rumour")!["state"]!);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task An_assignment_a_person_confirmed_does_not_stay_confirmed_when_its_event_loses_its_time()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-rumour","of":"pe-rumour","by":"ghosts","how":"Social media post workflow","reference":"ghosts-social-post","state":"confirmed"}""");

        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online"}""");
        await Matching(context).MatchAsync(Scenario, default);

        var assignment = Assignment("pe-rumour")!;
        Assert.Equal("needsApproval", (string)assignment["state"]!);
        Assert.Equal(ChronicleMatching.NoTime, (string)assignment["how"]!);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task A_draft_waiting_for_an_event_that_loses_its_time_or_is_removed_can_no_longer_be_approved()
    {
        await using var context = TestDb.New("matching");
        const string voicemail = """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master"OFFSET,"inject":{"channel":"phone","from":"Harbor Master","content":"Call me back."}}""";
        Event(voicemail.Replace("OFFSET", ""","offset":"00:10:00" """));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);

        _chronicle.Revise(ScenarioId, "intent", voicemail.Replace("OFFSET", ""));
        await Matching(context).MatchAsync(Scenario, default);

        // The draft waits for the time to come back, and cannot be approved until it does.
        var first = Assert.Single(context.WorkflowDrafts);
        Assert.Equal(WorkflowDraft.Pending, first.Status);
        Assert.Equal(ChronicleMatching.NoTime, (string)Assignment("pe-voicemail")!["how"]!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(first.Id, "range-operator", default));

        // Timed again its assignment waits for the same draft; removed, the draft is set aside with its assignment.
        _chronicle.Revise(ScenarioId, "intent", voicemail.Replace("OFFSET", ""","offset":"00:10:00" """));
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal("ghosts-voicemail", (string?)Assignment("pe-voicemail")!["reference"]);
        Assert.Single(_model.Requests);
        _chronicle.Retract(ScenarioId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.All(context.WorkflowDrafts, d => Assert.Equal(WorkflowDraft.Superseded, d.Status));
        Assert.Empty(_chronicle.Part(ScenarioId, "asBuilt"));
        Assert.Empty(_n8n.Requests);
    }

    [Fact]
    public async Task A_not_scheduled_assignment_a_person_confirmed_is_decided_in_full_when_its_event_gets_a_time()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "asBuilt", new JsonObject
        {
            ["kind"] = "assignment", ["id"] = "as-ghosts-pe-phish", ["of"] = "pe-phish", ["by"] = "ghosts", ["how"] = ChronicleMatching.NoTime, ["state"] = "confirmed"
        }.ToJsonString());

        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");

        // An execution made before the event is decided gets no item for it: the assignment says how nothing is done.
        var early = ExecutionRecord("harbor-ttx-x0");
        await Executions(context).HandleAsync(early, Entry(early.Id, 1, "world", "personaPool"), null, default);
        Assert.Empty(context.ExecutionTimelineItems);

        await Matching(context).MatchAsync(Scenario, default);

        var assignment = Assignment("pe-phish")!;
        Assert.Equal(("confirmed", "ghosts-send-email", "Send an email workflow"), ((string?)assignment["state"], (string?)assignment["reference"], (string?)assignment["how"]));

        // The execution carries it out by the workflow, not by its NPCs with nothing to do.
        var record = ExecutionRecord("harbor-ttx-x1");
        await Executions(context).HandleAsync(record, Entry(record.Id, 1, "world", "personaPool"), null, default);
        Assert.Equal("ghosts-send-email", context.ExecutionTimelineItems.Single().WorkflowId);
    }

    [Fact]
    public async Task A_draft_whose_assignment_chronicle_did_not_take_cannot_be_approved_once_its_event_is_removed()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Scenario, default));

        _chronicle.TakesNoEntries = false;
        _chronicle.Retract(ScenarioId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Scenario, default);

        var draft = Assert.Single(context.WorkflowDrafts);
        Assert.Equal(WorkflowDraft.Superseded, draft.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);
        Assert.Empty(_chronicle.Posted);
    }

    [Fact]
    public async Task A_draft_whose_assignment_a_person_changed_is_set_aside_when_its_event_is_removed()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-voicemail","of":"pe-voicemail","by":"ghosts","how":"A voicemail, once approved","reference":"ghosts-voicemail","state":"needsApproval"}""");

        _chronicle.Retract(ScenarioId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(WorkflowDraft.Superseded, Assert.Single(context.WorkflowDrafts).Status);
    }

    [Fact]
    public async Task A_workflow_the_model_chose_is_not_asked_for_again_when_the_events_time_is_cleared_and_set_again()
    {
        await using var context = TestDb.New("matching");
        const string rumour = """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""";
        Event(rumour);
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Scenario, default);

        _chronicle.Revise(ScenarioId, "intent", rumour.Replace(",\"offset\":\"00:10:00\"", ""));
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal(ChronicleMatching.NoTime, (string?)Assignment("pe-rumour")!["how"]);

        _chronicle.Revise(ScenarioId, "intent", rumour.Replace("00:10:00", "00:20:00"));
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(("proposed", "ghosts-social-post"), ((string?)Assignment("pe-rumour")!["state"], (string?)Assignment("pe-rumour")!["reference"]));
        Assert.Single(_model.Requests);

        // Changed while it had no time, it is put to the model when the time is back.
        _chronicle.Revise(ScenarioId, "intent", rumour.Replace(",\"offset\":\"00:10:00\"", ""));
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "intent", rumour.Replace("online", "in chat"));
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal("ghosts-chat-message", (string?)Assignment("pe-rumour")!["reference"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_draft_a_person_decided_is_not_drafted_again_when_the_events_time_is_cleared_and_set_again(bool approved)
    {
        await using var context = TestDb.New("matching");
        Event(Voicemail.Replace("CONTENT", "Call me back."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        var draft = context.WorkflowDrafts.Single();
        if (approved) await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        else await Drafts(context).RejectAsync(draft.Id, "range-operator", default);

        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal(ChronicleMatching.NoTime, (string?)Assignment("pe-voicemail")!["how"]);

        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Scenario, default);

        // The person's decision stands: the approved workflow carries it out, and a rejected one is not put up again.
        if (approved)
            Assert.Equal(("confirmed", "ghosts-voicemail", "Leave a voicemail workflow"), ((string?)Assignment("pe-voicemail")!["state"], (string?)Assignment("pe-voicemail")!["reference"], (string?)Assignment("pe-voicemail")!["how"]));
        else
            Assert.Null(Assignment("pe-voicemail"));
        Assert.Single(context.WorkflowDrafts);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task Approving_an_approved_draft_again_settles_its_copies_even_when_its_event_has_changed_since()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();

        // Approved, but the execution record does not take the confirmation of its copy.
        _chronicle.TakesNoEntriesOf.Add(record.Id);
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        // The scenario's assignment is confirmed, and says so; only the copies are not settled.
        Assert.NotNull(draft.AssignmentConfirmedAt);
        Assert.Null(draft.CopiesSettledAt);
        Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // The scenario's event changes before the person approves again.
        _chronicle.TakesNoEntriesOf.Clear();
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));
        var posted = _chronicle.Posted.Count(p => (string)p["chronicleId"]! == ScenarioId);
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);

        // The execution's event is what the draft was made for, and its copy is confirmed. Nothing is published for the
        // scenario's changed event, which is GHOSTS's to decide when it next matches the record.
        Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
        Assert.NotNull(draft.CopiesSettledAt);
        Assert.Equal(posted, _chronicle.Posted.Count(p => (string)p["chronicleId"]! == ScenarioId));
        Assert.Equal(2, _n8n.Requests.Count); // imported and activated once
    }

    [Fact]
    public async Task An_approved_drafts_assignment_is_marked_confirmed_only_when_the_confirmation_was_published()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();

        // n8n takes the workflow, but the scenario's record does not take the confirmation; then its event changes.
        _chronicle.TakesNoEntriesOf.Add(ScenarioId);
        await Assert.ThrowsAsync<ChronicleException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        _chronicle.TakesNoEntriesOf.Clear();
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));

        // Approving again publishes nothing for the changed event, so its assignment is not marked confirmed; the copy
        // in the execution, whose event is what the draft was made for, is confirmed and marked settled.
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        Assert.Null(draft.AssignmentConfirmedAt);
        Assert.NotNull(draft.CopiesSettledAt);
        Assert.Equal("needsApproval", (string?)Assignment("pe-voicemail")!["state"]);
        Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
    }

    [Fact]
    public async Task A_waiting_draft_is_used_when_the_time_is_back_even_with_no_decision_kept_for_its_event()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();
        // As a match made before decisions were kept left it: matched, with no decision stored.
        var match = context.ChronicleMatches.Single(m => m.ChronicleId == ScenarioId);
        match.DecidedFingerprint = match.Decision = null;
        await context.SaveChangesAsync();

        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Single(_model.Requests);
        Assert.Equal((draft.Id, WorkflowDraft.Pending), (context.WorkflowDrafts.Single().Id, draft.Status));
        Assert.Equal(("needsApproval", "ghosts-voicemail"), ((string?)Assignment("pe-voicemail")!["state"], (string?)Assignment("pe-voicemail")!["reference"]));
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // That decision is kept now: a person rejects the draft, and the rejection stands through another loss of time.
        await Drafts(context).RejectAsync(draft.Id, "range-operator", default);
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Scenario, default);
        _chronicle.Revise(ScenarioId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Single(_model.Requests);
        Assert.Single(context.WorkflowDrafts);
        Assert.Null(Assignment("pe-voicemail"));
    }

    [Fact]
    public async Task An_approval_stopped_while_its_copies_are_settled_is_still_marked_confirmed()
    {
        var db = $"matching-{Guid.NewGuid()}";
        Guid id;
        await using (var context = TestDb.Named(db))
        {
            var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
            id = context.WorkflowDrafts.Single().Id;

            // Chronicle takes the confirmation; the request is given up while the execution record is read.
            using var stop = new CancellationTokenSource();
            _chronicle.OnRequest = r => { if (r == $"GET /api/chronicles/{record.Id}") stop.Cancel(); };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Drafts(context).ApproveAsync(id, "range-operator", stop.Token));
            Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
        }

        await using var later = TestDb.Named(db);
        var draft = later.WorkflowDrafts.Single(d => d.Id == id);
        Assert.NotNull(draft.AssignmentConfirmedAt);
        Assert.Null(draft.CopiesSettledAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_left_unsettled_by_an_approval_or_a_rejection_is_settled_when_the_scenario_is_next_matched(bool approved)
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();
        _chronicle.TakesNoEntriesOf.Add(record.Id);
        if (approved) await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        else await Drafts(context).RejectAsync(draft.Id, "range-operator", default);
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // Nothing of the scenario has changed; its next match still settles the copy, once.
        _chronicle.TakesNoEntriesOf.Clear();
        await Matching(context).MatchAsync(Scenario, default);

        if (approved) Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
        else Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        _chronicle.Requests.Clear();
        await Matching(context).MatchAsync(Scenario, default);
        Assert.DoesNotContain($"GET /api/chronicles/{record.Id}", _chronicle.Requests);
    }

    // ── a record that changes with every edit ─────────────────────────────

    [Fact]
    public async Task Only_the_event_that_changed_is_decided_again_and_the_model_is_not_asked_twice_about_the_same_content()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master","offset":"00:20:00","inject":{"channel":"phone","from":"Harbor Master","content":"Call me back."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:30:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal(2, _model.Requests.Count);
        var posted = _chronicle.Posted.Count;
        var matchedAt = context.ChronicleMatches.AsNoTracking().ToDictionary(m => m.PlannedEventId, m => m.MatchedAt);

        // Edits that don't change what an event is: its time and phase, another event, a new persona. Nobody is asked again.
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","phase":"Opening","offset":"00:12:00"}""");
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master","offset":"00:25:00","inject":{"channel":"phone","from":"Harbor Master","content":"Call me back."}}""");
        _chronicle.Add(ScenarioId, "world", """{"kind":"persona","id":"p-pilot","name":"Harbor Pilot"}""");
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email, second wave","offset":"00:30:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal(2, _model.Requests.Count);
        Assert.Equal(posted, _chronicle.Posted.Count);
        Assert.Single(context.WorkflowDrafts);
        var after = context.ChronicleMatches.AsNoTracking().ToDictionary(m => m.PlannedEventId, m => m.MatchedAt);
        Assert.Equal(matchedAt["pe-rumour"], after["pe-rumour"]);
        Assert.Equal(matchedAt["pe-voicemail"], after["pe-voicemail"]);
        Assert.NotEqual(matchedAt["pe-phish"], after["pe-phish"]);
    }

    [Fact]
    public async Task An_event_removed_and_put_back_as_it_was_is_decided_again()
    {
        await using var context = TestDb.New("matching");
        const string phish = """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""";
        Event(phish);
        await Matching(context).MatchAsync(Scenario, default);

        _chronicle.Retract(ScenarioId, "intent", "pe-phish");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Empty(_chronicle.Part(ScenarioId, "asBuilt"));
        Assert.Empty(context.ChronicleMatches);

        Event(phish);
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal("confirmed", (string)Assignment("pe-phish")!["state"]!);
    }

    // ── a decision Chronicle did not take ─────────────────────────────────

    [Fact]
    public async Task A_match_the_model_made_that_chronicle_did_not_take_is_published_on_the_retry_without_asking_again()
    {
        var db = $"matching-{Guid.NewGuid()}";
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");

        _chronicle.TakesNoEntries = true;
        await using (var context = TestDb.Named(db))
        {
            await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Scenario, default));
            // Not matched: the event is tried again.
            Assert.DoesNotContain(context.ChronicleMatches, m => m.Fingerprint != null);
        }
        Assert.Null(Assignment("pe-rumour"));

        // The retry, as after a restart: nothing of the first try is left in memory.
        _chronicle.TakesNoEntries = false;
        await using (var context = TestDb.Named(db))
        {
            await Matching(context).MatchAsync(Scenario, default);
            Assert.NotNull(context.ChronicleMatches.Single().Fingerprint);
        }

        Assert.Equal(("proposed", "ghosts-social-post"), ((string?)Assignment("pe-rumour")!["state"], (string?)Assignment("pe-rumour")!["reference"]));
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task A_workflow_the_model_drafted_is_not_drafted_again_when_chronicle_did_not_take_its_assignment()
    {
        var db = $"matching-{Guid.NewGuid()}";
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));

        _chronicle.TakesNoEntries = true;
        await using (var context = TestDb.Named(db))
            await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Scenario, default));
        Assert.Null(Assignment("pe-voicemail"));

        _chronicle.TakesNoEntries = false;
        await using (var context = TestDb.Named(db))
        {
            await Matching(context).MatchAsync(Scenario, default);
            var draft = Assert.Single(context.WorkflowDrafts);
            Assert.Equal((WorkflowDraft.Pending, "ghosts-voicemail"), (draft.Status, draft.Ref));
        }

        var assignment = Assignment("pe-voicemail")!;
        Assert.Equal(("needsApproval", "ghosts-voicemail"), ((string?)assignment["state"], (string?)assignment["reference"]));
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task An_event_that_changed_since_chronicle_did_not_take_its_decision_is_put_to_the_model_again_once()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Scenario, default));

        _chronicle.TakesNoEntries = false;
        _chronicle.Revise(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour in chat","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Equal("ghosts-chat-message", (string)Assignment("pe-rumour")!["reference"]!);
        Assert.Equal(2, _model.Requests.Count);

        // Published, it is not asked about or published again.
        var posted = _chronicle.Posted.Count;
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal((2, posted), (_model.Requests.Count, _chronicle.Posted.Count));
    }

    [Fact]
    public async Task A_decision_chronicle_did_not_take_is_dropped_when_its_event_is_removed()
    {
        await using var context = TestDb.New("matching");
        const string rumour = """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""";
        Event(rumour);
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Scenario, default));

        _chronicle.TakesNoEntries = false;
        _chronicle.Retract(ScenarioId, "intent", "pe-rumour");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Empty(context.ChronicleMatches);
        Assert.Empty(_chronicle.Posted);

        // Put back as it was, it is a new event and is decided again.
        Event(rumour);
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(Scenario, default);
        Assert.Equal("ghosts-chat-message", (string)Assignment("pe-rumour")!["reference"]!);
    }

    [Fact]
    public async Task A_draft_rejected_before_chronicle_took_its_assignment_is_not_published_or_drafted_again()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Scenario, default));

        _chronicle.TakesNoEntries = false;
        await Drafts(context).RejectAsync(context.WorkflowDrafts.Single().Id, "range-operator", default);
        await Matching(context).MatchAsync(Scenario, default);
        await Matching(context).MatchAsync(Scenario, default);

        Assert.Null(Assignment("pe-voicemail"));
        Assert.Empty(_chronicle.Posted);
        Assert.Single(_model.Requests);
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private ChronicleClient Client() =>
        new(new HttpClient(_chronicle), Options.Create(new ChronicleOptions { Url = "http://chronicle", ApiKey = "key-ghosts" }));

    private WorkflowDrafts Drafts(DbContext context, string model = "test-model") =>
        new(context, Client(), new WorkflowCatalog(), new N8nClient(new HttpClient(_n8n)) { ApiUrl = "http://n8n/api/v1/workflows", ApiKey = "k-n8n" },
            _model, Options.Create(new ScenarioAuthoringOptions { Model = model }));

    private ChronicleMatching Matching(DbContext context, string model = "test-model") =>
        new(context, Client(), Drafts(context, model), _model, Options.Create(new ScenarioAuthoringOptions { Model = model }));

    private ChronicleExecutions Executions(DbContext context) =>
        new(context, new ExecutionService(context, new Mock<IClientHubService>().Object, new Mock<IHubContext<ExecutionHub>>().Object), Client());

    private void Event(string json) => _chronicle.Add(ScenarioId, "intent", json);

    private JsonNode? Assignment(string of) => _chronicle.Part(ScenarioId, "asBuilt").FirstOrDefault(a => (string)a!["of"]! == of && (string)a["by"]! == "ghosts");

    /// <summary>An execution record of the scenario as it stands, as Chronicle makes one: its World, Intent and assignments, copied with their authors.</summary>
    private ChronicleSummary ExecutionRecord(string id)
    {
        _chronicle.CopyRecord(ScenarioId, id);
        return new ChronicleSummary(id, id, "execution", [ScenarioId]);
    }

    private static ChronicleEntry Entry(string chronicleId, long sequence, string part, string kind) => new JsonObject
    {
        ["id"] = Guid.NewGuid().ToString(), ["chronicleId"] = chronicleId, ["sequence"] = sequence, ["recordedAt"] = DateTimeOffset.UtcNow.ToString("O"),
        ["part"] = part, ["kind"] = kind, ["op"] = "add", ["itemId"] = $"{kind}-{sequence}"
    }.Deserialize<ChronicleEntry>(ChronicleWire.Options)!;

    /// <summary>What a model drafts: a webhook and a code node, and its catalog entry.</summary>
    private static string Draft(string reference) => """
        Here is the workflow.
        {"workflow": {"name": "GHOSTS Leave Voicemail", "nodes": [
            {"name": "Webhook", "type": "n8n-nodes-base.webhook", "typeVersion": 2.1, "position": [0, 0], "parameters": {"httpMethod": "POST", "path": "REF", "responseMode": "lastNode", "options": {}}},
            {"name": "Record voicemail", "type": "n8n-nodes-base.code", "typeVersion": 2, "position": [220, 0], "parameters": {"jsCode": "return [{ json: { from: $json.body.from } }];"}}],
          "connections": {"Webhook": {"main": [[{"node": "Record voicemail", "type": "main", "index": 0}]]}},
          "settings": {"executionOrder": "v1"}, "active": true, "id": "should-not-be-sent"},
         "catalog": {"ref": "REF", "name": "Leave a voicemail", "handles": [{"channel": "phone", "action": "call"}],
           "inputs": [{"name": "from", "required": true, "description": "Who calls."}], "description": "Records a voicemail from the calling NPC."}}
        """.Replace("REF", reference);

    private sealed class FakeModel : IAuthoringModel
    {
        public Queue<string> Replies { get; } = new();
        public List<ConverseRequest> Requests { get; } = [];

        public Task<ConverseResponse> ConverseAsync(ConverseRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            var reply = Replies.Count > 0 ? Replies.Dequeue() : throw new InvalidOperationException("The test gave the model no reply");
            return Task.FromResult(new ConverseResponse
            {
                Output = new ConverseOutput { Message = new Message { Role = ConversationRole.Assistant, Content = [new ContentBlock { Text = reply }] } },
                StopReason = StopReason.End_turn
            });
        }
    }

    private sealed class FakeN8n : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body, string? Key)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Content == null ? null : await request.Content.ReadAsStringAsync(ct),
                request.Headers.TryGetValues("X-N8N-API-KEY", out var key) ? key.Single() : null));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"wf-1","active":true}""", Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>
    /// Chronicle's records, faked as its projection keeps them: an add appends an item, a revise replaces it and a
    /// retract removes it, each only as Chronicle allows (an add of a current id is ID_TAKEN; a revise or retract must
    /// name the item's last entry, or it is STALE), and each entry goes on the record's history.
    /// </summary>
    private sealed class FakeChronicle : HttpMessageHandler
    {
        private readonly Dictionary<string, JsonObject> _records = new();

        /// <summary>While true, nothing answers.</summary>
        public bool Down { get; set; }

        /// <summary>While true, records are read but every entry is refused.</summary>
        public bool TakesNoEntries { get; set; }

        /// <summary>The records Chronicle will not let GHOSTS read.</summary>
        public HashSet<string> Unreadable { get; } = [];

        /// <summary>The records whose every entry is refused.</summary>
        public HashSet<string> TakesNoEntriesOf { get; } = [];

        public List<JsonNode> Posted { get; } = [];
        public List<string> Requests { get; } = [];

        /// <summary>Called with each request ("GET /path") as it arrives.</summary>
        public Action<string>? OnRequest { get; set; }

        public void NewRecord(string id, string role = "scenario") =>
            _records[id] = new JsonObject
            {
                ["id"] = id, ["name"] = id, ["role"] = role, ["world"] = new JsonArray(), ["intent"] = new JsonArray(),
                ["asBuilt"] = new JsonArray(), ["asRun"] = new JsonArray(), ["history"] = new JsonArray()
            };

        public void CopyRecord(string from, string to)
        {
            NewRecord(to, "execution");
            _records[to]["seededFrom"] = new JsonArray(from);
            foreach (var part in new[] { "world", "intent", "asBuilt" })
                foreach (var item in Part(from, part))
                {
                    var last = History(from).Last(h => (string)h!["itemId"]! == (string)item!["id"]!)!;
                    Apply(to, Entry(to, part, "add", item!.DeepClone(), null, last["author"]!.DeepClone()));
                }
        }

        public JsonArray Part(string id, string part) => _records[id][part]!.AsArray();

        private JsonArray History(string id) => _records[id]["history"]!.AsArray();

        public void Add(string id, string part, string item) => Apply(id, Entry(id, part, "add", JsonNode.Parse(item), null, Person()));

        public void Revise(string id, string part, string item)
        {
            var node = JsonNode.Parse(item)!;
            Apply(id, Entry(id, part, "revise", node, LastEntry(id, (string)node["id"]!), Person()));
        }

        public void Retract(string id, string part, string itemId) => Apply(id, Entry(id, part, "retract", null, LastEntry(id, itemId), Person(), itemId));

        private static JsonObject Person() => new() { ["app"] = "mission-control", ["actor"] = "planner", ["via"] = "person" };

        private string? LastEntry(string id, string itemId) => (string?)History(id).LastOrDefault(h => (string)h!["itemId"]! == itemId)?["id"];

        private static JsonObject Entry(string id, string part, string op, JsonNode? item, string? revises, JsonNode author, string? itemId = null) => new()
        {
            ["id"] = Guid.NewGuid().ToString(), ["chronicleId"] = id, ["recordedAt"] = DateTimeOffset.UtcNow.ToString("O"), ["part"] = part,
            ["kind"] = (string?)item?["kind"] ?? "plannedEvent", ["op"] = op, ["itemId"] = itemId ?? (string)item!["id"]!, ["item"] = item,
            ["revises"] = revises, ["author"] = author
        };

        /// <summary>Applies an entry; the error code when Chronicle would refuse it.</summary>
        private string? Apply(string id, JsonObject entry)
        {
            var part = Part(id, (string)entry["part"]!);
            var itemId = (string)entry["itemId"]!;
            var current = part.FirstOrDefault(i => (string)i!["id"]! == itemId);
            var op = (string)entry["op"]!;
            if (op == "add" && current != null) return "ID_TAKEN";
            if (op != "add" && (current == null || (string?)entry["revises"] != LastEntry(id, itemId))) return "STALE";

            var item = entry["item"]?.DeepClone();
            if (op == "add") part.Add(item);
            else if (op == "revise") part[part.IndexOf(current)] = item;
            else part.Remove(current);
            var stored = entry.DeepClone();
            stored["sequence"] = History(id).Count + 1;
            History(id).Add(stored);
            return null;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add($"{request.Method} {path}");
            OnRequest?.Invoke($"{request.Method} {path}");
            ct.ThrowIfCancellationRequested();
            if (Down) throw new HttpRequestException("Connection refused");
            var id = Uri.UnescapeDataString(path.Split('/')[3]);
            if (!_records.ContainsKey(id)) return Json(HttpStatusCode.NotFound, """{"status":404,"code":"NOT_FOUND"}""");
            if (Unreadable.Contains(id)) return Json(HttpStatusCode.Forbidden, """{"status":403,"code":"FORBIDDEN"}""");

            if (request.Method == HttpMethod.Post && path.EndsWith("/entries"))
            {
                if (TakesNoEntries || TakesNoEntriesOf.Contains(id)) return Json(HttpStatusCode.ServiceUnavailable, """{"status":503}""");
                var entry = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                var refused = Apply(id, entry);
                if (refused != null) return Json(HttpStatusCode.Conflict, new JsonObject { ["status"] = 409, ["code"] = refused }.ToJsonString());
                Posted.Add(entry);
                return Json(HttpStatusCode.Created, entry.ToJsonString());
            }

            return Json(HttpStatusCode.OK, _records[id].ToJsonString());
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
