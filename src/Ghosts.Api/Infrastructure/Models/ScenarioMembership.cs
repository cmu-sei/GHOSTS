// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models
{
    /// <summary>One user's role on one scenario. Keyed by username, so someone can be added before they first sign in.</summary>
    [Table("scenariomemberships")]
    public class ScenarioMembership
    {
        public int Id { get; set; }
        public int ScenarioId { get; set; }
        public string Username { get; set; }

        /// <summary>Owner, Editor, Deployer or Participant.</summary>
        public string Role { get; set; }
    }

    public static class MembershipRoles
    {
        public const string Owner = "Owner";
        public const string Editor = "Editor";
        public const string Deployer = "Deployer";
        public const string Participant = "Participant";

        public static readonly string[] All = [Owner, Editor, Deployer, Participant];

        /// <summary>The role as GHOSTS spells it, or null for one it doesn't know.</summary>
        public static string Normalize(string role) =>
            Array.Find(All, r => string.Equals(r, role?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public record ScenarioMemberDto(string Username, string Role);
}
