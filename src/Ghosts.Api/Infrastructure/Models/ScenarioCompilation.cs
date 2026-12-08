// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models;

// What the former scenario builder's compile left behind. Nothing writes these any more; the dispatcher still seats the
// NPCs of a scenario's latest completed compilation, so scenarios compiled before keep running as they did.

[Table("scenario_compilations")]
public class ScenarioCompilation
{
    public int Id { get; set; }
    public int ScenarioId { get; set; }

    [MaxLength(500)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    public string Status { get; set; } = "Pending"; // Pending, Compiling, Completed, Failed

    [Column(TypeName = "jsonb")]
    public string PackageData { get; set; } = "{}"; // compiled GHOSTS-native scenario package

    public int NpcCount { get; set; }
    public int TimelineEventCount { get; set; }
    public int InjectCount { get; set; }

    public string ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    // Navigation
    public Scenario Scenario { get; set; }
}

[Table("scenario_npc_assignments")]
public class ScenarioNpcAssignment
{
    public int Id { get; set; }
    public int ScenarioId { get; set; }
    public int CompilationId { get; set; }

    /// <summary>NPC that will be deployed</summary>
    public Guid NpcId { get; set; }

    /// <summary>Registered machine that will execute the NPC's timeline</summary>
    public Guid MachineId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public Scenario Scenario { get; set; }
    public ScenarioCompilation Compilation { get; set; }
}
