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
/// ChronicleExecutions. A record is matched (ChronicleMatching) once its entries have been quiet for a moment, so a
/// record that changes with every edit is matched once per pause, not once per entry. Every few seconds it publishes
/// what GHOSTS did (ChronicleResults). A dropped stream reconnects with backoff; an entry that fails is not passed, so
/// it is tried again on the reconnect.
/// </summary>
public class ChronicleLink(IOptions<ChronicleOptions> options, IServiceScopeFactory scopes) : BackgroundService
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    /// <summary>How often results are published.</summary>
    public TimeSpan PublishInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The first wait before reconnecting; it doubles, up to a minute.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a record's entries must be quiet before it is matched. Mission Control writes a scenario after every
    /// edit, and a half-typed event must not be matched, least of all by a model, at each one.
    /// </summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromMinutes(1);

    /// <summary>Every record heard of, by id, for a scenario's name.</summary>
    private readonly ConcurrentDictionary<string, ChronicleSummary> _records = new();

    /// <summary>The records whose entries are being followed.</summary>
    private readonly HashSet<string> _following = [];

    /// <summary>
    /// The records waiting to be matched: each with the last entry heard that may change a decision (null when it is
    /// to be matched whatever was heard) and when it was heard.
    /// </summary>
    private readonly ConcurrentDictionary<string, (ChronicleSummary Record, ChronicleEntry Entry, DateTime At)> _unsettled = new();

    /// <summary>The records being matched now; a record is never matched twice at once.</summary>
    private readonly ConcurrentDictionary<string, bool> _matching = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        _log.Info($"Following Chronicle at {options.Value.Url}");
        await Task.WhenAll(FollowRecordsAsync(stoppingToken), MatchSettledAsync(stoppingToken), PublishAsync(stoppingToken));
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
        var first = true;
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

                // Entries passed before GHOSTS last stopped may not have been matched: matching waits for quiet.
                if (first) _unsettled.TryAdd(record.Id, (record, null, DateTime.UtcNow));
                first = false;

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
                    if (more && ChronicleMatching.Concerns(entry))
                        _unsettled.AddOrUpdate(record.Id, (record, entry, DateTime.UtcNow), (_, was) => (record, was.Entry == null ? null : entry, DateTime.UtcNow));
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

    /// <summary>Matches each record whose entries have been quiet for SettleDelay, records side by side.</summary>
    private async Task MatchSettledAsync(CancellationToken ct)
    {
        var tick = TimeSpan.FromTicks(Math.Max(1, Math.Min(SettleDelay.Ticks, TimeSpan.FromSeconds(1).Ticks)));
        while (await WaitAsync(tick, ct))
        {
            foreach (var (id, waiting) in _unsettled)
            {
                if (DateTime.UtcNow - waiting.At < SettleDelay || !_matching.TryAdd(id, true)) continue;
                // An entry heard since leaves the record waiting, for its own quiet.
                if (_unsettled.TryRemove(new KeyValuePair<string, (ChronicleSummary, ChronicleEntry, DateTime)>(id, waiting)))
                    _ = Task.Run(() => MatchAsync(waiting.Record, waiting.Entry, ct), ct);
                else
                    _matching.TryRemove(id, out _);
            }
        }
    }

    /// <summary>Matches one record. One that fails waits again, so it is tried after another SettleDelay.</summary>
    private async Task MatchAsync(ChronicleSummary record, ChronicleEntry entry, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var matching = scope.ServiceProvider.GetRequiredService<ChronicleMatching>();
            if (entry == null) await matching.MatchAsync(record, ct);
            else await matching.HandleAsync(record, entry, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ChronicleException ex) when (ex.Status == 404)
        {
            _log.Info($"Chronicle record '{record.Id}' is gone; nothing to match");
        }
        catch (Exception ex)
        {
            _log.Warn(ex, $"Matching Chronicle record '{record.Id}': {ex.Message}; trying again in {SettleDelay.TotalSeconds:F0}s");
            _unsettled.TryAdd(record.Id, (record, entry, DateTime.UtcNow));
        }
        finally
        {
            _matching.TryRemove(record.Id, out _);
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
