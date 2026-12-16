// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

[Collection("TIMELINE log")]
public class MissingSettingsTests
{
    // With Loop, a handler without its required settings waits before it tries again, so it does not log the same
    // error about once a second; it still stops at once when cancelled.
    [Theory]
    [MemberData(nameof(Handlers))]
    public void Run_Loop_WithoutRequiredSettings_WaitsBeforeTryingAgain(HandlerType type)
    {
        var log = ErrorLog();
        using var cts = new CancellationTokenSource();
        var thread = new Thread(Create(type, loop: true, cts.Token).Run) { IsBackground = true };
        thread.Start();

        Assert.True(SpinWait.SpinUntil(() => Errors(log, thread).Count > 0, TimeSpan.FromSeconds(5)), "the handler logged no error");
        Thread.Sleep(TimeSpan.FromSeconds(1.5)); // without the wait, Run starts a second run 1 second after the first
        var errors = Errors(log, thread);
        cts.Cancel();

        Assert.Equal(errors.Distinct(), errors);
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "the handler did not stop when cancelled");
    }

    // Without Loop there is no retry to wait for, so a one-shot run (e.g. --handle) ends at once.
    [Theory]
    [MemberData(nameof(Handlers))]
    public void Run_WithoutLoop_WithoutRequiredSettings_ReturnsAtOnce(HandlerType type)
    {
        var thread = new Thread(Create(type, loop: false, CancellationToken.None).Run) { IsBackground = true };
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "the handler waited before returning");
    }

    // Irc is left out: it loads its chat content first, which needs the client configuration these tests do not load
    public static TheoryData<HandlerType> Handlers => new()
    {
        HandlerType.Outlook, HandlerType.Pidgin, HandlerType.Rdp, HandlerType.Ssh, HandlerType.Sftp, HandlerType.Ftp,
        HandlerType.Wmi, HandlerType.Database, HandlerType.Mqtt
    };

    private static BaseHandler Create(HandlerType type, bool loop, CancellationToken token)
    {
        var timeline = new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run };
        var handler = new TimelineHandler
        {
            HandlerType = type,
            Loop = loop,
            HandlerArgs = new Dictionary<string, object>(),
            TimeLineEvents = new List<TimelineEvent> { new() { Command = "random", CommandArgs = new List<object> { "x" } } }
        };
        return type switch
        {
            HandlerType.Outlook => new Outlook(timeline, handler, token),
            HandlerType.Pidgin => new Pidgin(timeline, handler, token),
            HandlerType.Rdp => new Rdp(timeline, handler, token),
            HandlerType.Ssh => new Ssh(timeline, handler, token),
            HandlerType.Sftp => new Sftp(timeline, handler, token),
            HandlerType.Ftp => new Ftp(timeline, handler, token),
            HandlerType.Wmi => new Wmi(timeline, handler, token),
            HandlerType.Database => new Database(timeline, handler, token),
            _ => new Mqtt(timeline, handler, token)
        };
    }

    private static MemoryTarget ErrorLog()
    {
        var target = new MemoryTarget($"missing-settings-{Guid.NewGuid():N}") { Layout = "${threadid}|${message}" };
        var config = LogManager.Configuration ?? new LoggingConfiguration();
        config.AddRule(LogLevel.Error, LogLevel.Fatal, target);
        LogManager.Configuration = config;
        return target;
    }

    private static List<string> Errors(MemoryTarget log, Thread thread) =>
        log.Logs.Where(l => l.StartsWith($"{thread.ManagedThreadId}|")).ToList();
}
