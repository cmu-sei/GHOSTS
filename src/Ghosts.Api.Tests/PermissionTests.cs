// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace Ghosts.Api.Tests;

/// <summary>
/// Permissions, memberships, the users page and the hubs, against the API as it starts for real. Callers are API keys,
/// one per role and one per membership role, so every check goes through the same pipeline a request does.
/// </summary>
[Collection(GhostsApi.Collection)]
public class PermissionTests
{
    private const string AdminPassword = "correct horse battery";

    /// <summary>Key name → roles. The key itself is "key-" + its name.</summary>
    private static readonly Dictionary<string, string[]> Keys = new()
    {
        ["admin"] = [Roles.Administrator],
        ["ro"] = [Roles.RangeOperator],
        ["cd"] = [Roles.ContentDeveloper],
        ["cd2"] = [Roles.ContentDeveloper],
        ["int"] = [Roles.Integration],
        ["none"] = [],
        ["owner"] = [],
        ["editor"] = [],
        ["deployer"] = [],
        ["participant"] = [],
        ["outsider"] = []
    };

    private static Dictionary<string, string?> Settings(string mode = "Local")
    {
        var settings = new Dictionary<string, string?>
        {
            ["Authorization:Mode"] = mode,
            ["Authorization:Local:AdminPassword"] = AdminPassword
        };
        var i = 0;
        foreach (var (name, roles) in Keys)
        {
            settings[$"Authorization:ApiKeys:{i}:Name"] = name;
            settings[$"Authorization:ApiKeys:{i}:Key"] = $"key-{name}";
            for (var r = 0; r < roles.Length; r++)
                settings[$"Authorization:ApiKeys:{i}:Roles:{r}"] = roles[r];
            i++;
        }
        return settings;
    }

    private static HttpClient As(GhostsApi api, string key)
    {
        var client = api.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", $"key-{key}");
        return client;
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string path) =>
        client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method is "POST" or "PUT" ? new StringContent("{}", Encoding.UTF8, "application/json") : null
        });

    private static bool Refused(HttpStatusCode status) => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    // ===== Every protected action names what it needs =====

    [Fact]
    public void Every_action_names_its_permission_or_says_it_is_open()
    {
        var missing = typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Where(m => !Declares(t, m))
                .Select(m => $"{t.Name}.{m.Name}"))
            .ToList();
        Assert.Empty(missing);
    }

    private static bool Declares(Type controller, MethodInfo action) =>
        new MemberInfo[] { controller, action }.Any(member =>
            member.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()
            || member.GetCustomAttributes<PermissionAttribute>(true).Any()
            || member.GetCustomAttributes<SignedInAttribute>(true).Any())
        || action.GetCustomAttributes<ScenarioAccessAttribute>().Any()
        || action.GetCustomAttributes<ExecutionAccessAttribute>().Any();

    // ===== One allowed and one refused caller per permission row =====

    public static TheoryData<string, string, string, string> PermissionRows() => new()
    {
        // Machines and groups: read Range Operator and Content Developer, write Range Operator
        { "GET", "/api/machines", "cd", "int" },
        { "GET", "/api/machinegroups", "ro", "none" },
        { "POST", "/api/machines", "ro", "cd" },
        { "POST", "/api/machineupdates", "ro", "cd" },
        { "GET", "/api/trackables", "cd", "int" },
        { "GET", "/api/surveys/surveys/00000000-0000-0000-0000-000000000000", "ro", "int" },
        // Timelines sent to machines
        { "GET", "/api/timelines/00000000-0000-0000-0000-000000000000", "cd", "int" },
        { "POST", "/api/timelines", "ro", "cd" },
        // Saved timelines: write Content Developer
        { "GET", "/api/savedtimelines", "ro", "int" },
        { "POST", "/api/savedtimelines", "cd", "ro" },
        // Webhooks: Administrator
        { "GET", "/api/webhooks", "admin", "ro" },
        // NPCs: read Range Operator, Content Developer (and Integration's subset); write Content Developer
        { "GET", "/api/npcs", "ro", "int" },
        { "GET", "/api/npcs/list", "int", "none" },
        { "GET", "/api/npcs/lookup?username=x", "int", "none" },
        { "GET", "/api/npcs/00000000-0000-0000-0000-000000000000/beliefs", "int", "none" },
        { "POST", "/api/npcs/00000000-0000-0000-0000-000000000000/activity?activityType=x&detail=y", "int", "ro" },
        { "POST", "/api/npcs", "cd", "int" },
        { "DELETE", "/api/npcs/00000000-0000-0000-0000-000000000000", "cd", "int" },
        { "POST", "/api/npcsgenerate/one", "cd", "ro" },
        { "GET", "/api/social", "cd", "int" },
        { "GET", "/api/npcchat/config", "ro", "int" },
        // ATT&CK: any signed-in user reads, Administrator imports
        { "GET", "/api/attack/index/techniques?q=phish", "none", "" },
        { "POST", "/api/attack/import", "admin", "cd" },
        // Objectives and hypotheses: Content Developer
        { "GET", "/api/objectives", "cd", "ro" },
        { "POST", "/api/hypotheses", "cd", "ro" },
        // Scenarios: create, validate and import are Content Developer
        { "POST", "/api/scenarios", "cd", "ro" },
        { "POST", "/api/scenarios/validate", "cd", "int" },
        // AI authoring: Content Developer
        { "GET", "/api/scenario-authoring/models", "cd", "ro" },
        // n8n animations: Range Operator
        { "GET", "/api/animations/jobs", "ro", "cd" },
        { "GET", "/api/animations/workflows/catalog", "ro", "cd" },
        { "GET", "/api/animations/workflows/drafts", "ro", "cd" },
        { "GET", "/api/animations/workflows/drafts/00000000-0000-0000-0000-000000000001", "ro", "cd" },
        { "POST", "/api/animations/workflows/drafts/00000000-0000-0000-0000-000000000001/approve", "ro", "cd" },
        { "POST", "/api/animations/workflows/drafts/00000000-0000-0000-0000-000000000001/reject", "ro", "cd" },
        // Execution map features not tied to an execution in the route: Range Operator
        { "DELETE", "/api/executionmap/features/1", "ro", "cd" },
        // Users: Administrator
        { "GET", "/api/users", "admin", "cd" }
    };

    [Theory]
    [MemberData(nameof(PermissionRows))]
    public async Task Each_permission_has_an_allowed_and_a_refused_caller(string method, string path, string allowed, string refused)
    {
        using var api = new GhostsApi(Settings());
        var yes = await Send(As(api, allowed), method, path);
        Assert.False(Refused(yes.StatusCode), $"{allowed} was refused {method} {path}: {(int)yes.StatusCode}");

        var no = await Send(refused.Length == 0 ? api.Client() : As(api, refused), method, path);
        Assert.Equal(refused.Length == 0 ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, no.StatusCode);
    }

    [Fact]
    public async Task Me_lists_the_permissions_each_role_gives()
    {
        using var api = new GhostsApi(Settings());
        async Task<string[]> Of(string key) =>
            JsonNode.Parse(await As(api, key).GetStringAsync("/api/me"))!["permissions"]!.AsArray().Select(p => (string)p!).ToArray();

        Assert.Equal(Enum.GetNames<Permission>().Order(), (await Of("admin")).Order());
        Assert.Equal(["ReadNpcRecords", "RecordNpcActivity", "ViewAttack"], (await Of("int")).Order());
        Assert.Equal(["ViewAttack"], await Of("none"));
        Assert.Contains("ManageMachines", await Of("ro"));
        Assert.DoesNotContain("ManageMachines", await Of("cd"));
        Assert.Contains("CreateScenarios", await Of("cd"));
    }

    [Fact]
    public async Task None_mode_callers_hold_every_permission()
    {
        using var api = new GhostsApi([]);
        var me = JsonNode.Parse(await api.Client().GetStringAsync("/api/me"))!;
        Assert.Equal(Enum.GetNames<Permission>().Length, me["permissions"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.OK, (await api.Client().GetAsync("/api/webhooks")).StatusCode);
    }

    // ===== Memberships =====

    /// <summary>Scenario 1, a draft, with one member per role, and its execution 1. Scenario 2, published, has only "owner".</summary>
    private static async Task<GhostsApi> WithScenarios()
    {
        var api = new GhostsApi(Settings());
        await using (var db = api.Db())
        {
            db.Scenarios.AddRange(
                new Scenario { Id = 1, Name = "Draft", Author = "owner", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new Scenario { Id = 2, Name = "Published", Author = "owner", PublishedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            db.ScenarioMemberships.AddRange(
                new ScenarioMembership { ScenarioId = 1, Username = "owner", Role = MembershipRoles.Owner },
                new ScenarioMembership { ScenarioId = 1, Username = "Editor", Role = MembershipRoles.Editor },
                new ScenarioMembership { ScenarioId = 1, Username = "deployer", Role = MembershipRoles.Deployer },
                new ScenarioMembership { ScenarioId = 1, Username = "participant", Role = MembershipRoles.Participant },
                new ScenarioMembership { ScenarioId = 2, Username = "owner", Role = MembershipRoles.Owner });
            db.Executions.Add(new Execution { Id = 1, ScenarioId = 1, Name = "Run 1", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        return api;
    }

    public static TheoryData<string, string, string, HttpStatusCode?> MembershipRows() => new()
    {
        // View: any member and Range Operators; a draft is "not found" to everyone else
        { "GET", "/api/scenarios/1", "participant", null },
        { "GET", "/api/scenarios/1", "ro", null },
        { "GET", "/api/scenarios/1", "outsider", HttpStatusCode.NotFound },
        { "GET", "/api/scenarios/1", "cd", HttpStatusCode.NotFound },
        { "GET", "/api/scenarios/2", "cd", null },
        { "GET", "/api/scenarios/1/builder/sources", "deployer", null },
        // Edit: Owner and Editor
        { "PUT", "/api/scenarios/1", "editor", null },
        { "PUT", "/api/scenarios/1", "owner", null },
        { "PUT", "/api/scenarios/1", "deployer", HttpStatusCode.Forbidden },
        { "PUT", "/api/scenarios/1", "participant", HttpStatusCode.Forbidden },
        { "PUT", "/api/scenarios/1", "ro", HttpStatusCode.Forbidden },
        { "POST", "/api/scenarios/1/builder/sources/text", "editor", null },
        { "POST", "/api/scenarios/1/builder/sources/text", "participant", HttpStatusCode.Forbidden },
        // Publish, delete, members: Owner
        { "POST", "/api/scenarios/1/publish", "owner", null },
        { "POST", "/api/scenarios/1/publish", "editor", HttpStatusCode.Forbidden },
        { "DELETE", "/api/scenarios/1", "editor", HttpStatusCode.Forbidden },
        { "GET", "/api/scenarios/1/members", "owner", null },
        { "GET", "/api/scenarios/1/members", "editor", HttpStatusCode.Forbidden },
        { "GET", "/api/scenarios/1/members", "admin", null },
        // Executions: seen by members and Range Operators
        { "GET", "/api/executions/1", "participant", null },
        { "GET", "/api/executions/1", "ro", null },
        { "GET", "/api/executions/1", "outsider", HttpStatusCode.NotFound },
        { "GET", "/api/executions/1/state", "editor", null },
        // Run: Owner, Deployer and Range Operators (on a scenario they aren't a member of)
        { "POST", "/api/executions/1/pause", "deployer", null },
        { "POST", "/api/executions/1/pause", "ro", null },
        { "POST", "/api/executions/1/pause", "editor", HttpStatusCode.Forbidden },
        { "POST", "/api/executions/1/pause", "participant", HttpStatusCode.Forbidden },
        { "POST", "/api/executions/1/terrain", "participant", HttpStatusCode.Forbidden },
        { "POST", "/api/executions/1/npcs/autobind", "deployer", null },
        // Take part: any member
        { "POST", "/api/executions/1/timeline-items/1/response", "participant", null },
        { "POST", "/api/executions/1/timeline-items/1/decision", "editor", null },
        { "POST", "/api/executions/1/timeline-items/1/response", "ro", HttpStatusCode.Forbidden },
        { "POST", "/api/executions/1/timeline-items/1/response", "outsider", HttpStatusCode.NotFound }
    };

    [Theory]
    [MemberData(nameof(MembershipRows))]
    public async Task Each_membership_role_passes_its_checks_and_fails_the_others(string method, string path, string caller, HttpStatusCode? refusal)
    {
        using var api = await WithScenarios();
        var response = await Send(As(api, caller), method, path);
        if (refusal == null)
            Assert.False(Refused(response.StatusCode) || response.StatusCode == HttpStatusCode.NotFound && path.EndsWith("/1"),
                $"{caller} was refused {method} {path}: {(int)response.StatusCode}");
        else
            Assert.Equal(refusal, response.StatusCode);
    }

    [Theory]
    [InlineData("deployer", false)]
    [InlineData("ro", false)]
    [InlineData("editor", true)]
    [InlineData("outsider", true)]
    public async Task Creating_an_execution_needs_the_run_right_on_its_scenario(string caller, bool refused)
    {
        using var api = await WithScenarios();
        var response = await As(api, caller).PostAsJsonAsync("/api/executions", new { scenarioId = 1, name = "Run 2" });
        Assert.Equal(refused, response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("outsider", new string[0])]
    [InlineData("participant", new[] { "Draft" })]
    [InlineData("owner", new[] { "Draft", "Published" })]
    [InlineData("cd", new[] { "Published" })]
    [InlineData("ro", new[] { "Draft", "Published" })]
    [InlineData("admin", new[] { "Draft", "Published" })]
    public async Task The_scenario_list_shows_what_the_caller_may_see(string caller, string[] expected)
    {
        using var api = await WithScenarios();
        var list = JsonNode.Parse(await As(api, caller).GetStringAsync("/api/scenarios"))!.AsArray();
        Assert.Equal(expected, list.Select(s => (string)s!["name"]!).Order());
    }

    [Fact]
    public async Task Scenarios_carry_the_callers_membership_and_rights()
    {
        using var api = await WithScenarios();
        var asEditor = JsonNode.Parse(await As(api, "editor").GetStringAsync("/api/scenarios/1"))!;
        Assert.Equal("Editor", (string)asEditor["membership"]!);
        Assert.Equal(["view", "edit", "viewExecutions", "takePart"], asEditor["rights"]!.AsArray().Select(r => (string)r!));
    }

    [Theory]
    [InlineData("participant", new[] { "view", "viewExecutions", "takePart" })]
    [InlineData("deployer", new[] { "view", "viewExecutions", "run", "takePart" })]
    [InlineData("ro", new[] { "view", "viewExecutions", "run" })]
    public async Task Executions_carry_the_callers_rights(string caller, string[] expected)
    {
        using var api = await WithScenarios();
        var one = JsonNode.Parse(await As(api, caller).GetStringAsync("/api/executions/1"))!;
        Assert.Equal(expected, one["rights"]!.AsArray().Select(r => (string)r!));
        var listed = JsonNode.Parse(await As(api, caller).GetStringAsync("/api/executions"))!.AsArray().Single()!;
        Assert.Equal(expected, listed["rights"]!.AsArray().Select(r => (string)r!));
    }

    [Theory]
    [InlineData("outsider", 0)]
    [InlineData("participant", 1)]
    [InlineData("cd", 0)]
    [InlineData("ro", 1)]
    public async Task The_execution_list_shows_the_executions_of_scenarios_the_caller_may_see(string caller, int count)
    {
        using var api = await WithScenarios();
        Assert.Equal(count, JsonNode.Parse(await As(api, caller).GetStringAsync("/api/executions"))!.AsArray().Count);
    }

    [Fact]
    public async Task Owners_manage_members_and_a_scenario_keeps_an_owner()
    {
        using var api = await WithScenarios();
        var owner = As(api, "owner");

        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync("/api/scenarios/1/members/outsider", new { role = "participant" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(api, "outsider").GetAsync("/api/scenarios/1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync("/api/scenarios/1/members/outsider", new { role = "Boss" })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await owner.PutAsJsonAsync("/api/scenarios/1/members/owner", new { role = "Editor" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.DeleteAsync("/api/scenarios/1/members/owner")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync("/api/scenarios/1/members/editor", new { role = "Owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/scenarios/1/members/owner")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/scenarios/1")).StatusCode);

        var members = JsonNode.Parse(await As(api, "editor").GetStringAsync("/api/scenarios/1/members"))!.AsArray();
        Assert.Equal(["deployer:Deployer", "Editor:Owner", "outsider:Participant", "participant:Participant"],
            members.Select(m => $"{m!["username"]}:{m["role"]}"));
    }

    [Fact]
    public async Task Creating_a_scenario_makes_the_creator_its_owner()
    {
        using var api = await WithScenarios();
        var created = await As(api, "cd").PostAsJsonAsync("/api/scenarios", new { name = "Mine", description = "d" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = JsonNode.Parse(await created.Content.ReadAsStringAsync())!;
        Assert.Equal("Owner", (string)body["membership"]!);
        var id = (int)body["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await As(api, "cd").GetAsync($"/api/scenarios/{id}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(api, "outsider").GetAsync($"/api/scenarios/{id}")).StatusCode);
    }

    [Fact]
    public async Task Each_authors_scenario_becomes_theirs_on_start_once()
    {
        var api = new GhostsApi(Settings());
        await using (var db = api.Db())
        {
            db.Scenarios.AddRange(
                new Scenario { Id = 7, Name = "Old", Author = "alice", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new Scenario { Id = 8, Name = "Kept", Author = "bob", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            db.ScenarioMemberships.Add(new ScenarioMembership { ScenarioId = 8, Username = "carol", Role = MembershipRoles.Owner });
            await db.SaveChangesAsync();
        }
        using (api)
        {
            api.Client();
            await using var db = api.Db();
            await ScenarioAccess.BackfillOwnersAsync(db);
            var rows = await db.ScenarioMemberships.OrderBy(m => m.ScenarioId).Select(m => $"{m.ScenarioId}:{m.Username}:{m.Role}").ToListAsync();
            Assert.Equal(["7:alice:Owner", "8:carol:Owner"], rows);
        }
    }

    [Fact]
    public async Task An_authoring_session_is_its_creators()
    {
        using var api = await WithScenarios();
        var created = await As(api, "cd").PostAsJsonAsync("/api/scenario-authoring/sessions", new { });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!;

        Assert.Equal(HttpStatusCode.OK, (await As(api, "cd").GetAsync($"/api/scenario-authoring/sessions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(api, "cd2").GetAsync($"/api/scenario-authoring/sessions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(api, "cd2").PostAsJsonAsync($"/api/scenario-authoring/sessions/{id}/turns", new { message = "hi" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(api, "admin").GetAsync($"/api/scenario-authoring/sessions/{id}")).StatusCode);

        await using var db = api.Db();
        var session = db.AuthoringSessions.Single();
        Assert.Equal(("cd", "Content Developer"), (session.CreatedBy, session.CreatedByRoles));
    }

    [Fact]
    public async Task A_session_from_before_sign_in_belongs_to_its_scenarios_owners()
    {
        using var api = await WithScenarios();
        await using (var db = api.Db())
        {
            db.AuthoringSessions.Add(new AuthoringSession { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Model = "m", ScenarioId = 1 });
            // Two Content Developers on the scenario: cd2 an Owner, cd an Editor
            db.ScenarioMemberships.AddRange(
                new ScenarioMembership { ScenarioId = 1, Username = "cd2", Role = MembershipRoles.Owner },
                new ScenarioMembership { ScenarioId = 1, Username = "cd", Role = MembershipRoles.Editor });
            await db.SaveChangesAsync();
        }
        const string path = "/api/scenario-authoring/sessions/11111111-1111-1111-1111-111111111111";
        Assert.Equal(HttpStatusCode.NotFound, (await As(api, "cd").GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(api, "cd2").GetAsync(path)).StatusCode);
    }

    // ===== Users (Local mode) =====

    private static async Task<HttpClient> SignedIn(GhostsApi api, string username, string password)
    {
        var client = api.Client();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    [Fact]
    public async Task Administrators_add_users_set_roles_and_reset_passwords()
    {
        using var api = new GhostsApi(Settings());
        var admin = await SignedIn(api, "admin", AdminPassword);

        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/users",
            new { username = "lee", displayName = "Lee", password = "lee's password", roles = new[] { "range operator" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/users",
            new { username = "LEE", password = "another password", roles = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users",
            new { username = "kim", password = "short", roles = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users",
            new { username = "kim", password = "kim's password", roles = new[] { "Boss" } })).StatusCode);

        var lee = await SignedIn(api, "lee", "lee's password");
        Assert.Equal(["Range Operator"], JsonNode.Parse(await lee.GetStringAsync("/api/me"))!["roles"]!.AsArray().Select(r => (string)r!));
        Assert.Equal(HttpStatusCode.Forbidden, (await lee.GetAsync("/api/users")).StatusCode);

        // A role change reaches Lee's live session on the next request
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/users/lee", new { roles = new[] { "Content Developer" } })).StatusCode);
        Assert.Equal(["Content Developer"], JsonNode.Parse(await lee.GetStringAsync("/api/me"))!["roles"]!.AsArray().Select(r => (string)r!));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/users/lee/password", new { password = "a fresh password" })).StatusCode);
        await SignedIn(api, "lee", "a fresh password");

        var list = JsonNode.Parse(await admin.GetStringAsync("/api/users"))!.AsArray();
        Assert.Equal(["admin", "lee"], list.Select(u => (string)u!["username"]!));
    }

    [Fact]
    public async Task A_disabled_users_live_session_is_refused()
    {
        using var api = new GhostsApi(Settings());
        var admin = await SignedIn(api, "admin", AdminPassword);
        await admin.PostAsJsonAsync("/api/users", new { username = "lee", password = "lee's password", roles = new[] { "Range Operator" } });
        var lee = await SignedIn(api, "lee", "lee's password");
        Assert.Equal(HttpStatusCode.OK, (await lee.GetAsync("/api/machines")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/users/lee", new { disabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await lee.GetAsync("/api/machines")).StatusCode);
        Assert.False((bool)JsonNode.Parse(await lee.GetStringAsync("/api/me"))!["signedIn"]!);
    }

    [Fact]
    public async Task The_last_enabled_administrator_cant_be_disabled_or_demoted()
    {
        using var api = new GhostsApi(Settings());
        var admin = await SignedIn(api, "admin", AdminPassword);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync("/api/users/admin", new { disabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync("/api/users/admin", new { roles = new[] { "Range Operator" } })).StatusCode);

        await admin.PostAsJsonAsync("/api/users", new { username = "second", password = "second password", roles = new[] { "Administrator" } });
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/users/admin", new { roles = new[] { "Range Operator" } })).StatusCode);

        var second = await SignedIn(api, "second", "second password");
        Assert.Equal(HttpStatusCode.Conflict, (await second.PutAsJsonAsync("/api/users/second", new { disabled = true })).StatusCode);
    }

    [Fact]
    public async Task The_users_page_is_local_mode_only()
    {
        using var api = new GhostsApi([]);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client().GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task ResetAdminPassword_recovers_a_locked_out_admin_at_startup()
    {
        var settings = Settings();
        settings["Authorization:Local:MaxFailedSignIns"] = "1";
        using var first = new GhostsApi(settings);
        var client = first.Client();
        await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = AdminPassword })).StatusCode);

        // The same database, started again with the recovery setting
        settings["Authorization:Local:ResetAdminPassword"] = "recovered password";
        using var second = new GhostsApi(settings, database: first.Database);
        await SignedIn(second, "admin", "recovered password");
    }

    // ===== Keycloak =====

    [Fact]
    public async Task Sign_in_says_503_when_keycloak_cant_be_reached()
    {
        using var api = new GhostsApi(new()
        {
            ["Authorization:Mode"] = "Keycloak",
            ["Authorization:Authority"] = "http://127.0.0.1:9/realms/unreachable",
            ["Authorization:RequireHttpsMetadata"] = "false"
        });
        var response = await api.Client().GetAsync("/api/auth/login?returnUrl=%2F");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("can't reach Keycloak", await response.Content.ReadAsStringAsync());
    }

    // ===== Hubs =====

    /// <summary>Connects as the key, and says whether the hub kept the connection.</summary>
    private static async Task<bool> Connects(GhostsApi api, string key, string path)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, path), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>($"key-{key}");
            })
            .Build();
        var closed = new TaskCompletionSource();
        connection.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        try
        {
            await connection.StartAsync();
        }
        catch (Exception)
        {
            return false;
        }
        var outcome = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(2)));
        var kept = outcome != closed.Task && connection.State == HubConnectionState.Connected;
        await connection.DisposeAsync();
        return kept;
    }

    [Theory]
    [InlineData("/api/hubs/activities", "ro", true)]
    [InlineData("/api/hubs/activities", "int", false)]
    [InlineData("/api/hubs/execution?executionId=1", "participant", true)]
    [InlineData("/api/hubs/execution?executionId=1", "outsider", false)]
    [InlineData("/api/hubs/execution?executionId=1", "cd", false)]
    [InlineData("/api/hubs/scenarioBuilder?scenarioId=1", "editor", true)]
    [InlineData("/api/hubs/scenarioBuilder?scenarioId=1", "outsider", false)]
    [InlineData("/api/hubs/scenarioBuilder", "owner", false)]
    public async Task Hubs_check_the_caller_when_they_connect(string path, string key, bool kept)
    {
        using var api = await WithScenarios();
        Assert.Equal(kept, await Connects(api, key, path));
    }
}
