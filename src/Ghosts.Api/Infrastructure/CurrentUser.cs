// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Microsoft.AspNetCore.Http;

namespace Ghosts.Api.Infrastructure
{
    /// <summary>
    /// The user making the request, as authentication named them (see Auth/Login): the session's user, the token's
    /// or the API key's name, or in None mode the auth proxy's header or Authorization:DefaultUser. Work done outside
    /// a request, like seeding, has no user and is "anonymous".
    /// </summary>
    public class CurrentUser(IHttpContextAccessor accessor)
    {
        public const string Anonymous = "anonymous";

        public string Name
        {
            get
            {
                var user = accessor.HttpContext?.User;
                if (user?.Identity?.IsAuthenticated != true)
                    return Anonymous;
                var name = user.Identity.Name ?? user.FindFirst("sub")?.Value;
                return string.IsNullOrWhiteSpace(name) ? Anonymous : name.Trim();
            }
        }
    }
}
