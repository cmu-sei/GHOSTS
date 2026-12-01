// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Text.Json.Nodes;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Ghosts.Api.Tests;

/// <summary>
/// The authoring agent's tools act as the session's user: what the model can list and read is what that user could
/// through the API, and a scenario they can't see is "not found" to the model too.
/// </summary>
public class AuthoringToolAccessTests
{
    /// <summary>Alice's draft (1), Bob's draft (2), and Bob's published scenario (3).</summary>
    private static async Task<ApplicationDbContext> Scenarios()
    {
        var context = TestDb.New("tool-access");
        context.Scenarios.AddRange(
            new Scenario { Id = 1, Name = "Alice's draft", Author = "alice" },
            new Scenario { Id = 2, Name = "Bob's draft", Author = "bob" },
            new Scenario { Id = 3, Name = "Published", Author = "bob", PublishedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();
        await ScenarioAccess.BackfillOwnersAsync(context);
        return context;
    }

    private static ScenarioAuthoringTools Tools(ApplicationDbContext context)
    {
        var services = new ServiceCollection().AddSingleton<IScenarioService>(new ScenarioService(context)).BuildServiceProvider();
        return new ScenarioAuthoringTools(context, services.GetRequiredService<IServiceScopeFactory>(), null!, TimeSpan.FromSeconds(5));
    }

    private static AuthoringSession Session(int? scenarioId, string user = "alice", string roles = Roles.ContentDeveloper) =>
        new() { Id = Guid.NewGuid(), Model = "test", ScenarioId = scenarioId, CreatedBy = user, CreatedByRoles = roles };

    private static JsonObject Input(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public async Task A_content_developers_session_lists_only_what_they_may_see()
    {
        await using var context = await Scenarios();
        var outcome = await Tools(context).RunAsync(ScenarioAuthoringTools.List, Input("{}"), Session(null), default);

        Assert.True(outcome.Ok);
        var names = JsonNode.Parse(outcome.Text)!.AsArray().Select(s => (string)s!["name"]!).Order();
        Assert.Equal(["Alice's draft", "Published"], names);
    }

    [Fact]
    public async Task A_content_developers_session_cant_export_another_authors_draft()
    {
        await using var context = await Scenarios();
        var outcome = await Tools(context).RunAsync(ScenarioAuthoringTools.Export, Input("""{"scenarioId":2}"""), Session(null), default);

        Assert.False(outcome.Ok);
        Assert.Contains("There is no scenario 2", outcome.Text);
        Assert.DoesNotContain("Bob's draft", outcome.Text);
    }

    [Fact]
    public async Task A_session_on_a_scenario_its_user_cant_see_reads_nothing_of_it()
    {
        await using var context = await Scenarios();
        var tools = Tools(context);
        foreach (var tool in new[] { ScenarioAuthoringTools.SourcesList, ScenarioAuthoringTools.SourceSearch, ScenarioAuthoringTools.EntitiesList })
        {
            var outcome = await tools.RunAsync(tool, Input("""{"query":"x"}"""), Session(2), default);
            Assert.False(outcome.Ok);
            Assert.Contains("There is no scenario 2", outcome.Text);
        }
    }

    [Fact]
    public async Task Reading_needs_view_and_validating_needs_edit()
    {
        await using var context = await Scenarios();
        var tools = Tools(context);

        // Alice may see the published scenario 3 but not change it
        Assert.True((await tools.RunAsync(ScenarioAuthoringTools.SourcesList, Input("{}"), Session(3), default)).Ok);
        var validate = await tools.RunAsync(ScenarioAuthoringTools.Validate, Input("""{"document":"{}"}"""), Session(3), default);
        Assert.False(validate.Ok);
        Assert.Contains("change scenario 3", validate.Text);
    }

    [Fact]
    public async Task A_session_with_no_user_reaches_no_scenario()
    {
        await using var context = await Scenarios();
        var tools = Tools(context);
        var legacy = new AuthoringSession { Id = Guid.NewGuid(), Model = "test" };

        Assert.Equal("[]", (await tools.RunAsync(ScenarioAuthoringTools.List, Input("{}"), legacy, default)).Text);
        Assert.False((await tools.RunAsync(ScenarioAuthoringTools.Export, Input("""{"scenarioId":3}"""), legacy, default)).Ok);
    }

    [Fact]
    public async Task The_sessions_own_roles_count_not_an_administrators()
    {
        await using var context = await Scenarios();
        var outcome = await Tools(context).RunAsync(ScenarioAuthoringTools.List, Input("{}"), Session(null, "rory", Roles.RangeOperator), default);
        Assert.Equal(3, JsonNode.Parse(outcome.Text)!.AsArray().Count);
    }
}
