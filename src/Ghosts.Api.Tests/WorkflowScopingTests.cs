// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure.Animations.AnimationDefinitions;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;

namespace Ghosts.Api.Tests;

/// <summary>
/// The bundled animation webhooks are GET, so a run's id travels in the query string: the scheduler names the execution
/// and item, and the job appends that to whatever webhook URL n8n reports at call time. POST webhooks also get the
/// event's details in the body, taken from the item's extras.
/// </summary>
public class WorkflowScopingTests
{
    [Fact]
    public void A_runs_webhook_query_names_its_execution_and_item()
    {
        var item = new ExecutionTimelineItem { Id = 42, ExecutionId = 7 };

        Assert.Equal("executionId=7&timelineItemId=42", ExecutionWorkflowScheduler.ExecutionQuery(item));
    }

    [Theory]
    [InlineData("http://n8n:5678/webhook/beliefs", "executionId=7", "http://n8n:5678/webhook/beliefs?executionId=7")]
    [InlineData("http://n8n:5678/webhook/beliefs?x=1", "executionId=7", "http://n8n:5678/webhook/beliefs?x=1&executionId=7")]
    [InlineData("http://n8n:5678/webhook/beliefs", null, "http://n8n:5678/webhook/beliefs")]
    [InlineData("http://n8n:5678/webhook/beliefs", "", "http://n8n:5678/webhook/beliefs")]
    public void The_query_is_appended_to_the_webhook_url(string url, string? query, string expected)
    {
        Assert.Equal(expected, WorkflowJob.AppendQuery(url, query));
    }

    [Fact]
    public void A_post_webhook_is_sent_the_events_details_from_the_items_extras()
    {
        var item = new ExecutionTimelineItem
        {
            Id = 42, ExecutionId = 7, Number = 3, Description = "Berth schedule update", Assigned = "Green Cell",
            Extras = """
                {"id":"pe-berth","title":"Berth schedule changes","expectedResponse":"Staff acknowledge",
                 "execution":{"targets":{"pools":["office-staff"]}},
                 "inject":{"channel":"email","from":"harbor-master","to":["office-staff","port-security"],"content":"Updated berth schedule attached."}}
                """
        };

        var body = JsonNode.Parse(ExecutionWorkflowScheduler.WebhookBody(item))!;

        Assert.Equal(7, (int)body["executionId"]!);
        Assert.Equal(42, (int)body["timelineItemId"]!);
        Assert.Equal(3, (int)body["timelineItemNumber"]!);
        Assert.Equal("Berth schedule update", (string)body["description"]!);
        Assert.Equal("Green Cell", (string)body["assigned"]!);
        Assert.Equal("pe-berth", (string)body["plannedEventId"]!);
        Assert.Equal("Berth schedule changes", (string)body["title"]!);
        Assert.Equal("email", (string)body["channel"]!);
        Assert.Equal("harbor-master", (string)body["from"]!);
        Assert.Equal(["office-staff", "port-security"], body["to"]!.AsArray().Select(t => (string)t!));
        Assert.Equal("Updated berth schedule attached.", (string)body["content"]!);
        Assert.Equal("office-staff", (string)body["targets"]!["pools"]![0]!);
        Assert.Equal("Staff acknowledge", (string)body["expectedResponse"]!);
    }

    [Fact]
    public void An_item_without_extras_sends_what_it_has_and_its_description_as_title()
    {
        var item = new ExecutionTimelineItem { Id = 42, ExecutionId = 7, Number = 1, Description = "Refresh the social graph" };

        var body = JsonNode.Parse(ExecutionWorkflowScheduler.WebhookBody(item))!.AsObject();

        Assert.Equal("Refresh the social graph", (string)body["title"]!);
        Assert.Equal(7, (int)body["executionId"]!);
        foreach (var absent in new[] { "plannedEventId", "channel", "from", "to", "content", "targets", "expectedResponse" })
            Assert.False(body.ContainsKey(absent), absent);
    }
}
