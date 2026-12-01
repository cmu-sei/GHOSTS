// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Ghosts.Api.Tests;

/// <summary>PathBase (/ghosts): everything works under the prefix, open endpoints outside it too, and without it nothing changes.</summary>
[Collection(GhostsApi.Collection)]
public class PathBaseTests
{
    private const string Issuer = "https://keycloak.invalid/realms/test";
    private const string AdminPassword = "correct horse battery";

    private static Dictionary<string, string?> Local(string? pathBase = "/ghosts") => new()
    {
        ["PathBase"] = pathBase,
        ["Authorization:Mode"] = "Local",
        ["Authorization:Local:AdminPassword"] = AdminPassword
    };

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("/", "")]
    [InlineData("ghosts", "/ghosts")]
    [InlineData("/ghosts/", "/ghosts")]
    [InlineData(" /range/ghosts/ ", "/range/ghosts")]
    public void The_path_base_gets_one_leading_slash_and_no_trailing_one(string? value, string expected) =>
        Assert.Equal(expected, PathBase.Normalize(value!));

    [Fact]
    public async Task Sign_in_and_a_protected_call_work_under_the_prefix_and_the_cookie_is_the_prefixes()
    {
        using var api = new GhostsApi(Local());
        var client = api.Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ghosts/api/machines")).StatusCode);
        var signIn = await client.PostAsJsonAsync("/ghosts/api/auth/login", new { username = "admin", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var cookie = Assert.Single(signIn.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ghosts="));
        Assert.Contains("path=/ghosts", cookie);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/ghosts/api/machines")).StatusCode);
        var me = JsonNode.Parse(await client.GetStringAsync("/ghosts/api/me"))!;
        Assert.Equal("admin", (string)me["user"]!);
    }

    [Fact]
    public async Task Return_addresses_get_the_prefix_and_stay_local()
    {
        using var api = new GhostsApi(Local());
        var client = api.Client();
        Assert.Equal("/ghosts/scenarios/3", (await client.GetAsync("/ghosts/api/auth/login?returnUrl=%2Fscenarios%2F3")).Headers.Location!.OriginalString);
        Assert.Equal("/ghosts/", (await client.GetAsync("/ghosts/api/auth/login?returnUrl=https%3A%2F%2Fevil.example%2F")).Headers.Location!.OriginalString);
        Assert.Equal("/ghosts/", (await client.PostAsync("/ghosts/api/auth/logout", null)).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Keycloaks_redirect_uri_is_under_the_prefix()
    {
        using var api = new GhostsApi(new() { ["PathBase"] = "ghosts/", ["Authorization:Mode"] = "Keycloak", ["Authorization:Authority"] = Issuer },
            services => services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme,
                o => o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                    new OpenIdConnectConfiguration { Issuer = Issuer, AuthorizationEndpoint = $"{Issuer}/protocol/openid-connect/auth" })));
        var response = await api.Client().GetAsync("/ghosts/api/auth/login?returnUrl=%2Fscenarios");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(Uri.EscapeDataString("http://localhost/ghosts/api/auth/callback"), response.Headers.Location!.ToString());
    }

    [Theory]
    [InlineData("/ghosts/clientHub/negotiate?negotiateVersion=1")]
    [InlineData("/ghosts/api/clientHub/negotiate?negotiateVersion=1")]
    [InlineData("/clientHub/negotiate?negotiateVersion=1")]
    public async Task The_client_hub_negotiates_under_the_prefix_and_outside_it(string path)
    {
        using var api = new GhostsApi(Local());
        Assert.Equal(HttpStatusCode.OK, (await api.Client().PostAsync(path, null)).StatusCode);
    }

    [Fact]
    public async Task The_ui_hubs_negotiate_under_the_prefix_once_signed_in()
    {
        using var api = new GhostsApi(Local());
        var client = api.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/ghosts/api/hubs/activities/negotiate?negotiateVersion=1", null)).StatusCode);
        await client.PostAsJsonAsync("/ghosts/api/auth/login", new { username = "admin", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/ghosts/api/hubs/activities/negotiate?negotiateVersion=1", null)).StatusCode);
    }

    [Theory]
    [InlineData("/ghosts/server")]
    [InlineData("/server")]
    [InlineData("/ghosts/api/me")]
    public async Task Open_endpoints_answer_under_the_prefix_and_outside_it(string path)
    {
        using var api = new GhostsApi(Local());
        Assert.Equal(HttpStatusCode.OK, (await api.Client().GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Swagger_is_under_the_prefix_and_its_server_is_the_prefix()
    {
        using var api = new GhostsApi(Local());
        var client = api.Client();
        var document = JsonNode.Parse(await client.GetStringAsync("/ghosts/swagger/v9/swagger.json"))!;
        Assert.Equal("/ghosts", (string)document["servers"]![0]!["url"]!);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/ghosts/swagger/index.html")).StatusCode);
        Assert.Contains("\"v9/swagger.json\"", await client.GetStringAsync("/ghosts/swagger/index.js"));
    }

    [Fact]
    public async Task Without_a_path_base_nothing_moves()
    {
        using var api = new GhostsApi(Local(null));
        var client = api.Client();
        var signIn = await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = AdminPassword });
        Assert.Contains("path=/;", Assert.Single(signIn.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ghosts=")));
        Assert.Equal("/scenarios/3", (await client.GetAsync("/api/auth/login?returnUrl=%2Fscenarios%2F3")).Headers.Location!.OriginalString);
        Assert.Null(JsonNode.Parse(await client.GetStringAsync("/swagger/v9/swagger.json"))!["servers"]);
    }
}
