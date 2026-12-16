// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Domain;
using Moq;
using Newtonsoft.Json;
using Renci.SshNet.Sftp;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class SftpHandlerTests
{
    private static Timeline CreateTimeline()
    {
        return new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run };
    }

    private static TimelineHandler CreateHandler(Dictionary<string, object> handlerArgs = null)
    {
        return new TimelineHandler
        {
            HandlerType = HandlerType.Sftp,
            Loop = false,
            HandlerArgs = handlerArgs ?? new Dictionary<string, object>
            {
                ["Credentials"] = JsonConvert.SerializeObject(new { Credentials = new Dictionary<string, object> { ["test"] = new { Username = "user", Password = "pass" } } })
            },
            TimeLineEvents = new List<TimelineEvent>
            {
                new() { Command = "random", CommandArgs = new List<object> { "192.168.1.1|test|get file.txt" }, DelayAfter = 0, DelayBefore = 0 }
            }
        };
    }

    [Fact]
    public void Sftp_CanBeConstructed_WithValidTimelineAndHandler()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var sftpHandler = new Sftp(timeline, handler, cts.Token);

        Assert.NotNull(sftpHandler);
    }

    [Fact]
    public void Sftp_CanBeConstructed_WithNoCredentials()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        var sftpHandler = new Sftp(timeline, handler, cts.Token);
        Assert.NotNull(sftpHandler);
    }

    [Fact]
    public void Sftp_Run_WithNoCredentials_CompletesWithoutException()
    {
        // When no credentials are supplied, the handler logs an error and returns
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        var sftpHandler = new Sftp(timeline, handler, cts.Token);

        sftpHandler.Run();
    }

    [Fact]
    public void Sftp_Run_WithCredentials_FailsOnConnection()
    {
        // When credentials are supplied but the host is unreachable,
        // the handler catches the connection exception and continues
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var sftpHandler = new Sftp(timeline, handler, cts.Token);

        sftpHandler.Run();
    }

    [Fact]
    public void Sftp_Run_WaitsDelayAfterOncePerEvent()
    {
        var handler = CreateHandler();
        handler.TimeLineEvents = new List<TimelineEvent> { new() { Command = "random", CommandArgs = new List<object> { "" }, DelayAfter = 2000, DelayBefore = 0 } };

        var watch = Stopwatch.StartNew();
        new Sftp(CreateTimeline(), handler, CancellationToken.None).Run();

        Assert.InRange(watch.ElapsedMilliseconds, 2000, 3900); // waiting twice takes 4000
    }

    [Fact]
    public void Sftp_RemoteDir_PicksOneOfTheDirectories()
    {
        var files = Enumerable.Range(0, 5).Select(i => RemoteEntry($"file{i}", isDirectory: false)).ToList();
        var dir = RemoteEntry("sub", isDirectory: true);
        var listing = files.Append(dir).ToList();

        for (var i = 0; i < 50; i++)
        {
            Assert.Same(dir, SftpSupport.PickRemoteDir(listing));
        }
    }

    [Fact]
    public void Sftp_RemoteDir_SkipsCurrentAndParentDirectory()
    {
        var listing = new List<ISftpFile> { RemoteEntry(".", isDirectory: true), RemoteEntry("..", isDirectory: true) };

        Assert.Null(SftpSupport.PickRemoteDir(listing));
    }

    private static ISftpFile RemoteEntry(string name, bool isDirectory)
    {
        var entry = new Mock<ISftpFile>();
        entry.Setup(f => f.Name).Returns(name);
        entry.Setup(f => f.IsDirectory).Returns(isDirectory);
        entry.Setup(f => f.IsRegularFile).Returns(!isDirectory);
        return entry.Object;
    }
}
