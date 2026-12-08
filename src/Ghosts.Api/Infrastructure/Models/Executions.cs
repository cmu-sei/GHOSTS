#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models;

/// <summary>
/// Represents a specific execution/run of a Scenario template.
/// Multiple executions can be created from the same scenario with different parameters.
/// </summary>
[Table("executions")]
public class Execution
{
    public int Id { get; set; }

    /// <summary>
    /// Reference to the Scenario template being executed
    /// </summary>
    public int ScenarioId { get; set; }

    /// <summary>
    /// Custom name for this execution run (e.g., "APT Exercise - Team Alpha")
    /// If not provided, defaults to "{Scenario.Name} - Run {N}"
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Notes or description specific to this execution
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Current status of the execution
    /// </summary>
    public ExecutionStatus Status { get; set; } = ExecutionStatus.Created;

    /// <summary>
    /// When this execution was created/configured
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// When the execution actually started running
    /// </summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>
    /// When the execution completed (successfully or failed)
    /// </summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>
    /// JSON-serialized parameter overrides for this specific execution.
    /// Allows varying parameters like time scales, weights, random seeds, etc.
    /// Example: {"timeScale": 2.0, "engagementMultiplier": 1.5, "randomSeed": 12345}
    /// </summary>
    public string ParameterOverrides { get; set; } = "{}";

    /// <summary>
    /// JSON-serialized execution configuration.
    /// Example: {"autoStart": true, "pauseOnError": false, "recordDetailedMetrics": true}
    /// </summary>
    public string Configuration { get; set; } = "{}";

    /// <summary>
    /// JSON-serialized runtime metrics collected during execution.
    /// Updated as the execution runs.
    /// Example: {"npcActionsProcessed": 1250, "postsCreated": 342, "engagementScore": 8.7}
    /// </summary>
    public string Metrics { get; set; } = "{}";

    /// <summary>
    /// JSON-serialized error information if execution failed
    /// Example: {"error": "NPCInitializationException", "message": "Failed to load...", "timestamp": "..."}
    /// </summary>
    public string ErrorDetails { get; set; } = "{}";

    /// <summary>When the run was paused, while it is paused; null otherwise.</summary>
    public DateTime? PausedAt { get; set; }

    /// <summary>Total seconds the run has spent paused. The exercise clock is wall time since start minus this.</summary>
    public double PausedSeconds { get; set; }

    /// <summary>The run's ground truth: flags, facts, objectives met and decisions recorded (ExecutionRunState).</summary>
    [Column(TypeName = "jsonb")]
    public string? RunState { get; set; }

    /// <summary>The terrain provider's status for this run's instance (queued, building, ready, failed, tearing-down, deleted); null before any build.</summary>
    public string? TerrainStatus { get; set; }

    /// <summary>This run's terrain: provider, base, enclave, instance id, progress, log and manifest (ExecutionTerrainDto).</summary>
    [Column(TypeName = "jsonb")]
    public string? Terrain { get; set; }

    /// <summary>The Chronicle execution record this execution was built from and follows; null for one made in GHOSTS.</summary>
    public string? ChronicleId { get; set; }

    /// <summary>The record's last entry its timeline and NPCs reflect, so entries already built from are skipped.</summary>
    public long ChronicleSequence { get; set; }

    /// <summary>The last NPC activity published to the record as an observation.</summary>
    public int ChronicleActivityId { get; set; }

    // Navigation properties
    public Scenario Scenario { get; set; } = null!;
    public ICollection<ExecutionEvent> Events { get; set; } = new List<ExecutionEvent>();
    public ICollection<ExecutionMetricSnapshot> MetricSnapshots { get; set; } = new List<ExecutionMetricSnapshot>();
    public ICollection<ExecutionTimelineItem> TimelineItems { get; set; } = new List<ExecutionTimelineItem>();
}

/// <summary>
/// Status of an execution lifecycle
/// </summary>
public enum ExecutionStatus
{
    /// <summary>
    /// Execution has been created but not started
    /// </summary>
    Created,

    /// <summary>
    /// Execution is currently running
    /// </summary>
    Running,

    /// <summary>
    /// Execution has been paused by user or system
    /// </summary>
    Paused,

    /// <summary>
    /// Execution completed successfully
    /// </summary>
    Completed,

    /// <summary>
    /// Execution failed with errors
    /// </summary>
    Failed,

    /// <summary>
    /// Execution was cancelled by user
    /// </summary>
    Cancelled
}

/// <summary>
/// Represents a specific event that occurred during an execution.
/// Used for audit trail and debugging.
/// </summary>
[Table("execution_events")]
public class ExecutionEvent
{
    public int Id { get; set; }
    public int ExecutionId { get; set; }

    /// <summary>
    /// When this event occurred
    /// </summary>
    public DateTime Timestamp { get; set; }

    /// <summary>
    /// Type of event (e.g., "StatusChange", "InjectFired", "Error", "UserAction")
    /// </summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>
    /// Human-readable description of the event
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// JSON-serialized event data/context
    /// </summary>
    public string Data { get; set; } = "{}";

    /// <summary>
    /// Severity level (Info, Warning, Error)
    /// </summary>
    public string Severity { get; set; } = "Info";

    public Execution Execution { get; set; } = null!;
}

/// <summary>
/// Point-in-time snapshot of execution metrics.
/// Enables time-series analysis and visualization.
/// </summary>
[Table("execution_metric_snapshots")]
public class ExecutionMetricSnapshot
{
    public int Id { get; set; }
    public int ExecutionId { get; set; }

    /// <summary>
    /// When this snapshot was captured
    /// </summary>
    public DateTime Timestamp { get; set; }

    /// <summary>
    /// Elapsed time since execution start (in seconds)
    /// </summary>
    public int ElapsedSeconds { get; set; }

    /// <summary>
    /// JSON-serialized metrics at this point in time
    /// Example: {
    ///   "activeNpcs": 1000,
    ///   "totalPosts": 523,
    ///   "totalEngagements": 1847,
    ///   "viralPosts": 12,
    ///   "averageEngagementRate": 0.087,
    ///   "cpuUsagePercent": 45.2,
    ///   "memoryUsageMB": 2048
    /// }
    /// </summary>
    public string Metrics { get; set; } = "{}";

    public Execution Execution { get; set; } = null!;
}

/// <summary>
/// A snapshot of a ScenarioTimelineEvent scoped to a specific execution run.
/// Created when an execution is created; tracks independent per-run status.
/// </summary>
[Table("execution_timeline_items")]
public class ExecutionTimelineItem
{
    public int Id { get; set; }
    public int ExecutionId { get; set; }

    /// <summary>
    /// Original ScenarioTimelineEvent ID this was copied from (nullable for manually added items)
    /// </summary>
    public int? SourceTimelineEventId { get; set; }

    public string Time { get; set; } = string.Empty;
    public int Number { get; set; }
    public string Assigned { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending"; // Pending, Queued, Deployed, Completed, Failed, Skipped
    public string AutomationKind { get; set; } = "Manual"; // Manual, Workflow, MachineUpdate
    public string? WorkflowId { get; set; }
    public string? CompletedBy { get; set; }
    public string? Notes { get; set; }
    public string ResultData { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public TriggerKind TriggerKind { get; set; } = TriggerKind.PointInTime;
    public string? Schedule { get; set; }
    public string? TriggerCondition { get; set; }
    public DateTime? LastFiredAt { get; set; }
    public int FireCount { get; set; }

    /// <summary>The scenario event's extras (EventExtrasDto: document id, effects, expected response, indicators), copied at create.</summary>
    [Column(TypeName = "jsonb")]
    public string? Extras { get; set; }

    /// <summary>The Chronicle planned event this item carries out, for an execution built from a Chronicle record.</summary>
    public string? ChroniclePlannedEventId { get; set; }

    /// <summary>When the item's result was published to the Chronicle record; null until then.</summary>
    public DateTime? ChroniclePublishedAt { get; set; }

    public Execution Execution { get; set; } = null!;
}

// Request/Response DTOs

public record ExecutionDto(
    int Id,
    int ScenarioId,
    string ScenarioName, // Denormalized for convenience
    string Name,
    string Description,
    string Status,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    string ParameterOverrides,
    string Configuration,
    string Metrics,
    string ErrorDetails,
    // The caller's rights on the execution's scenario (viewExecutions, run, takePart...), so the UI can decide what to show
    string[] Rights = null,
    // Where an execution from Mission Control came from: its Chronicle execution record and scenario record; null for one made in GHOSTS
    string ChronicleId = null,
    string ScenarioChronicleId = null
);

public record CreateExecutionDto(
    int ScenarioId,
    string? Name,
    string? Description,
    string? ParameterOverrides,
    string? Configuration
);

public record UpdateExecutionDto(
    string? Name,
    string? Description,
    string? ParameterOverrides,
    string? Configuration
);

public record ExecutionEventDto(
    int Id,
    DateTime Timestamp,
    string EventType,
    string Description,
    string Data,
    string Severity
);

public record CreateExecutionEventDto(
    string EventType,
    string Description,
    string? Data,
    string? Severity
);

public record ExecutionMetricSnapshotDto(
    int Id,
    DateTime Timestamp,
    int ElapsedSeconds,
    string Metrics
);

/// <summary>
/// Summary statistics for an execution
/// </summary>
public record ExecutionSummaryDto(
    int Id,
    string Name,
    string Status,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    int? DurationSeconds,
    string ScenarioName,
    int EventCount,
    int SnapshotCount,
    string[] Rights = null,
    string ChronicleId = null,
    string ScenarioChronicleId = null
);

public record ExecutionTimelineItemDto(
    int Id,
    int ExecutionId,
    int? SourceTimelineEventId,
    string Time,
    int Number,
    string Assigned,
    string Description,
    string Status,
    string AutomationKind,
    string? WorkflowId,
    string? CompletedBy,
    string? Notes,
    string ResultData,
    DateTime CreatedAt,
    DateTime? CompletedAt,
    string TriggerKind,
    string? Schedule,
    string? TriggerCondition,
    DateTime? LastFiredAt,
    int FireCount,
    string? Extras,
    // The Chronicle planned event the item carries out, for an execution from Mission Control
    string? ChroniclePlannedEventId = null
);

public record CompleteTimelineItemDto(
    string Status, // Completed, Failed, Skipped
    string? Notes,
    string? CompletedBy
);
