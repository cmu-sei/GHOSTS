// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>
    /// Swagger UI's Authorize button, with a Keycloak login (Keycloak mode): Swagger calls the API straight, not through
    /// the UI's proxy, so it carries no session cookie and sends a bearer token instead (code flow with PKCE, for
    /// <see cref="LoginOptions.SwaggerClientId"/>).
    /// </summary>
    public static class SwaggerLogin
    {
        private const string Scheme = "keycloak";

        /// <summary>The OpenAPI document says every operation takes Keycloak's OAuth2 code flow.</summary>
        public static void AddKeycloakSecurity(this SwaggerGenOptions options, LoginOptions login)
        {
            options.AddSecurityDefinition(Scheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Flows = new OpenApiOAuthFlows
                {
                    AuthorizationCode = new OpenApiOAuthFlow
                    {
                        AuthorizationUrl = new Uri(login.AuthorizationUrlOrDefault),
                        TokenUrl = new Uri(login.TokenUrlOrDefault),
                        Scopes = new Dictionary<string, string> { ["openid"] = "Sign in", ["profile"] = "Your name" }
                    }
                }
            });
            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(Scheme, document)] = ["openid", "profile"]
            });
        }

        /// <summary>Swagger UI signs in as the API's own client, with PKCE and no secret.</summary>
        public static void UseKeycloakLogin(this SwaggerUIOptions options, LoginOptions login)
        {
            options.OAuthClientId(login.SwaggerClientId);
            options.OAuthUsePkce();
            options.OAuthScopes("openid", "profile");
        }
    }
}
