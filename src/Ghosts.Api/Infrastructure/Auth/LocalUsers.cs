// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Infrastructure.Auth
{
    /// <summary>
    /// Local mode's users: the first administrator, signing in with lockout, and changing one's own password. A failed
    /// sign-in looks the same whether the user is unknown, locked out, disabled or gave the wrong password.
    /// </summary>
    public class LocalUsers(ApplicationDbContext context, IOptions<LoginOptions> login)
    {
        private static readonly PasswordHasher<AppUser> Hasher = new();

        /// <summary>Checked against when there's no user or hash, so a miss takes as long as a wrong password.</summary>
        private static readonly string Decoy = Hasher.HashPassword(new AppUser(), Guid.NewGuid().ToString());

        /// <summary>
        /// Creates the first administrator when the table is empty, from Authorization:Local; without a password there,
        /// GHOSTS stops instead of starting with nobody able to sign in. After that, the configured password is ignored.
        /// </summary>
        public async Task EnsureAdminAsync(CancellationToken ct = default)
        {
            var local = login.Value.Local ?? new LocalLoginOptions();
            var username = string.IsNullOrWhiteSpace(local.AdminUsername) ? "admin" : local.AdminUsername.Trim();

            if (!string.IsNullOrWhiteSpace(local.ResetAdminPassword))
            {
                await ResetAdminAsync(username, local.ResetAdminPassword, ct);
                return;
            }

            if (await context.Users.AnyAsync(ct))
                return;

            if (string.IsNullOrWhiteSpace(local.AdminPassword))
                throw new InvalidOperationException(
                    "Authorization:Mode is Local and there are no users yet, but Authorization:Local:AdminPassword isn't set. " +
                    "Set it (Authorization__Local__AdminPassword) to create the first administrator.");

            await AddAsync(username, username, local.AdminPassword, [Roles.Administrator], ct);
        }

        /// <summary>The recovery Authorization:Local:ResetAdminPassword asks for.</summary>
        private async Task ResetAdminAsync(string username, string password, CancellationToken ct)
        {
            var user = await FindAsync(username, ct);
            if (user == null)
            {
                await AddAsync(username, username, password, [Roles.Administrator], ct);
            }
            else
            {
                user.PasswordHash = Hasher.HashPassword(user, password);
                user.Disabled = false;
                user.FailedSignIns = 0;
                user.LockedUntil = null;
                if (!user.RoleList().Contains(Roles.Administrator))
                    user.Roles = string.Join(",", user.RoleList().Append(Roles.Administrator));
                await context.SaveChangesAsync(ct);
            }
            NLog.LogManager.GetCurrentClassLogger().Warn(
                $"Authorization:Local:ResetAdminPassword reset {username}'s password. Remove the setting now that it has.");
        }

        // ===== The users page (Administrators, Local mode) =====

        public Task<List<AppUser>> ListAsync(CancellationToken ct = default) =>
            context.Users.AsNoTracking().OrderBy(u => u.Username).ToListAsync(ct);

        /// <summary>A new user, or null when the username is taken.</summary>
        public async Task<AppUser> AddAsync(string username, string displayName, string password, IEnumerable<string> roles, CancellationToken ct = default)
        {
            if (await FindAsync(username, ct) != null)
                return null;
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                Username = username.Trim(),
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? username.Trim() : displayName.Trim(),
                Roles = JoinRoles(roles),
                CreatedAt = DateTime.UtcNow
            };
            user.PasswordHash = Hasher.HashPassword(user, password);
            context.Users.Add(user);
            await context.SaveChangesAsync(ct);
            return user;
        }

        /// <summary>
        /// Changes a user's display name, roles or whether they're disabled. Refused (false) when it would leave no
        /// enabled Administrator.
        /// </summary>
        public async Task<(AppUser User, bool Allowed)> UpdateAsync(string username, string displayName, IEnumerable<string> roles, bool? disabled, CancellationToken ct = default)
        {
            var user = await FindAsync(username, ct);
            if (user == null) return (null, true);

            var newRoles = roles == null ? user.Roles : JoinRoles(roles);
            var newDisabled = disabled ?? user.Disabled;
            var wasAdmin = !user.Disabled && user.RoleList().Contains(Roles.Administrator);
            var staysAdmin = !newDisabled && new AppUser { Roles = newRoles }.RoleList().Contains(Roles.Administrator);
            if (wasAdmin && !staysAdmin && await EnabledAdministratorsAsync(ct) <= 1)
                return (user, false);

            if (displayName != null) user.DisplayName = displayName.Trim();
            user.Roles = newRoles;
            user.Disabled = newDisabled;
            await context.SaveChangesAsync(ct);
            return (user, true);
        }

        /// <summary>An administrator sets a user's password; it also lifts a lockout.</summary>
        public async Task<bool> ResetPasswordAsync(string username, string password, CancellationToken ct = default)
        {
            var user = await FindAsync(username, ct);
            if (user == null) return false;
            user.PasswordHash = Hasher.HashPassword(user, password);
            user.FailedSignIns = 0;
            user.LockedUntil = null;
            await context.SaveChangesAsync(ct);
            return true;
        }

        /// <summary>The user behind a session, if they still exist and aren't disabled.</summary>
        public async Task<AppUser> ActiveAsync(string username, CancellationToken ct = default)
        {
            var user = await FindAsync(username, ct);
            return user is { Disabled: false } ? user : null;
        }

        private async Task<int> EnabledAdministratorsAsync(CancellationToken ct) =>
            (await context.Users.AsNoTracking().Where(u => !u.Disabled).Select(u => u.Roles).ToListAsync(ct))
            .Count(r => new AppUser { Roles = r }.RoleList().Contains(Roles.Administrator));

        private static string JoinRoles(IEnumerable<string> roles) =>
            string.Join(",", (roles ?? []).Select(Roles.Normalize).Where(r => r.Length > 0).Distinct());

        /// <summary>The user, signed in, or null.</summary>
        public async Task<AppUser> SignInAsync(string username, string password, CancellationToken ct = default)
        {
            var user = await FindAsync(username, ct);
            var now = DateTime.UtcNow;
            if (user == null || user.Disabled || user.LockedUntil > now || string.IsNullOrEmpty(user.PasswordHash))
            {
                Hasher.VerifyHashedPassword(new AppUser(), Decoy, password ?? "");
                return null;
            }

            var result = Hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "");
            if (result == PasswordVerificationResult.Failed)
            {
                var local = login.Value.Local ?? new LocalLoginOptions();
                user.FailedSignIns++;
                if (user.FailedSignIns >= Math.Max(1, local.MaxFailedSignIns))
                {
                    user.LockedUntil = now.AddMinutes(local.LockoutMinutes);
                    user.FailedSignIns = 0;
                }
                await context.SaveChangesAsync(ct);
                return null;
            }

            if (result == PasswordVerificationResult.SuccessRehashNeeded)
                user.PasswordHash = Hasher.HashPassword(user, password);
            user.FailedSignIns = 0;
            user.LockedUntil = null;
            user.LastSignInAt = now;
            await context.SaveChangesAsync(ct);
            return user;
        }

        /// <summary>Changes the user's own password, given the current one.</summary>
        public async Task<bool> ChangePasswordAsync(string username, string current, string replacement, CancellationToken ct = default)
        {
            var user = await FindAsync(username, ct);
            if (user == null || user.Disabled || string.IsNullOrEmpty(user.PasswordHash)
                || Hasher.VerifyHashedPassword(user, user.PasswordHash, current ?? "") == PasswordVerificationResult.Failed)
                return false;

            user.PasswordHash = Hasher.HashPassword(user, replacement);
            await context.SaveChangesAsync(ct);
            return true;
        }

        public Task<AppUser> FindAsync(string username, CancellationToken ct)
        {
            var key = (username ?? "").Trim().ToLower();
            return key.Length == 0
                ? Task.FromResult<AppUser>(null)
                : context.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == key, ct);
        }
    }
}
