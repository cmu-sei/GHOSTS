// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Controllers.Api;

/// <summary>
/// Scenario authoring: a session, its turns, its record, and the import. No more open than the rest of the
/// API (I1): a scenario's sessions are shown to whoever the scenario is shown to (I2). A turn runs in the
/// background and reports through the Scenario Builder's hub; the session's record is what the page reads
/// when the turn ends.
/// </summary>
[ApiController]
[Route("api/scenario-authoring")]
[Permission(Permission.AuthorScenarios)]
public class ScenarioAuthoringController(IScenarioAuthoringService authoring, ScenarioAuthoringRunner runner,
    IOptions<ScenarioAuthoringOptions> options, ScenarioAccess access) : ControllerBase
{
    /// <summary>Null when the caller has this right on the scenario, or the refusal (404 when they can't see it).</summary>
    private async Task<IActionResult> Refused(int scenarioId, ScenarioRight right, CancellationToken ct) =>
        ScenarioAccess.Refusal(await access.CheckScenarioAsync(User, scenarioId, right, ct));

    /// <summary>
    /// A session is its creator's (and Administrators'): anyone else gets 404. A session from before sign-in (no
    /// creator) is its scenario's Owners'. One tied to a scenario also needs the right on it.
    /// </summary>
    private async Task<IActionResult> RefusedSession(Guid sessionId, ScenarioRight right, CancellationToken ct)
    {
        var session = await authoring.FindSessionAsync(sessionId, ct);
        if (session == null) return null;
        if (!await Mine(session.CreatedBy, session.ScenarioId, ct)) return NotFound();
        return session.ScenarioId is int scenarioId ? await Refused(scenarioId, right, ct) : null;
    }

    private async Task<bool> Mine(string createdBy, int? scenarioId, CancellationToken ct) =>
        Permissions.IsAdministrator(User)
        || (createdBy != null
            ? string.Equals(createdBy, ScenarioAccess.NameOf(User), StringComparison.OrdinalIgnoreCase)
            : scenarioId is int id && await access.CheckScenarioAsync(User, id, ScenarioRight.Manage, ct) == AccessResult.Allowed);

    /// <summary>The session's tools act as its creator, with their roles as of now.</summary>
    private Task ActAs(Guid sessionId, CancellationToken ct) =>
        authoring.ActAsAsync(sessionId, ScenarioAccess.NameOf(User), RoleClaims.Of(User), ct);

    public class SessionRequest
    {
        /// <summary>The Scenario Builder's scenario, which the import replaces. Without one, the import makes a new scenario.</summary>
        public int? ScenarioId { get; set; }

        /// <summary>One of the configured models' ids. Without one, the session uses the default.</summary>
        public string Model { get; set; }

        /// <summary>One of the model's effort levels (H3). Without one, the model's default.</summary>
        public string Effort { get; set; }
    }

    public class TurnRequest
    {
        public string Message { get; set; }
    }

    public class ImportRequest
    {
        public string Hash { get; set; }
        public bool Again { get; set; }
        public bool Replace { get; set; }
    }

    /// <summary>The models a new session may use, and the one it uses by default.</summary>
    // GET: api/scenario-authoring/models
    [HttpGet("models")]
    public IActionResult GetModels() => Ok(new { model = options.Value.Model, models = options.Value.Models });

    // POST: api/scenario-authoring/sessions
    [HttpPost("sessions")]
    public async Task<IActionResult> CreateSession([FromBody] SessionRequest request, CancellationToken ct)
    {
        try
        {
            if (request?.ScenarioId is int scenarioId && await Refused(scenarioId, ScenarioRight.Edit, ct) is { } refused)
                return refused;
            var session = await authoring.CreateSessionAsync(request?.ScenarioId, request?.Model, request?.Effort, ct);
            await ActAs(session.Id, ct);
            return Ok(new { id = session.Id, model = session.Model, effort = session.Effort, scenarioId = session.ScenarioId });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>The readiness dashboard for a scenario with no session yet: what the conversation will ask.</summary>
    // GET: api/scenario-authoring/readiness?scenarioId=5
    [HttpGet("readiness")]
    public async Task<IActionResult> GetReadiness([FromQuery] int scenarioId, CancellationToken ct) =>
        await Refused(scenarioId, ScenarioRight.View, ct) ?? Ok(await authoring.GetReadinessAsync(scenarioId, ct));

    /// <summary>A scenario's sessions, newest first.</summary>
    // GET: api/scenario-authoring/sessions?scenarioId=5
    [HttpGet("sessions")]
    public async Task<IActionResult> GetSessions([FromQuery] int scenarioId, CancellationToken ct)
    {
        if (await Refused(scenarioId, ScenarioRight.View, ct) is { } refused) return refused;
        var mine = new List<AuthoringSessionSummary>();
        foreach (var s in await authoring.SessionsAsync(scenarioId, ct))
            if (await Mine(s.CreatedBy, scenarioId, ct)) mine.Add(s);
        return Ok(mine);
    }

    /// <summary>
    /// Starts one turn and returns at once. The turn is not tied to the request: a browser that goes away
    /// does not cancel it; its own limit does. Its progress and its end come through the hub.
    /// </summary>
    // POST: api/scenario-authoring/sessions/{id}/turns
    [HttpPost("sessions/{id:guid}/turns")]
    public async Task<IActionResult> RunTurn(Guid id, [FromBody] TurnRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request?.Message)) return BadRequest(new { error = "A turn needs a message." });
        if (await RefusedSession(id, ScenarioRight.Edit, ct) is { } refused) return refused;
        var session = await authoring.FindSessionAsync(id, ct);
        if (session == null) return NotFound(new { error = $"No authoring session {id}." });
        await ActAs(id, ct);

        return runner.TryStart(id, session.ScenarioId, request.Message)
            ? Accepted(new { sessionId = id })
            : Conflict(new { error = $"A turn is already running in session {id}." });
    }

    /// <summary>The session's turns and their results, its documents' counts, its model calls, and its token totals.</summary>
    // GET: api/scenario-authoring/sessions/{id}
    [HttpGet("sessions/{id:guid}")]
    public async Task<IActionResult> GetSession(Guid id, CancellationToken ct)
    {
        if (await RefusedSession(id, ScenarioRight.View, ct) is { } refused) return refused;
        var session = await authoring.GetSessionAsync(id, runner.IsRunning(id) || await authoring.IsBusyAsync(id, ct), ct);
        return session == null ? NotFound() : Ok(session);
    }

    /// <summary>
    /// One validated document, with its findings and change list. Returning it records that the developer
    /// was shown it (A3).
    /// </summary>
    // GET: api/scenario-authoring/sessions/{id}/documents/{hash}
    [HttpGet("sessions/{id:guid}/documents/{hash}")]
    public async Task<IActionResult> GetDocument(Guid id, string hash, CancellationToken ct)
    {
        if (await RefusedSession(id, ScenarioRight.View, ct) is { } refused) return refused;
        var document = await authoring.GetDocumentAsync(id, hash, ct);
        return document == null ? NotFound() : Ok(document);
    }

    /// <summary>
    /// One validated document as an exercise plan in Markdown, rendered by the server from the document (B4).
    /// Returning it records that the developer was shown the document (A3), as the document endpoint does.
    /// </summary>
    // GET: api/scenario-authoring/sessions/{id}/documents/{hash}/plan
    [HttpGet("sessions/{id:guid}/documents/{hash}/plan")]
    [Produces("text/markdown")]
    public async Task<IActionResult> GetPlan(Guid id, string hash, CancellationToken ct)
    {
        if (await RefusedSession(id, ScenarioRight.View, ct) is { } refused) return refused;
        var plan = await authoring.GetPlanAsync(id, hash, ct);
        return plan == null ? NotFound() : Content(plan, "text/markdown");
    }

    /// <summary>The text of a source chunk a reply cites (J2).</summary>
    // GET: api/scenario-authoring/sessions/{id}/chunks/{chunkId}
    [HttpGet("sessions/{id:guid}/chunks/{chunkId:int}")]
    public async Task<IActionResult> GetChunk(Guid id, int chunkId, CancellationToken ct)
    {
        if (await RefusedSession(id, ScenarioRight.View, ct) is { } refused) return refused;
        var chunk = await authoring.GetChunkAsync(id, chunkId, ct);
        return chunk == null ? NotFound() : Ok(chunk);
    }

    /// <summary>
    /// Imports the session's latest document, when it is the one named, validated with 0 errors and shown.
    /// Anything else is refused with the reason. A hash imported before needs "again": true, and replacing
    /// what the Scenario Builder's scenario holds needs "replace": true.
    /// </summary>
    // POST: api/scenario-authoring/sessions/{id}/import
    [HttpPost("sessions/{id:guid}/import")]
    public async Task<IActionResult> Import(Guid id, [FromBody] ImportRequest request, CancellationToken ct)
    {
        if (await RefusedSession(id, ScenarioRight.Edit, ct) is { } refused) return refused;
        if (runner.IsRunning(id) || await authoring.IsBusyAsync(id, ct)) return Conflict(new { error = $"A turn is running in session {id}; import when it ends." });
        try
        {
            var result = await authoring.ImportAsync(id, request?.Hash, request?.Again ?? false, request?.Replace ?? false, ct);
            var body = new
            {
                result.Imported,
                result.ScenarioId,
                result.Hash,
                result.Reason,
                result.NeedsConfirmation,
                result.Confirm,
                result.Report
            };
            return result.Imported ? Ok(body) : StatusCode(StatusCodes.Status409Conflict, body);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (AuthoringSessionBusyException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }
}
