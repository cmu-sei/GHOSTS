// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>Who the caller is: a fixed administrator, a user in GHOSTS's own users table, or a Keycloak user.</summary>
    public enum AuthMode
    {
        None,
        Local,
        Keycloak
    }

    /// <summary>The app-wide roles. Fixed in code; Keycloak's realm roles carry the same names.</summary>
    public static class Roles
    {
        public const string Administrator = "Administrator";
        public const string ContentDeveloper = "Content Developer";
        public const string RangeOperator = "Range Operator";
        public const string Integration = "Integration";

        public static readonly string[] All = [Administrator, ContentDeveloper, RangeOperator, Integration];

        /// <summary>A role as GHOSTS spells it, matched without regard to case; a name it doesn't know is kept as it is.</summary>
        public static string Normalize(string role)
        {
            var trimmed = role?.Trim() ?? "";
            return Array.Find(All, r => string.Equals(r, trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
        }
    }

    /// <summary>
    /// The <c>Authorization</c> section. <c>Mode</c> is None (the default), Local or Keycloak; the Keycloak keys are the
    /// ones Chronicle and Scenario Builder already have.
    /// </summary>
    public class LoginOptions
    {
        public const string Section = "Authorization";

        /// <summary>None, Local or Keycloak. Anything else stops the API at startup.</summary>
        public string Mode { get; set; }

        /// <summary>In None mode, the administrator's name when no auth proxy names the caller.</summary>
        public string DefaultUser { get; set; } = "admin";

        /// <summary>The realm, e.g. https://localhost:8443/realms/crucible. Keycloak mode needs it.</summary>
        public string Authority { get; set; }

        /// <summary>A public client with PKCE whose redirect URIs cover the UI's origin; the API signs in through the UI's /api proxy.</summary>
        public string ClientId { get; set; } = "ghosts.ui";

        /// <summary>The audience an access token must carry to call the API.</summary>
        public string Audience { get; set; } = "ghosts";

        /// <summary>The client Swagger UI signs in as; its redirect URIs cover the API's own origin.</summary>
        public string SwaggerClientId { get; set; } = "ghosts.api";

        /// <summary>Keycloak's authorization endpoint, for Swagger UI; under Authority unless set.</summary>
        public string AuthorizationUrl { get; set; }

        /// <summary>Keycloak's token endpoint, for Swagger UI; under Authority unless set.</summary>
        public string TokenUrl { get; set; }

        public string AuthorizationUrlOrDefault => AuthorizationUrl ?? $"{Authority!.TrimEnd('/')}/protocol/openid-connect/auth";

        public string TokenUrlOrDefault => TokenUrl ?? $"{Authority!.TrimEnd('/')}/protocol/openid-connect/token";

        public bool RequireHttpsMetadata { get; set; } = true;

        /// <summary>The claim that names the user.</summary>
        public string UserClaim { get; set; } = "preferred_username";

        /// <summary>Where the token keeps the user's realm roles: a claim, then a path into its JSON.</summary>
        public string RolesClaimPath { get; set; } = "realm_access.roles";

        public int SessionHours { get; set; } = 8;

        public LocalLoginOptions Local { get; set; } = new();

        /// <summary>Keys for apps and tools: <c>Authorization: Bearer &lt;key&gt;</c>. Each has its own roles and no others.</summary>
        public List<ApiKeyOptions> ApiKeys { get; set; } = [];

        /// <summary>The mode, or a startup error for one GHOSTS doesn't know.</summary>
        public AuthMode ParsedMode
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Mode))
                    return AuthMode.None;
                if (Enum.TryParse<AuthMode>(Mode.Trim(), true, out var mode) && Enum.IsDefined(mode))
                    return mode;
                throw new InvalidOperationException(
                    $"Authorization:Mode is '{Mode}', which GHOSTS doesn't know. Set it to None, Local or Keycloak.");
            }
        }
    }

    public class LocalLoginOptions
    {
        /// <summary>The first administrator, created when the users table is empty.</summary>
        public string AdminUsername { get; set; } = "admin";

        /// <summary>The first administrator's password. Read only while the users table is empty.</summary>
        public string AdminPassword { get; set; }

        /// <summary>
        /// Recovery: at startup, gives AdminUsername this password, unlocks and enables them and makes them an
        /// Administrator (creating them if they're gone). Remove it once you've signed in.
        /// </summary>
        public string ResetAdminPassword { get; set; }

        /// <summary>Failed sign-ins in a row before the user is locked out.</summary>
        public int MaxFailedSignIns { get; set; } = 5;

        public int LockoutMinutes { get; set; } = 15;
    }

    public class ApiKeyOptions
    {
        public string Name { get; set; }
        public string Key { get; set; }
        public List<string> Roles { get; set; } = [];
    }
}
