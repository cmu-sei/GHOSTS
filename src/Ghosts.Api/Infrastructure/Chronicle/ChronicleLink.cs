// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NLog;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// GHOSTS's link to Chronicle, on while Chronicle:Url is set. It follows the stream of records and, for each record it
/// may see that isn't archived, that record's entries, from where it left off (chronicle_cursors), handing each to
/// ChronicleExecutions, then to ChronicleMatching. Every few seconds it publishes what GHOSTS did (ChronicleResults). A dropped stream reconnects
/// with backoff; an entry that fails is not passed, so it is tried again on the reconnect.
/// </summary>
public class ChronicleLink(IOptions<ChronicleOptions> options, IServiceScopeFactory scopes) : BackgroundService
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    /// <summary>How often results are published.</summary>
    public TimeSpan PublishInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The first wait before reconnecting; it doubles, up to a minute.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromMinutes(1);

    /// <summary>Every record heard of, by id, for a scenario's name.</summary>
    private readonly ConcurrentDictionary<string, ChronicleSummary> _records = new();

    /// <summary>The records whose entries are being followed.</summary>
    private readonly HashSet<string> _following = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        _log.Info($"Following Chronicle at {options.Value.Url}");
        await Task.WhenAll(FollowRecordsAsync(stoppingToken), PublishAsync(stoppingToken));
    }

    private async Task FollowRecordsAsync(CancellationToken ct)
    {
        var delay = ReconnectDelay;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await foreach (var e in scope.ServiceProvider.GetRequiredService<ChronicleClient>().RecordsAsync(ct))
                {
                    delay = ReconnectDelay;
                    if (e.EventType != "chronicle") continue;
                    var record = JsonSerializer.Deserialize<ChronicleSummary>(e.Data, ChronicleWire.Options);
                    _records[record.Id] = record;
                    if (!record.Archived && _following.Add(record.Id))
                        _ = Task.Run(() => FollowRecordAsync(record, ct), ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Warn($"Chronicle records: {ex.Message}; reconnecting in {delay.TotalSeconds:F0}s");
            }

            if (!await WaitAsync(delay, ct)) return;
            delay = Longer(delay);
        }
    }

    private async Task FollowRecordAsync(ChronicleSummary record, CancellationToken ct)
    {
        var delay = ReconnectDelay;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                long after;
                using (var scope = scopes.CreateScope())
                {
                    var handler = scope.ServiceProvider.GetRequiredService<ChronicleExecutions>();
                    await handler.ListAsync(record, ct);
                    if (await handler.FinishedAsync(record.Id, ct)) return;
                    after = await handler.CursorAsync(record.Id, ct);
                }

                using var streamScope = scopes.CreateScope();
                await foreach (var e in streamScope.ServiceProvider.GetRequiredService<ChronicleClient>().EntriesAsync(record.Id, after, ct))
                {
                    delay = ReconnectDelay;
                    if (e.EventType != "entry") continue;
                    var entry = JsonSerializer.Deserialize<ChronicleEntry>(e.Data, ChronicleWire.Options);
                    if (entry.Sequence is not { } sequence || sequence <= after) continue;

                    using var scope = scopes.CreateScope();
                    var handler = scope.ServiceProvider.GetRequiredService<ChronicleExecutions>();
                    var more = await handler.HandleAsync(record, entry, ScenarioName(record), ct);
                    if (more) await scope.ServiceProvider.GetRequiredService<ChronicleMatching>().HandleAsync(record, entry, ct);
                    await handler.AdvanceAsync(record.Id, sequence, ct);
                    after = sequence;
                    if (!more) return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (ChronicleException ex) when (ex.Status == 404)
            {
                _log.Info($"Chronicle record '{record.Id}' is gone; no longer following it");
                return;
            }
            catch (Exception ex)
            {
                _log.Warn(ex, $"Chronicle record '{record.Id}': {ex.Message}; reconnecting in {delay.TotalSeconds:F0}s");
            }

            if (!await WaitAsync(delay, ct)) return;
            delay = Longer(delay);
        }
    }

    private string ScenarioName(ChronicleSummary record) =>
        record.ScenarioId != null && _records.TryGetValue(record.ScenarioId, out var scenario) ? scenario.Name : null;

    private async Task PublishAsync(CancellationToken ct)
    {
        while (await WaitAsync(PublishInterval, ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ChronicleResults>().PublishAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Warn($"Publishing to Chronicle: {ex.Message}; trying again in {PublishInterval.TotalSeconds:F0}s");
            }
        }
    }

    private static TimeSpan Longer(TimeSpan delay) => TimeSpan.FromTicks(Math.Min(MaxReconnectDelay.Ticks, delay.Ticks * 2));

    /// <summary>Waits; false when stopping.</summary>
    private static async Task<bool> WaitAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
