// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Ghosts.Api.Infrastructure.Models
{
    /// <summary>A user who signs in with GHOSTS's own form (Authorization:Mode Local). Other modes leave the table empty.</summary>
    [Table("users")]
    public class AppUser
    {
        public Guid Id { get; set; }

        /// <summary>Unique without regard to case.</summary>
        public string Username { get; set; }

        public string DisplayName { get; set; }

        /// <summary>From ASP.NET Core's PasswordHasher.</summary>
        public string PasswordHash { get; set; }

        /// <summary>The user's app-wide roles, comma-separated.</summary>
        public string Roles { get; set; }

        public bool Disabled { get; set; }

        /// <summary>Failed sign-ins since the last good one or the last lockout.</summary>
        public int FailedSignIns { get; set; }

        public DateTime? LockedUntil { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime? LastSignInAt { get; set; }

        public string[] RoleList() =>
            (Roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToArray();
    }
}
