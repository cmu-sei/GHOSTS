// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using Xunit;
using static Ghosts.Client.Universal.Tests.Handlers.TrackableReportTests;

namespace Ghosts.Client.Universal.Tests.Handlers;

/// <summary>A command-line handler reports the output of the command it just ran, not of every command before it.</summary>
[Collection("TIMELINE log")]
public class CommandResultTests
{
    [Fact]
    public void Bash_ReportsOnlyTheOutputOfEachCommand()
    {
        if (!OperatingSystem.IsLinux()) return; //runs bash
        var log = TimelineLog();
        var handler = Handler(HandlerType.Bash, "echo AAA", Guid.NewGuid().ToString());
        var second = AddEvent(handler, "echo BBB");

        new Bash(Timeline(), handler, CancellationToken.None).Run();

        Assert.Equal("BBB\n", Reported(log, second).Result);
    }

    [Fact]
    public void Aws_ReportsOnlyTheOutputOfEachCommand()
    {
        if (!OperatingSystem.IsLinux()) return; //fakes the aws CLI with an echo script
        var log = TimelineLog();
        var handler = Handler(HandlerType.Aws, "run", Guid.NewGuid().ToString(), "AAA");
        var second = AddEvent(handler, "run", "BBB");

        WithFakeCli("aws", () => new Aws(Timeline(), handler, CancellationToken.None).Run());

        Assert.Equal("BBB --no-verify\n", Reported(log, second).Result);
    }

    [Fact]
    public void Azure_ReportsOnlyTheOutputOfEachCommand()
    {
        if (!OperatingSystem.IsLinux()) return; //fakes the az CLI with an echo script
        var log = TimelineLog();
        var handler = Handler(HandlerType.Azure, "run", Guid.NewGuid().ToString(), "AAA");
        var second = AddEvent(handler, "run", "BBB");

        WithFakeCli("az", () => new Azure(Timeline(), handler, CancellationToken.None).Run());

        Assert.Equal("BBB\n", Reported(log, second).Result);
    }

    /// <summary>Adds an event with its own trackable, so that event's report can be found.</summary>
    private static string AddEvent(TimelineHandler handler, string command, params object[] args)
    {
        var trackable = Guid.NewGuid().ToString();
        handler.TimeLineEvents.Add(new TimelineEvent { Command = command, CommandArgs = new List<object>(args), TrackableId = trackable });
        return trackable;
    }
}
