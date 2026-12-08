// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Chronicle;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Controllers.Api;

[ApiController]
[Route("api/[controller]")]
public class ExecutionsController : ControllerBase
{
    private readonly IExecutionService _executionService;
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<ExecutionsController> _logger;

    private readonly ScenarioAccess _access;

    public ExecutionsController(IExecutionService executionService, ApplicationDbContext dbContext, ScenarioAccess access, ILogger<ExecutionsController> logger)
    {
        _access = access;
        _executionService = executionService;
        _dbContext = dbContext;
        _logger = logger;
    }

    // GET: api/executions
    [SignedIn]
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ExecutionSummaryDto>>> GetExecutions(
        [FromQuery] int? scenarioId,
        CancellationToken ct)
    {
        try
        {
            var executions = await _executionService.GetAllAsync(scenarioId, ct);
            // The executions of scenarios the caller is a member of; all of them for Range Operators and Administrators
            var scenarios = await _access.ExecutionScenariosAsync(User, ct);
            var ids = executions.Select(e => e.Id).ToList();
            var scenarioOf = await _dbContext.Executions.AsNoTracking().Where(e => ids.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.ScenarioId, ct);
            var rights = await _access.RightsAsync(User, scenarioOf.Values, ct);
            return Ok(executions
                .Where(e => scenarioOf.TryGetValue(e.Id, out var s) && (scenarios == null || scenarios.Contains(s)))
                .Select(e => e with { Rights = rights[scenarioOf[e.Id]] }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting executions");
            return StatusCode(500, new { error = "Error retrieving executions" });
        }
    }

    // GET: api/executions/5
    [ExecutionAccess(ScenarioRight.ViewExecutions)]
    [HttpGet("{id}")]
    public async Task<ActionResult<ExecutionDto>> GetExecution(int id, CancellationToken ct)
    {
        try
        {
            var execution = await _executionService.GetByIdAsync(id, ct);
            return Ok(await WithRights(MapToDto(execution)));
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error retrieving execution" });
        }
    }

    // GET: api/executions/5/events
    [ExecutionAccess(ScenarioRight.ViewExecutions)]
    [HttpGet("{id}/events")]
    public async Task<ActionResult<IEnumerable<ExecutionEventDto>>> GetExecutionEvents(
        int id,
        [FromQuery] string eventType = null,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        try
        {
            var events = await _executionService.GetEventsAsync(id, eventType, limit, ct);

            return Ok(events.Select(e => new ExecutionEventDto(
                e.Id,
                e.Timestamp,
                e.EventType,
                e.Description,
                e.Data,
                e.Severity
            )));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting events for execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error retrieving execution events" });
        }
    }

    // GET: api/executions/5/metrics
    [ExecutionAccess(ScenarioRight.ViewExecutions)]
    [HttpGet("{id}/metrics")]
    public async Task<ActionResult<IEnumerable<ExecutionMetricSnapshotDto>>> GetExecutionMetrics(
        int id,
        [FromQuery] int? limit = 100,
        CancellationToken ct = default)
    {
        try
        {
            var snapshots = await _executionService.GetMetricsAsync(id, limit, ct);

            return Ok(snapshots.Select(ms => new ExecutionMetricSnapshotDto(
                ms.Id,
                ms.Timestamp,
                ms.ElapsedSeconds,
                ms.Metrics
            )));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting metrics for execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error retrieving execution metrics" });
        }
    }

    // POST: api/executions
    [SignedIn]
    [HttpPost]
    public async Task<ActionResult<ExecutionDto>> CreateExecution(CreateExecutionDto dto, CancellationToken ct)
    {
        // Running a scenario needs Owner or Deployer on it, or Range Operator
        if (ScenarioAccess.Refusal(await _access.CheckScenarioAsync(User, dto.ScenarioId, ScenarioRight.Run, ct)) is { } refused)
            return (ActionResult)refused;
        try
        {
            var execution = await _executionService.CreateAsync(dto, ct);
            return CreatedAtAction(nameof(GetExecution), new { id = execution.Id }, await WithRights(MapToDto(execution)));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating execution");
            return StatusCode(500, new { error = "Error creating execution" });
        }
    }

    // PUT: api/executions/5
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateExecution(int id, UpdateExecutionDto dto, CancellationToken ct)
    {
        try
        {
            await _executionService.UpdateAsync(id, dto, ct);
            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error updating execution" });
        }
    }

    // DELETE: api/executions/5
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteExecution(int id, CancellationToken ct)
    {
        try
        {
            if (await ControlledInMissionControl(id, ct) is { } refused) return refused;
            await _executionService.DeleteAsync(id, ct);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            // Check if it's a "cannot delete" error vs "not found" error
            if (ex.Message.Contains("Cannot delete"))
            {
                return BadRequest(new { error = ex.Message });
            }
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error deleting execution" });
        }
    }

    // POST: api/executions/5/start
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/start")]
    public async Task<ActionResult<ExecutionDto>> StartExecution(int id, CancellationToken ct)
    {
        try
        {
            if (await ControlledInMissionControl(id, ct) is { } refused) return refused;
            var execution = await _executionService.StartAsync(id, ct);
            return Ok(await WithRights(MapToDto(execution)));
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("Cannot start"))
            {
                return BadRequest(new { error = ex.Message });
            }
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error starting execution" });
        }
    }

    // POST: api/executions/5/pause
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/pause")]
    public async Task<ActionResult<ExecutionDto>> PauseExecution(int id, CancellationToken ct)
    {
        try
        {
            if (await ControlledInMissionControl(id, ct) is { } refused) return refused;
            var execution = await _executionService.PauseAsync(id, ct);
            return Ok(await WithRights(MapToDto(execution)));
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("Can only pause"))
            {
                return BadRequest(new { error = ex.Message });
            }
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error pausing execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error pausing execution" });
        }
    }

    // POST: api/executions/5/stop
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/stop")]
    public async Task<ActionResult<ExecutionDto>> StopExecution(int id, [FromQuery] bool failed = false, CancellationToken ct = default)
    {
        try
        {
            if (await ControlledInMissionControl(id, ct) is { } refused) return refused;
            var execution = await _executionService.StopAsync(id, failed, ct);
            return Ok(await WithRights(MapToDto(execution)));
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("already in terminal state"))
            {
                return BadRequest(new { error = ex.Message });
            }
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error stopping execution" });
        }
    }

    // POST: api/executions/5/cancel
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/cancel")]
    public async Task<ActionResult<ExecutionDto>> CancelExecution(int id, CancellationToken ct)
    {
        try
        {
            if (await ControlledInMissionControl(id, ct) is { } refused) return refused;
            var execution = await _executionService.CancelAsync(id, ct);
            return Ok(await WithRights(MapToDto(execution)));
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("already in terminal state"))
            {
                return BadRequest(new { error = ex.Message });
            }
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error cancelling execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error cancelling execution" });
        }
    }

    /// <summary>
    /// 409 for an execution from Mission Control: Mission Control starts, pauses and ends it, and GHOSTS follows its
    /// milestones, so it is not started, paused, stopped, cancelled or deleted here.
    /// </summary>
    private async Task<ObjectResult> ControlledInMissionControl(int id, CancellationToken ct) =>
        await _dbContext.Executions.AnyAsync(e => e.Id == id && e.ChronicleId != null, ct)
            ? Conflict(new { error = "This execution is controlled in Mission Control: start, pause and end it there." })
            : null;

    // POST: api/executions/5/events
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/events")]
    public async Task<ActionResult<ExecutionEventDto>> AddExecutionEvent(int id, CreateExecutionEventDto dto, CancellationToken ct)
    {
        try
        {
            var executionEvent = await _executionService.AddEventAsync(id, dto, ct);

            return CreatedAtAction(
                nameof(GetExecutionEvents),
                new { id },
                new ExecutionEventDto(
                    executionEvent.Id,
                    executionEvent.Timestamp,
                    executionEvent.EventType,
                    executionEvent.Description,
                    executionEvent.Data,
                    executionEvent.Severity
                )
            );
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adding event to execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error adding execution event" });
        }
    }

    // POST: api/executions/5/metrics
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/metrics")]
    public async Task<ActionResult<ExecutionMetricSnapshotDto>> AddMetricSnapshot(int id, [FromBody] JsonElement metricsData, CancellationToken ct)
    {
        try
        {
            var snapshot = await _executionService.AddMetricSnapshotAsync(id, metricsData, ct);

            return CreatedAtAction(
                nameof(GetExecutionMetrics),
                new { id },
                new ExecutionMetricSnapshotDto(
                    snapshot.Id,
                    snapshot.Timestamp,
                    snapshot.ElapsedSeconds,
                    snapshot.Metrics
                )
            );
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adding metric snapshot to execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error adding metric snapshot" });
        }
    }

    // PUT: api/executions/5/metrics (update current metrics in execution)
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPut("{id}/metrics")]
    public async Task<IActionResult> UpdateExecutionMetrics(int id, [FromBody] JsonElement metricsData, CancellationToken ct)
    {
        try
        {
            await _executionService.UpdateMetricsAsync(id, metricsData, ct);
            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating metrics for execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error updating execution metrics" });
        }
    }

    // PUT: api/executions/5/error (set error details)
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPut("{id}/error")]
    public async Task<IActionResult> SetExecutionError(int id, [FromBody] JsonElement errorData, CancellationToken ct)
    {
        try
        {
            await _executionService.SetErrorAsync(id, errorData, ct);
            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting error details for execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error setting execution error" });
        }
    }

    // GET: api/executions/5/timeline-items
    [ExecutionAccess(ScenarioRight.ViewExecutions)]
    [HttpGet("{id}/timeline-items")]
    public async Task<ActionResult<IEnumerable<ExecutionTimelineItemDto>>> GetTimelineItems(int id, CancellationToken ct)
    {
        try
        {
            var items = await _executionService.GetTimelineItemsAsync(id, ct);
            return Ok(items.Select(MapTimelineItemToDto));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting timeline items for execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error retrieving timeline items" });
        }
    }

    /// <summary>
    /// For an execution from Mission Control: its Chronicle record and scenario, and how each planned event maps in
    /// GHOSTS (a workflow, an NPC action, or not GHOSTS'), with GHOSTS's assignment state and its item's state. The
    /// record is read from Chronicle; when that fails, the events are those GHOSTS made items for. 404 for an execution
    /// made in GHOSTS. GHOSTS reads the record as a designer, which sees every planned event, so only a caller who may
    /// run the execution gets the record's events; anyone else who may see the execution gets the events GHOSTS made
    /// items for, which its timeline shows them already.
    /// </summary>
    // GET: api/executions/5/chronicle
    [ExecutionAccess(ScenarioRight.ViewExecutions)]
    [HttpGet("{id}/chronicle")]
    public async Task<ActionResult<ExecutionChronicleDto>> GetChronicle(int id, [FromServices] ChronicleClient chronicle,
        [FromServices] IOptions<ChronicleOptions> options, CancellationToken ct)
    {
        var execution = await _dbContext.Executions.AsNoTracking().Include(e => e.Scenario).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (execution?.ChronicleId == null)
            return NotFound();

        var items = await _dbContext.ExecutionTimelineItems.AsNoTracking().Where(i => i.ExecutionId == id).ToListAsync(ct);
        string error;
        if (await _access.CheckExecutionAsync(User, id, ScenarioRight.Run, ct) != AccessResult.Allowed)
            error = "Only those who may run this execution see every planned event of its record.";
        else if (!options.Value.Enabled)
            error = "The Chronicle link is off (Chronicle:Url is empty).";
        else
        {
            try
            {
                var view = await chronicle.GetRecordAsync(execution.ChronicleId, ct);
                return new ExecutionChronicleDto(execution.ChronicleId, execution.Scenario?.ChronicleId, true, null, ChronicleEventMap.FromRecord(view, items));
            }
            catch (Exception ex) when (ex is ChronicleException or System.Net.Http.HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Could not read Chronicle record {ChronicleId} for execution {ExecutionId}", execution.ChronicleId, id);
                error = $"Chronicle could not be read: {ex.Message}";
            }
        }
        return new ExecutionChronicleDto(execution.ChronicleId, execution.Scenario?.ChronicleId, false, error, ChronicleEventMap.FromItems(items));
    }

    // POST: api/executions/5/timeline-items/3/complete
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/timeline-items/{itemId}/complete")]
    public async Task<ActionResult<ExecutionTimelineItemDto>> CompleteTimelineItem(
        int id, int itemId, CompleteTimelineItemDto dto, CancellationToken ct)
    {
        try
        {
            var item = await _executionService.CompleteTimelineItemAsync(id, itemId, dto, ct);
            return Ok(MapTimelineItemToDto(item));
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("not found"))
                return NotFound(new { error = ex.Message });
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error completing timeline item {ItemId} for execution {ExecutionId}", itemId, id);
            return StatusCode(500, new { error = "Error completing timeline item" });
        }
    }

    // POST: api/executions/5/timeline-items/3/report
    [ExecutionAccess(ScenarioRight.Run)]
    [HttpPost("{id}/timeline-items/{itemId}/report")]
    public async Task<ActionResult<ExecutionTimelineItemDto>> ReportTimelineItemResult(
        int id, int itemId, [FromBody] JsonElement resultData, CancellationToken ct)
    {
        try
        {
            var item = await _executionService.ReportTimelineItemResultAsync(id, itemId, resultData, ct);
            return Ok(MapTimelineItemToDto(item));
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("not found"))
                return NotFound(new { error = ex.Message });
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reporting result for timeline item {ItemId} in execution {ExecutionId}", itemId, id);
            return StatusCode(500, new { error = "Error reporting timeline item result" });
        }
    }

    // GET: api/executions/5/beliefs
    [ExecutionAccess(ScenarioRight.ViewExecutions)]
    [HttpGet("{id}/beliefs")]
    public async Task<IActionResult> GetExecutionBeliefs(
        int id,
        [FromQuery] Guid? npcId,
        [FromQuery] string hypothesis,
        CancellationToken ct)
    {
        try
        {
            var query = _dbContext.NpcBeliefs
                .Where(b => b.Npc.ExecutionId == id)
                .AsQueryable();

            if (npcId.HasValue)
                query = query.Where(b => b.NpcId == npcId.Value);

            if (!string.IsNullOrEmpty(hypothesis))
                query = query.Where(b => b.Name == hypothesis);

            var beliefs = await query
                .OrderBy(b => b.NpcId)
                .ThenBy(b => b.Name)
                .ThenBy(b => b.Step)
                .Select(b => new
                {
                    b.Id,
                    b.NpcId,
                    b.FromNpcId,
                    Hypothesis = b.Name,
                    b.Step,
                    b.Likelihood,
                    b.Posterior,
                    b.CreatedUtc
                })
                .ToListAsync(ct);

            return Ok(beliefs);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting beliefs for execution {ExecutionId}", id);
            return StatusCode(500, new { error = "Error retrieving execution beliefs" });
        }
    }

    // Helper methods
    /// <summary>The execution with the caller's rights on its scenario.</summary>
    private async Task<ExecutionDto> WithRights(ExecutionDto dto) =>
        dto with { Rights = (await _access.RightsAsync(User, [dto.ScenarioId], HttpContext?.RequestAborted ?? default))[dto.ScenarioId] };

    private static ExecutionDto MapToDto(Execution execution)
    {
        return new ExecutionDto(
            execution.Id,
            execution.ScenarioId,
            execution.Scenario.Name ?? "Unknown",
            execution.Name,
            execution.Description,
            execution.Status.ToString(),
            execution.CreatedAt,
            execution.StartedAt,
            execution.CompletedAt,
            execution.ParameterOverrides,
            execution.Configuration,
            execution.Metrics,
            execution.ErrorDetails,
            ChronicleId: execution.ChronicleId,
            ScenarioChronicleId: execution.Scenario.ChronicleId
        );
    }

    private static ExecutionTimelineItemDto MapTimelineItemToDto(ExecutionTimelineItem item)
    {
        return new ExecutionTimelineItemDto(
            item.Id,
            item.ExecutionId,
            item.SourceTimelineEventId,
            item.Time,
            item.Number,
            item.Assigned,
            item.Description,
            item.Status,
            item.AutomationKind,
            item.WorkflowId,
            item.CompletedBy,
            item.Notes,
            item.ResultData,
            item.CreatedAt,
            item.CompletedAt,
            item.TriggerKind.ToString(),
            item.Schedule,
            item.TriggerCondition,
            item.LastFiredAt,
            item.FireCount,
            item.Extras,
            item.ChroniclePlannedEventId
        );
    }
}
