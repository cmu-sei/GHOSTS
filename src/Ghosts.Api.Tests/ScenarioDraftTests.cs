// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Text.Json;
using System.Text.Json.Nodes;
using Ghosts.Animator.Models;
using Ghosts.Api.Controllers.Api;
using Ghosts.Api.Infrastructure;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ghosts.Api.Tests;

/// <summary>
/// Drafts and publishing (I2), and the approved version of an imported document (A5). The author comes
/// from the signed-in user; a draft is shown only to its author, published only by its author when its
/// document validates, and never run.
/// </summary>
public class ScenarioDraftTests
{
    [Fact]
    public void The_user_is_the_signed_in_principal_or_anonymous()
    {
        Assert.Equal("alice", User("alice").Name);
        Assert.Equal(CurrentUser.Anonymous, User(null).Name);

        // A header alone names nobody: only None mode's handler reads it, into the principal
        Assert.Equal(CurrentUser.Anonymous, new CurrentUser(Accessor("X-Forwarded-User", "bob")).Name);
    }

    [Fact]
    public async Task A_new_scenario_is_its_authors_draft_and_they_are_its_owner()
    {
        await using var context = NewContext();

        var scenario = await new ScenarioService(context, User("alice")).CreateAsync(new CreateScenarioDto("Draft", "d", null, null, null, null), default);

        Assert.Equal("alice", scenario.Author);
        Assert.Null(scenario.PublishedAt);
        var owner = Assert.Single(context.ScenarioMemberships);
        Assert.Equal(("alice", MembershipRoles.Owner), (owner.Username, owner.Role));
        var access = new ScenarioAccess(context);
        Assert.Equal(AccessResult.Allowed, await access.CheckScenarioAsync(Principal("alice"), scenario.Id, ScenarioRight.Manage));
        Assert.Equal(AccessResult.NotFound, await access.CheckScenarioAsync(Principal("bob", Roles.ContentDeveloper), scenario.Id, ScenarioRight.View));
    }

    [Fact]
    public async Task The_list_shows_a_content_developer_published_scenarios_and_their_own_drafts()
    {
        await using var context = NewContext();
        context.Scenarios.AddRange(
            new Scenario { Id = 1, Name = "Published", Author = "bob", PublishedAt = DateTime.UtcNow },
            new Scenario { Id = 2, Name = "Alice's draft", Author = "alice" },
            new Scenario { Id = 3, Name = "Bob's draft", Author = "bob" });
        await context.SaveChangesAsync();
        await ScenarioAccess.BackfillOwnersAsync(context);

        var result = await Controller(context, "alice", Roles.ContentDeveloper).GetScenarios(default);

        var list = Assert.IsAssignableFrom<IEnumerable<ScenarioDto>>(Assert.IsType<OkObjectResult>(result.Result).Value).ToList();
        Assert.Equal(["Alice's draft", "Published"], list.Select(s => s.Name).Order());
        Assert.Equal(MembershipRoles.Owner, list.Single(s => s.Id == 2).Membership);
        Assert.Null(list.Single(s => s.Id == 1).Membership);
        Assert.Equal(["view"], list.Single(s => s.Id == 1).Rights);

        // Without a role, only memberships count: the published scenario isn't Alice's
        var bare = await Controller(context, "alice").GetScenarios(default);
        Assert.Equal(["Alice's draft"], Assert.IsAssignableFrom<IEnumerable<ScenarioDto>>(Assert.IsType<OkObjectResult>(bare.Result).Value).Select(s => s.Name));
    }

    [Fact]
    public async Task The_builders_endpoints_hide_another_authors_draft()
    {
        await using var context = NewContext();
        var draft = await new ScenarioService(context, User("alice")).ImportDocumentAsync(Document(), [], default);

        Assert.IsType<NotFoundResult>(await Filter(context, Principal("bob", Roles.ContentDeveloper), draft.Id, ScenarioRight.View));
        Assert.Null(await Filter(context, Principal("alice"), draft.Id, ScenarioRight.View));
        Assert.IsType<NotFoundResult>(await Filter(context, Principal("alice"), draft.Id + 1, ScenarioRight.View));
    }

    /// <summary>Runs the scenario access check for a route with this scenarioId: the result it set, or null to go on.</summary>
    private static async Task<IActionResult?> Filter(ApplicationDbContext context, System.Security.Claims.ClaimsPrincipal user, int scenarioId, ScenarioRight right)
    {
        var services = new ServiceCollection().AddSingleton(new ScenarioAccess(context)).BuildServiceProvider();
        var http = new DefaultHttpContext { User = user, RequestServices = services };
        var routeData = new RouteData();
        routeData.Values["scenarioId"] = scenarioId.ToString();
        var authorizing = new AuthorizationFilterContext(new ActionContext(http, routeData, new ActionDescriptor()), []);
        await new ScenarioAccessAttribute(right, "scenarioId").OnAuthorizationAsync(authorizing);
        return authorizing.Result;
    }

    [Fact]
    public async Task Only_an_owner_publishes_a_draft_and_only_once()
    {
        await using var context = NewContext();
        var draft = await new ScenarioService(context, User("alice")).ImportDocumentAsync(Document(), [], default);
        context.ScenarioMemberships.Add(new ScenarioMembership { ScenarioId = draft.Id, Username = "bob", Role = MembershipRoles.Editor });
        await context.SaveChangesAsync();

        Assert.Equal(403, Assert.IsType<ObjectResult>(await Filter(context, Principal("bob"), draft.Id, ScenarioRight.Manage)).StatusCode);
        Assert.Null(await Filter(context, Principal("alice"), draft.Id, ScenarioRight.Manage));

        var byAlice = await Controller(context, "alice").PublishScenario(draft.Id, default);
        var published = Assert.IsType<ScenarioDto>(Assert.IsType<OkObjectResult>(byAlice).Value);
        Assert.NotNull(published.PublishedAt);

        Assert.IsType<ConflictObjectResult>(await Controller(context, "alice").PublishScenario(draft.Id, default));
    }

    [Fact]
    public async Task A_draft_cannot_be_run()
    {
        await using var context = NewContext();
        context.Scenarios.Add(new Scenario { Id = 1, Name = "Unreviewed", Author = "alice" });
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExecutionService(context, null!, null!).CreateAsync(new CreateExecutionDto(1, null, null, null, null), default));

        Assert.Contains("is a draft", ex.Message);
    }

    [Fact]
    public async Task The_approved_document_is_kept_and_an_edit_since_is_listed()
    {
        await using var context = NewContext();
        var service = new ScenarioService(context);
        var scenario = await service.ImportDocumentAsync(Document(), [], default);

        var approved = await service.ApprovedDocumentAsync(scenario.Id, default);
        Assert.False(approved.Edited);
        Assert.Empty(approved.Changes);
        Assert.Equal("Phishing Drill: First Contact", JsonNode.Parse(approved.Document)!["name"]!.GetValue<string>());

        var row = await context.Scenarios.SingleAsync();
        row.Name = "Renamed in the planner";
        await context.SaveChangesAsync();

        approved = await service.ApprovedDocumentAsync(scenario.Id, default);
        Assert.True(approved.Edited);
        Assert.Contains("/name: Phishing Drill: First Contact → Renamed in the planner", approved.Changes);
        Assert.Equal("Phishing Drill: First Contact", JsonNode.Parse(approved.Document)!["name"]!.GetValue<string>());
    }

    private static ScenariosController Controller(ApplicationDbContext context, string user, params string[] roles) =>
        new(new ScenarioService(context, User(user)), null!, null!, new NoClients(), new ScenarioAccess(context), context, NullLogger<ScenariosController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(user, roles) } }
        };

    private static System.Security.Claims.ClaimsPrincipal Principal(string name, params string[] roles) => Login.Principal("Test", name, name, roles);

    /// <summary>The validator reaches nothing over the network for the schema's example.</summary>
    private sealed class NoClients : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private static CurrentUser User(string? name)
    {
        var http = new DefaultHttpContext();
        if (name != null) http.User = Login.Principal("Test", name, name, []);
        return new CurrentUser(new HttpContextAccessor { HttpContext = http });
    }

    private static IHttpContextAccessor Accessor(string header, string? value)
    {
        var http = new DefaultHttpContext();
        if (value != null) http.Request.Headers[header] = value;
        return new HttpContextAccessor { HttpContext = http };
    }

    /// <summary>The schema's own example that validates clean.</summary>
    private static JsonObject Document()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "schemas", "scenario-document", "examples", "phishing-drill.scenario.json");
            if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        }
        throw new FileNotFoundException("schemas/scenario-document/examples/phishing-drill.scenario.json");
    }

    private static ApplicationDbContext NewContext() => new TestDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase($"drafts-{Guid.NewGuid()}")
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    /// <summary>As in ScenarioDocumentStorageTests: NpcProfile is jsonb, which only Npgsql maps.</summary>
    private class TestDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<NpcRecord>().Property(n => n.NpcProfile).HasConversion(
                profile => JsonSerializer.Serialize(profile, (JsonSerializerOptions?)null),
                text => JsonSerializer.Deserialize<NpcProfile>(text, (JsonSerializerOptions?)null)!);
        }
    }
}
