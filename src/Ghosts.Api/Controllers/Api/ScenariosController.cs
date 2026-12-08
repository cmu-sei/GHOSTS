// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.Extensions.Logging;
using Swashbuckle.AspNetCore.Annotations;
using Ghosts.Api.Infrastructure.Auth;

namespace Ghosts.Api.Controllers.Api;

/// <summary>
/// The scenarios GHOSTS holds: listed, read, run and deleted here, and their members managed. Scenarios are built in
/// Mission Control now, so there is nothing here to create or edit one.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class ScenariosController : ControllerBase
{
    private readonly IScenarioService _scenarioService;
    private readonly INpcService _npcService;
    private readonly ScenarioAccess _access;
    private readonly ApplicationDbContext _context;
    private readonly ILogger<ScenariosController> _logger;

    public ScenariosController(
        IScenarioService scenarioService,
        INpcService npcService,
        ScenarioAccess access,
        ApplicationDbContext context,
        ILogger<ScenariosController> logger)
    {
        _scenarioService = scenarioService;
        _npcService = npcService;
        _access = access;
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// The scenarios the caller may see: those they're a member of, every one for Range Operators and Administrators,
    /// and published ones for Content Developers. Each says the caller's membership and rights.
    /// </summary>
    // GET: api/scenarios
    [SignedIn]
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ScenarioDto>>> GetScenarios(CancellationToken ct)
    {
        try
        {
            var scenarios = await _scenarioService.GetAllAsync(ct);
            var memberships = await _access.MembershipsAsync(User, ct);
            return Ok(scenarios
                .Where(s => ScenarioAccess.Allows(User, memberships.GetValueOrDefault(s.Id), s.PublishedAt != null, ScenarioRight.View))
                .Select(s => ForCaller(s, memberships.GetValueOrDefault(s.Id))));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting scenarios");
            return StatusCode(500, new { error = "Error retrieving scenarios" });
        }
    }

    // GET: api/scenarios/5
    [ScenarioAccess(ScenarioRight.View)]
    [HttpGet("{id}")]
    public async Task<ActionResult<ScenarioDto>> GetScenario(int id, CancellationToken ct)
    {
        try
        {
            var scenario = await _scenarioService.GetByIdAsync(id, ct);
            return Ok(ForCaller(scenario, await _access.MembershipAsync(User, id, ct)));
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting scenario {ScenarioId}", id);
            return StatusCode(500, new { error = "Error retrieving scenario" });
        }
    }

    // DELETE: api/scenarios/5
    [ScenarioAccess(ScenarioRight.Manage)]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteScenario(int id, CancellationToken ct)
    {
        try
        {
            // Deleting it would delete its executions, which Mission Control controls and GHOSTS could not rebuild as they were.
            if (await _context.Scenarios.AnyAsync(s => s.Id == id && s.ChronicleId != null, ct))
                return Conflict(new { error = "This scenario came from Mission Control, which controls its executions: it cannot be deleted here." });
            await _scenarioService.DeleteAsync(id, ct);
            return NoContent();
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting scenario {ScenarioId}", id);
            return StatusCode(500, new { error = "Error deleting scenario" });
        }
    }

    /// <summary>
    /// Get all NPCs associated with a specific scenario
    /// </summary>
    /// <param name="scenarioId">The scenario ID</param>
    /// <returns>List of NPCs bound to the scenario</returns>
    [ProducesResponseType(typeof(ActionResult<IEnumerable<NpcRecord>>), (int)HttpStatusCode.OK)]
    [SwaggerResponse((int)HttpStatusCode.OK, Type = typeof(ActionResult<IEnumerable<NpcRecord>>))]
    [SwaggerOperation("GetScenarioNpcs")]
    [ScenarioAccess(ScenarioRight.View, "scenarioId")]
    [HttpGet("{scenarioId}/npcs")]
    public async Task<ActionResult<IEnumerable<NpcRecord>>> GetScenarioNpcs(int scenarioId)
    {
        try
        {
            var npcs = await _npcService.GetByScenarioId(scenarioId);
            return Ok(npcs);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting NPCs for scenario {ScenarioId}", scenarioId);
            return StatusCode(500, new { error = "Error retrieving scenario NPCs" });
        }
    }

    /// <summary>The scenario's members. Owners and Administrators only.</summary>
    // GET: api/scenarios/5/members
    [ScenarioAccess(ScenarioRight.Manage)]
    [HttpGet("{id}/members")]
    public async Task<ActionResult<IEnumerable<ScenarioMemberDto>>> GetMembers(int id, CancellationToken ct) =>
        Ok(await _context.ScenarioMemberships.AsNoTracking().Where(m => m.ScenarioId == id)
            .OrderBy(m => m.Username).Select(m => new ScenarioMemberDto(m.Username, m.Role)).ToListAsync(ct));

    /// <summary>Adds a member or changes their role. A scenario always keeps at least one Owner.</summary>
    // PUT: api/scenarios/5/members/alice  {"role": "Editor"}
    [ScenarioAccess(ScenarioRight.Manage)]
    [HttpPut("{id}/members/{username}")]
    public async Task<IActionResult> PutMember(int id, string username, [FromBody] ScenarioMemberDto body, CancellationToken ct)
    {
        var role = MembershipRoles.Normalize(body?.Role);
        if (role == null)
            return BadRequest(new { error = $"The role must be one of {string.Join(", ", MembershipRoles.All)}." });
        if (string.IsNullOrWhiteSpace(username))
            return BadRequest(new { error = "A member needs a username." });

        var key = username.Trim().ToLower();
        var member = await _context.ScenarioMemberships.FirstOrDefaultAsync(m => m.ScenarioId == id && m.Username.ToLower() == key, ct);
        if (member == null)
        {
            member = new ScenarioMembership { ScenarioId = id, Username = username.Trim(), Role = role };
            _context.ScenarioMemberships.Add(member);
        }
        else
        {
            if (member.Role == MembershipRoles.Owner && role != MembershipRoles.Owner && await LastOwner(id, ct))
                return Conflict(new { error = "A scenario needs at least one Owner. Make someone else Owner first." });
            member.Role = role;
        }
        await _context.SaveChangesAsync(ct);
        return Ok(new ScenarioMemberDto(member.Username, member.Role));
    }

    /// <summary>Removes a member. The last Owner can't be removed.</summary>
    // DELETE: api/scenarios/5/members/alice
    [ScenarioAccess(ScenarioRight.Manage)]
    [HttpDelete("{id}/members/{username}")]
    public async Task<IActionResult> DeleteMember(int id, string username, CancellationToken ct)
    {
        var key = (username ?? "").Trim().ToLower();
        var member = await _context.ScenarioMemberships.FirstOrDefaultAsync(m => m.ScenarioId == id && m.Username.ToLower() == key, ct);
        if (member == null) return NotFound();
        if (member.Role == MembershipRoles.Owner && await LastOwner(id, ct))
            return Conflict(new { error = "A scenario needs at least one Owner. Make someone else Owner first." });
        _context.ScenarioMemberships.Remove(member);
        await _context.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<bool> LastOwner(int id, CancellationToken ct) =>
        await _context.ScenarioMemberships.CountAsync(m => m.ScenarioId == id && m.Role == MembershipRoles.Owner, ct) <= 1;

    /// <summary>The scenario with the caller's membership and rights on it.</summary>
    private ScenarioDto ForCaller(Scenario scenario, string membership) =>
        MapToDto(scenario) with { Membership = membership, Rights = ScenarioAccess.RightsOf(User, membership, scenario.PublishedAt != null) };

    // Helper methods
    private static ScenarioDto MapToDto(Scenario scenario)
    {
        return new ScenarioDto(
            scenario.Id,
            scenario.Name,
            scenario.Description,
            scenario.CreatedAt,
            scenario.UpdatedAt,
            scenario.ScenarioParameters != null ? new ScenarioParametersDto(
                scenario.ScenarioParameters.Nations.Select(n => new NationDto(n.Name, n.Alignment)).ToList(),
                scenario.ScenarioParameters.ThreatActors.Select(ta => new ThreatActorDto(
                    ta.Name,
                    ta.Type,
                    ta.Capability,
                    ta.Ttps?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string>(),
                    ScenarioExtras.Read<AdversaryExtrasDto>(ta.Extras)
                )).ToList(),
                scenario.ScenarioParameters.Injects.Select(i => new InjectDto(i.Trigger, i.Title, ScenarioExtras.Read<EventExtrasDto>(i.Extras))).ToList(),
                scenario.ScenarioParameters.UserPools.Select(up => new UserPoolDto(up.Role, up.Count, ScenarioExtras.Read<PoolExtrasDto>(up.Extras))).ToList(),
                scenario.ScenarioParameters.Objectives,
                scenario.ScenarioParameters.PoliticalContext,
                scenario.ScenarioParameters.RulesOfEngagement,
                scenario.ScenarioParameters.VictoryConditions,
                scenario.ScenarioParameters.WorkflowBindings.Select(wb => new ScenarioWorkflowBindingDto(
                    wb.WorkflowRef, wb.DisplayName, wb.Cron, wb.Enabled)).ToList()
            ) : null,
            scenario.TechnicalEnvironment != null ? new TechnicalEnvironmentDto(
                scenario.TechnicalEnvironment.NetworkTopology,
                scenario.TechnicalEnvironment.Services,
                scenario.TechnicalEnvironment.Assets,
                JsonSerializer.Deserialize<List<string>>(scenario.TechnicalEnvironment.Defenses ?? "[]") ?? new List<string>(),
                scenario.TechnicalEnvironment.Vulnerabilities.Select(v => new VulnerabilityDto(v.Asset, v.Cve, v.Severity,
                    ScenarioExtras.Read<VulnerabilityExtrasDto>(v.Extras))).ToList()
            ) : null,
            scenario.GameMechanics != null ? new GameMechanicsDto(
                scenario.GameMechanics.TimelineType,
                scenario.GameMechanics.DurationHours,
                scenario.GameMechanics.AdjudicationType,
                scenario.GameMechanics.EscalationLadder,
                scenario.GameMechanics.BranchingLogic,
                new TelemetryDto(
                    scenario.GameMechanics.CollectLogs,
                    scenario.GameMechanics.CollectNetwork,
                    scenario.GameMechanics.CollectEndpoint,
                    scenario.GameMechanics.CollectChat
                ),
                scenario.GameMechanics.PerformanceMetrics
            ) : null,
            scenario.ScenarioTimeline != null ? new TimelineDto(
                scenario.ScenarioTimeline.ExerciseDuration,
                scenario.ScenarioTimeline.ScenarioTimelineEvents.Select(e => new TimelineEventDto(e.Time, e.Number, e.Assigned, e.Description, e.Status,
                    !string.IsNullOrEmpty(e.ObjectiveIds) ? JsonSerializer.Deserialize<List<int>>(e.ObjectiveIds) : new List<int>(),
                    e.TriggerKind.ToString(),
                    e.Schedule,
                    e.TriggerCondition,
                    e.ExecutionType.ToString().ToLowerInvariant(),
                    e.WorkflowId,
                    ScenarioExtras.Read<EventExtrasDto>(e.Extras)
                )).ToList()
            ) : null,
            scenario.BuilderStatus ?? "None",
            scenario.Author,
            scenario.PublishedAt,
            ScenarioExtras.Read<ScenarioExtrasDto>(scenario.Extras),
            ChronicleId: scenario.ChronicleId
        );
    }

}
