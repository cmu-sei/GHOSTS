// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Chronicle;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;
using Swashbuckle.AspNetCore.Annotations;

namespace Ghosts.Api.Controllers.Api;

/// <summary>
/// Workflows a model drafted for Chronicle events nothing in the catalog fits. None reaches n8n until a person
/// approves it here; rejecting one withdraws GHOSTS's assignment of its event.
/// </summary>
[Route("api/animations/workflows/drafts")]
[Produces("application/json")]
public class WorkflowDraftsController(WorkflowDrafts drafts, CurrentUser user) : Controller
{
    [SwaggerOperation("WorkflowDraftsList")]
    [Permission(Permission.ManageAnimations)]
    [HttpGet]
    public async Task<IEnumerable<WorkflowDraftDto>> List(CancellationToken ct) =>
        (await drafts.ListAsync(ct)).Select(d => WorkflowDraftDto.From(d, false));

    [SwaggerOperation("WorkflowDraftsGet")]
    [Permission(Permission.ManageAnimations)]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await drafts.GetAsync(id, ct) is { } draft ? Ok(WorkflowDraftDto.From(draft, true)) : NotFound();

    /// <summary>Imports the draft into n8n, adds it to the catalog and confirms its assignment.</summary>
    [SwaggerOperation("WorkflowDraftsApprove")]
    [Permission(Permission.ManageAnimations)]
    [HttpPost("{id:guid}/approve")]
    public Task<IActionResult> Approve(Guid id, CancellationToken ct) => Decide(() => drafts.ApproveAsync(id, user.Name, ct));

    /// <summary>Sets the draft aside and retracts its assignment.</summary>
    [SwaggerOperation("WorkflowDraftsReject")]
    [Permission(Permission.ManageAnimations)]
    [HttpPost("{id:guid}/reject")]
    public Task<IActionResult> Reject(Guid id, CancellationToken ct) => Decide(() => drafts.RejectAsync(id, user.Name, ct));

    private async Task<IActionResult> Decide(Func<Task<WorkflowDraft>> decide)
    {
        try
        {
            return Ok(WorkflowDraftDto.From(await decide(), false));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        catch (Exception ex) when (ex is HttpRequestException or ChronicleException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }
}

/// <summary>A workflow draft; its workflow only when one draft is asked for.</summary>
public record WorkflowDraftDto(
    Guid Id, string ChronicleId, string PlannedEventId, string EventTitle, string Ref, string Name, string Status,
    string N8nId, DateTime CreatedAt, DateTime? DecidedAt, string DecidedBy, DateTime? AssignmentConfirmedAt, JToken Catalog, JToken Workflow)
{
    public static WorkflowDraftDto From(WorkflowDraft d, bool withWorkflow) => new(
        d.Id, d.ChronicleId, d.PlannedEventId, d.EventTitle, d.Ref, d.Name, d.Status, d.N8nId, d.CreatedAt, d.DecidedAt, d.DecidedBy, d.AssignmentConfirmedAt,
        JToken.Parse(d.Catalog), withWorkflow ? JToken.Parse(d.Workflow) : null);
}
