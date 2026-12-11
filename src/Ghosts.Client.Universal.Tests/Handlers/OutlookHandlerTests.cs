// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using MailKit;
using MimeKit;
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

    private static MessageSummary Summary(uint uid, string subject, string from) =>
        new(0) { UniqueId = new UniqueId(uid), Envelope = new Envelope { Subject = subject, From = { MailboxAddress.Parse(from) } } };

    [Fact]
    public void NewestMatch_PicksTheNewestMessageWithTheSubject_IgnoringCase()
    {
        var messages = new List<IMessageSummary>
        {
            Summary(1, "Quarterly Report", "alice@example.com"),
            Summary(3, "QUARTERLY REPORT v2", "bob@example.com"),
            Summary(2, "Lunch", "carol@example.com")
        };

        Assert.Equal(3u, Outlook.NewestMatch(messages, "quarterly report", "").UniqueId.Id);
        Assert.Equal(1u, Outlook.NewestMatch(messages, "report", "ALICE@").UniqueId.Id);
    }

    [Fact]
    public void NewestMatch_Throws_WhenNoMessageMatches()
    {
        var messages = new List<IMessageSummary> { Summary(1, "Quarterly Report", "alice@example.com") };

        var e = Assert.Throws<FileNotFoundException>(() => Outlook.NewestMatch(messages, "report", "bob@"));
        Assert.Equal("no email with subject 'report' from 'bob@'", e.Message);
        Assert.Equal("no email with subject 'invoice'", Assert.Throws<FileNotFoundException>(() => Outlook.NewestMatch(messages, "invoice", "")).Message);
    }

    private static MimeMessage MessageWith(params string[] attachmentNames)
    {
        var body = new BodyBuilder { TextBody = "hi" };
        foreach (var name in attachmentNames)
            body.Attachments.Add(name, new byte[] { 1, 2, 3 });
        return new MimeMessage { Subject = "Invoice", Body = body.ToMessageBody() };
    }

    [Fact]
    public void PickAttachment_MatchesTheFileNameIgnoringCase_OrTakesTheFirstForStar()
    {
        var message = MessageWith("a.txt", "Invoice.PDF");

        Assert.Equal("Invoice.PDF", ((MimePart)Outlook.PickAttachment(message, "invoice.pdf")).FileName);
        Assert.Equal("a.txt", ((MimePart)Outlook.PickAttachment(message, "*")).FileName);
    }

    [Fact]
    public void PickAttachment_Throws_WhenTheAttachmentIsMissing()
    {
        Assert.Equal("no attachment 'b.txt' in 'Invoice'",
            Assert.Throws<FileNotFoundException>(() => Outlook.PickAttachment(MessageWith("a.txt"), "b.txt")).Message);
        Assert.Equal("no attachment '*' in 'Invoice'",
            Assert.Throws<FileNotFoundException>(() => Outlook.PickAttachment(MessageWith(), "*")).Message);
    }

    [Theory]
    [InlineData(@"..\..\Windows\evil.exe", "evil.exe")]
    [InlineData("../../etc/evil.sh", "evil.sh")]
    [InlineData("report:stream.pdf", "report_stream.pdf")]
    [InlineData("..", "attachment")]
    [InlineData(null, "attachment")]
    public void SavePath_KeepsOnlyTheFileName(string name, string expected)
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.Equal(Path.Combine(folder, expected), Outlook.SavePath(folder, name));
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void SavePath_DoesNotOverwriteAnExistingFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "report.pdf"), "");
        File.WriteAllText(Path.Combine(folder, "report (1).pdf"), "");

        Assert.Equal(Path.Combine(folder, "report (2).pdf"), Outlook.SavePath(folder, "report.pdf"));
    }

    [Fact]
    public void SavePath_DoesNotUseTheNameOfAnExistingFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "invoice.pdf"));

        Assert.Equal(Path.Combine(folder, "invoice (1).pdf"), Outlook.SavePath(folder, "invoice.pdf"));
    }

    [Fact]
    public void OpenStartInfo_StartsTheFileWithItsDefaultProgram()
    {
        var info = Outlook.OpenStartInfo("/tmp/invoice.docx");

        Assert.Equal("/tmp/invoice.docx", info.FileName);
        Assert.True(info.UseShellExecute);
    }

    [Fact]
    public void SavePath_ExpandsEnvironmentVariablesInTheFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("GHOSTS_TEST_DIR", root);

        Assert.Equal(Path.Combine(root, "Downloads", "a.txt"), Outlook.SavePath("%GHOSTS_TEST_DIR%/Downloads", "a.txt"));
        Assert.Equal(Path.Combine(root, "Downloads", "a.txt"), Outlook.SavePath("$GHOSTS_TEST_DIR/Downloads", "a.txt"));
    }
}
