// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Ghosts.Api.Tests;

/// <summary>
/// Authorization:Mode (None, Local, Keycloak), API keys and the endpoints that stay open, against the API as it
/// starts for real, in-process, on an in-memory database and without its background services. One class, so the
/// hosts start one at a time.
/// </summary>
[Collection(GhostsApi.Collection)]
public class AuthenticationTests
{
    private const string Issuer = "https://keycloak.invalid/realms/test";
    private static readonly SymmetricSecurityKey Key = new(Encoding.UTF8.GetBytes("a-test-signing-key-that-is-long-enough-for-hs256"));
    private const string AdminPassword = "correct horse battery";
    private const string PandoraKey = "pandora-key-0123456789";
    private const string McpKey = "mcp-key-0123456789";

    private static readonly Dictionary<string, string?> Local = new()
    {
        ["Authorization:Mode"] = "Local",
        ["Authorization:Local:AdminPassword"] = AdminPassword,
        ["Authorization:Local:MaxFailedSignIns"] = "3",
        ["Authorization:ApiKeys:0:Name"] = "pandora",
        ["Authorization:ApiKeys:0:Key"] = PandoraKey,
        ["Authorization:ApiKeys:0:Roles:0"] = "integration",
        // A key left blank in configuration must never match
        ["Authorization:ApiKeys:1:Name"] = "blank",
        ["Authorization:ApiKeys:1:Key"] = "",
        ["Authorization:ApiKeys:1:Roles:0"] = "Administrator",
        ["Authorization:ApiKeys:2:Name"] = "mcp",
        ["Authorization:ApiKeys:2:Key"] = McpKey,
        ["Authorization:ApiKeys:2:Roles:0"] = "Content Developer"
    };

    private static readonly Dictionary<string, string?> Keycloak = new()
    {
        ["Authorization:Mode"] = "Keycloak",
        ["Authorization:Authority"] = Issuer,
        ["Authorization:ApiKeys:0:Name"] = "pandora",
        ["Authorization:ApiKeys:0:Key"] = PandoraKey,
        ["Authorization:ApiKeys:0:Roles:0"] = "Integration"
    };

    /// <summary>The calls NPC clients, the footer, the simulator and Swagger make, none with credentials.</summary>
    public static TheoryData<string, string> OpenEndpoints() => new()
    {
        { "GET", "/api/clientid" },
        { "POST", "/api/clientresults" },
        { "POST", "/api/clientresults/secure" },
        { "POST", "/api/clientsurvey" },
        { "POST", "/api/clientsurvey/secure" },
        { "POST", "/api/clienttimeline" },
        { "GET", "/api/clientupdates" },
        { "POST", "/clientHub/negotiate?negotiateVersion=1" },
        { "POST", "/api/clientHub/negotiate?negotiateVersion=1" },
        { "GET", "/server" },
        { "GET", "/stubs/grayspace/api/v1/base" },
        { "GET", "/swagger/v9/swagger.json" },
        { "GET", "/swagger/index.html" },
        { "GET", "/api/me" },
        { "GET", "/api/apps" },
        { "GET", "/api/auth/login?returnUrl=%2F" }
    };

    [Theory]
    [MemberData(nameof(OpenEndpoints))]
    public async Task Open_endpoints_answer_without_credentials_in_Local_mode(string method, string path)
    {
        using var api = new GhostsApi(Local);
        await AssertOpen(api, method, path);
    }

    [Theory]
    [MemberData(nameof(OpenEndpoints))]
    public async Task Open_endpoints_answer_without_credentials_in_Keycloak_mode(string method, string path)
    {
        // Keycloak's sign-in redirect needs its discovery document, which there is no Keycloak to serve
        if (path.StartsWith("/api/auth/login")) return;
        using var api = new GhostsApi(Keycloak);
        await AssertOpen(api, method, path);
    }

    private static readonly (string, string)[] ClientHeaders =
    [
        ("ghosts-name", "workstation1"), ("ghosts-fqdn", "workstation1.corp.local"), ("ghosts-host", "workstation1"),
        ("ghosts-domain", "corp.local"), ("ghosts-resolvedhost", "workstation1"), ("ghosts-ip", "10.0.0.5"),
        ("ghosts-user", "DavidLightman"), ("ghosts-version", "8.0.0")
    ];

    private static async Task AssertOpen(GhostsApi api, string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST" ? new StringContent("{}", Encoding.UTF8, "application/json") : null
        };
        // What an NPC client sends: who it is, and no credentials
        foreach (var (name, value) in ClientHeaders)
            request.Headers.Add(name, value);
        var response = await api.Client().SendAsync(request);
        // The client endpoints answer 401 themselves, with a reason, for a machine they don't know; the sign-in's 401 is bare
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            Assert.False(string.IsNullOrEmpty(await response.Content.ReadAsStringAsync()), $"{method} {path} asked for credentials");
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True((int)response.StatusCode < 500, $"{method} {path} answered {(int)response.StatusCode}");
        if (path is "/server" or "/swagger/v9/swagger.json" || path.Contains("negotiate"))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Local", "GET", "/api/savedtimelines")]
    [InlineData("Local", "GET", "/api/machines")]
    [InlineData("Local", "POST", "/hubs/activities/negotiate?negotiateVersion=1")]
    [InlineData("Local", "POST", "/api/hubs/execution/negotiate?negotiateVersion=1")]
    [InlineData("Local", "POST", "/api/auth/password")]
    [InlineData("Keycloak", "GET", "/api/savedtimelines")]
    [InlineData("Keycloak", "GET", "/api/scenarios")]
    [InlineData("Keycloak", "POST", "/api/hubs/execution/negotiate?negotiateVersion=1")]
    public async Task Protected_endpoints_refuse_a_caller_without_credentials(string mode, string method, string path)
    {
        using var api = new GhostsApi(mode == "Local" ? Local : Keycloak);
        var response = await api.Client().SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST" ? new StringContent("{}", Encoding.UTF8, "application/json") : null
        });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Without_credentials_me_says_nobody_is_signed_in()
    {
        using var api = new GhostsApi(Local);
        var me = await Me(api.Client());
        Assert.Equal("Local", (string)me["mode"]!);
        Assert.False((bool)me["signedIn"]!);
        Assert.Null(me["user"]?.GetValue<string>());
        Assert.Empty(me["roles"]!.AsArray());
        Assert.Empty(me["permissions"]!.AsArray());
    }

    [Fact]
    public async Task None_mode_is_the_default_and_every_caller_is_the_administrator()
    {
        using var api = new GhostsApi([]);
        var client = api.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/savedtimelines")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/hubs/activities/negotiate?negotiateVersion=1", null)).StatusCode);

        var me = await Me(client);
        Assert.Equal("None", (string)me["mode"]!);
        Assert.Equal("admin", (string)me["user"]!);
        Assert.Equal(["Administrator"], me["roles"]!.AsArray().Select(r => (string)r!));
    }

    [Fact]
    public async Task None_mode_names_the_user_from_the_proxys_header_or_DefaultUser()
    {
        using var api = new GhostsApi(new() { ["Authorization:DefaultUser"] = "operator" });
        Assert.Equal("operator", (string)(await Me(api.Client()))["user"]!);

        var client = api.Client();
        client.DefaultRequestHeaders.Add("X-Forwarded-User", "alice");
        var me = await Me(client);
        Assert.Equal("alice", (string)me["user"]!);
        Assert.Equal(["Administrator"], me["roles"]!.AsArray().Select(r => (string)r!));
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Keycloak")]
    public async Task The_proxys_header_names_nobody_outside_None_mode(string mode)
    {
        using var api = new GhostsApi(mode == "Local" ? Local : Keycloak);
        var client = api.Client();
        client.DefaultRequestHeaders.Add("X-Forwarded-User", "admin");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/savedtimelines")).StatusCode);
        Assert.False((bool)(await Me(client))["signedIn"]!);
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Keycloak")]
    public async Task An_api_key_is_its_name_with_its_roles(string mode)
    {
        using var api = new GhostsApi(mode == "Local" ? Local : Keycloak);
        var client = api.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", PandoraKey);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/npcs/list")).StatusCode);
        var me = await Me(client);
        Assert.Equal("pandora", (string)me["user"]!);
        Assert.Equal(["Integration"], me["roles"]!.AsArray().Select(r => (string)r!));
    }

    [Theory]
    [InlineData("Bearer wrong-key")]
    [InlineData("Bearer pandora-key-012345678")]
    [InlineData("Bearer ")]
    [InlineData("Basic cGFuZG9yYTpwYW5kb3Jh")]
    public async Task A_wrong_or_empty_api_key_is_refused(string header)
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", header);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/savedtimelines")).StatusCode);
        Assert.False((bool)(await Me(client))["signedIn"]!);
    }

    [Fact]
    public async Task A_keycloak_token_names_the_user_and_carries_their_ghosts_roles_in_any_case()
    {
        using var api = new GhostsApi(Keycloak, TrustTestKey);
        var client = api.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Token("ghosts", "contentdev", DateTime.UtcNow.AddMinutes(5), "content developer", "offline_access"));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/savedtimelines")).StatusCode);
        var me = await Me(client);
        Assert.Equal("contentdev", (string)me["user"]!);
        // Keycloak's built-in roles (offline_access, default-roles-*) are dropped
        Assert.Equal(["Content Developer"], me["roles"]!.AsArray().Select(r => (string)r!));
    }

    [Fact]
    public async Task A_bad_keycloak_token_never_yields_the_administrator()
    {
        using var api = new GhostsApi(Keycloak, TrustTestKey);
        var forged = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "ghosts",
            Subject = new ClaimsIdentity([new Claim("preferred_username", "admin"), new Claim("realm_access", "{\"roles\":[\"Administrator\"]}", JsonClaimValueTypes.Json)]),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes("some-other-key-that-is-long-enough-for-hs256")), SecurityAlgorithms.HmacSha256)
        });

        foreach (var token in new[]
                 {
                     forged,
                     Token("ghosts", "admin", DateTime.UtcNow.AddMinutes(-10), "Administrator"), // expired
                     Token("chronicle", "admin", DateTime.UtcNow.AddMinutes(5), "Administrator"), // someone else's audience
                     "eyJhbGciOiJub25lIn0.eyJzdWIiOiJhZG1pbiJ9.x"
                 })
        {
            var client = api.Client();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/savedtimelines")).StatusCode);
            var me = await Me(client);
            Assert.False((bool)me["signedIn"]!);
            Assert.Empty(me["roles"]!.AsArray());
        }
    }

    [Fact]
    public async Task An_unreachable_keycloak_refuses_the_caller()
    {
        using var api = new GhostsApi(new()
        {
            ["Authorization:Mode"] = "Keycloak",
            ["Authorization:Authority"] = "http://127.0.0.1:9/realms/unreachable",
            ["Authorization:RequireHttpsMetadata"] = "false"
        });
        var client = api.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Token("ghosts", "admin", DateTime.UtcNow.AddMinutes(5), "Administrator"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/savedtimelines")).StatusCode);
        Assert.False((bool)(await Me(client))["signedIn"]!);
    }

    [Fact]
    public async Task Keycloak_sign_in_goes_to_keycloak_with_pkce_and_comes_back_to_the_callback()
    {
        using var api = new GhostsApi(Keycloak, services => services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme,
            o => o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                new OpenIdConnectConfiguration { Issuer = Issuer, AuthorizationEndpoint = $"{Issuer}/protocol/openid-connect/auth" })));
        var response = await api.Client().GetAsync("/api/auth/login?returnUrl=%2Fscenarios");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith($"{Issuer}/protocol/openid-connect/auth", location);
        Assert.Contains("client_id=ghosts.ui", location);
        Assert.Contains("code_challenge=", location);
        Assert.Contains(Uri.EscapeDataString("/api/auth/callback"), location);
    }

    [Fact]
    public async Task Swagger_signs_in_with_keycloak_as_the_apis_own_client()
    {
        using var api = new GhostsApi(Keycloak);
        var client = api.Client();
        var document = JsonNode.Parse(await client.GetStringAsync("/swagger/v9/swagger.json"))!;
        var flow = document["components"]!["securitySchemes"]!["keycloak"]!["flows"]!["authorizationCode"]!;
        Assert.Equal($"{Issuer}/protocol/openid-connect/auth", (string)flow["authorizationUrl"]!);
        Assert.Contains("ghosts.api", await client.GetStringAsync("/swagger/index.js"));
    }

    [Theory]
    [InlineData("Banana", "Authorization:Mode")]
    [InlineData("Keycloak", "Authorization:Authority")]
    [InlineData("Local", "Authorization:Local:AdminPassword")]
    public void A_misconfigured_mode_stops_at_startup(string mode, string named)
    {
        using var api = new GhostsApi(new() { ["Authorization:Mode"] = mode });
        var error = Assert.ThrowsAny<Exception>(() => api.Client());
        while (error is not InvalidOperationException && error.InnerException != null) error = error.InnerException;
        Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(named, error.Message);
    }

    [Fact]
    public async Task Local_sign_in_issues_the_session_and_sign_out_ends_it()
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();

        var signIn = await client.PostAsJsonAsync("/api/auth/login", new { username = "ADMIN", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Contains(signIn.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ghosts=") && c.Contains("httponly") && c.Contains("samesite=lax"));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/savedtimelines")).StatusCode);
        var me = await Me(client);
        Assert.True((bool)me["signedIn"]!);
        Assert.Equal("admin", (string)me["user"]!);
        Assert.Equal(["Administrator"], me["roles"]!.AsArray().Select(r => (string)r!));

        var signOut = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        Assert.False((bool)(await Me(client))["signedIn"]!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/savedtimelines")).StatusCode);
    }

    [Fact]
    public async Task A_failed_local_sign_in_looks_the_same_for_a_wrong_password_and_an_unknown_user()
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();
        var wrong = await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = "nope" });
        var unknown = await client.PostAsJsonAsync("/api/auth/login", new { username = "nobody", password = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        string Said(string body) { var problem = JsonNode.Parse(body)!; return $"{problem["title"]}: {problem["detail"]}"; }
        Assert.Equal(Said(await wrong.Content.ReadAsStringAsync()), Said(await unknown.Content.ReadAsStringAsync()));
        Assert.False((bool)(await Me(client))["signedIn"]!);
    }

    [Fact]
    public async Task Repeated_failures_lock_the_user_out_even_with_the_right_password()
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = "nope" })).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = AdminPassword })).StatusCode);

        using var scope = api.Services.CreateScope();
        var admin = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync();
        Assert.True(admin.LockedUntil > DateTime.UtcNow.AddMinutes(14));
    }

    [Fact]
    public async Task A_disabled_user_cannot_sign_in()
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();
        using (var scope = api.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = new AppUser { Id = Guid.NewGuid(), Username = "lee", Roles = "Range Operator", Disabled = true, CreatedAt = DateTime.UtcNow };
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, "lee's password");
            context.Users.Add(user);
            await context.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "lee", password = "lee's password" })).StatusCode);
    }

    [Fact]
    public async Task A_local_user_changes_their_own_password()
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();
        await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = AdminPassword });

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = "nope", newPassword = "a new password" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/api/auth/password", new { currentPassword = AdminPassword, newPassword = "a new password" })).StatusCode);

        var fresh = api.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = AdminPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fresh.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = "a new password" })).StatusCode);
    }

    [Fact]
    public async Task Another_sites_page_cant_write_with_the_session_but_an_api_key_can()
    {
        using var api = new GhostsApi(Local);
        var client = api.Client();
        await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = AdminPassword });

        HttpRequestMessage Write(string site)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/savedtimelines") { Content = JsonContent.Create(new { name = "t", timeLineHandlers = Array.Empty<object>() }) };
            request.Headers.Add("Sec-Fetch-Site", site);
            return request;
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Write("cross-site"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Write("same-site"))).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await client.SendAsync(Write("same-origin"))).StatusCode);

        var app = api.Client();
        app.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", McpKey);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await app.SendAsync(Write("cross-site"))).StatusCode);
    }

    [Fact]
    public async Task The_first_administrator_is_created_once_and_the_configured_password_is_then_ignored()
    {
        using var api = new GhostsApi(Local);
        api.Client();
        using var scope = api.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<LocalUsers>();
        await users.EnsureAdminAsync();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var admin = await context.Users.SingleAsync();
        Assert.Equal("admin", admin.Username);
        Assert.Equal("Administrator", admin.Roles);
        Assert.DoesNotContain(AdminPassword, admin.PasswordHash);
    }

    [Theory]
    [InlineData("/scenarios/1?tab=a", "/scenarios/1?tab=a")]
    [InlineData(null, "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example/", "/")]
    public void Sign_in_only_returns_to_this_site(string? returnUrl, string expected) =>
        Assert.Equal(expected, Login.LocalPath(returnUrl!));

    private static async Task<JsonNode> Me(HttpClient client)
    {
        var response = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private static string Token(string audience, string user, DateTime expires, params string[] roles) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Subject = new ClaimsIdentity([
                new Claim("preferred_username", user),
                new Claim("realm_access", new JsonObject { ["roles"] = new JsonArray(roles.Select(r => (JsonNode)r).ToArray()) }.ToJsonString(), JsonClaimValueTypes.Json)
            ]),
            NotBefore = expires.AddMinutes(-30),
            IssuedAt = expires.AddMinutes(-30),
            Expires = expires,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)
        });

    /// <summary>Bearer tokens checked for real, against a test key in place of Keycloak's.</summary>
    private static void TrustTestKey(IServiceCollection services) =>
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            o.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
            o.TokenValidationParameters.ValidIssuer = Issuer;
            o.TokenValidationParameters.IssuerSigningKey = Key;
        });
}
