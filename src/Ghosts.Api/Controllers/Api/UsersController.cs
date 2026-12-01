// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Controllers.Api;

public sealed record UserView(string Username, string DisplayName, string[] Roles, bool Disabled, DateTime? LockedUntil,
    DateTime CreatedAt, DateTime? LastSignInAt);

public sealed record NewUserRequest(string Username, string DisplayName, string Password, string[] Roles);

public sealed record UpdateUserRequest(string DisplayName, string[] Roles, bool? Disabled);

public sealed record ResetPasswordRequest(string Password);

/// <summary>
/// Local mode's users page: Administrators add users, disable them, reset passwords and set roles. There's no
/// self-registration, and the last enabled Administrator can't be disabled or demoted. Other modes answer 404.
/// </summary>
[ApiController]
[Route("api/users")]
[Permission(Permission.ManageUsers)]
public sealed class UsersController(LocalUsers users, IOptions<LoginOptions> login) : ControllerBase
{
    private bool Local => login.Value.ParsedMode == AuthMode.Local;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Local ? Ok((await users.ListAsync(ct)).Select(View)) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] NewUserRequest request, CancellationToken ct)
    {
        if (!Local) return NotFound();
        if (string.IsNullOrWhiteSpace(request?.Username)) return BadRequest(new { error = "A user needs a username." });
        if (PasswordProblem(request.Password) is { } problem) return problem;
        if (RolesProblem(request.Roles) is { } roles) return roles;
        var user = await users.AddAsync(request.Username, request.DisplayName, request.Password, request.Roles ?? [], ct);
        return user == null
            ? Conflict(new { error = $"There's already a user {request.Username.Trim()}." })
            : Created($"{Request.PathBase}/api/users/{Uri.EscapeDataString(user.Username)}", View(user));
    }

    [HttpPut("{username}")]
    public async Task<IActionResult> Update(string username, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        if (!Local) return NotFound();
        if (RolesProblem(request?.Roles) is { } roles) return roles;
        var (user, allowed) = await users.UpdateAsync(username, request?.DisplayName, request?.Roles, request?.Disabled, ct);
        if (user == null) return NotFound();
        return allowed
            ? Ok(View(user))
            : Conflict(new { error = "GHOSTS needs at least one enabled Administrator. Make someone else an Administrator first." });
    }

    [HttpPost("{username}/password")]
    public async Task<IActionResult> ResetPassword(string username, [FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        if (!Local) return NotFound();
        if (PasswordProblem(request?.Password) is { } problem) return problem;
        return await users.ResetPasswordAsync(username, request.Password, ct) ? NoContent() : NotFound();
    }

    private IActionResult PasswordProblem(string password) =>
        string.IsNullOrEmpty(password) || password.Length < 8
            ? BadRequest(new { error = "The password needs at least 8 characters." })
            : null;

    private IActionResult RolesProblem(IEnumerable<string> roles)
    {
        var unknown = (roles ?? []).Where(r => !Roles.All.Contains(Roles.Normalize(r))).ToList();
        return unknown.Count == 0
            ? null
            : BadRequest(new { error = $"GHOSTS has no role {string.Join(", ", unknown)}. The roles are {string.Join(", ", Roles.All)}." });
    }

    private static UserView View(AppUser u) =>
        new(u.Username, u.DisplayName, u.RoleList(), u.Disabled, u.LockedUntil, u.CreatedAt, u.LastSignInAt);
}
