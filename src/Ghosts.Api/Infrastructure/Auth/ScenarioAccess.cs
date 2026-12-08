// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>What a caller may do with one scenario, and with its executions.</summary>
    public enum ScenarioRight
    {
        /// <summary>See the scenario: members, Range Operators, and Content Developers once it is published.</summary>
        View,
        /// <summary>Change it: Owner and Editor.</summary>
        Edit,
        /// <summary>Publish, delete, manage members: Owner.</summary>
        Manage,
        /// <summary>See its executions: members and Range Operators.</summary>
        ViewExecutions,
        /// <summary>Create, start, stop and steer its executions: Owner, Deployer and Range Operators.</summary>
        Run,
        /// <summary>Answer an execution's timeline items: any member.</summary>
        TakePart
    }

    public enum AccessResult
    {
        Allowed,
        NotFound,
        Forbidden
    }

    /// <summary>
    /// Scenario- and execution-scoped checks: memberships, with app-wide roles on top. Administrators may do
    /// everything. A scenario the caller can't see is "not found", so its existence isn't given away.
    /// </summary>
    public class ScenarioAccess(ApplicationDbContext context)
    {
        public static bool Allows(ClaimsPrincipal user, string membership, bool published, ScenarioRight right)
        {
            if (user?.Identity?.IsAuthenticated != true) return false;
            if (Permissions.IsAdministrator(user)) return true;
            var rangeOperator = Permissions.IsRangeOperator(user);
            return right switch
            {
                ScenarioRight.View => membership != null || rangeOperator || (published && Permissions.IsContentDeveloper(user)),
                ScenarioRight.Edit => membership is MembershipRoles.Owner or MembershipRoles.Editor,
                ScenarioRight.Manage => membership is MembershipRoles.Owner,
                ScenarioRight.ViewExecutions => membership != null || rangeOperator,
                ScenarioRight.Run => membership is MembershipRoles.Owner or MembershipRoles.Deployer || rangeOperator,
                ScenarioRight.TakePart => membership != null,
                _ => false
            };
        }

        /// <summary>Every right the caller has on the scenario, for the UI.</summary>
        public static string[] RightsOf(ClaimsPrincipal user, string membership, bool published) =>
            Enum.GetValues<ScenarioRight>().Where(r => Allows(user, membership, published, r))
                .Select(r => char.ToLowerInvariant(r.ToString()[0]) + r.ToString()[1..]).ToArray();

        public static string NameOf(ClaimsPrincipal user) => user?.Identity?.Name ?? user?.FindFirst("sub")?.Value;

        /// <summary>The caller's membership role on each scenario they're a member of.</summary>
        public async Task<Dictionary<int, string>> MembershipsAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            var name = NameOf(user)?.Trim().ToLower();
            if (string.IsNullOrEmpty(name)) return [];
            var rows = await context.ScenarioMemberships.AsNoTracking()
                .Where(m => m.Username.ToLower() == name)
                .Select(m => new { m.ScenarioId, m.Role })
                .ToListAsync(ct);
            return rows.GroupBy(r => r.ScenarioId).ToDictionary(g => g.Key, g => g.First().Role);
        }

        public async Task<string> MembershipAsync(ClaimsPrincipal user, int scenarioId, CancellationToken ct = default)
        {
            var name = NameOf(user)?.Trim().ToLower();
            if (string.IsNullOrEmpty(name)) return null;
            return await context.ScenarioMemberships.AsNoTracking()
                .Where(m => m.ScenarioId == scenarioId && m.Username.ToLower() == name)
                .Select(m => m.Role).FirstOrDefaultAsync(ct);
        }

        public async Task<AccessResult> CheckScenarioAsync(ClaimsPrincipal user, int scenarioId, ScenarioRight right, CancellationToken ct = default)
        {
            var scenario = await context.Scenarios.AsNoTracking().Where(s => s.Id == scenarioId)
                .Select(s => new { s.PublishedAt }).FirstOrDefaultAsync(ct);
            if (scenario == null) return AccessResult.NotFound;
            var membership = await MembershipAsync(user, scenarioId, ct);
            var published = scenario.PublishedAt != null;
            // An execution's scenario is seen by whoever may see its executions
            var seen = right is ScenarioRight.ViewExecutions or ScenarioRight.Run or ScenarioRight.TakePart
                ? Allows(user, membership, published, ScenarioRight.ViewExecutions)
                : Allows(user, membership, published, ScenarioRight.View);
            if (!seen) return AccessResult.NotFound;
            return Allows(user, membership, published, right) ? AccessResult.Allowed : AccessResult.Forbidden;
        }

        public async Task<AccessResult> CheckExecutionAsync(ClaimsPrincipal user, int executionId, ScenarioRight right, CancellationToken ct = default)
        {
            var scenarioId = await context.Executions.AsNoTracking().Where(e => e.Id == executionId)
                .Select(e => (int?)e.ScenarioId).FirstOrDefaultAsync(ct);
            return scenarioId == null ? AccessResult.NotFound : await CheckScenarioAsync(user, scenarioId.Value, right, ct);
        }

        /// <summary>The caller's rights on each of these scenarios (for execution responses).</summary>
        public async Task<Dictionary<int, string[]>> RightsAsync(ClaimsPrincipal user, IEnumerable<int> scenarioIds, CancellationToken ct = default)
        {
            var ids = scenarioIds.Distinct().ToList();
            var published = await context.Scenarios.AsNoTracking().Where(s => ids.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.PublishedAt != null, ct);
            var memberships = await MembershipsAsync(user, ct);
            return ids.ToDictionary(id => id, id => RightsOf(user, memberships.GetValueOrDefault(id), published.GetValueOrDefault(id)));
        }

        /// <summary>The scenarios whose executions the caller may see, or null for all of them.</summary>
        public async Task<HashSet<int>> ExecutionScenariosAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            if (Permissions.IsAdministrator(user) || Permissions.IsRangeOperator(user)) return null;
            return (await MembershipsAsync(user, ct)).Keys.ToHashSet();
        }

        /// <summary>Makes the user the scenario's Owner (creating a scenario does this).</summary>
        public static void AddOwner(ApplicationDbContext context, int scenarioId, string username)
        {
            if (string.IsNullOrWhiteSpace(username)) return;
            context.ScenarioMemberships.Add(new ScenarioMembership { ScenarioId = scenarioId, Username = username.Trim(), Role = MembershipRoles.Owner });
        }

        /// <summary>
        /// Each scenario made in GHOSTS with no members gets its author as Owner. Safe to run on every start. A scenario
        /// from Chronicle is left alone: its author is "chronicle", which says where it came from and is nobody's username.
        /// </summary>
        public static async Task BackfillOwnersAsync(ApplicationDbContext context, CancellationToken ct = default)
        {
            var orphans = await context.Scenarios
                .Where(s => s.ChronicleId == null && s.Author != null && s.Author != "" && !context.ScenarioMemberships.Any(m => m.ScenarioId == s.Id))
                .Select(s => new { s.Id, s.Author })
                .ToListAsync(ct);
            foreach (var s in orphans)
                AddOwner(context, s.Id, s.Author);
            if (orphans.Count > 0)
                await context.SaveChangesAsync(ct);
        }

        public static IActionResult Refusal(AccessResult result) => result switch
        {
            AccessResult.NotFound => new NotFoundResult(),
            AccessResult.Forbidden => new ObjectResult(new { error = "You don't have that right on this scenario." }) { StatusCode = 403 },
            _ => null
        };
    }

    /// <summary>The action needs this right on the scenario whose id is in the route (by default "id").</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class ScenarioAccessAttribute(ScenarioRight right, string routeKey = "id") : Attribute, IAsyncAuthorizationFilter
    {
        public ScenarioRight Right { get; } = right;

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            if (!context.RouteData.Values.TryGetValue(routeKey, out var value) || !int.TryParse(value?.ToString(), out var id))
            {
                context.Result = new NotFoundResult();
                return;
            }
            var access = context.HttpContext.RequestServices.GetRequiredService<ScenarioAccess>();
            context.Result = ScenarioAccess.Refusal(await access.CheckScenarioAsync(context.HttpContext.User, id, Right, context.HttpContext.RequestAborted));
        }
    }

    /// <summary>The action needs this right on the scenario of the execution whose id is in the route (by default "id").</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class ExecutionAccessAttribute(ScenarioRight right, string routeKey = "id") : Attribute, IAsyncAuthorizationFilter
    {
        public ScenarioRight Right { get; } = right;

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            if (!context.RouteData.Values.TryGetValue(routeKey, out var value) || !int.TryParse(value?.ToString(), out var id))
            {
                context.Result = new NotFoundResult();
                return;
            }
            var access = context.HttpContext.RequestServices.GetRequiredService<ScenarioAccess>();
            context.Result = ScenarioAccess.Refusal(await access.CheckExecutionAsync(context.HttpContext.User, id, Right, context.HttpContext.RequestAborted));
        }
    }
}
