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
/// GHOSTS decides how it will carry out an execution's events and publishes each decision as an assignment by ghosts: an
/// NPC event with a channel the catalog handles is confirmed; an event from anyone else is left alone; a prose event is
/// proposed by a model, or left unassigned with none; when nothing fits, a model drafts a workflow that waits for a
/// person's approval before it can run or reach n8n. A changed event is decided again, without a second assignment.
/// A scenario record is left alone, and a later execution of the scenario takes what was decided for an earlier one.
/// </summary>
// Building an execution generates NPCs, and Npc.Generate builds the profile in a static
[Collection("Npc.Generate")]
public class ChronicleMatchingTests
{
    private const string ScenarioId = "harbor-ttx";
    private const string RecordId = "harbor-ttx-x1";
    private static readonly ChronicleSummary Scenario = new(ScenarioId, "Harbor TTX");

    /// <summary>The scenario's first execution, which the tests' events are added to.</summary>
    private static readonly ChronicleSummary Record = new(RecordId, RecordId, "execution", [ScenarioId]);

    private readonly FakeChronicle _chronicle = new();
    private readonly FakeModel _model = new();
    private readonly FakeN8n _n8n = new();

    public ChronicleMatchingTests()
    {
        _chronicle.NewRecord(ScenarioId);
        _chronicle.NewRecord(RecordId, "execution", ScenarioId);
        _chronicle.Add(RecordId, "world", """{"kind":"personaPool","id":"pool-office","name":"Office staff","count":3}""");
        _chronicle.Add(RecordId, "world", """{"kind":"persona","id":"p-harbor-master","name":"Harbor Master","poolId":"pool-office"}""");
    }

    // ── pass one: structured fields ───────────────────────────────────────

    [Fact]
    public async Task An_npc_event_with_a_channel_the_catalog_handles_is_confirmed_without_the_model()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","to":["soc"],"content":"Open the schedule."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-post","title":"Rumour","offset":"00:10:00","influence":{"action":"post","actorId":"pool-office","text":"The port is closed"}}""");

        await Matching(context).MatchAsync(Record, default);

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

        await Matching(context).MatchAsync(Record, default);
        Assert.Equal("npc:BrowserFirefox", (string)Assignment("pe-browse")!["reference"]!);

        await BuildAsync(context, Record);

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
        await Matching(context).MatchAsync(Record, default);

        await BuildAsync(context, Record);

        var browse = ScenarioExtras.Read<EventExtrasDto>(context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-browse").Extras).Execution;
        Assert.Equal(["browse"], browse.Action.Commands);
        Assert.Equal(["https://tides.example/today"], browse.Action.CommandArgs);
        Assert.Equal(["p-harbor-master", "Harbor Master"], browse.Targets.Npcs);
        Assert.Null(browse.Targets.Pools);
        // The target is the persona, and the name its NPC was given.
        Assert.Contains(context.Npcs.AsEnumerable(), n => n.ChroniclePersonaId == browse.Targets.Npcs[0] && n.NpcProfile.Name.ToString() == browse.Targets.Npcs[1]);

        // With no address, the browser does what it does by default, still only for that NPC.
        var idle = ScenarioExtras.Read<EventExtrasDto>(context.ExecutionTimelineItems.Single(i => i.ChroniclePlannedEventId == "pe-idle").Extras).Execution;
        Assert.Null(idle.Action.Commands);
        Assert.Equal(["p-harbor-master", "Harbor Master"], idle.Targets.Npcs);
    }

    [Fact]
    public async Task An_event_with_only_influence_activity_reaches_its_workflow_with_its_actor_text_and_service()
    {
        await using var context = TestDb.New("matching");
        _chronicle.Add(RecordId, "world", """{"kind":"service","id":"svc-chirp","name":"x"}""");
        Event("""{"kind":"plannedEvent","id":"pe-post","title":"Rumour","offset":"00:10:00","influence":{"action":"post","actorId":"pool-office","text":"The port is closed"}}""");
        Event("""{"kind":"plannedEvent","id":"pe-chirp","title":"Denial","offset":"00:10:00","influence":{"action":"post","actorId":"p-harbor-master","serviceId":"svc-chirp","text":"The port is open"}}""");
        await Matching(context).MatchAsync(Record, default);

        await BuildAsync(context, Record);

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

        await Matching(context).MatchAsync(Record, default);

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

        await Matching(context).MatchAsync(Record, default);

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

        await Matching(context, model: "").MatchAsync(Record, default);

        Assert.Empty(_chronicle.Posted);
        Assert.Empty(_model.Requests);
    }

    [Fact]
    public async Task A_prose_event_the_model_says_is_not_npc_activity_is_left_alone_and_a_failed_call_is_tried_on_the_next_change()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-brief","title":"The facilitator briefs the players","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": false, "ref": null}""");
        await Matching(context).MatchAsync(Record, default);
        Assert.Empty(_chronicle.Posted);

        Event("""{"kind":"plannedEvent","id":"pe-other","title":"Something happens","offset":"00:10:00"}""");
        _model.Replies.Enqueue("not json at all");
        await Matching(context).MatchAsync(Record, default);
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

        await Matching(context).MatchAsync(Record, default);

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

        // Before approval: not in the catalog, not in n8n, and the execution gets no item for it.
        Assert.DoesNotContain(await Drafts(context).CatalogAsync(default), c => c.Ref == "ghosts-voicemail");
        Assert.Empty(_n8n.Requests);
        await BuildAsync(context, Record);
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

        // After approval, the execution carries it out with the new workflow.
        await Executions(context).HandleAsync(Record, Entry(RecordId, 99, "asBuilt", "assignment"), null, default);
        Assert.Equal("ghosts-voicemail", Assert.Single(context.ExecutionTimelineItems).WorkflowId);

        // So does a later execution of the scenario, with nothing drafted or approved again.
        var later = ExecutionRecord("harbor-ttx-x2");
        await Matching(context).MatchAsync(later, default);
        await BuildAsync(context, later);
        Assert.Equal("ghosts-voicemail", Assert.Single(context.ExecutionTimelineItems, i => i.Execution.ChronicleId == later.Id).WorkflowId);
        Assert.Single(_model.Requests);
        Assert.Single(context.WorkflowDrafts);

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
        await Matching(context).MatchAsync(Record, default);
        var draft = context.WorkflowDrafts.Single();

        await Drafts(context).RejectAsync(draft.Id, "range-operator", default);

        Assert.Equal(WorkflowDraft.Rejected, draft.Status);
        Assert.Null(Assignment("pe-voicemail"));
        Assert.Equal("retract", (string)_chronicle.Posted.Last()["op"]!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);

        // Unchanged, the event is not drafted again.
        await Matching(context).MatchAsync(Record, default);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task A_draft_that_does_not_pass_the_checks_is_not_kept_and_the_event_stays_unassigned()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-send-email"));

        await Matching(context).MatchAsync(Record, default);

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
        await Matching(context).MatchAsync(Record, default);

        // Unchanged, or only moved in time: nothing is published.
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:30:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);
        Assert.Single(_chronicle.Posted);

        // Sent by chat now: the one assignment is revised.
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing message","offset":"00:10:00","inject":{"channel":"chat","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(["add", "revise"], _chronicle.Posted.Select(p => (string)p["op"]!));
        var assignments = _chronicle.Part(RecordId, "asBuilt");
        var assignment = Assert.Single(assignments);
        Assert.Equal("ghosts-chat-message", (string)assignment!["reference"]!);
    }

    [Fact]
    public async Task An_entry_triggers_matching_only_for_planned_events_not_matched_since()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        var matching = Matching(context);

        await matching.HandleAsync(Record, Entry(RecordId, 2, "world", "organization"), default);
        Assert.Empty(_chronicle.Requests);

        await matching.HandleAsync(Record, Entry(RecordId, 3, "intent", "plannedEvent"), default);
        Assert.Single(_chronicle.Posted);
        Assert.Equal(3, context.ChronicleCursors.Single().MatchedSequence);

        _chronicle.Requests.Clear();
        await matching.HandleAsync(Record, Entry(RecordId, 3, "intent", "plannedEvent"), default);
        Assert.Empty(_chronicle.Requests);
    }

    [Fact]
    public async Task An_event_whose_actor_becomes_a_persona_later_is_matched_then()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-memo","title":"Memo from the pilot","offset":"00:10:00","inject":{"channel":"email","from":"p-pilot","content":"Fog at the bar."}}""");
        var matching = Matching(context);
        await matching.HandleAsync(Record, Entry(RecordId, 3, "intent", "plannedEvent"), default);
        Assert.Empty(_chronicle.Posted);

        // Unchanged, and the pilot still nobody's persona: the event is not decided again.
        await matching.MatchAsync(Record, default);
        Assert.Empty(_chronicle.Posted);

        _chronicle.Add(RecordId, "world", """{"kind":"persona","id":"p-pilot","name":"Harbor Pilot"}""");
        await matching.HandleAsync(Record, Entry(RecordId, 4, "world", "persona"), default);

        Assert.Equal("ghosts-send-email", (string)Assignment("pe-memo")!["reference"]!);
        Assert.Equal("confirmed", (string)Assignment("pe-memo")!["state"]!);
    }

    [Fact]
    public void An_events_fingerprint_is_as_it_was_unless_its_actor_is_not_a_persona_or_pool_or_it_is_unscheduled()
    {
        var view = new ChronicleRecordView(RecordId, RecordId, World: [JsonSerializer.SerializeToElement(new { kind = "persona", id = "p-harbor-master", name = "Harbor Master" })]);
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
        await Matching(context).MatchAsync(Record, default);
        var looked = context.WorkflowDrafts.Single().Id;

        // The event changes while the first draft is open in someone's browser, and the model drafts another.
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Wire the money today."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail-urgent"));
        await Matching(context).MatchAsync(Record, default);

        var waiting = Assert.Single(context.WorkflowDrafts, d => d.Status == WorkflowDraft.Pending);
        Assert.NotEqual(looked, waiting.Id);
        Assert.Equal("ghosts-voicemail-urgent", waiting.Ref);
        Assert.Equal(WorkflowDraft.Superseded, context.WorkflowDrafts.Single(d => d.Id == looked).Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(looked, "range-operator", default));
        Assert.Empty(_n8n.Requests);
        Assert.Equal("needsApproval", (string)Assignment("pe-voicemail")!["state"]!);
    }

    [Fact]
    public async Task Approving_a_draft_once_confirms_it_in_every_execution_of_the_scenario_that_waits_for_it()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:05:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var draft = context.WorkflowDrafts.Single();

        // Mission Control makes two more executions while the draft waits. GHOSTS has built and matched the first,
        // which waits for the same draft; the second it has not heard of yet.
        var built = ExecutionRecord("harbor-ttx-x2");
        await BuildAsync(context, built);
        await Matching(context).MatchAsync(built, default);
        var waiting = _chronicle.Part(built.Id, "asBuilt").Single()!;
        Assert.Equal(("needsApproval", "ghosts-voicemail"), ((string?)waiting["state"], (string?)waiting["reference"]));
        Assert.Single(context.WorkflowDrafts);
        var unheard = ExecutionRecord("harbor-ttx-x3");
        Assert.Empty(context.ExecutionTimelineItems);

        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);

        // The assignment in the other execution GHOSTS follows is confirmed, and its next entry makes the item.
        var copy = _chronicle.Part(built.Id, "asBuilt").Single()!;
        Assert.Equal(("confirmed", "ghosts-voicemail"), ((string?)copy["state"], (string?)copy["reference"]));
        Assert.NotNull(draft.AssignmentConfirmedAt);
        await Executions(context).HandleAsync(built, Entry(built.Id, 99, "asBuilt", "assignment"), null, default);
        Assert.Equal("ghosts-voicemail", context.ExecutionTimelineItems.Single().WorkflowId);

        // The one not heard of is confirmed when GHOSTS first matches it.
        Assert.Empty(_chronicle.Part(unheard.Id, "asBuilt"));
        await Matching(context).MatchAsync(unheard, default);
        Assert.Equal("confirmed", (string?)_chronicle.Part(unheard.Id, "asBuilt").Single()!["state"]);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task Rejecting_a_draft_retracts_its_assignment_in_the_scenarios_other_executions_too()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var record = ExecutionRecord("harbor-ttx-x2");
        await BuildAsync(context, record);
        await Matching(context).MatchAsync(record, default);
        Assert.Single(_chronicle.Part(record.Id, "asBuilt"));

        await Drafts(context).RejectAsync(context.WorkflowDrafts.Single().Id, "range-operator", default);

        Assert.Empty(_chronicle.Part(RecordId, "asBuilt"));
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));

        // Rejected is decided, for that execution and for one made later: the event is not drafted again for either.
        await Matching(context).MatchAsync(record, default);
        var later = ExecutionRecord("harbor-ttx-x3");
        await Matching(context).MatchAsync(later, default);
        Assert.Single(_model.Requests);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        Assert.Empty(_chronicle.Part(later.Id, "asBuilt"));
    }

    [Fact]
    public async Task An_approval_chronicle_did_not_take_is_not_marked_confirmed_until_approving_again_gets_through()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Record, default);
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
        await Matching(context).MatchAsync(Record, default);

        // Proposed: the execution doesn't carry it out.
        await BuildAsync(context, Record);
        Assert.Empty(context.ExecutionTimelineItems);

        // A person confirms it, choosing the chat workflow; then the event changes. GHOSTS keeps the person's choice.
        _chronicle.Revise(RecordId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-rumour","of":"pe-rumour","by":"ghosts","how":"Chat it","reference":"ghosts-chat-message","state":"confirmed"}""");
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour in chat","offset":"00:10:00"}""");
        var posted = _chronicle.Posted.Count;
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal(posted, _chronicle.Posted.Count);
        Assert.Single(_model.Requests);

        await Executions(context).HandleAsync(Record, Entry(RecordId, 99, "asBuilt", "assignment"), null, default);
        Assert.Equal("ghosts-chat-message", context.ExecutionTimelineItems.Single().WorkflowId);

        // A later execution of the scenario is confirmed as the person confirmed this one: nobody confirms it again.
        var later = ExecutionRecord("harbor-ttx-x2");
        await Matching(context).MatchAsync(later, default);
        var carried = _chronicle.Part(later.Id, "asBuilt").Single()!;
        Assert.Equal(("confirmed", "ghosts-chat-message", "Chat it"), ((string?)carried["state"], (string?)carried["reference"], (string?)carried["how"]));
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task An_assignment_of_an_event_that_is_gone_is_retracted()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);

        _chronicle.Retract(RecordId, "intent", "pe-phish");
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal("retract", (string)_chronicle.Posted.Last()["op"]!);
        Assert.Empty(_chronicle.Part(RecordId, "asBuilt"));
    }

    // ── a scenario record, and the executions of one scenario ─────────────

    [Fact]
    public async Task A_scenario_record_is_left_alone()
    {
        await using var context = TestDb.New("matching");
        _chronicle.Add(ScenarioId, "world", """{"kind":"persona","id":"p-harbor-master","name":"Harbor Master"}""");
        _chronicle.Add(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        _chronicle.Add(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _chronicle.Add(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");

        Assert.True(await Matching(context).MatchAsync(Scenario, default));
        Assert.True(await Matching(context).HandleAsync(Scenario, Entry(ScenarioId, 4, "intent", "plannedEvent"), default));

        // Nothing is read, asked, drafted, stored or published for it.
        Assert.Empty(_chronicle.Requests);
        Assert.Empty(_chronicle.Posted);
        Assert.Empty(_model.Requests);
        Assert.Empty(context.ChronicleMatches);
        Assert.Empty(context.ChronicleCursors);
        Assert.Empty(context.WorkflowDrafts);
        Assert.Empty(context.Scenarios);
    }

    [Fact]
    public async Task A_persons_confirmation_in_one_execution_confirms_the_same_event_in_the_scenarios_other_executions()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        // Two more executions made before anyone confirmed: each has the proposal. One's event is then changed there.
        var same = ExecutionRecord("harbor-ttx-x2");
        var changed = ExecutionRecord("harbor-ttx-x3");
        var over = ExecutionRecord("harbor-ttx-x4");
        foreach (var record in new[] { same, changed, over })
        {
            await Matching(context).MatchAsync(record, default);
            await BuildAsync(context, record);
        }
        _chronicle.Revise(changed.Id, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour by the coffee machine","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(changed, default);
        context.Executions.Single(e => e.ChronicleId == over.Id).Status = ExecutionStatus.Completed;
        await context.SaveChangesAsync();
        JsonNode Of(ChronicleSummary record) => _chronicle.Part(record.Id, "asBuilt").Single(a => (string)a!["of"]! == "pe-rumour")!;
        Assert.All(new[] { same, changed, over }, record => Assert.Equal("proposed", (string)Of(record)["state"]!));

        // A person confirms it in the first, choosing the chat workflow.
        const string confirmed = """{"kind":"assignment","id":"as-ghosts-pe-rumour","of":"pe-rumour","by":"ghosts","how":"Chat it","reference":"ghosts-chat-message","state":"confirmed"}""";
        _chronicle.Revise(RecordId, "asBuilt", confirmed);
        var asked = _model.Requests.Count;
        _chronicle.Posted.Clear();
        await Matching(context).SpreadConfirmationAsync(Record, Confirmation(RecordId, confirmed, "mission-control", "person"), default);

        // The execution with the event as it is here is confirmed the same way, once; the changed one and the one that is over are not.
        Assert.Equal(("confirmed", "ghosts-chat-message", "Chat it"), ((string?)Of(same)["state"], (string?)Of(same)["reference"], (string?)Of(same)["how"]));
        Assert.Equal("proposed", (string)Of(changed)["state"]!);
        Assert.Equal("proposed", (string)Of(over)["state"]!);
        Assert.Equal(same.Id, (string)Assert.Single(_chronicle.Posted)["chronicleId"]!);
        Assert.Equal(asked, _model.Requests.Count);

        // What GHOSTS itself published there is nobody's confirmation to spread, and hearing the person's again changes nothing.
        await Matching(context).SpreadConfirmationAsync(same, Confirmation(same.Id, confirmed, "ghosts", "app"), default);
        await Matching(context).SpreadConfirmationAsync(Record, Confirmation(RecordId, confirmed, "mission-control", "person"), default);
        Assert.Single(_chronicle.Posted);

        // Matching the confirmed execution again leaves the confirmation be.
        await Matching(context).MatchAsync(same, default);
        Assert.Equal("confirmed", (string)Of(same)["state"]!);
        Assert.Single(_chronicle.Posted);
    }

    [Fact]
    public async Task A_confirmation_no_longer_standing_is_not_spread_and_one_spread_is_kept_whatever_becomes_of_another_execution()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var same = ExecutionRecord("harbor-ttx-x2");
        var unwell = ExecutionRecord("harbor-ttx-x3");
        foreach (var record in new[] { same, unwell })
        {
            await Matching(context).MatchAsync(record, default);
            await BuildAsync(context, record);
        }
        JsonNode Of(ChronicleSummary record) => _chronicle.Part(record.Id, "asBuilt").Single(a => (string)a!["of"]! == "pe-rumour")!;

        // A person confirmed it in the first and then took that back; GHOSTS hears the old confirmation only now.
        const string confirmed = """{"kind":"assignment","id":"as-ghosts-pe-rumour","of":"pe-rumour","by":"ghosts","how":"Chat it","reference":"ghosts-chat-message","state":"confirmed"}""";
        _chronicle.Revise(RecordId, "asBuilt", confirmed);
        _chronicle.Revise(RecordId, "asBuilt", confirmed.Replace("\"confirmed\"", "\"proposed\""));
        _chronicle.Posted.Clear();
        await Matching(context).SpreadConfirmationAsync(Record, Confirmation(RecordId, confirmed, "mission-control", "person"), default);
        Assert.Empty(_chronicle.Posted);
        Assert.Equal("proposed", (string)Of(same)["state"]!);

        // They confirm it again. One other execution's record takes nothing just now: that stops neither this record nor the other.
        _chronicle.Revise(RecordId, "asBuilt", confirmed);
        _chronicle.TakesNoEntriesOf.Add(unwell.Id);
        var unreached = await Matching(context).SpreadConfirmationAsync(Record, Confirmation(RecordId, confirmed, "mission-control", "person"), default);
        Assert.Equal("confirmed", (string)Of(same)["state"]!);
        Assert.Equal("proposed", (string)Of(unwell)["state"]!);

        // The one it did not reach is named, to be carried again. Before that happens a person there turns the proposal
        // down: matching it again publishes nothing, and carrying the confirmation again leaves their decision alone.
        Assert.Equal([unwell.Id], unreached);
        _chronicle.TakesNoEntriesOf.Clear();
        var declined = ExecutionRecord("harbor-ttx-x4");
        await Matching(context).MatchAsync(declined, default);
        await BuildAsync(context, declined);
        _chronicle.Retract(declined.Id, "asBuilt", "as-ghosts-pe-rumour");
        var before = _model.Requests.Count;
        await Matching(context).MatchAsync(unwell, default);
        Assert.Equal("proposed", (string)Of(unwell)["state"]!);
        Assert.Empty(await Matching(context).SpreadConfirmationAsync(Record, Confirmation(RecordId, confirmed, "mission-control", "person"), default));
        Assert.Equal(("confirmed", "ghosts-chat-message"), ((string?)Of(unwell)["state"], (string?)Of(unwell)["reference"]));
        Assert.DoesNotContain(_chronicle.Part(declined.Id, "asBuilt"), a => (string?)a!["of"] == "pe-rumour");
        Assert.Equal(before, _model.Requests.Count);

        // Chronicle had taken a confirmation and the answer was lost, so GHOSTS still keeps the proposal as its decision
        // there: carrying it again finds it confirmed, and keeps that.
        var lost = await context.ChronicleMatches.SingleAsync(m => m.ChronicleId == same.Id && m.PlannedEventId == "pe-rumour");
        lost.Decision = """{"State":"proposed","How":"Post it","Reference":"ghosts-social-post"}""";
        await context.SaveChangesAsync();
        Assert.Empty(await Matching(context).SpreadConfirmationAsync(Record, Confirmation(RecordId, confirmed, "mission-control", "person"), default));
        Assert.Contains("confirmed", (await context.ChronicleMatches.AsNoTracking().SingleAsync(m => m.ChronicleId == same.Id && m.PlannedEventId == "pe-rumour")).Decision);

        // The confirmation is the other execution's decision now: when its event loses its time and has it back, it is confirmed as it was.
        var asked = _model.Requests.Count;
        _chronicle.Revise(same.Id, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online"}""");
        await Matching(context).MatchAsync(same, default);
        Assert.Equal("needsApproval", (string)Of(same)["state"]!);
        _chronicle.Revise(same.Id, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        await Matching(context).MatchAsync(same, default);
        Assert.Equal(("confirmed", "ghosts-chat-message"), ((string?)Of(same)["state"], (string?)Of(same)["reference"]));
        Assert.Equal(asked, _model.Requests.Count);
    }

    [Fact]
    public async Task An_event_from_a_person_ghosts_made_up_for_a_pool_is_ghostss_to_carry_out()
    {
        await using var context = TestDb.New("matching");
        // GHOSTS published the pool member into the As Built; an event added later names them.
        _chronicle.Add(RecordId, "asBuilt", """{"kind":"persona","id":"ghosts-pool-office-1a2b3c4d","name":"Dana Reyes","origin":"generated","poolId":"pool-office"}""");
        Event("""{"kind":"plannedEvent","id":"pe-mail","title":"A note to the SOC","offset":"00:10:00","inject":{"channel":"email","from":"ghosts-pool-office-1a2b3c4d","to":["soc"],"content":"Is the port open?"}}""");

        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(("confirmed", "ghosts-send-email"), ((string?)Assignment("pe-mail")!["state"], (string?)Assignment("pe-mail")!["reference"]));
    }

    [Fact]
    public async Task A_scenario_record_that_does_not_take_a_retraction_is_not_forgotten_and_is_cleared_the_next_time()
    {
        await using var context = TestDb.New("matching");
        _chronicle.Add(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-phish","of":"pe-phish","by":"ghosts","how":"Send email workflow","reference":"ghosts-send-email","state":"confirmed"}""");
        context.ChronicleMatches.Add(new ChronicleMatch { ChronicleId = ScenarioId, PlannedEventId = "pe-phish", Fingerprint = "f", MatchedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();

        // Another writer changed the assignment after GHOSTS read it: Chronicle refuses the retraction as stale.
        _chronicle.StaleFor.Add(ScenarioId);
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).ClearScenarioAsync(Scenario, default));
        Assert.Single(context.ChronicleMatches);
        Assert.Single(_chronicle.Part(ScenarioId, "asBuilt"));

        _chronicle.StaleFor.Remove(ScenarioId);
        Assert.True(await Matching(context).ClearScenarioAsync(Scenario, default));
        Assert.Empty(context.ChronicleMatches);
        Assert.Empty(_chronicle.Part(ScenarioId, "asBuilt"));
    }

    [Fact]
    public async Task What_ghosts_left_on_a_scenario_record_is_cleared_once_and_a_scenario_it_kept_nothing_for_is_not_read()
    {
        await using var context = TestDb.New("matching");
        // As an earlier GHOSTS left it: its assignments on the scenario record, a draft waiting there, its decisions and cursor.
        _chronicle.NewRecord(ScenarioId);
        _chronicle.Add(ScenarioId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00"}""");
        _chronicle.Add(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-phish","of":"pe-phish","by":"ghosts","how":"Send email workflow","reference":"ghosts-send-email","state":"confirmed"}""");
        _chronicle.Add(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-voicemail","of":"pe-voicemail","by":"ghosts","how":"Drafted","reference":"draft-voicemail","state":"needsApproval"}""");
        _chronicle.Add(ScenarioId, "asBuilt", """{"kind":"assignment","id":"as-excon-pe-call","of":"pe-call","by":"excon","state":"confirmed"}""");
        context.ChronicleMatches.Add(new ChronicleMatch { ChronicleId = ScenarioId, PlannedEventId = "pe-phish", Fingerprint = "f", MatchedAt = DateTime.UtcNow });
        context.ChronicleCursors.Add(new ChronicleCursor { ChronicleId = ScenarioId, Sequence = 3, MatchedSequence = 3, UpdatedAt = DateTime.UtcNow });
        context.WorkflowDrafts.Add(new WorkflowDraft
        {
            Id = Guid.NewGuid(), ChronicleId = ScenarioId, PlannedEventId = "pe-voicemail", EventTitle = "Voicemail", Ref = "draft-voicemail", Name = "Voicemail",
            Workflow = "{}", Catalog = "{}", CreatedAt = DateTime.UtcNow
        });
        // A scenario row made when the scenario was heard of, with no execution; and one for a scenario Chronicle no longer has.
        foreach (var id in new[] { ScenarioId, "old-ttx" })
            context.Scenarios.Add(new Scenario { Name = id, Description = id, Author = "chronicle", ChronicleId = id, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();

        Assert.True(await Matching(context).ClearScenarioAsync(Scenario, default));
        Assert.True(await Matching(context).ClearScenarioAsync(new ChronicleSummary("old-ttx", "Old TTX"), default));

        // GHOSTS's assignments are off the scenario record, so no execution made of it starts with them; excon's stays.
        Assert.Equal(["as-excon-pe-call"], _chronicle.Part(ScenarioId, "asBuilt").Select(a => (string)a!["id"]!));
        Assert.Equal(["retract", "retract"], _chronicle.Posted.Select(p => (string)p!["op"]!));
        Assert.Empty(context.ChronicleMatches);
        Assert.Empty(context.ChronicleCursors);
        Assert.Equal(WorkflowDraft.Superseded, context.WorkflowDrafts.Single().Status);
        Assert.Empty(context.Scenarios);

        // Cleared once: nothing is kept for it, so it is not read again. Nor is a scenario GHOSTS never acted on.
        _chronicle.Requests.Clear();
        Assert.False(await Matching(context).ClearScenarioAsync(Scenario, default));
        Assert.False(await Matching(context).ClearScenarioAsync(new ChronicleSummary("never-ttx", "Never"), default));
        Assert.Empty(_chronicle.Requests);

        // The row of a scenario with an execution is its executions' and stays; an execution record is never cleared.
        // An event of that execution whose assignment waited for a draft made on the scenario record is forgotten
        // there, to be decided afresh; its other decisions are kept.
        await BuildAsync(context, Record);
        context.WorkflowDrafts.Add(new WorkflowDraft
        {
            Id = Guid.NewGuid(), ChronicleId = ScenarioId, PlannedEventId = "pe-late", EventTitle = "Late", Ref = "draft-late", Name = "Late",
            Workflow = "{}", Catalog = "{}", CreatedAt = DateTime.UtcNow
        });
        foreach (var e in new[] { "pe-late", "pe-phish" })
            context.ChronicleMatches.Add(new ChronicleMatch { ChronicleId = RecordId, PlannedEventId = e, Fingerprint = "f", MatchedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();
        Assert.True(await Matching(context).ClearScenarioAsync(Scenario, default));
        Assert.False(await Matching(context).ClearScenarioAsync(Record, default));
        Assert.Equal((RecordId, "pe-phish"), context.ChronicleMatches.Select(m => new { m.ChronicleId, m.PlannedEventId }).AsEnumerable().Select(m => (m.ChronicleId, m.PlannedEventId)).Single());
        Assert.All(context.WorkflowDrafts, d => Assert.Equal(WorkflowDraft.Superseded, d.Status));
        Assert.Single(context.Scenarios);
        Assert.Single(context.Executions);
    }

    [Fact]
    public async Task A_later_execution_takes_the_first_executions_decisions_and_an_event_added_to_it_is_decided_there()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        Event("""{"kind":"plannedEvent","id":"pe-brief","title":"The facilitator briefs the players","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        _model.Replies.Enqueue("""{"npc": false, "ref": null}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var record = ExecutionRecord("harbor-ttx-x2");
        _chronicle.Add(record.Id, "intent", """{"kind":"plannedEvent","id":"pe-added","title":"Harbor master posts an update","offset":"00:10:00","inject":{"channel":"social","from":"p-harbor-master","content":"All clear."}}""");
        _chronicle.Posted.Clear();

        await Matching(context).MatchAsync(record, default);

        // What the model was asked about for the first execution, it is not asked about again: the event it chose a
        // workflow for is proposed here as there, and the one it said is not GHOSTS's is left alone here too.
        Assert.Equal(2, _model.Requests.Count);
        Assert.All(_chronicle.Posted, posted => Assert.Equal(record.Id, (string)posted["chronicleId"]!));
        Assert.Equal(["as-ghosts-pe-phish", "as-ghosts-pe-rumour", "as-ghosts-pe-added"], _chronicle.Posted.Select(posted => (string)posted["itemId"]!));
        var rumour = _chronicle.Part(record.Id, "asBuilt").Single(a => (string)a!["of"]! == "pe-rumour")!;
        Assert.Equal(("proposed", "ghosts-social-post", "Post to social media workflow"), ((string?)rumour["state"], (string?)rumour["reference"], (string?)rumour["how"]));
        Assert.Equal(4, context.ChronicleMatches.Count(m => m.ChronicleId == record.Id && m.Fingerprint != null));
    }

    [Fact]
    public async Task An_event_that_is_not_as_the_earlier_execution_has_it_is_decided_afresh()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);

        // The scenario's event had changed when its next execution was made.
        var record = ExecutionRecord("harbor-ttx-x2");
        _chronicle.Revise(record.Id, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour in chat","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(record, default);

        Assert.Equal(2, _model.Requests.Count);
        Assert.Equal("ghosts-chat-message", (string)_chronicle.Part(record.Id, "asBuilt").Single()!["reference"]!);
        Assert.Equal("ghosts-social-post", (string)Assignment("pe-rumour")!["reference"]!);
    }

    [Fact]
    public async Task An_event_taken_from_an_earlier_execution_is_not_decided_again_when_that_execution_loses_it()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var record = ExecutionRecord("harbor-ttx-x2");
        await Matching(context).MatchAsync(record, default);

        _chronicle.Retract(RecordId, "intent", "pe-rumour");
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Posted.Clear();

        // As after a restart, when every followed record is matched whatever was heard.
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
    public async Task An_earlier_execution_whose_record_is_gone_decides_nothing_for_a_later_one()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var record = ExecutionRecord("harbor-ttx-x2");
        _chronicle.Remove(RecordId);

        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(record, default);

        Assert.Equal(2, _model.Requests.Count);
        Assert.Equal("ghosts-chat-message", (string)_chronicle.Part(record.Id, "asBuilt").Single()!["reference"]!);
    }

    [Fact]
    public async Task A_draft_waiting_in_an_execution_record_is_not_settled_by_an_older_rejected_draft_of_the_same_workflow()
    {
        await using var context = TestDb.New("matching");
        var record = Record;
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
    public async Task An_assignment_waiting_for_another_executions_draft_is_retracted_when_the_draft_is_set_aside()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var built = ExecutionRecord("harbor-ttx-x2");
        await BuildAsync(context, built);
        await Matching(context).MatchAsync(built, default);
        var unheard = ExecutionRecord("harbor-ttx-x3");

        // The execution the draft was made in drops the event: the draft is set aside, and nobody can approve it any more.
        _chronicle.Retract(RecordId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(WorkflowDraft.Superseded, context.WorkflowDrafts.Single().Status);
        Assert.Empty(_chronicle.Part(built.Id, "asBuilt"));

        // An execution record GHOSTS had not heard of is decided as the other was left. Neither drafts it again.
        await Matching(context).MatchAsync(unheard, default);
        await Matching(context).MatchAsync(built, default);
        Assert.Empty(_chronicle.Part(unheard.Id, "asBuilt"));
        Assert.Empty(_chronicle.Part(built.Id, "asBuilt"));
        Assert.Single(_model.Requests);
    }

    private const string Voicemail = """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"CONTENT"}}""";

    /// <summary>
    /// The voicemail event drafted in the first execution, and a second execution of the scenario, built and matched,
    /// whose assignment of the event (the copy) waits for the same draft.
    /// </summary>
    private async Task<ChronicleSummary> ExecutionWithACopyOfAWaitingDraft(DbContext context, string reference)
    {
        Event(Voicemail.Replace("CONTENT", "Call me back."));
        _model.Replies.Enqueue(Draft(reference));
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        var record = ExecutionRecord("harbor-ttx-x2");
        await BuildAsync(context, record);
        await Matching(context).MatchAsync(record, default);
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
        Assert.Single(_model.Requests);
        return record;
    }

    [Fact]
    public async Task A_copy_waiting_for_a_draft_is_retracted_when_the_event_is_drafted_again_where_the_draft_was_made()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");

        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back today."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail-today"));
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal("ghosts-voicemail-today", (string?)Assignment("pe-voicemail")!["reference"]);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        // Nobody decided the draft set aside: it has no decision time for the catalog page to show.
        Assert.Null(context.WorkflowDrafts.Single(d => d.Status == WorkflowDraft.Superseded).DecidedAt);
    }

    [Fact]
    public async Task An_execution_record_that_cannot_be_settled_does_not_hold_up_the_match_of_the_drafts_record_and_is_settled_later()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");

        // The first execution's event is drafted again and another is added after it, while the other execution record can't be read.
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back today."));
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:20:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail-today"));
        _chronicle.Unreadable.Add(record.Id);
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal("ghosts-voicemail-today", (string?)Assignment("pe-voicemail")!["reference"]);
        Assert.Equal("confirmed", (string?)Assignment("pe-phish")!["state"]);
        Assert.All(context.ChronicleMatches.Where(m => m.ChronicleId == RecordId), m => Assert.NotNull(m.Fingerprint));
        Assert.Single(_chronicle.Part(record.Id, "asBuilt"));

        // Readable again, its copy is retracted the next time the first execution's event is decided, with nobody asked
        // again about the other execution's event.
        _chronicle.Unreadable.Clear();
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back today.").Replace("00:10:00", "00:10:00\",\"expectedResponse\":\"They call back"));
        _model.Replies.Enqueue(Draft("ghosts-voicemail-today"));
        await Matching(context).MatchAsync(Record, default);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));

        // Something in the catalog carries it out now, which sets the last draft aside; that settled, a later decision
        // of the event has no draft's copies to look for, and reads no execution record.
        const string email = """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"CONTENT"}}""";
        _chronicle.Revise(RecordId, "intent", email.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Requests.Clear();
        _chronicle.Revise(RecordId, "intent", email.Replace("CONTENT", "Call me back tomorrow."));
        await Matching(context).MatchAsync(Record, default);
        Assert.DoesNotContain($"GET /api/chronicles/{record.Id}", _chronicle.Requests);
    }

    [Fact]
    public async Task A_copy_chronicle_did_not_take_the_retraction_of_is_retracted_when_its_execution_record_is_matched()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");

        _chronicle.Retract(RecordId, "intent", "pe-voicemail");
        _chronicle.TakesNoEntriesOf.Add(record.Id);
        await Matching(context).MatchAsync(Record, default);
        Assert.Single(_chronicle.Part(record.Id, "asBuilt"));
        Assert.Empty(context.ChronicleMatches.Where(m => m.ChronicleId == RecordId));

        _chronicle.TakesNoEntriesOf.Clear();
        await Matching(context).MatchAsync(record, default);

        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
    }

    [Fact]
    public async Task A_draft_and_its_copies_wait_while_its_event_has_no_time_and_the_draft_is_used_when_the_time_is_back()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();

        // A person clears the time to type another, and pauses.
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(ChronicleMatching.NoTime, (string?)Assignment("pe-voicemail")!["how"]);
        Assert.Equal(WorkflowDraft.Pending, draft.Status);
        // Not approvable meanwhile: its assignment says the event is not scheduled, and stays so.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);
        // The other execution's event has its time, and its copy still waits.
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Record, default);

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
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","inject":{"channel":"phone","from":"Exercise Control","content":"Call me back."}}""");
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(WorkflowDraft.Superseded, draft.Status);
        Assert.Null(Assignment("pe-voicemail"));
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));

        // With its time back it is still not what the draft was made for, and the draft cannot be approved.
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"Exercise Control","content":"Call me back."}}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        Assert.Empty(_n8n.Requests);
    }

    [Fact]
    public async Task A_draft_cannot_be_approved_once_its_event_is_not_what_it_was_drafted_for()
    {
        await using var context = TestDb.New("matching");
        Event(Voicemail.Replace("CONTENT", "Call me back."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Record, default);
        var draft = context.WorkflowDrafts.Single();

        // The event changes, and a person approves the draft before GHOSTS has matched the record again.
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));

        Assert.Empty(_n8n.Requests);
        Assert.Equal("needsApproval", (string?)Assignment("pe-voicemail")!["state"]);

        // A change of time alone leaves it what the draft was made for.
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("00:10:00", "00:20:00"));
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
    }

    [Fact]
    public async Task A_copy_is_not_confirmed_by_a_later_draft_of_the_same_workflow_made_for_the_changed_event()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var unheard = ExecutionRecord("harbor-ttx-x3");

        // The first execution's event changes, and the model drafts for it under the ref the waiting draft had.
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        await Matching(context).MatchAsync(Record, default);
        var again = context.WorkflowDrafts.Single(d => d.Status == WorkflowDraft.Pending);
        await Drafts(context).ApproveAsync(again.Id, "range-operator", default);

        // Its assignment is confirmed; the other executions' events are as they were, and nothing was approved for those.
        Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
        Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        await Matching(context).MatchAsync(unheard, default);
        Assert.Empty(_chronicle.Part(unheard.Id, "asBuilt"));
        Assert.Equal(2, _model.Requests.Count);
    }

    [Fact]
    public async Task An_event_whose_actor_is_not_a_persona_of_the_later_execution_is_decided_there()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);
        await BuildAsync(context, Record);
        Assert.Equal("confirmed", (string?)Assignment("pe-phish")!["state"]);

        // The persona is not in the later execution: its email is nobody's to simulate there.
        var record = ExecutionRecord("harbor-ttx-x2");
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

        await Matching(context).MatchAsync(Record, default);

        foreach (var assignment in new[] { "pe-phish", "pe-follow-up" }.Select(id => Assignment(id)!.AsObject()))
        {
            Assert.Equal("needsApproval", (string)assignment["state"]!);
            Assert.Equal(ChronicleMatching.NoTime, (string)assignment["how"]!);
            Assert.StartsWith("Not scheduled: this event has no time", (string)assignment["how"]!);
            Assert.Null(assignment["reference"]);
        }
        Assert.Empty(_model.Requests);

        // The execution gets no item for either, so neither happens at the start.
        await BuildAsync(context, Record);
        Assert.Empty(context.ExecutionTimelineItems);

        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:05:30","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);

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
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal("confirmed", (string)Assignment("pe-phish")!["state"]!);

        _chronicle.Revise(RecordId, "intent", $$$"""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"{{{offset}}}","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);

        var assignment = Assert.Single(_chronicle.Part(RecordId, "asBuilt"))!.AsObject();
        Assert.Equal("needsApproval", (string)assignment["state"]!);
        Assert.Equal(ChronicleMatching.BadTime, (string)assignment["how"]!);
        Assert.StartsWith("Refused: this event's time is before the start of the execution or can't be read", (string)assignment["how"]!);
        Assert.Null(assignment["reference"]);

        await BuildAsync(context, Record);
        Assert.Empty(context.ExecutionTimelineItems);
    }

    [Fact]
    public async Task No_model_is_asked_about_an_event_with_no_time_and_someone_elses_is_still_left_alone()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online"}""");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master","inject":{"channel":"phone","from":"Harbor Master","content":"Call me back."}}""");
        Event("""{"kind":"plannedEvent","id":"pe-brief","title":"Briefing","inject":{"channel":"email","from":"Exercise Control","content":"Welcome."}}""");

        await Matching(context).MatchAsync(Record, default);

        // Prose is nobody's until a model says so, and nothing is drafted for an event that can't be scheduled.
        Assert.Empty(_model.Requests);
        Assert.Empty(context.WorkflowDrafts);
        Assert.Null(Assignment("pe-rumour"));
        Assert.Null(Assignment("pe-brief"));
        Assert.Equal(ChronicleMatching.NoTime, (string)Assignment("pe-voicemail")!["how"]!);

        // With a time, each is decided in full.
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal("proposed", (string)Assignment("pe-rumour")!["state"]!);
        Assert.Single(_model.Requests);
    }

    [Fact]
    public async Task An_assignment_a_person_confirmed_does_not_stay_confirmed_when_its_event_loses_its_time()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-rumour","of":"pe-rumour","by":"ghosts","how":"Social media post workflow","reference":"ghosts-social-post","state":"confirmed"}""");

        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online"}""");
        await Matching(context).MatchAsync(Record, default);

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
        await Matching(context).MatchAsync(Record, default);

        _chronicle.Revise(RecordId, "intent", voicemail.Replace("OFFSET", ""));
        await Matching(context).MatchAsync(Record, default);

        // The draft waits for the time to come back, and cannot be approved until it does.
        var first = Assert.Single(context.WorkflowDrafts);
        Assert.Equal(WorkflowDraft.Pending, first.Status);
        Assert.Equal(ChronicleMatching.NoTime, (string)Assignment("pe-voicemail")!["how"]!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Drafts(context).ApproveAsync(first.Id, "range-operator", default));

        // Timed again its assignment waits for the same draft; removed, the draft is set aside with its assignment.
        _chronicle.Revise(RecordId, "intent", voicemail.Replace("OFFSET", ""","offset":"00:10:00" """));
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal("ghosts-voicemail", (string?)Assignment("pe-voicemail")!["reference"]);
        Assert.Single(_model.Requests);
        _chronicle.Retract(RecordId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Record, default);

        Assert.All(context.WorkflowDrafts, d => Assert.Equal(WorkflowDraft.Superseded, d.Status));
        Assert.Empty(_chronicle.Part(RecordId, "asBuilt"));
        Assert.Empty(_n8n.Requests);
    }

    [Fact]
    public async Task A_not_scheduled_assignment_a_person_confirmed_is_decided_in_full_when_its_event_gets_a_time()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "asBuilt", new JsonObject
        {
            ["kind"] = "assignment", ["id"] = "as-ghosts-pe-phish", ["of"] = "pe-phish", ["by"] = "ghosts", ["how"] = ChronicleMatching.NoTime, ["state"] = "confirmed"
        }.ToJsonString());

        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email","offset":"00:10:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");

        // Until the event is decided the execution has no item for it: the assignment says how nothing is done.
        await BuildAsync(context, Record);
        Assert.Empty(context.ExecutionTimelineItems);

        await Matching(context).MatchAsync(Record, default);

        var assignment = Assignment("pe-phish")!;
        Assert.Equal(("confirmed", "ghosts-send-email", "Send an email workflow"), ((string?)assignment["state"], (string?)assignment["reference"], (string?)assignment["how"]));

        // The execution carries it out by the workflow, not by its NPCs with nothing to do.
        await Executions(context).HandleAsync(Record, Entry(RecordId, 99, "asBuilt", "assignment"), null, default);
        Assert.Equal("ghosts-send-email", context.ExecutionTimelineItems.Single().WorkflowId);
    }

    [Fact]
    public async Task A_draft_whose_assignment_chronicle_did_not_take_cannot_be_approved_once_its_event_is_removed()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Record, default));

        _chronicle.TakesNoEntries = false;
        _chronicle.Retract(RecordId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Record, default);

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
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "asBuilt", """{"kind":"assignment","id":"as-ghosts-pe-voicemail","of":"pe-voicemail","by":"ghosts","how":"A voicemail, once approved","reference":"ghosts-voicemail","state":"needsApproval"}""");

        _chronicle.Retract(RecordId, "intent", "pe-voicemail");
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(WorkflowDraft.Superseded, Assert.Single(context.WorkflowDrafts).Status);
    }

    [Fact]
    public async Task A_workflow_the_model_chose_is_not_asked_for_again_when_the_events_time_is_cleared_and_set_again()
    {
        await using var context = TestDb.New("matching");
        const string rumour = """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","offset":"00:10:00"}""";
        Event(rumour);
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-social-post"}""");
        await Matching(context).MatchAsync(Record, default);

        _chronicle.Revise(RecordId, "intent", rumour.Replace(",\"offset\":\"00:10:00\"", ""));
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal(ChronicleMatching.NoTime, (string?)Assignment("pe-rumour")!["how"]);

        _chronicle.Revise(RecordId, "intent", rumour.Replace("00:10:00", "00:20:00"));
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal(("proposed", "ghosts-social-post"), ((string?)Assignment("pe-rumour")!["state"], (string?)Assignment("pe-rumour")!["reference"]));
        Assert.Single(_model.Requests);

        // Changed while it had no time, it is put to the model when the time is back.
        _chronicle.Revise(RecordId, "intent", rumour.Replace(",\"offset\":\"00:10:00\"", ""));
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "intent", rumour.Replace("online", "in chat"));
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(Record, default);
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
        await Matching(context).MatchAsync(Record, default);
        var draft = context.WorkflowDrafts.Single();
        if (approved) await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        else await Drafts(context).RejectAsync(draft.Id, "range-operator", default);

        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal(ChronicleMatching.NoTime, (string?)Assignment("pe-voicemail")!["how"]);

        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Record, default);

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
        // The draft's own assignment is confirmed, and says so; only the copies are not settled.
        Assert.NotNull(draft.AssignmentConfirmedAt);
        Assert.Null(draft.CopiesSettledAt);
        Assert.Equal("confirmed", (string?)Assignment("pe-voicemail")!["state"]);
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // The first execution's event changes before the person approves again.
        _chronicle.TakesNoEntriesOf.Clear();
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));
        var posted = _chronicle.Posted.Count(p => (string)p["chronicleId"]! == RecordId);
        await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);

        // The other execution's event is what the draft was made for, and its copy is confirmed. Nothing is published
        // for the changed event, which is GHOSTS's to decide when it next matches its record.
        Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
        Assert.NotNull(draft.CopiesSettledAt);
        Assert.Equal(posted, _chronicle.Posted.Count(p => (string)p["chronicleId"]! == RecordId));
        Assert.Equal(2, _n8n.Requests.Count); // imported and activated once
    }

    [Fact]
    public async Task An_approved_drafts_assignment_is_marked_confirmed_only_when_the_confirmation_was_published()
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();

        // n8n takes the workflow, but the draft's record does not take the confirmation; then its event changes.
        _chronicle.TakesNoEntriesOf.Add(RecordId);
        await Assert.ThrowsAsync<ChronicleException>(() => Drafts(context).ApproveAsync(draft.Id, "range-operator", default));
        _chronicle.TakesNoEntriesOf.Clear();
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Wire the money today."));

        // Approving again publishes nothing for the changed event, so its assignment is not marked confirmed; the copy
        // in the other execution, whose event is what the draft was made for, is confirmed and marked settled.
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
        var match = context.ChronicleMatches.Single(m => m.ChronicleId == RecordId);
        match.DecidedFingerprint = match.Decision = null;
        await context.SaveChangesAsync();

        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Record, default);

        Assert.Single(_model.Requests);
        Assert.Equal((draft.Id, WorkflowDraft.Pending), (context.WorkflowDrafts.Single().Id, draft.Status));
        Assert.Equal(("needsApproval", "ghosts-voicemail"), ((string?)Assignment("pe-voicemail")!["state"], (string?)Assignment("pe-voicemail")!["reference"]));
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // That decision is kept now: a person rejects the draft, and the rejection stands through another loss of time.
        await Drafts(context).RejectAsync(draft.Id, "range-operator", default);
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back.").Replace("\"offset\":\"00:10:00\",", ""));
        await Matching(context).MatchAsync(Record, default);
        _chronicle.Revise(RecordId, "intent", Voicemail.Replace("CONTENT", "Call me back."));
        await Matching(context).MatchAsync(Record, default);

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

            // Chronicle takes the confirmation; the request is given up while the other execution record is read.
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
    public async Task A_copy_left_unsettled_by_an_approval_or_a_rejection_is_settled_when_the_drafts_record_is_next_matched(bool approved)
    {
        await using var context = TestDb.New("matching");
        var record = await ExecutionWithACopyOfAWaitingDraft(context, "ghosts-voicemail");
        var draft = context.WorkflowDrafts.Single();
        _chronicle.TakesNoEntriesOf.Add(record.Id);
        if (approved) await Drafts(context).ApproveAsync(draft.Id, "range-operator", default);
        else await Drafts(context).RejectAsync(draft.Id, "range-operator", default);
        Assert.Equal("needsApproval", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);

        // Nothing of the draft's record has changed; its next match still settles the copy, once.
        _chronicle.TakesNoEntriesOf.Clear();
        await Matching(context).MatchAsync(Record, default);

        if (approved) Assert.Equal("confirmed", (string?)_chronicle.Part(record.Id, "asBuilt").Single()!["state"]);
        else Assert.Empty(_chronicle.Part(record.Id, "asBuilt"));
        _chronicle.Requests.Clear();
        await Matching(context).MatchAsync(Record, default);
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
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal(2, _model.Requests.Count);
        var posted = _chronicle.Posted.Count;
        var matchedAt = context.ChronicleMatches.AsNoTracking().ToDictionary(m => m.PlannedEventId, m => m.MatchedAt);

        // Edits that don't change what an event is: its time and phase, another event, a new persona. Nobody is asked again.
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour online","phase":"Opening","offset":"00:12:00"}""");
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail from the harbor master","offset":"00:25:00","inject":{"channel":"phone","from":"Harbor Master","content":"Call me back."}}""");
        _chronicle.Add(RecordId, "world", """{"kind":"persona","id":"p-pilot","name":"Harbor Pilot"}""");
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-phish","title":"Phishing email, second wave","offset":"00:30:00","inject":{"channel":"email","from":"p-harbor-master","content":"Open it."}}""");
        await Matching(context).MatchAsync(Record, default);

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
        await Matching(context).MatchAsync(Record, default);

        _chronicle.Retract(RecordId, "intent", "pe-phish");
        await Matching(context).MatchAsync(Record, default);
        Assert.Empty(_chronicle.Part(RecordId, "asBuilt"));
        Assert.Empty(context.ChronicleMatches);

        Event(phish);
        await Matching(context).MatchAsync(Record, default);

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
            await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Record, default));
            // Not matched: the event is tried again.
            Assert.DoesNotContain(context.ChronicleMatches, m => m.Fingerprint != null);
        }
        Assert.Null(Assignment("pe-rumour"));

        // The retry, as after a restart: nothing of the first try is left in memory.
        _chronicle.TakesNoEntries = false;
        await using (var context = TestDb.Named(db))
        {
            await Matching(context).MatchAsync(Record, default);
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
            await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Record, default));
        Assert.Null(Assignment("pe-voicemail"));

        _chronicle.TakesNoEntries = false;
        await using (var context = TestDb.Named(db))
        {
            await Matching(context).MatchAsync(Record, default);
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
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Record, default));

        _chronicle.TakesNoEntries = false;
        _chronicle.Revise(RecordId, "intent", """{"kind":"plannedEvent","id":"pe-rumour","title":"Office staff spread a rumour in chat","offset":"00:10:00"}""");
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(Record, default);

        Assert.Equal("ghosts-chat-message", (string)Assignment("pe-rumour")!["reference"]!);
        Assert.Equal(2, _model.Requests.Count);

        // Published, it is not asked about or published again.
        var posted = _chronicle.Posted.Count;
        await Matching(context).MatchAsync(Record, default);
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
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Record, default));

        _chronicle.TakesNoEntries = false;
        _chronicle.Retract(RecordId, "intent", "pe-rumour");
        await Matching(context).MatchAsync(Record, default);
        Assert.Empty(context.ChronicleMatches);
        Assert.Empty(_chronicle.Posted);

        // Put back as it was, it is a new event and is decided again.
        Event(rumour);
        _model.Replies.Enqueue("""{"npc": true, "ref": "ghosts-chat-message"}""");
        await Matching(context).MatchAsync(Record, default);
        Assert.Equal("ghosts-chat-message", (string)Assignment("pe-rumour")!["reference"]!);
    }

    [Fact]
    public async Task A_draft_rejected_before_chronicle_took_its_assignment_is_not_published_or_drafted_again()
    {
        await using var context = TestDb.New("matching");
        Event("""{"kind":"plannedEvent","id":"pe-voicemail","title":"Voicemail","offset":"00:10:00","inject":{"channel":"phone","from":"p-harbor-master","content":"Call me back."}}""");
        _model.Replies.Enqueue(Draft("ghosts-voicemail"));
        _chronicle.TakesNoEntries = true;
        await Assert.ThrowsAsync<ChronicleException>(() => Matching(context).MatchAsync(Record, default));

        _chronicle.TakesNoEntries = false;
        await Drafts(context).RejectAsync(context.WorkflowDrafts.Single().Id, "range-operator", default);
        await Matching(context).MatchAsync(Record, default);
        await Matching(context).MatchAsync(Record, default);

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

    /// <summary>Adds an event to the first execution's record.</summary>
    private void Event(string json) => _chronicle.Add(RecordId, "intent", json);

    /// <summary>GHOSTS's assignment of an event in the first execution's record.</summary>
    private JsonNode? Assignment(string of) => _chronicle.Part(RecordId, "asBuilt").FirstOrDefault(a => (string)a!["of"]! == of && (string)a["by"]! == "ghosts");

    /// <summary>
    /// Another execution record of the scenario, as Chronicle makes one: the World and Intent the first execution has
    /// now, which stand for the scenario's, copied with their authors. It has no assignment by ghosts, since GHOSTS
    /// writes none to a scenario record.
    /// </summary>
    private ChronicleSummary ExecutionRecord(string id)
    {
        _chronicle.CopyRecord(RecordId, id);
        return new ChronicleSummary(id, id, "execution", [ScenarioId]);
    }

    /// <summary>Has GHOSTS build its execution of the record, as on the first entry it hears of it.</summary>
    private Task BuildAsync(DbContext context, ChronicleSummary record) =>
        Executions(context).HandleAsync(record, Entry(record.Id, 1, "world", "personaPool"), null, default);

    private static ChronicleEntry Entry(string chronicleId, long sequence, string part, string kind) => new JsonObject
    {
        ["id"] = Guid.NewGuid().ToString(), ["chronicleId"] = chronicleId, ["sequence"] = sequence, ["recordedAt"] = DateTimeOffset.UtcNow.ToString("O"),
        ["part"] = part, ["kind"] = kind, ["op"] = "add", ["itemId"] = $"{kind}-{sequence}"
    }.Deserialize<ChronicleEntry>(ChronicleWire.Options)!;

    /// <summary>The entry that revised an assignment to <paramref name="item"/>, as the record's stream carries it.</summary>
    private static ChronicleEntry Confirmation(string chronicleId, string item, string app, string via) => new JsonObject
    {
        ["id"] = Guid.NewGuid().ToString(), ["chronicleId"] = chronicleId, ["sequence"] = 99, ["recordedAt"] = DateTimeOffset.UtcNow.ToString("O"),
        ["part"] = "asBuilt", ["kind"] = "assignment", ["op"] = "revise", ["itemId"] = (string)JsonNode.Parse(item)!["id"]!, ["item"] = JsonNode.Parse(item),
        ["author"] = new JsonObject { ["app"] = app, ["actor"] = "planner", ["via"] = via }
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

        /// <summary>The records whose every entry is refused as stale, as when another writer changed the item first.</summary>
        public HashSet<string> StaleFor { get; } = [];

        public List<JsonNode> Posted { get; } = [];
        public List<string> Requests { get; } = [];

        /// <summary>Called with each request ("GET /path") as it arrives.</summary>
        public Action<string>? OnRequest { get; set; }

        public void NewRecord(string id, string role = "scenario", string? seededFrom = null)
        {
            _records[id] = new JsonObject
            {
                ["id"] = id, ["name"] = id, ["role"] = role, ["world"] = new JsonArray(), ["intent"] = new JsonArray(),
                ["asBuilt"] = new JsonArray(), ["asRun"] = new JsonArray(), ["history"] = new JsonArray()
            };
            if (seededFrom != null) _records[id]["seededFrom"] = new JsonArray(seededFrom);
        }

        public void Remove(string id) => _records.Remove(id);

        /// <summary>A new execution record of the same scenario as <paramref name="from"/>, with its World and Intent.</summary>
        public void CopyRecord(string from, string to)
        {
            NewRecord(to, "execution", (string)_records[from]["seededFrom"]![0]!);
            foreach (var part in new[] { "world", "intent" })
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
                var refused = StaleFor.Contains(id) ? "STALE" : Apply(id, entry);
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
