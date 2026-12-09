// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Text.Json.Nodes;

namespace Ghosts.Api.Tests;

[Collection(GhostsApi.Collection)]
public class AppsTests
{
    [Fact]
    public async Task Lists_the_Ranger_apps_without_links_by_default()
    {
        using var api = new GhostsApi([]);
        var apps = JsonNode.Parse(await api.Client().GetStringAsync("/api/apps"))!.AsArray();

        Assert.Equal(["mission-control", "grayspace", "chronicle", "ghosts"], apps.Select(a => (string?)a!["id"]));
        Assert.All(apps, a => Assert.Null(a!["url"]));
    }

    [Fact]
    public async Task Gives_an_app_the_link_its_setting_has()
    {
        using var api = new GhostsApi(new() { ["Apps:0:Url"] = "http://localhost:4330/" });
        var apps = JsonNode.Parse(await api.Client().GetStringAsync("/api/apps"))!.AsArray();

        Assert.Equal("Mission Control", (string?)apps[0]!["name"]);
        Assert.Equal("http://localhost:4330/", (string?)apps[0]!["url"]);
        Assert.Null(apps[2]!["url"]);
    }
}
