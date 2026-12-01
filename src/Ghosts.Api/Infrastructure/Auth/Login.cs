// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>
    /// Authorization:Mode decides who the caller is. None: a fixed administrator (<see cref="NoSignInHandler"/>). Local:
    /// a user in GHOSTS's users table, signed in with POST /api/auth/login. Keycloak: the Keycloak user, signed in through
    /// /api/auth/login. Local and Keycloak sessions are a cookie; apps send a bearer token: a JWT is a Keycloak token,
    /// anything else an API key. Every endpoint needs a caller unless it says AllowAnonymous.
    /// </summary>
    public static class Login
    {
        public const string CallbackPath = "/api/auth/callback";
        public const string SignedOutPath = "/api/auth/signed-out";
        private const string Either = "CookieOrBearer";

        /// <summary>The claims on identities GHOSTS makes itself, and the role claim on Keycloak's.</summary>
        public const string NameClaim = "preferred_username";
        public const string DisplayNameClaim = "name";
        public const string RoleClaim = "role";

        /// <summary>Registers the mode's authentication, or stops at startup when it's misconfigured.</summary>
        public static LoginOptions AddLogin(this WebApplicationBuilder builder)
        {
            var section = builder.Configuration.GetSection(LoginOptions.Section);
            builder.Services.Configure<LoginOptions>(section);
            var options = section.Get<LoginOptions>() ?? new LoginOptions();
            var mode = options.ParsedMode;

            builder.Services.AddScoped<LocalUsers>();
            builder.Services.AddScoped<ScenarioAccess>();
            builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
            builder.Services.AddAuthorization(o =>
            {
                o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
                Permissions.AddPolicies(o);
            });

            if (mode == AuthMode.None)
            {
                builder.Services.AddAuthentication(NoSignInHandler.Scheme)
                    .AddScheme<AuthenticationSchemeOptions, NoSignInHandler>(NoSignInHandler.Scheme, null);
                return options;
            }

            if (mode == AuthMode.Keycloak && string.IsNullOrWhiteSpace(options.Authority))
                throw new InvalidOperationException(
                    "Authorization:Mode is Keycloak but Authorization:Authority isn't set. Set it to the Keycloak realm, " +
                    "e.g. https://localhost:8443/realms/crucible, or set Authorization:Mode to None or Local.");

            var auth = builder.Services.AddAuthentication(o =>
                {
                    o.DefaultScheme = Either;
                    o.DefaultChallengeScheme = Either;
                })
                // A bearer token means an app calling; anything else is a browser with (or without) its session.
                .AddPolicyScheme(Either, Either, o => o.ForwardDefaultSelector = context => SchemeFor(context.Request, mode))
                .AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyHandler.Scheme, null)
                .AddCookie(o =>
                {
                    o.Cookie.Name = "ghosts";
                    // Two apps on one host don't send each other their sessions
                    o.Cookie.Path = PathBase.Normalize(builder.Configuration[PathBase.Setting]) is { Length: > 0 } path ? path : "/";
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SameSite = SameSiteMode.Lax;
                    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    o.ExpireTimeSpan = TimeSpan.FromHours(options.SessionHours);
                    o.SlidingExpiration = true;
                    // An API answers, it doesn't redirect: the UI sends the person to sign in.
                    o.Events.OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    };
                    // Local mode: each request re-checks the user still exists and isn't disabled, and takes their current roles
                    if (mode == AuthMode.Local)
                        o.Events.OnValidatePrincipal = ValidateLocalSession;
                    o.Events.OnRedirectToAccessDenied = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    };
                });

            if (mode != AuthMode.Keycloak)
                return options;

            auth.AddJwtBearer(o =>
                {
                    o.Authority = options.Authority;
                    o.Audience = options.Audience;
                    o.RequireHttpsMetadata = options.RequireHttpsMetadata;
                    o.MapInboundClaims = false;
                    o.TokenValidationParameters.NameClaimType = options.UserClaim;
                    o.TokenValidationParameters.RoleClaimType = RoleClaim;
                    o.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = context =>
                        {
                            if (context.Principal?.Identity is ClaimsIdentity identity)
                                AddRoles(identity, RealmRoles(identity.Claims, options.RolesClaimPath));
                            return Task.CompletedTask;
                        }
                    };
                })
                .AddOpenIdConnect(o =>
                {
                    o.Authority = options.Authority;
                    o.ClientId = options.ClientId;
                    o.RequireHttpsMetadata = options.RequireHttpsMetadata;
                    o.ResponseType = "code";
                    o.UsePkce = true;
                    // Query, not form_post: Keycloak's cross-site POST back wouldn't carry the Lax correlation cookie over http.
                    o.ResponseMode = "query";
                    o.CallbackPath = CallbackPath;
                    o.SignedOutCallbackPath = SignedOutPath;
                    o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    o.Scope.Clear();
                    o.Scope.Add("openid");
                    o.Scope.Add("profile");
                    o.Scope.Add("email");
                    // Keeps only the ID token, for Keycloak's end-session, so the session cookie stays small (see Chronicle's Login).
                    o.SaveTokens = false;
                    o.Events.OnTokenValidated = context =>
                    {
                        if ((context.TokenEndpointResponse?.IdToken ?? context.ProtocolMessage.IdToken) is { Length: > 0 } idToken)
                            context.Properties!.StoreTokens([new AuthenticationToken { Name = "id_token", Value = idToken }]);
                        if (context.Principal?.Identity is ClaimsIdentity identity)
                        {
                            // Keycloak puts realm roles in the access token; the ID token has them only if a mapper adds them.
                            // The access token came straight from the token endpoint, so its claims are Keycloak's.
                            var roles = RealmRoles(identity.Claims, options.RolesClaimPath).ToList();
                            if (roles.Count == 0 && context.TokenEndpointResponse?.AccessToken is { Length: > 0 } access)
                                roles = AccessTokenRoles(access, options.RolesClaimPath);
                            AddRoles(identity, roles);
                        }
                        return Task.CompletedTask;
                    };
                    o.MapInboundClaims = false;
                    o.TokenValidationParameters.NameClaimType = options.UserClaim;
                    o.TokenValidationParameters.RoleClaimType = RoleClaim;
                    o.CorrelationCookie.SameSite = SameSiteMode.Lax;
                    o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    o.NonceCookie.SameSite = SameSiteMode.Lax;
                    o.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                });
            return options;
        }

        private static async Task ValidateLocalSession(CookieValidatePrincipalContext context)
        {
            var name = context.Principal?.Identity?.Name;
            var user = name == null ? null : await context.HttpContext.RequestServices.GetRequiredService<LocalUsers>().ActiveAsync(name);
            if (user == null)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            var current = RoleClaims.Of(context.Principal!).Order().ToArray();
            var stored = user.RoleList().Select(Roles.Normalize).Distinct().Order().ToArray();
            if (!current.SequenceEqual(stored) || context.Principal!.FindFirst(DisplayNameClaim)?.Value != user.DisplayName)
            {
                context.ReplacePrincipal(Principal(CookieAuthenticationDefaults.AuthenticationScheme, user.Username, user.DisplayName, stored));
                context.ShouldRenew = true;
            }
        }

        public static WebApplication UseLogin(this WebApplication app)
        {
            app.UseAuthentication();
            app.Use(RefuseCrossSiteWrites);
            app.UseAuthorization();
            return app;
        }

        /// <summary>A JWT goes to Keycloak's bearer handler (Keycloak mode), any other bearer value is an API key, and the rest is the cookie.</summary>
        public static string SchemeFor(HttpRequest request, AuthMode mode)
        {
            var token = BearerToken(request);
            if (token == null)
                return CookieAuthenticationDefaults.AuthenticationScheme;
            return mode == AuthMode.Keycloak && LooksLikeJwt(token) ? JwtBearerDefaults.AuthenticationScheme : ApiKeyHandler.Scheme;
        }

        /// <summary>The value after "Bearer ", or null without one.</summary>
        public static string BearerToken(HttpRequest request)
        {
            var header = request.Headers.Authorization.ToString();
            return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null;
        }

        private static bool LooksLikeJwt(string token)
        {
            var parts = token.Split('.');
            return parts.Length == 3 && parts.All(p => p.Length > 0);
        }

        /// <summary>An identity as GHOSTS makes it: None mode's administrator, an API key, or a Local user.</summary>
        public static ClaimsPrincipal Principal(string authenticationType, string user, string displayName, IEnumerable<string> roles)
        {
            var identity = new ClaimsIdentity(authenticationType, NameClaim, RoleClaim);
            identity.AddClaim(new Claim(NameClaim, user));
            if (!string.IsNullOrWhiteSpace(displayName))
                identity.AddClaim(new Claim(DisplayNameClaim, displayName));
            AddRoles(identity, roles);
            return new ClaimsPrincipal(identity);
        }

        /// <summary>Adds each role, spelled as GHOSTS spells it, once.</summary>
        public static void AddRoles(ClaimsIdentity identity, IEnumerable<string> roles)
        {
            // Only GHOSTS's own roles: Keycloak's built-ins (default-roles-*, offline_access, ...) mean nothing here,
            // as in Chronicle and Scenario Builder.
            foreach (var role in roles.Select(Roles.Normalize).Where(r => Roles.All.Contains(r)).Distinct())
                if (!identity.HasClaim(identity.RoleClaimType, role))
                    identity.AddClaim(new Claim(identity.RoleClaimType, role));
        }

        /// <summary>
        /// The roles at <paramref name="path"/>: its first part is a claim, the rest a path into the claim's JSON. With
        /// realm_access.roles, that's Keycloak's <c>"realm_access": { "roles": [...] }</c>.
        /// </summary>
        public static IEnumerable<string> RealmRoles(IEnumerable<Claim> claims, string path)
        {
            var parts = (path ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0)
                return [];
            var roles = new List<string>();
            foreach (var claim in claims.Where(c => c.Type == parts[0]))
            {
                if (parts.Length == 1)
                {
                    // A top-level array arrives as one claim per value
                    roles.Add(claim.Value);
                    continue;
                }
                var node = Parse(claim.Value);
                foreach (var part in parts.Skip(1))
                    node = node is JsonObject o ? o[part] : null;
                if (node is JsonArray array)
                    roles.AddRange(array.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).Where(s => s != null));
                else if (node is JsonValue value && value.TryGetValue<string>(out var single))
                    roles.Add(single);
            }
            return roles;
        }

        private static List<string> AccessTokenRoles(string accessToken, string path)
        {
            try
            {
                return RealmRoles(new JsonWebToken(accessToken).Claims, path).ToList();
            }
            catch (ArgumentException)
            {
                return [];
            }
        }

        private static JsonNode Parse(string json)
        {
            try
            {
                return JsonNode.Parse(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// The session is a cookie, so another site's page could send it along with a write. Browsers say where a request
        /// came from in Sec-Fetch-Site; the UI's own calls are same-origin. A bearer token isn't sent on its own, so it's
        /// left alone, and None mode has no session to protect.
        /// </summary>
        private static async Task RefuseCrossSiteWrites(HttpContext context, RequestDelegate next)
        {
            var method = context.Request.Method;
            if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method)
                && context.User.Identity?.IsAuthenticated == true
                && BearerToken(context.Request) == null
                && context.RequestServices.GetRequiredService<IOptions<LoginOptions>>().Value.ParsedMode != AuthMode.None
                && context.Request.Headers["Sec-Fetch-Site"].ToString() is { Length: > 0 } site
                && site is not ("same-origin" or "none"))
            {
                await Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "CROSS_SITE",
                        detail: "Changes come from GHOSTS's own pages.", extensions: new Dictionary<string, object> { ["code"] = "CROSS_SITE" })
                    .ExecuteAsync(context);
                return;
            }
            await next(context);
        }

        /// <summary>Where to send the browser for a local path: the path under the app's path base (/ghosts/scenarios/3).</summary>
        public static string UnderPathBase(HttpRequest request, string localPath) => $"{request.PathBase}{LocalPath(localPath)}";

        /// <summary>A path on this site to go back to, or the home page: never somewhere else.</summary>
        public static string LocalPath(string returnUrl) =>
            returnUrl is { Length: > 0 } url && url[0] == '/' && !url.StartsWith("//") && !url.StartsWith("/\\") && !url.Any(char.IsControl)
                ? url
                : "/";
    }
}
