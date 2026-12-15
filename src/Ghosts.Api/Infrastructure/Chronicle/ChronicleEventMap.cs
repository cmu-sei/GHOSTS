// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using Ghosts.Api.Infrastructure.Models;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// How each planned event of an execution from Mission Control maps in GHOSTS: by a workflow, by an NPC action, or not
/// GHOSTS' at all, with GHOSTS's assignment state and, when GHOSTS made an item for it, the item's state.
/// </summary>
public record ExecutionChronicleDto(
    string ChronicleId,
    string ScenarioChronicleId,
    // False when the record couldn't be read; Events then holds only what GHOSTS's own items say
    bool RecordRead,
    string Error,
    List<ChronicleEventMappingDto> Events);

/// <param name="Carrier">workflow, npcAction or notGhosts.</param>
/// <param name="State">GHOSTS's assignment state: confirmed, proposed or needsApproval; null when it has none.</param>
/// <param name="ItemStatus">The timeline item's status (Pending, Completed, Failed, Skipped...); null when there is no item.</param>
public record ChronicleEventMappingDto(
    string PlannedEventId,
    string Title,
    string Phase,
    string Time,
    string Carrier,
    string State,
    string How,
    string Reference,
    int? ItemId,
    string ItemStatus);

public static class ChronicleEventMap
{
    public const string Workflow = "workflow";
    public const string NpcAction = "npcAction";
    public const string NotGhosts = "notGhosts";

    /// <summary>Every planned event in the record, in offset order, with GHOSTS's assignment of it and its item.</summary>
    public static List<ChronicleEventMappingDto> FromRecord(ChronicleRecordView view, IReadOnlyList<ExecutionTimelineItem> items)
    {
        var ours = view.Assignments.Where(a => a.By == ChronicleWire.App && a.Of != null)
            .GroupBy(a => a.Of).ToDictionary(g => g.Key, g => g.Last());
        var itemOf = ItemsByEvent(items);
        return view.PlannedEvents
            .Where(e => e.Id != null) // nothing can be assigned to an event with no id, and it cannot key a lookup
            .OrderBy(e => e.Unscheduled == null ? e.Offset : TimeSpan.MaxValue) // a stable sort: events at one time keep the record's order; those with no time GHOSTS can keep come last
            .Select(e =>
            {
                ours.TryGetValue(e.Id, out var assignment);
                itemOf.TryGetValue(e.Id, out var item);
                return new ChronicleEventMappingDto(e.Id, e.Title ?? e.Id, e.Phase,
                    e.Time,
                    assignment == null ? NotGhosts : CarrierOf(assignment.Reference),
                    assignment?.State, assignment?.How, assignment?.Reference, item?.Id, item?.Status);
            })
            .ToList();
    }

    /// <summary>When the record can't be read: the events GHOSTS made items for, which are the ones it confirmed.</summary>
    public static List<ChronicleEventMappingDto> FromItems(IReadOnlyList<ExecutionTimelineItem> items) =>
        items.Where(i => i.ChroniclePlannedEventId != null)
            .OrderBy(i => i.Number)
            .Select(i =>
            {
                var extras = ScenarioExtras.Read<EventExtrasDto>(i.Extras);
                var handler = extras?.Execution?.Action?.Handler;
                var reference = i.WorkflowId ?? (handler == null ? null : ChronicleMatching.NpcPrefix + handler);
                return new ChronicleEventMappingDto(i.ChroniclePlannedEventId, i.Description, extras?.Phase, i.Time,
                    CarrierOf(reference), ChronicleMatching.Confirmed, null, reference, i.Id, i.Status);
            })
            .ToList();

    /// <summary>A workflow ref, or an NPC action: "npc:{HandlerType}", or no reference, which goes to the execution's NPCs.</summary>
    private static string CarrierOf(string reference) =>
        string.IsNullOrWhiteSpace(reference) || reference.StartsWith(ChronicleMatching.NpcPrefix) ? NpcAction : Workflow;

    private static Dictionary<string, ExecutionTimelineItem> ItemsByEvent(IReadOnlyList<ExecutionTimelineItem> items) =>
        items.Where(i => i.ChroniclePlannedEventId != null)
            .GroupBy(i => i.ChroniclePlannedEventId).ToDictionary(g => g.Key, g => g.First());
}
