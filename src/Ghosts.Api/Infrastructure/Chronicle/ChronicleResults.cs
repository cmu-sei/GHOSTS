// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.EntityFrameworkCore;
using NLog;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// Publishes what GHOSTS did into each Chronicle execution record, as ghosts: the result of each item it carried out
/// (the As Run kind that fits its planned event, with plannedEventId), and what the execution's NPCs did, as
/// observations. Item ids are derived from what they report, so publishing one twice is refused by Chronicle (ID_TAKEN)
/// and taken as done.
/// </summary>
public class ChronicleResults(DbContext context, ChronicleClient chronicle)
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    /// <summary>How long after an execution ends its NPCs' last activity is still published.</summary>
    private static readonly TimeSpan Afterwards = TimeSpan.FromMinutes(10);

    private const int MaxText = 1000;

    /// <summary>Publishes everything not published yet. Returns how many entries were sent.</summary>
    public async Task<int> PublishAsync(CancellationToken ct)
    {
        return await PublishResultsAsync(ct) + await PublishActivityAsync(ct);
    }

    private async Task<int> PublishResultsAsync(CancellationToken ct)
    {
        var items = await context.Set<ExecutionTimelineItem>()
            .Include(i => i.Execution)
            .Where(i => i.ChroniclePlannedEventId != null && i.ChroniclePublishedAt == null && i.Execution.ChronicleId != null
                        && (i.Status == "Completed" || i.Status == "Failed"))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var group in items.GroupBy(i => i.Execution.ChronicleId))
        {
            // One record Chronicle can't take results for now must not hold up the others'.
            try
            {
                var planned = (await chronicle.GetRecordAsync(group.Key, ct)).PlannedEvents
                    .Where(e => e.Id != null).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (var item in group)
                {
                    if (await PublishOrGiveUpAsync(group.Key, Entry(group.Key, Result(item, planned.GetValueOrDefault(item.ChroniclePlannedEventId)),
                            $"GHOSTS carried out timeline item #{item.Number}."), ct))
                        sent++;
                    item.ChroniclePublishedAt = DateTime.UtcNow;
                    await context.SaveChangesAsync(ct);
                }
            }
            catch (ChronicleException ex)
            {
                _log.Warn($"Publishing results to Chronicle record '{group.Key}': {ex.Message}; trying again later");
            }
        }
        return sent;
    }

    /// <summary>
    /// A completed item's result: cyberActivity for a cyber event, influenceActivity for influence activity, and
    /// injectDelivery otherwise, each with plannedEventId. A failed item is an observation saying so, about the event.
    /// </summary>
    private static Item Result(ExecutionTimelineItem item, PlannedEventItem planned)
    {
        var id = $"ghosts-result-{item.ChroniclePlannedEventId}";
        var at = Utc(item.CompletedAt ?? DateTime.UtcNow);
        var plannedEventId = item.ChroniclePlannedEventId;

        // Not a result: Mission Control takes any As Run item naming the event by plannedEventId as its having happened.
        if (item.Status == "Failed")
            return new Item("observation", id, new
            {
                kind = "observation", id, at, by = ChronicleWire.App,
                text = Clip($"GHOSTS could not carry out '{item.Description}': {item.ResultData}"),
                about = new[] { plannedEventId }
            });
        if (planned?.Cyber is { } cyber)
            return new Item("cyberActivity", id, new { kind = "cyberActivity", id, at, plannedEventId, @event = cyber, observedBy = ChronicleWire.App });
        if (planned?.Influence is { } influence)
            return new Item("influenceActivity", id, new { kind = "influenceActivity", id, at, plannedEventId, activity = influence });
        return new Item("injectDelivery", id, new
        {
            kind = "injectDelivery", id, at, plannedEventId,
            to = planned?.Inject?.To is { Count: > 0 } to ? to : null,
            note = item.WorkflowId != null ? $"Carried out by GHOSTS with the {item.WorkflowId} workflow." : "Carried out by GHOSTS's NPCs."
        });
    }

    private async Task<int> PublishActivityAsync(CancellationToken ct)
    {
        var since = DateTime.UtcNow - Afterwards;
        var executions = await context.Set<Execution>()
            .Where(e => e.ChronicleId != null && (e.Status == ExecutionStatus.Running || e.Status == ExecutionStatus.Paused
                                                  || (e.CompletedAt != null && e.CompletedAt > since)))
            .ToListAsync(ct);

        var sent = 0;
        foreach (var execution in executions)
        {
            var activities = await (
                    from a in context.Set<NpcActivity>()
                    join n in context.Set<NpcRecord>() on a.NpcId equals n.Id
                    where n.ExecutionId == execution.Id && a.Id > execution.ChronicleActivityId
                    orderby a.Id
                    select new { Activity = a, n.NpcProfile })
                .Take(100)
                .ToListAsync(ct);

            try
            {
                foreach (var row in activities)
                {
                    var id = $"ghosts-activity-{row.Activity.Id}";
                    var npc = row.NpcProfile?.Name?.ToString() ?? row.Activity.NpcId.ToString();
                    if (await PublishOrGiveUpAsync(execution.ChronicleId, Entry(execution.ChronicleId, new Item("observation", id, new
                        {
                            kind = "observation", id, at = Utc(row.Activity.CreatedUtc), by = ChronicleWire.App,
                            text = Clip($"{npc} ({row.Activity.ActivityType}): {row.Activity.Detail}")
                        }), "What a GHOSTS NPC did."), ct))
                        sent++;
                    execution.ChronicleActivityId = row.Activity.Id;
                    await context.SaveChangesAsync(ct);
                }
            }
            catch (ChronicleException ex)
            {
                _log.Warn($"Publishing NPC activity to Chronicle record '{execution.ChronicleId}': {ex.Message}; trying again later");
            }
        }
        if (sent > 0) _log.Info($"Published {sent} NPC activity observation(s) to Chronicle");
        return sent;
    }

    /// <summary>
    /// Publishes an entry. False when Chronicle refused it for a rule it will always break (422), which is logged and
    /// given up on so it doesn't hold up everything after it; a conflict (409 other than ID_TAKEN), a refusal of the
    /// key, or no answer throws, to be tried again.
    /// </summary>
    private async Task<bool> PublishOrGiveUpAsync(string chronicleId, object entry, CancellationToken ct)
    {
        try
        {
            await chronicle.PublishAsync(chronicleId, entry, ct);
            return true;
        }
        catch (ChronicleException ex) when (ex.Status == 422)
        {
            _log.Error($"Chronicle record '{chronicleId}' refused an entry GHOSTS published, which is given up on: {ex.Message}");
            return false;
        }
    }

    private record Item(string Kind, string Id, object Body);

    private static object Entry(string chronicleId, Item item, string reason)
    {
        var now = DateTimeOffset.UtcNow;
        return new
        {
            id = Guid.CreateVersion7(now),
            chronicleId,
            recordedAt = now,
            part = "asRun",
            kind = item.Kind,
            op = "add",
            itemId = item.Id,
            item = item.Body,
            author = new ChronicleAuthor(ChronicleWire.App),
            reason
        };
    }

    private static DateTimeOffset Utc(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    private static string Clip(string text) => text.Length > MaxText ? text[..MaxText] : text;
}
