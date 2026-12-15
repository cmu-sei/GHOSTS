// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Domain;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Domain.Code;
using Ghosts.Domain.Messages.MesssagesForServer;
using Newtonsoft.Json;
using NLog;

namespace Ghosts.Client.Universal.Handlers;

public interface IHandler
{
    //Task Run();
    void Run();
}

public abstract class BaseHandler : IHandler
{
    private static readonly Logger _timelineLog = LogManager.GetLogger("TIMELINE");
    internal static readonly Logger _log = LogManager.GetCurrentClassLogger();
    internal static readonly Random _random = new();
    private static readonly Dictionary<string, DateTime> _lastErrorSent = new();
    internal static readonly TimeSpan ErrorThrottle = TimeSpan.FromMinutes(5);
    internal static readonly AsyncLocal<Guid> CurrentTimelineId = new();

    public int JitterFactor = 0;
    protected readonly TimelineHandler Handler;
    protected readonly Timeline Timeline;
    protected readonly CancellationToken Token;
    protected string Result { get; set; }
    protected string Command { get; set; }
    protected int ExecutionProbability = 100;
    /// <summary>
    /// Used with Jitter.JitterFactorDelay
    /// </summary>

    public string Arg { get; set; }
    public string TrackableId { get; set; }

    protected BaseHandler(Timeline timeline, TimelineHandler handler, CancellationToken token)
    {
        this.Handler = handler;
        this.Timeline = timeline;
        this.Token = token;

        WorkingHours.Is(handler);
    }

    
    // Run() is already on its own task, so it blocks on RunOnce() instead of awaiting it.
    // It must block: a RunOnce() that returns before its work is done (Task.Run, async) would
    // otherwise be restarted at once in the loop, spawning tasks without end (Clicks, Watcher, Outlook).
    public void Run()
    {
        // Run is synchronous, so the value stays in the caller's flow: put the caller's back when done
        var callerTimelineId = CurrentTimelineId.Value;
        CurrentTimelineId.Value = this.Timeline.Id;
        _log.Info($"{GetType().Name} executing for timeline {this.Timeline.Id} (loop={this.Handler.Loop})");
        try
        {
            if (this.Handler.Loop)
            {
                while (!this.Token.IsCancellationRequested)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    RunOnce().GetAwaiter().GetResult();

                    // Start a run at most once a second, so a handler that returns at once cannot spin
                    var remaining = TimeSpan.FromSeconds(1) - watch.Elapsed;
                    if (remaining > TimeSpan.Zero && this.Token.WaitHandle.WaitOne(remaining)) this.Token.ThrowIfCancellationRequested();
                }
            }
            else
            {
                RunOnce().GetAwaiter().GetResult();
            }

            _log.Info($"{GetType().Name} finished successfully for timeline {this.Timeline.Id}");
        }
        catch (OperationCanceledException)
        {
            _log.Info($"{GetType().Name} handler cancelled for timeline {this.Timeline.Id}");
        }
        catch (Exception e)
        {
            _log.Error($"{GetType().Name} failed for timeline {this.Timeline.Id}: {e.Message}");
            _log.Debug(e);
            ReportError(this.Handler.HandlerType.ToString(), ErrorClassifier.FromException(e, ErrorCode.HandlerCrashed), e.Message);
            throw;
        }
        finally
        {
            CurrentTimelineId.Value = callerTimelineId;
        }
    }

    /// <summary>
    /// Wait before a handler retries after a failed run. Without it a handler that cannot start its application
    /// (Word stuck on a dialog, a browser driver that will not start) retries every few seconds, leaves a process
    /// behind each time and runs the workstation out of memory.
    /// </summary>
    protected static readonly TimeSpan FailureDelay = TimeSpan.FromMinutes(1);

    protected abstract Task RunOnce();

    public static void Report(ReportItem reportItem)
    {
        var result = new TimeLineRecord
        {
            Handler = reportItem.Handler,
            Command = reportItem.Command,
            CommandArg = reportItem.Arg,
            Result = reportItem.Result,
            TrackableId = reportItem.Trackable,
            StartedUtc = reportItem.StartedUtc,
            FinishedUtc = DateTime.UtcNow,
            ProcessId = reportItem.ProcessId
        };

        var o = JsonConvert.SerializeObject(result,
            Formatting.None,
            new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });

        _timelineLog.Info($"TIMELINE|{DateTime.UtcNow.ToString("MM/dd/yyyy HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)}Z|{o}");
    }

    /// <summary>
    /// Sends a handler error to the server. The same handler, code, target and timeline is sent at most once per ErrorThrottle,
    /// so a handler failing on every loop does not flood the server.
    /// </summary>
    public static void ReportError(string handler, ErrorCode code, string message, string target = null)
    {
        _log.Error($"{handler} {code}: {message} {target}");
        var timelineId = CurrentTimelineId.Value == Guid.Empty ? (Guid?)null : CurrentTimelineId.Value;
        if (!ShouldSendError($"{handler}|{code}|{target}|{timelineId}", DateTime.UtcNow)) return;

        var o = JsonConvert.SerializeObject(new ResultError { Handler = handler, Code = code, Message = message, Target = target, TimelineId = timelineId },
            Formatting.None,
            new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });

        _timelineLog.Info($"ERROR|{DateTime.UtcNow.ToString("MM/dd/yyyy HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)}Z|{o}");
    }

    internal static bool ShouldSendError(string key, DateTime now)
    {
        lock (_lastErrorSent) // check and update together, so two handlers failing at once send one error
        {
            if (_lastErrorSent.TryGetValue(key, out var last) && now - last < ErrorThrottle) return false;
            _lastErrorSent[key] = now;
            return true;
        }
    }

    public bool CheckProbabilityVar(string name, int value)
    {
        if (!(value >= 0 && value <= 100))
        {
            _log.Trace($"Variable {name} with value {value} must be an int between 0 and 100, setting to 0");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Select an action from a list of probabilities.
    /// It is assumed that the list of probabilities adds up to <= 100.
    /// Each probability is associated with a string name in action list
    /// If the probabilities add up to less than 100, then null can be returned
    /// which means that no action was chosen
    /// </summary>
    /// <param name="probabilityList"></param>
    /// <param name="actionList"></param>
    /// <returns></returns>
    public static string SelectActionFromProbabilities(int[] probabilityList, string[] actionList)
    {
        int choice = _random.Next(0, 101);
        int endRange;
        int startRange = 0;
        int index = 0;
        foreach (var probability in probabilityList)
        {
            if (probability > 0)
            {
                endRange = startRange + probability;
                if (choice >= startRange && choice <= endRange) return actionList[index];
                else startRange = endRange + 1;
            }
            index++;
        }

        return null;
    }
}
