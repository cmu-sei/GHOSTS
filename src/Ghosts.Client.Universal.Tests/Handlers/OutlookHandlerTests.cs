// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class OutlookHandlerTests
{
    private static Timeline CreateTimeline()
    {
        return new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run };
    }

    private static TimelineHandler CreateHandler(Dictionary<string, object> handlerArgs = null)
    {
        return new TimelineHandler
        {
            HandlerType = HandlerType.Outlook,
            Loop = false,
            HandlerArgs = handlerArgs ?? new Dictionary<string, object>(),
            TimeLineEvents = new List<TimelineEvent>
            {
                new() { Command = "send", CommandArgs = new List<object>(), DelayAfter = 0, DelayBefore = 0 }
            }
        };
    }

    [Fact]
    public void Outlook_CanBeConstructed_WithValidTimelineAndHandler()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var outlookHandler = new Outlook(timeline, handler, cts.Token);

        Assert.NotNull(outlookHandler);
    }

    [Fact]
    public void Outlook_Run_WithNoSmtpHost_CompletesWithoutThrowing()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        var outlookHandler = new Outlook(timeline, handler, cts.Token);

        // Without smtp-host, the handler logs an error and returns
        outlookHandler.Run();
    }

    [Fact]
    public void Outlook_Run_WithSmtpHost_FailsOnConnectionGracefully()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>
        {
            ["smtp-host"] = "192.0.2.1",
            ["smtp-port"] = "587",
            ["username"] = "test@example.com",
            ["password"] = "password123",
            ["delay-jitter"] = "0"
        });
        handler.TimeLineEvents = new List<TimelineEvent>
        {
            new()
            {
                Command = "send",
                CommandArgs = new List<object>
                {
                    "test@example.com",
                    "recipient@example.com",
                    "",
                    "",
                    "Test Subject",
                    "Test Body",
                    "PlainText",
                    ""
                },
                DelayAfter = 0,
                DelayBefore = 0
            }
        };
        var cts = new CancellationTokenSource();

        var outlookHandler = new Outlook(timeline, handler, cts.Token);

        // Connection will fail but handler should not crash
        var ex = Record.Exception(() => outlookHandler.Run());
        Assert.Null(ex);
    }

    [Fact]
    public void Outlook_Run_RespectsCanc()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>
        {
            ["smtp-host"] = "192.0.2.1",
            ["initial-outlook-delay"] = "60000"
        });
        var cts = new CancellationTokenSource();

        var outlookHandler = new Outlook(timeline, handler, cts.Token);

        // Cancel immediately
        cts.Cancel();
        var ex = Record.Exception(() => outlookHandler.Run());

        // Should get OperationCanceledException (wrapped or direct)
        Assert.True(ex == null || ex is OperationCanceledException);
    }

    // A failed send reaches the server like a failed Word or PowerPoint run, not only in the workstation's app.log.
    [Fact]
    public void Outlook_Run_ReportsAFailedSendToTheServer()
    {
        var target = new MemoryTarget("outlook-errors") { Layout = "${message}" };
        var config = LogManager.Configuration ?? new LoggingConfiguration();
        config.AddRuleForAllLevels(target, "TIMELINE");
        LogManager.Configuration = config;
        var smtpHost = $"mail-{Guid.NewGuid():N}.example";
        var handler = CreateHandler(new Dictionary<string, object> { ["smtp-host"] = smtpHost });

        new Outlook(CreateTimeline(), handler, CancellationToken.None).Run();

        var line = Assert.Single(target.Logs, l => l.StartsWith("ERROR|") && l.Contains(smtpHost));
        Assert.Contains("\"Handler\":\"Outlook\"", line);
        Assert.Contains("\"Code\":\"HandlerCrashed\"", line);
        Assert.Contains("\"Message\":\"send: ", line);
    }

    [Theory]
    [InlineData("alice@example.com", "alice@example.com")]
    [InlineData("CurrentUser", "alice")]
    [InlineData("", "alice")]
    public void ReplySender_UsesTheEmailAddressArgument_OrFallsBackToTheUsername(string firstArg, string expected)
    {
        var sender = Outlook.ReplySender(new List<object> { firstArg, "All" }, "alice");

        Assert.Equal(expected, sender);
    }

    [Fact]
    public void ReplySender_FallsBackToTheUsername_WhenThereAreNoArguments()
    {
        Assert.Equal("alice", Outlook.ReplySender(new List<object>(), "alice"));
        Assert.Equal("alice", Outlook.ReplySender(null, "alice"));
    }

    [Theory]
    [InlineData("read", "imap.example", "smtp.example", "imap.example")]
    [InlineData("READ", "imap.example", "smtp.example", "imap.example")]
    [InlineData("reply", "imap.example", "smtp.example", "imap.example, smtp.example")]
    [InlineData("reply", "mail.example", "mail.example", "mail.example")]
    [InlineData("send", "imap.example", "smtp.example", "smtp.example")]
    public void ErrorTarget_NamesTheServerTheCommandTalksTo(string command, string imapHost, string smtpHost, string expected)
    {
        Assert.Equal(expected, Outlook.ErrorTarget(command, smtpHost, imapHost));
    }
}
