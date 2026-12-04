// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Controllers.Api;

/// <summary>Who is at the keyboard, for the UI: their roles and the app-wide permissions those give (see Permissions).</summary>
public sealed record MeView(string Mode, bool SignedIn, string User, string DisplayName, string[] Roles, string[] Permissions);

public sealed record SignInRequest(string Username, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>Signing in and out (Local and Keycloak modes), and who is signed in.</summary>
[ApiController]
[Route("api")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AuthController(IOptions<LoginOptions> login, LocalUsers users) : ControllerBase
{
    private AuthMode Mode => login.Value.ParsedMode;

    /// <summary>GET /api/me: who is signed in, or signedIn false. Never 401, so the UI can always ask.</summary>
    [HttpGet("me")]
    [AllowAnonymous]
    public MeView Me()
    {
        var mode = Mode.ToString();
        if (User.Identity?.IsAuthenticated != true)
            return new MeView(mode, false, null, null, [], []);

        var user = User.Identity.Name ?? User.FindFirst("sub")?.Value;
        var displayName = User.FindFirst(Login.DisplayNameClaim)?.Value ?? user;
        return new MeView(mode, true, user, displayName, RoleClaims.Of(User), PermissionNames(User));
    }

    /// <summary>
    /// GET /api/auth/login?returnUrl= — a browser navigation, not a call: in Keycloak mode off to Keycloak, then back to
    /// returnUrl signed in. In the other modes, straight back (Local mode's form posts here instead).
    /// </summary>
    [HttpGet("auth/login")]
    [AllowAnonymous]
    public async Task<IActionResult> SignIn(string returnUrl, [FromServices] IOptionsMonitor<OpenIdConnectOptions> oidc, CancellationToken ct)
    {
        // returnUrl is a path inside the app; the redirect puts the path base in front of it
        var target = Login.UnderPathBase(Request, returnUrl);
        if (Mode != AuthMode.Keycloak)
            return LocalRedirect(target);

        // Keycloak's discovery document first, so an unreachable Keycloak is a clear 503 and not an error page
        try
        {
            var options = oidc.Get(OpenIdConnectDefaults.AuthenticationScheme);
            if (options.Configuration == null && options.ConfigurationManager != null)
                await options.ConfigurationManager.GetConfigurationAsync(ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or System.Net.Http.HttpRequestException)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "KEYCLOAK_UNREACHABLE",
                detail: $"GHOSTS can't reach Keycloak at {login.Value.Authority}, so it can't sign you in. Try again later, or ask whoever runs GHOSTS.");
        }
        return Challenge(new AuthenticationProperties { RedirectUri = target }, OpenIdConnectDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// POST /api/auth/login {username, password} — Local mode's sign-in, answered with the session cookie. A failure says
    /// only that it failed: not whether the user exists, is locked out or is disabled.
    /// </summary>
    [HttpPost("auth/login")]
    [AllowAnonymous]
    public async Task<IActionResult> SignInLocal([FromBody] SignInRequest request, CancellationToken ct)
    {
        if (Mode != AuthMode.Local)
            return NotFound();

        var user = await users.SignInAsync(request?.Username, request?.Password, ct);
        if (user == null)
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "SIGN_IN_FAILED",
                detail: "That username and password don't match a user who can sign in.");

        var principal = Login.Principal(CookieAuthenticationDefaults.AuthenticationScheme, user.Username, user.DisplayName, user.RoleList());
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Ok(new MeView(Mode.ToString(), true, user.Username, user.DisplayName ?? user.Username, RoleClaims.Of(principal), PermissionNames(principal)));
    }

    private static string[] PermissionNames(ClaimsPrincipal user) => Permissions.Of(user).Select(p => p.ToString()).ToArray();

    /// <summary>POST /api/auth/password {currentPassword, newPassword} — a Local user changes their own password.</summary>
    [SignedIn]
    [HttpPost("auth/password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        if (Mode != AuthMode.Local || User.Identity?.AuthenticationType != CookieAuthenticationDefaults.AuthenticationScheme)
            return NotFound();
        if (string.IsNullOrEmpty(request?.NewPassword) || request.NewPassword.Length < 8)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "PASSWORD_TOO_SHORT",
                detail: "The new password needs at least 8 characters.");
        if (!await users.ChangePasswordAsync(User.Identity.Name, request.CurrentPassword, request.NewPassword, ct))
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "WRONG_PASSWORD",
                detail: "The current password isn't right.");
        return NoContent();
    }

    /// <summary>POST /api/auth/logout — a form post from the profile menu: ends the session (and Keycloak's), then home.</summary>
    [HttpPost("auth/logout")]
    [AllowAnonymous]
    public IActionResult Logout() => Mode switch
    {
        AuthMode.Keycloak => SignOut(new AuthenticationProperties { RedirectUri = Login.UnderPathBase(Request, "/") },
            CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme),
        AuthMode.Local => SignOut(new AuthenticationProperties { RedirectUri = Login.UnderPathBase(Request, "/") }, CookieAuthenticationDefaults.AuthenticationScheme),
        _ => LocalRedirect(Login.UnderPathBase(Request, "/"))
    };
}
