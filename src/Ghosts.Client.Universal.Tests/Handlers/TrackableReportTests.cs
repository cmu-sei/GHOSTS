// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using Ghosts.Domain.Code;
using Newtonsoft.Json;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

/// <summary>Handlers that run a timeline event report its TrackableId with what they did.</summary>
[Collection("TIMELINE log")]
public class TrackableReportTests
{
    [Fact]
    public void Bash_ReportsTheEventTrackableId()
    {
        if (!OperatingSystem.IsLinux()) return; //runs bash
        var log = TimelineLog();
        var trackable = Guid.NewGuid().ToString();

        new Bash(Timeline(), Handler(HandlerType.Bash, "echo hi", trackable), CancellationToken.None).Run();

        var record = Reported(log, trackable);
        Assert.Equal("echo hi", record.Command);
    }

    [Fact]
    public void Curl_ReportsTheEventTrackableId()
    {
        var log = TimelineLog();
        var trackable = Guid.NewGuid().ToString();

        new Curl(Timeline(), Handler(HandlerType.Curl, "--version", trackable), CancellationToken.None).Run();

        Assert.StartsWith("--version", Reported(log, trackable).Command);
    }

    [Fact]
    public void Aws_ReportsTheEventTrackableId()
    {
        if (!OperatingSystem.IsLinux()) return; //fakes the aws CLI with an echo script
        var log = TimelineLog();
        var trackable = Guid.NewGuid().ToString();

        WithFakeCli("aws", () => new Aws(Timeline(), Handler(HandlerType.Aws, "run", trackable, "s3 ls"), CancellationToken.None).Run());

        Assert.Equal("s3 ls --no-verify", Reported(log, trackable).Command);
    }

    [Fact]
    public void Azure_ReportsTheEventTrackableId()
    {
        if (!OperatingSystem.IsLinux()) return; //fakes the az CLI with an echo script
        var log = TimelineLog();
        var trackable = Guid.NewGuid().ToString();

        WithFakeCli("az", () => new Azure(Timeline(), Handler(HandlerType.Azure, "run", trackable, "vm list"), CancellationToken.None).Run());

        Assert.Equal("vm list", Reported(log, trackable).Command);
    }

    [Fact]
    public void NpcSystem_ReportsTheScenarioActionTrackableId()
    {
        var log = TimelineLog();
        var trackable = Guid.NewGuid().ToString();

        new NpcSystem(Timeline(), Handler(HandlerType.NpcSystem, "npc-scenario-action", trackable, "a"), CancellationToken.None).Run();

        Assert.Equal("npc-scenario-action", Reported(log, trackable).Command);
    }

    [Fact]
    public async Task Watcher_ReportsTheFolderEventTrackableIdWhenItDeletes()
    {
        var log = TimelineLog();
        var trackable = Guid.NewGuid().ToString();
        var folder = Directory.CreateTempSubdirectory().FullName;
        var handler = Handler(HandlerType.Watcher, "folder", trackable, $"path:{folder}", "size:0", "deletionApproach:oldest");
        using var cts = new CancellationTokenSource();
        var watching = Task.Run(() => new Watcher(Timeline(), handler, cts.Token).Run());

        try
        {
            var deadline = Stopwatch.StartNew();
            // the watcher starts asynchronously: keep writing until it reacts and deletes
            while (!log.Logs.Any(l => l.Contains(trackable)) && deadline.Elapsed < TimeSpan.FromSeconds(20))
            {
                File.WriteAllText(Path.Combine(folder, $"{Guid.NewGuid():N}.txt"), new string('x', 100));
                await Task.Delay(250);
            }

            Assert.Equal("folder-delete", Reported(log, trackable).Command);
        }
        finally
        {
            cts.Cancel();
            await Task.WhenAny(watching, Task.Delay(TimeSpan.FromSeconds(5)));
            Directory.Delete(folder, true);
        }
    }

    internal static Timeline Timeline() => new() { Id = Guid.NewGuid(), Status = Ghosts.Domain.Timeline.TimelineStatus.Run };

    internal static TimelineHandler Handler(HandlerType type, string command, string trackable, params object[] args) => new()
    {
        HandlerType = type,
        Loop = false,
        HandlerArgs = new Dictionary<string, object>(),
        TimeLineEvents = new List<TimelineEvent> { new() { Command = command, CommandArgs = args.ToList(), TrackableId = trackable } }
    };

    internal static MemoryTarget TimelineLog()
    {
        var target = new MemoryTarget($"trackable-{Guid.NewGuid():N}") { Layout = "${message}" };
        var config = LogManager.Configuration ?? new LoggingConfiguration();
        config.AddRuleForAllLevels(target, "TIMELINE");
        LogManager.Configuration = config;
        return target;
    }

    /// <summary>The TIMELINE record the handler reported for the event (the trackable is unique per test).</summary>
    internal static TimeLineRecord Reported(MemoryTarget log, string trackable)
    {
        var line = log.Logs.First(l => l.Contains(trackable));
        var record = JsonConvert.DeserializeObject<TimeLineRecord>(line.Split('|', 3)[2]);
        Assert.Equal(trackable, record.TrackableId);
        return record;
    }

    /// <summary>Runs with a stand-in for a cloud CLI first on PATH, so the handler's process starts without the real one.</summary>
    internal static void WithFakeCli(string name, Action run)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var cli = Path.Combine(folder, name);
        // a script, not a copy of /bin/echo: a multi-call coreutils echo refuses to run under another name
        File.WriteAllText(cli, "#!/bin/sh\necho \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{folder}{Path.PathSeparator}{path}");
        try
        {
            run();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            Directory.Delete(folder, true);
        }
    }
}
