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

    /// <summary>
    /// The <see cref="Fingerprint"/> of the content GHOSTS last decided in full, and the decision (JSON; null when
    /// GHOSTS does not carry the event out). They are stored before the decision is published and kept after, so that
    /// publishing it again, when Chronicle did not take it or the event lost its time for a while and has it back, asks
    /// no model again. A decision taken from an earlier execution of the scenario is kept the same way. Both are null
    /// before the first such decision, and once a person's confirmed assignment is kept in its place.
    /// </summary>
    public string DecidedFingerprint { get; set; }

    public string Decision { get; set; }
}
