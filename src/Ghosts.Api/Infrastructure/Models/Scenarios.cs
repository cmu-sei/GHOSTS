using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models;

public class Scenario
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Who created it, for display. Who may do what is in its memberships; the author became its first Owner.</summary>
    public string Author { get; set; }

    /// <summary>Null while the scenario is a draft: shown only to its members (and Range Operators), and not deployable.</summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>What its document says that no column holds (<see cref="ScenarioExtrasDto"/>).</summary>
    [Column(TypeName = "jsonb")]
    public string Extras { get; set; }

    /// <summary>
    /// The Chronicle scenario record this is the thin row for: the scenario that executions built from Chronicle belong
    /// to, so permissions, duration and NPC seating have a scenario to hang off. Null for a scenario made in GHOSTS.
    /// </summary>
    public string ChronicleId { get; set; }

    // Navigation properties
    public ScenarioParameters ScenarioParameters { get; set; }
    public TechnicalEnvironment TechnicalEnvironment { get; set; }
    public GameMechanics GameMechanics { get; set; }
    public ScenarioTimeline ScenarioTimeline { get; set; }
    public ICollection<Execution> Executions { get; set; } = new List<Execution>();
    public virtual ICollection<NpcRecord> Npcs { get; set; } = new List<NpcRecord>();

    // Scenario Builder navigation properties
    public string BuilderStatus { get; set; } = "None"; // None, Sources, Extracted, Enriched, Compiled

    /// <summary>The model the Scenario Builder uses for this scenario, for extraction and the conversation alike; null for the default.</summary>
    [System.ComponentModel.DataAnnotations.MaxLength(200)]
    public string BuilderModel { get; set; }

    /// <summary>The model's effort level for this scenario's conversations (H3); null for the model's default.</summary>
    [System.ComponentModel.DataAnnotations.MaxLength(20)]
    public string BuilderEffort { get; set; }
    public ICollection<ScenarioSource> Sources { get; set; } = new List<ScenarioSource>();
    public ICollection<ScenarioEntity> Entities { get; set; } = new List<ScenarioEntity>();
    public ICollection<ScenarioEdge> Edges { get; set; } = new List<ScenarioEdge>();
    public ICollection<ScenarioEnrichment> Enrichments { get; set; } = new List<ScenarioEnrichment>();
    public ICollection<ScenarioCompilation> Compilations { get; set; } = new List<ScenarioCompilation>();
    public ICollection<Objective> Objectives { get; set; } = new List<Objective>();
}

[Table("scenario_parameters")]
public class ScenarioParameters
{
    public int Id { get; set; }
    public int ScenarioId { get; set; }
    public string Objectives { get; set; }
    public string PoliticalContext { get; set; }
    public string RulesOfEngagement { get; set; }
    public string VictoryConditions { get; set; }

    // Navigation properties
    public Scenario Scenario { get; set; }
    public ICollection<Nation> Nations { get; set; } = new List<Nation>();
    public ICollection<ThreatActor> ThreatActors { get; set; } = new List<ThreatActor>();
    public ICollection<Inject> Injects { get; set; } = new List<Inject>();
    public ICollection<UserPool> UserPools { get; set; } = new List<UserPool>();
    public ICollection<ScenarioWorkflowBinding> WorkflowBindings { get; set; } = new List<ScenarioWorkflowBinding>();
}

/// <summary>
/// Binds an n8n animation workflow to a scenario so a run automatically schedules it.
/// Referenced by stable webhook path (e.g. "beliefs") rather than the n8n workflow id,
/// which REST import can reassign. Resolved to the live workflow/webhook at fire time.
/// </summary>
public class ScenarioWorkflowBinding
{
    public int Id { get; set; }
    public int ScenarioParametersId { get; set; }

    /// <summary>Stable reference to the n8n workflow — its webhook path (e.g. "beliefs", "social_graph").</summary>
    public string WorkflowRef { get; set; } = string.Empty;

    /// <summary>Human-friendly label for the bound workflow (e.g. "GHOSTS Belief").</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Cron schedule the workflow fires on during a run.</summary>
    public string Cron { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public ScenarioParameters ScenarioParameters { get; set; }

    /// <summary>
    /// The default animation workflow set seeded onto new scenarios so a run comes alive
    /// out of the box. Referenced by webhook path; edit here to change the shipped defaults.
    /// </summary>
    public static IReadOnlyList<ScenarioWorkflowBinding> Defaults() => new List<ScenarioWorkflowBinding>
    {
        new() { WorkflowRef = "beliefs",      DisplayName = "GHOSTS Belief",              Cron = "*/15 * * * *", Enabled = true },
        new() { WorkflowRef = "social_graph", DisplayName = "GHOSTS Social Graph",        Cron = "*/30 * * * *", Enabled = true },
        new() { WorkflowRef = "super-looper",  DisplayName = "GHOSTS Post to Social Media", Cron = "*/10 * * * *", Enabled = true }
    };
}

public class Nation
{
    public int Id { get; set; }
    public int ScenarioParametersId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Alignment { get; set; } = string.Empty; // friendly, adversary, neutral

    public ScenarioParameters ScenarioParameters { get; set; }
}

[Table("threat_actors")]
public class ThreatActor
{
    public int Id { get; set; }
    public int ScenarioParametersId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // state, criminal, hacktivist, insider
    public int Capability { get; set; }
    public string Ttps { get; set; } // Comma-separated MITRE ATT&CK techniques

    [Column(TypeName = "jsonb")]
    public string Extras { get; set; } // AdversaryExtrasDto

    public ScenarioParameters ScenarioParameters { get; set; }
}

public class Inject
{
    public int Id { get; set; }
    public int ScenarioParametersId { get; set; }
    public string Trigger { get; set; } = string.Empty; // e.g., T+10m, OnDetect
    public string Title { get; set; } = string.Empty;

    [Column(TypeName = "jsonb")]
    public string Extras { get; set; } // EventExtrasDto

    public ScenarioParameters ScenarioParameters { get; set; }
}

public class UserPool
{
    public int Id { get; set; }
    public int ScenarioParametersId { get; set; }
    public string Role { get; set; } = string.Empty;
    public int Count { get; set; }

    [Column(TypeName = "jsonb")]
    public string Extras { get; set; } // PoolExtrasDto

    public ScenarioParameters ScenarioParameters { get; set; }
}

[Table("technical_environments")]
public class TechnicalEnvironment
{
    public int Id { get; set; }
    public int ScenarioId { get; set; }
    public string NetworkTopology { get; set; }
    public string Services { get; set; }
    public string Assets { get; set; }
    public string Defenses { get; set; } // JSON array serialized as string

    public Scenario Scenario { get; set; }
    public ICollection<Vulnerability> Vulnerabilities { get; set; } = new List<Vulnerability>();
}

public class Vulnerability
{
    public int Id { get; set; }
    public int TechnicalEnvironmentId { get; set; }
    public string Asset { get; set; } = string.Empty;
    public string Cve { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;

    [Column(TypeName = "jsonb")]
    public string Extras { get; set; } // VulnerabilityExtrasDto

    public TechnicalEnvironment TechnicalEnvironment { get; set; }
}

[Table("game_mechanics")]
public class GameMechanics
{
    public int Id { get; set; }
    public int ScenarioId { get; set; }
    public string TimelineType { get; set; } = "real-time"; // real-time, compressed, turn-based
    public int DurationHours { get; set; }
    public string AdjudicationType { get; set; } = "manual"; // manual, automated, hybrid
    public string EscalationLadder { get; set; }
    public string BranchingLogic { get; set; }
    public bool CollectLogs { get; set; }
    public bool CollectNetwork { get; set; }
    public bool CollectEndpoint { get; set; }
    public bool CollectChat { get; set; }
    public string PerformanceMetrics { get; set; }

    public Scenario Scenario { get; set; }
}

[Table("scenario_timeline")]
public class ScenarioTimeline
{
    public int Id { get; set; }
    public int ScenarioId { get; set; }
    public int ExerciseDuration { get; set; }

    public Scenario Scenario { get; set; }
    public ICollection<ScenarioTimelineEvent> ScenarioTimelineEvents { get; set; } = new List<ScenarioTimelineEvent>();
}

public enum TriggerKind
{
    PointInTime,
    Scheduled,
    Triggered
}

public enum ExecutionType
{
    Manual,
    Workflow,
    /// <summary>Dispatched to the clients of the targeted NPCs (scenario document 1.2.0, execution.mode "npc").</summary>
    Npc
}

[Table("scenario_timeline_events")]
public class ScenarioTimelineEvent
{
    public int Id { get; set; }
    public int ScenarioTimelineId { get; set; }
    public string Time { get; set; } = string.Empty;
    public int Number { get; set; }
    public string Assigned { get; set; } = string.Empty; // White Cell, Red Team, Blue Team, Green Cell
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending"; // Pending, Active, Complete
    public string ObjectiveIds { get; set; } // JSON array of objective IDs, e.g. "[1,2,3]"

    public TriggerKind TriggerKind { get; set; } = TriggerKind.PointInTime;
    public string Schedule { get; set; } // Cron expression or interval (e.g. "*/5 * * * *", "PT5M")
    public string TriggerCondition { get; set; } // Event name or expression (e.g. "OnDetect", "NpcCount > 50")

    public ExecutionType ExecutionType { get; set; } = ExecutionType.Manual;
    public string WorkflowId { get; set; }

    [Column(TypeName = "jsonb")]
    public string Extras { get; set; } // EventExtrasDto

    public ScenarioTimeline Timeline { get; set; }
}

// Request/Response DTOs
public record ScenarioDto(
    int Id,
    string Name,
    string Description,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    ScenarioParametersDto ScenarioParameters,
    TechnicalEnvironmentDto TechnicalEnvironment,
    GameMechanicsDto GameMechanics,
    TimelineDto Timeline,
    string BuilderStatus,
    string Author = null,
    DateTime? PublishedAt = null,
    ScenarioExtrasDto Extras = null,
    // The caller's membership role (Owner, Editor, Deployer, Participant or null) and rights, so the UI can decide what to show
    string Membership = null,
    string[] Rights = null
);

public record CreateScenarioDto(
    string Name,
    string Description,
    ScenarioParametersDto ScenarioParameters,
    TechnicalEnvironmentDto TechnicalEnvironment,
    GameMechanicsDto GameMechanics,
    TimelineDto Timeline,
    List<ScenarioEntityImportDto> Entities = null,
    List<ScenarioEdgeImportDto> Edges = null,
    List<ScenarioObjectiveImportDto> Objectives = null,
    ScenarioExtrasDto Extras = null
);

/// <summary>An entity created with the scenario. <see cref="Id"/> is document-local; edges refer to it.</summary>
public record ScenarioEntityImportDto(
    string Id,
    string Name,
    string Type,
    string Description,
    string Properties,
    string ExternalId,
    string Origin,
    decimal Confidence,
    bool IsReviewed
);

/// <summary>An edge created with the scenario, between two document-local entity ids.</summary>
public record ScenarioEdgeImportDto(
    string From,
    string To,
    string Type,
    string Label,
    decimal Weight,
    string Properties,
    string Origin,
    decimal Confidence,
    bool IsReviewed
);

/// <summary>
/// An objective created with the scenario. <see cref="Id"/> is document-local: timeline events
/// refer to it, and create rewrites those references to the database ids it assigns.
/// </summary>
public record ScenarioObjectiveImportDto(
    int Id,
    int? ParentId,
    string Name,
    string Description,
    string Type,
    int Priority,
    string SuccessCriteria,
    string Assigned,
    int SortOrder,
    ObjectiveExtrasDto Extras = null
);

public record UpdateScenarioDto(
    string Name,
    string Description,
    ScenarioParametersDto ScenarioParameters,
    TechnicalEnvironmentDto TechnicalEnvironment,
    GameMechanicsDto GameMechanics,
    TimelineDto Timeline,
    string BuilderStatus = null,
    ScenarioExtrasDto Extras = null
);

public record ScenarioParametersDto(
    List<NationDto> Nations,
    List<ThreatActorDto> ThreatActors,
    List<InjectDto> Injects,
    List<UserPoolDto> UserPools,
    string Objectives,
    string PoliticalContext,
    string RulesOfEngagement,
    string VictoryConditions,
    List<ScenarioWorkflowBindingDto> WorkflowBindings = null
);

public record NationDto(string Name, string Alignment);

public record ThreatActorDto(string Name, string Type, int Capability, List<string> Ttps, AdversaryExtrasDto Extras = null);

public record InjectDto(string Trigger, string Title, EventExtrasDto Extras = null);

public record UserPoolDto(string Role, int Count, PoolExtrasDto Extras = null);

public record ScenarioWorkflowBindingDto(string WorkflowRef, string DisplayName, string Cron, bool Enabled);

public record TechnicalEnvironmentDto(
    string NetworkTopology,
    string Services,
    string Assets,
    List<string> Defenses,
    List<VulnerabilityDto> Vulnerabilities
);

public record VulnerabilityDto(string Asset, string Cve, string Severity, VulnerabilityExtrasDto Extras = null);

public record GameMechanicsDto(
    string TimelineType,
    int DurationHours,
    string AdjudicationType,
    string EscalationLadder,
    string BranchingLogic,
    TelemetryDto Telemetry,
    string PerformanceMetrics
);

public record TelemetryDto(
    bool CollectLogs,
    bool CollectNetwork,
    bool CollectEndpoint,
    bool CollectChat
);

public record TimelineDto(
    int ExerciseDuration,
    List<TimelineEventDto> Events
);

public record TimelineEventDto(
    string Time,
    int Number,
    string Assigned,
    string Description,
    string Status,
    List<int> ObjectiveIds = null,
    string TriggerKind = "PointInTime",
    string Schedule = null,
    string TriggerCondition = null,
    string ExecutionType = "Manual",
    string WorkflowId = null,
    EventExtrasDto Extras = null
);
