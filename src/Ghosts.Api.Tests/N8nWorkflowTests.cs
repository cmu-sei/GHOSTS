// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Text.Json;

namespace Ghosts.Api.Tests;

/// <summary>
/// The workflows provisioned into every n8n are configuration that ships, so they are checked like code: no
/// browser session pasted into a request, no NPC list that spans every run, no trigger that runs on its own
/// outside an execution, Pandora reached through one setting, and GHOSTS called with its API key when one is set.
/// </summary>
public class N8nWorkflowTests
{
    public static TheoryData<string> Workflows()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(WorkflowDir(), "*.json").Where(f => !f.EndsWith(".catalog.json")).Order())
            data.Add(Path.GetFileName(f));
        return data;
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void No_request_carries_a_cookie_or_pasted_browser_headers(string file)
    {
        foreach (var node in Nodes(file).Where(IsHttpRequest))
        {
            var names = HeaderNames(node).Select(n => n.ToLowerInvariant()).ToList();
            Assert.DoesNotContain("cookie", names);
            Assert.DoesNotContain("user-agent", names);
            Assert.DoesNotContain(names, n => n.StartsWith("sec-"));
        }
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Every_npc_list_call_is_scoped_to_the_execution_that_triggered_it(string file)
    {
        foreach (var node in Nodes(file).Where(IsHttpRequest))
        {
            var url = Url(node);
            if (!url.Contains("/api/npcs/list")) continue;
            Assert.Contains("executionId=", url);
            Assert.Contains("query.executionId", url);
        }
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void No_workflow_runs_on_its_own_schedule(string file)
    {
        Assert.DoesNotContain(Nodes(file), n => Type(n) == "n8n-nodes-base.scheduleTrigger");
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Pandora_is_reached_through_the_pandora_url_setting(string file)
    {
        foreach (var node in Nodes(file).Where(IsHttpRequest))
        {
            var url = Url(node);
            if (!(url.Contains("pandora", StringComparison.OrdinalIgnoreCase) || url.Contains(":6360") || url.Contains(":8800") || url.Contains("/messages/send"))) continue;
            Assert.Contains("$env.PANDORA_URL", url);
        }
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Every_ghosts_api_call_sends_the_api_key_when_one_is_set(string file)
    {
        foreach (var node in Nodes(file).Where(IsHttpRequest))
        {
            if (!Url(node).Contains("ghosts-api:5000")) continue;
            var header = node.GetProperty("parameters").GetProperty("headerParameters").GetProperty("parameters").EnumerateArray()
                .Single(h => h.GetProperty("name").GetString() == "Authorization");
            Assert.Contains("$env.GHOSTS_API_KEY", header.GetProperty("value").GetString());
            Assert.True(node.GetProperty("parameters").GetProperty("sendHeaders").GetBoolean());
        }
    }

    // ===== The event workflows: one per channel, sent the event's details by POST =====

    public static TheoryData<string, string, string> EventWorkflows() => new()
    {
        { "GHOSTS Send Email.json", "ghosts-send-email", "EmailSent" },
        { "GHOSTS Post Chat Message.json", "ghosts-chat-message", "SocialMediaDirectMessage" },
        { "GHOSTS Post Social Media Event.json", "ghosts-social-post", "SocialMediaPost" },
        { "GHOSTS Drop File.json", "ghosts-drop-file", "FileDropped" }
    };

    [Theory]
    [MemberData(nameof(EventWorkflows))]
    public void An_event_workflow_takes_the_event_by_post_and_records_what_its_npc_did(string file, string path, string activityType)
    {
        var nodes = Nodes(file).ToList();
        var webhook = nodes.Single(n => Type(n) == "n8n-nodes-base.webhook");
        Assert.Equal("POST", webhook.GetProperty("parameters").GetProperty("httpMethod").GetString());
        Assert.Equal(path, webhook.GetProperty("parameters").GetProperty("path").GetString());

        // The webhook runs, in order: the execution's NPCs, a code node that reads the event from the body, ...,
        // and last the NPC's activity.
        var chain = Chain(file, "Webhook").Select(name => nodes.Single(n => Name(n) == name)).ToList();
        Assert.Contains("/api/npcs/list?executionId=", Url(chain[1]));
        Assert.Equal("n8n-nodes-base.code", Type(chain[2]));
        Assert.Contains("$('Webhook').first().json.body", chain[2].GetProperty("parameters").GetProperty("jsCode").GetString());
        var last = chain[^1];
        Assert.Contains("/activity", Url(last));
        Assert.Equal("POST", last.GetProperty("parameters").GetProperty("method").GetString());
        Assert.Equal(activityType, QueryValue(last, "activityType"));
        Assert.Equal(nodes.Count, chain.Count);
    }

    [Fact]
    public void Email_is_recorded_on_the_npc_because_nothing_delivers_it_yet()
    {
        Assert.Equal(["Webhook", "Get execution NPCs", "Pick sender", "Record NPC activity"], Chain("GHOSTS Send Email.json", "Webhook"));
    }

    [Fact]
    public void A_chat_message_is_a_pandora_direct_message_to_each_recipient()
    {
        var send = Nodes("GHOSTS Post Chat Message.json").Single(n => Name(n) == "Send message to Pandora");
        Assert.Equal("={{ $env.PANDORA_URL }}/messages/send", Url(send));
        Assert.Equal(["toUsername", "message", "fromUsername", "theme"], BodyNames(send));
        var pick = Nodes("GHOSTS Post Chat Message.json").Single(n => Name(n) == "Pick sender");
        Assert.Contains("to.map(", pick.GetProperty("parameters").GetProperty("jsCode").GetString());
    }

    [Fact]
    public void A_social_media_post_goes_to_pandora_in_the_channels_theme()
    {
        var post = Nodes("GHOSTS Post Social Media Event.json").Single(n => Name(n) == "Post to Pandora");
        Assert.Equal("={{ $env.PANDORA_URL }}", Url(post));
        Assert.Equal("={{ $json.theme }}", QueryValue(post, "theme"));
        Assert.Equal(["user", "message"], BodyNames(post));
    }

    [Fact]
    public void A_dropped_file_is_uploaded_to_pandora_and_its_link_recorded()
    {
        var nodes = Nodes("GHOSTS Drop File.json").ToList();
        var upload = nodes.Single(n => Name(n) == "Upload file to Pandora");
        Assert.Equal("={{ $env.PANDORA_URL }}/files", Url(upload));
        Assert.Equal("multipart-form-data", upload.GetProperty("parameters").GetProperty("contentType").GetString());
        var part = upload.GetProperty("parameters").GetProperty("bodyParameters").GetProperty("parameters").EnumerateArray().Single();
        Assert.Equal("formBinaryData", part.GetProperty("parameterType").GetString());
        Assert.Equal("data", part.GetProperty("inputDataFieldName").GetString());
        Assert.Contains("binary: { data:", nodes.Single(n => Name(n) == "Make file").GetProperty("parameters").GetProperty("jsCode").GetString());
        Assert.Contains("$json.data", QueryValue(nodes.Single(n => Name(n) == "Record NPC activity"), "detail"));
    }

    /// <summary>The node names reached from <paramref name="start"/> along each node's only main output.</summary>
    private static List<string> Chain(string file, string start)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(WorkflowDir(), file)));
        var connections = doc.RootElement.GetProperty("connections");
        var chain = new List<string> { start };
        while (connections.TryGetProperty(chain[^1], out var c))
        {
            var next = c.GetProperty("main").EnumerateArray().Single().EnumerateArray().Single().GetProperty("node").GetString()!;
            chain.Add(next);
        }
        return chain;
    }

    private static string Name(JsonElement node) => node.GetProperty("name").GetString() ?? "";

    private static string QueryValue(JsonElement node, string name) =>
        node.GetProperty("parameters").GetProperty("queryParameters").GetProperty("parameters").EnumerateArray()
            .Single(q => q.GetProperty("name").GetString() == name).GetProperty("value").GetString() ?? "";

    private static List<string> BodyNames(JsonElement node) =>
        node.GetProperty("parameters").GetProperty("bodyParameters").GetProperty("parameters").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString() ?? "").ToList();

    private static IEnumerable<JsonElement> Nodes(string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(WorkflowDir(), file)));
        return doc.RootElement.GetProperty("nodes").EnumerateArray().Select(n => n.Clone()).ToList();
    }

    private static string Type(JsonElement node) => node.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";

    private static bool IsHttpRequest(JsonElement node) => Type(node) == "n8n-nodes-base.httpRequest";

    private static string Url(JsonElement node) =>
        node.TryGetProperty("parameters", out var p) && p.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";

    private static IEnumerable<string> HeaderNames(JsonElement node)
    {
        if (!node.TryGetProperty("parameters", out var p) || !p.TryGetProperty("headerParameters", out var hp)
            || !hp.TryGetProperty("parameters", out var list)) return [];
        return list.EnumerateArray().Select(h => h.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "").ToList();
    }

    internal static string WorkflowDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "configuration", "n8n-workflows");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("configuration/n8n-workflows not found above the test binaries");
    }
}
