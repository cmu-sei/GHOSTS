// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NLog;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>
/// GHOSTS's link to Chronicle, on while Chronicle:Url is set. It follows the stream of records and, for each execution
/// record it may see that isn't archived, that record's entries, from where it left off (chronicle_cursors), handing
/// each to ChronicleExecutions. A scenario record is only remembered, for its name: GHOSTS acts on executions alone,
/// and clears what it left on a scenario record when it still acted on those. A person's confirmation of GHOSTS's
/// proposal in one execution is carried to the scenario's other executions.
/// A record is matched (ChronicleMatching) once its entries have been quiet for a moment, so a
/// record that changes with every edit is matched once per pause, not once per entry. Two executions of one scenario
/// are never matched at once, so the second finds what was decided for the first. A record whose match failed
/// waits longer after each failure before it is matched again. Every few seconds it publishes what GHOSTS did
/// (ChronicleResults). A dropped stream reconnects with backoff; an entry that fails is not passed, so it is tried
/// again on the reconnect.
/// </summary>
public class ChronicleLink(IOptions<ChronicleOptions> options, IServiceScopeFactory scopes) : BackgroundService
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    /// <summary>How often results are published.</summary>
    public TimeSpan PublishInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The first wait before reconnecting; it doubles, up to a minute.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a record's entries must be quiet before it is matched. A record may change with every edit, and a
    /// half-typed event must not be matched, least of all by a model, at each one.
    /// </summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The longest a record whose match failed waits before it is matched again. The wait starts at SettleDelay and
    /// doubles at each failure.
    /// </summary>
    public TimeSpan MaxMatchDelay { get; init; } = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How many records are matched at once. Every followed record is due when GHOSTS starts, and each match reads
    /// Chronicle and the database and may ask a model.
    /// </summary>
    private const int MatchesAtOnce = 4;

    private readonly SemaphoreSlim _matchSlots = new(MatchesAtOnce, MatchesAtOnce);

    /// <summary>Every record heard of, by id, for a scenario's name.</summary>
    private readonly ConcurrentDictionary<string, ChronicleSummary> _records = new();

    /// <summary>The scenario records looked at for what an earlier GHOSTS left on them.</summary>
    private readonly HashSet<string> _cleared = [];

    /// <summary>The records whose entries are being followed.</summary>
    private readonly HashSet<string> _following = [];

    /// <summary>
    /// The records waiting to be matched: each with the last entry heard that may change a decision (null when it is
    /// to be matched whatever was heard) and when it was heard.
    /// </summary>
    private readonly ConcurrentDictionary<string, (ChronicleSummary Record, ChronicleEntry Entry, DateTime At)> _unsettled = new();

    /// <summary>The confirmations (a record's assignment entry) that did not reach every other execution of the scenario, when each was last tried and how long it waits.</summary>
    private readonly ConcurrentDictionary<string, (ChronicleSummary Record, ChronicleEntry Entry, DateTime At, TimeSpan Delay)> _unspread = new();

    /// <summary>
    /// The records being matched now, each with its scenario's record (itself when it names none). A record is never
    /// matched twice at once, nor are two executions of one scenario.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _matching = new();

    /// <summary>
    /// The records whose last match failed: how long each waits before it is matched again, when it failed, and whether
    /// that match was an early one, made for an entry heard during the wait.
    /// </summary>
    private readonly ConcurrentDictionary<string, (TimeSpan Delay, DateTime At, bool Early)> _failed = new();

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
                    // What was cleared may leave an event of an execution already followed to decide afresh.
                    if (!record.IsExecution && _cleared.Add(record.Id) && await ClearScenarioAsync(record, ct))
                        foreach (var execution in _records.Values.Where(r => r.ScenarioId == record.Id && _following.Contains(r.Id)))
                            _unsettled.TryAdd(execution.Id, (execution, null, DateTime.UtcNow));
                    if (record.IsExecution && !record.Archived && _following.Add(record.Id))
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

    /// <summary>
    /// Clears what an earlier GHOSTS, which acted on scenarios, left on a scenario record (ChronicleMatching). One that
    /// fails is tried again when the record is next heard of, as on a reconnect. True when something was cleared.
    /// </summary>
    private async Task<bool> ClearScenarioAsync(ChronicleSummary record, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ChronicleMatching>().ClearScenarioAsync(record, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.Warn($"Scenario record '{record.Id}' was not cleared of what GHOSTS left there: {ex.Message}; trying again when it is next heard of");
            _cleared.Remove(record.Id);
            return false;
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
                    if (more && entry.Kind == "assignment")
                        // A confirmation that did not reach every other execution is carried again later, as it stands then.
                        if ((await scope.ServiceProvider.GetRequiredService<ChronicleMatching>().SpreadConfirmationAsync(record, entry, ct)).Count > 0)
                            _unspread[$"{record.Id}/{sequence}"] = (record, entry, DateTime.UtcNow, SettleDelay);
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

    /// <summary>
    /// Matches each record whose entries have been quiet for SettleDelay, a few records side by side (MatchesAtOnce);
    /// the rest wait their turn. One whose last match failed waits out its delay first. An entry heard since the
    /// failure may be what puts it right, so the record is
    /// matched early for it, once: when that match fails too, entries wait like the rest, so a record that keeps
    /// changing is matched at most twice in a wait.
    /// </summary>
    private async Task MatchSettledAsync(CancellationToken ct)
    {
        var tick = TimeSpan.FromTicks(Math.Max(1, Math.Min(SettleDelay.Ticks, TimeSpan.FromSeconds(1).Ticks)));
        while (await WaitAsync(tick, ct))
        {
            foreach (var (key, spread) in _unspread)
                if (DateTime.UtcNow - spread.At >= spread.Delay && _unspread.TryRemove(new KeyValuePair<string, (ChronicleSummary, ChronicleEntry, DateTime, TimeSpan)>(key, spread)))
                    _ = Task.Run(() => SpreadAgainAsync(key, spread.Record, spread.Entry, spread.Delay, ct), ct);
            // The longest quiet first: with more records due than turns, none is passed over for good.
            foreach (var (id, waiting) in _unsettled.OrderBy(u => u.Value.At))
            {
                var now = DateTime.UtcNow;
                if (now - waiting.At < SettleDelay) continue;
                var early = _failed.TryGetValue(id, out var failed) && now - failed.At < failed.Delay;
                if (early && (failed.Early || waiting.At <= failed.At)) continue;
                var scenario = waiting.Record.ScenarioId ?? id;
                if (_matching.ContainsKey(id) || _matching.Values.Contains(scenario)) continue;
                // A record with no turn yet stays waiting, so an entry heard before it gets one still has its quiet.
                if (!_matchSlots.Wait(0)) break;
                // An entry heard since leaves the record waiting, for its own quiet.
                if (_unsettled.TryRemove(new KeyValuePair<string, (ChronicleSummary, ChronicleEntry, DateTime)>(id, waiting)))
                {
                    _matching[id] = scenario;
                    _ = Task.Run(() => MatchAsync(waiting.Record, waiting.Entry, early, ct), ct);
                }
                else
                {
                    _matchSlots.Release();
                }
            }
        }
    }

    /// <summary>
    /// Carries a person's confirmation again to the scenario's other executions it did not reach, as the records are
    /// now: one taken back since, or an execution a person has decided otherwise in, is left alone. What still does
    /// not take it is tried after twice the wait, up to MaxMatchDelay. It is kept in memory only: after a restart the
    /// executions it did not reach keep their proposal, for a person to confirm there.
    /// </summary>
    private async Task SpreadAgainAsync(string key, ChronicleSummary record, ChronicleEntry entry, TimeSpan delay, CancellationToken ct)
    {
        var again = true;
        try
        {
            using var scope = scopes.CreateScope();
            again = (await scope.ServiceProvider.GetRequiredService<ChronicleMatching>().SpreadConfirmationAsync(record, entry, ct)).Count > 0;
        }
        catch (ChronicleException ex) when (ex.Status == 404)
        {
            again = false;   // the record the confirmation is in is gone
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"Carrying a confirmation in '{record.Id}' to the scenario's other executions: {ex.Message}");
        }
        if (again)
            _unspread[key] = (record, entry, DateTime.UtcNow, TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxMatchDelay.Ticks)));
    }

    /// <summary>
    /// Matches one record, whose turn (a place in _matchSlots) the caller took and this gives back. One that fails is tried again after a wait: SettleDelay at first, doubling at each failure
    /// up to MaxMatchDelay, until a match succeeds. One with an event left undecided, as when a model fails, is not
    /// tried again by itself (the event is decided on the record's next change), but its next changes wait the same way.
    /// </summary>
    private async Task MatchAsync(ChronicleSummary record, ChronicleEntry entry, bool early, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var matching = scope.ServiceProvider.GetRequiredService<ChronicleMatching>();
            if (entry == null ? await matching.MatchAsync(record, ct) : await matching.HandleAsync(record, entry, ct))
                _failed.TryRemove(record.Id, out _);
            else
                _log.Warn($"Matching Chronicle record '{record.Id}' left an event undecided; not matched again before {Failed(record.Id, early).Until:HH:mm:ss} UTC, bar once if it changes");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancelled, not failed: nothing to log, and no wait before the next try.
        }
        catch (ChronicleException ex) when (ex.Status == 404)
        {
            _log.Info($"Chronicle record '{record.Id}' is gone; nothing to match");
            _failed.TryRemove(record.Id, out _);
        }
        catch (Exception ex)
        {
            var (at, until) = Failed(record.Id, early);
            _log.Warn(ex, $"Matching Chronicle record '{record.Id}': {ex.Message}; trying again in {(until - at).TotalSeconds:F0}s, at {until:HH:mm:ss} UTC");
            _unsettled.TryAdd(record.Id, (record, entry, at));
        }
        finally
        {
            _matchSlots.Release();
            _matching.TryRemove(record.Id, out _);
        }
    }

    /// <summary>Notes that the record's match failed, now, and makes its wait SettleDelay, or twice what it was; gives when the wait ends.</summary>
    private (DateTime At, DateTime Until) Failed(string id, bool early)
    {
        var delay = _failed.TryGetValue(id, out var was) ? was.Delay * 2 : SettleDelay;
        if (delay > MaxMatchDelay) delay = MaxMatchDelay;
        var at = DateTime.UtcNow;
        _failed[id] = (delay, at, early);
        return (at, at + delay);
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
