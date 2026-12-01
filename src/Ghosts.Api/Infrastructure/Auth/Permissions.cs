// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>
    /// What a caller may do app-wide. Scenario- and execution-scoped rights (view, edit, run...) come from memberships
    /// instead; see <see cref="ScenarioAccess"/>.
    /// </summary>
    public enum Permission
    {
        ViewMachines,
        ManageMachines,
        ViewTimelines,
        ManageTimelines,
        ViewSavedTimelines,
        EditSavedTimelines,
        ManageWebhooks,
        /// <summary>Every NPC read: lists, campaigns, the social graph, photos, chat config.</summary>
        ViewNpcs,
        /// <summary>The NPC reads Integration callers make: lookup, list, one NPC and its sub-resources.</summary>
        ReadNpcRecords,
        EditNpcs,
        /// <summary>POSTs to an NPC's activity, connections, beliefs, preferences and knowledge.</summary>
        RecordNpcActivity,
        ViewAttack,
        ImportAttack,
        ViewObjectives,
        EditObjectives,
        CreateScenarios,
        AuthorScenarios,
        /// <summary>Execution data not tied to one execution in the route (map features).</summary>
        RunAnyExecution,
        ManageAnimations,
        ManageUsers
    }

    /// <summary>The one map from app-wide roles to permissions. Administrators hold every permission.</summary>
    public static class Permissions
    {
        private static readonly Permission[] Everyone = [Permission.ViewAttack];

        private static readonly Dictionary<string, Permission[]> ByRole = new(StringComparer.OrdinalIgnoreCase)
        {
            [Roles.Administrator] = Enum.GetValues<Permission>(),
            [Roles.RangeOperator] =
            [
                Permission.ViewMachines, Permission.ManageMachines, Permission.ViewTimelines, Permission.ManageTimelines,
                Permission.ViewSavedTimelines, Permission.ViewNpcs, Permission.ReadNpcRecords, Permission.RunAnyExecution,
                Permission.ManageAnimations
            ],
            [Roles.ContentDeveloper] =
            [
                Permission.ViewMachines, Permission.ViewTimelines, Permission.ViewSavedTimelines, Permission.EditSavedTimelines,
                Permission.ViewNpcs, Permission.ReadNpcRecords, Permission.EditNpcs, Permission.RecordNpcActivity,
                Permission.ViewObjectives, Permission.EditObjectives, Permission.CreateScenarios, Permission.AuthorScenarios
            ],
            [Roles.Integration] = [Permission.ReadNpcRecords, Permission.RecordNpcActivity]
        };

        public static IReadOnlyList<Permission> For(IEnumerable<string> roles) =>
            roles.SelectMany(r => ByRole.TryGetValue(r, out var p) ? p : []).Concat(Everyone).Distinct().Order().ToList();

        public static IReadOnlyList<Permission> Of(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true ? For(RoleClaims.Of(user)) : [];

        public static bool Has(ClaimsPrincipal user, Permission permission) => Of(user).Contains(permission);

        public static bool IsAdministrator(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true && user.IsInRole(Roles.Administrator);

        public static bool IsRangeOperator(ClaimsPrincipal user) => user?.IsInRole(Roles.RangeOperator) == true;

        public static bool IsContentDeveloper(ClaimsPrincipal user) => user?.IsInRole(Roles.ContentDeveloper) == true;

        public static string PolicyName(Permission permission) => $"Permission:{permission}";

        public static void AddPolicies(AuthorizationOptions options)
        {
            foreach (var permission in Enum.GetValues<Permission>())
                options.AddPolicy(PolicyName(permission), b => b.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)));
        }
    }

    /// <summary>An action needs this app-wide permission.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class PermissionAttribute(Permission permission) : AuthorizeAttribute(Permissions.PolicyName(permission))
    {
        public Permission Permission { get; } = permission;
    }

    /// <summary>
    /// An action any signed-in user may call, because it filters or checks what it returns itself (the scenario and
    /// execution lists, changing one's own password, creating an execution of a scenario the caller may run).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class SignedInAttribute : AuthorizeAttribute;

    public sealed class PermissionRequirement(Permission permission) : IAuthorizationRequirement
    {
        public Permission Permission { get; } = permission;
    }

    public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            if (Permissions.Has(context.User, requirement.Permission))
                context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }
}
