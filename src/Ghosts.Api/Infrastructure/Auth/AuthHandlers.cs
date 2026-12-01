// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>
    /// None mode: every caller is an administrator. An auth proxy's header (Identity:UserHeader, X-Forwarded-User by
    /// default) names them, so an author's drafts stay theirs; without one the name is Authorization:DefaultUser. It names
    /// users, it doesn't authorize them: this mode is not a security boundary.
    /// </summary>
    public class NoSignInHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
        IOptions<LoginOptions> login, IConfiguration configuration)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Scheme = "None";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = configuration["Identity:UserHeader"] ?? "X-Forwarded-User";
            var named = Request.Headers[header].ToString().Trim();
            var user = named.Length > 0 ? named : login.Value.DefaultUser ?? "admin";
            var principal = Login.Principal(Scheme, user, user, [Roles.Administrator]);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme)));
        }
    }

    /// <summary>
    /// <c>Authorization: Bearer &lt;key&gt;</c> for apps and tools (Pandora, n8n, the MCP tool). The caller is the key's
    /// Name and has the key's Roles. Keys are compared in constant time; a key left blank in configuration matches nothing.
    /// </summary>
    public class ApiKeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
        IOptions<LoginOptions> login)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Scheme = "ApiKey";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var presented = Login.BearerToken(Request);
            if (string.IsNullOrEmpty(presented))
                return Task.FromResult(AuthenticateResult.NoResult());

            var match = Find(login.Value.ApiKeys, presented);
            if (match == null)
                return Task.FromResult(AuthenticateResult.Fail("Unknown API key"));

            var principal = Login.Principal(Scheme, match.Name, match.Name, match.Roles ?? []);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme)));
        }

        /// <summary>The configured key that matches, looking at every one so the time taken doesn't say which, or how close.</summary>
        public static ApiKeyOptions Find(IEnumerable<ApiKeyOptions> keys, string presented)
        {
            var given = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
            ApiKeyOptions found = null;
            foreach (var key in keys ?? [])
            {
                if (string.IsNullOrEmpty(key?.Key) || string.IsNullOrWhiteSpace(key.Name))
                    continue;
                if (CryptographicOperations.FixedTimeEquals(given, SHA256.HashData(Encoding.UTF8.GetBytes(key.Key))) && found == null)
                    found = key;
            }
            return found;
        }
    }

    internal static class RoleClaims
    {
        /// <summary>The roles on the principal, as GHOSTS spells them.</summary>
        public static string[] Of(ClaimsPrincipal user) =>
            user.Identities.SelectMany(i => i.FindAll(i.RoleClaimType)).Select(c => c.Value).Distinct().ToArray();
    }
}
