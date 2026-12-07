// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models;

/// <summary>Where GHOSTS is in one Chronicle record's history: the last entry it handled, so a restart resumes after it.</summary>
[Table("chronicle_cursors")]
public class ChronicleCursor
{
    [Key]
    public string ChronicleId { get; set; }

    public long Sequence { get; set; }

    public DateTime UpdatedAt { get; set; }
}
