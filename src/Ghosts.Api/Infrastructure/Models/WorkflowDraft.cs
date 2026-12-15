// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ghosts.Api.Infrastructure.Models;

/// <summary>
/// An n8n workflow a model drafted for a Chronicle planned event nothing in the catalog fits, with its catalog entry.
/// It reaches n8n and the catalog only when a person approves it.
/// </summary>
[Table("workflow_drafts")]
public class WorkflowDraft
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    /// <summary>The event changed and something else carries it out now.</summary>
    public const string Superseded = "Superseded";

    public Guid Id { get; set; }

    /// <summary>The Chronicle record whose planned event it is for, and where its assignment is.</summary>
    public string ChronicleId { get; set; }

    public string PlannedEventId { get; set; }

    public string EventTitle { get; set; }

    /// <summary>
    /// The event as it was drafted for (ChronicleMatching.Fingerprint). A copy of the draft's assignment in an execution
    /// record is settled by this draft only while its event there is the same. Null on a draft made before this was kept.
    /// </summary>
    public string Fingerprint { get; set; }

    /// <summary>The assignment published for it, by its item id.</summary>
    public string AssignmentId { get; set; }

    /// <summary>Its webhook path, which is its catalog entry's ref.</summary>
    public string Ref { get; set; }

    public string Name { get; set; }

    /// <summary>The n8n workflow as JSON: name, nodes, connections and settings.</summary>
    public string Workflow { get; set; }

    /// <summary>Its catalog entry as JSON, in the shape of a {workflow}.catalog.json.</summary>
    public string Catalog { get; set; }

    public string Status { get; set; } = Pending;

    /// <summary>Its id in n8n, once approved and imported.</summary>
    public string N8nId { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When a person approved or rejected it.</summary>
    public DateTime? DecidedAt { get; set; }

    public string DecidedBy { get; set; }

    /// <summary>
    /// When an approved draft's assignment was last confirmed in its own record in Chronicle. Null on an approved draft
    /// means that was not published: it failed after n8n took the workflow, so its event still needs approval there
    /// until it is approved again, or the event was no longer what the draft was made for. Copies are CopiesSettledAt's.
    /// </summary>
    public DateTime? AssignmentConfirmedAt { get; set; }

    /// <summary>
    /// On a draft that no longer waits (approved, rejected or set aside): when the copies of its assignment in the
    /// scenario's execution records were all settled. Null until then, so they are looked for when the record is next matched.
    /// </summary>
    public DateTime? CopiesSettledAt { get; set; }
}
