// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Ghosts.Api.Infrastructure.Models;

/// <summary>A planned event GHOSTS has decided how to carry out, and what the event said then, so it is decided again only when it changes.</summary>
[Table("chronicle_matches")]
[PrimaryKey(nameof(ChronicleId), nameof(PlannedEventId))]
public class ChronicleMatch
{
    public string ChronicleId { get; set; }

    public string PlannedEventId { get; set; }

    /// <summary>A hash of the event's title, inject, influence, cyber event and expected response, and of its actor not being a persona or pool and its having no time GHOSTS can keep.</summary>
    public string Fingerprint { get; set; }

    public DateTime MatchedAt { get; set; }
}
