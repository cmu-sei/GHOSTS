// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Client.Universal.Health;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Domain;
using Ghosts.Domain.Code;
using Ghosts.Domain.Messages.MesssagesForServer;
using MailKit.Security;
using Newtonsoft.Json;
using NLog;
using NLog.Config;
using NLog.Targets;
using Renci.SshNet.Common;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Infrastructure;

[Collection("TIMELINE log")]
public class AgentErrorTests
{
    [Theory]
    [InlineData("[ERROR][com.freerdp.core] - transport_connect_nla:freerdp_set_last_error_ex ERRCONNECT_LOGON_FAILURE [0x00020014]", ErrorCode.WrongPassword)]
    [InlineData("nla_recv_pdu: ERRCONNECT_ACCOUNT_DISABLED [0x00020012]", ErrorCode.AccountDisabled)]
    [InlineData("SEC_E_LOGON_DENIED STATUS_ACCOUNT_LOCKED_OUT", ErrorCode.AccountLocked)]
    [InlineData("ERRCONNECT_PASSWORD_EXPIRED", ErrorCode.PasswordExpired)]
    [InlineData("ERRINFO_DISCONNECTED_BY_OTHERCONNECTION", ErrorCode.SessionTakenOver)]
    [InlineData("ERRCONNECT_DNS_NAME_NOT_FOUND", ErrorCode.ConnectionFailed)]
    [InlineData("Your Remote Desktop Services session has ended. Another user connected to the remote computer, so your connection was lost.", ErrorCode.SessionTakenOver)]
    [InlineData("The logon attempt failed", ErrorCode.WrongPassword)]
    [InlineData("Your account has been disabled. Please see your system administrator.", ErrorCode.AccountDisabled)]
    public void FromText_MapsRdpOutput(string text, ErrorCode expected)
    {
        Assert.Equal(expected, ErrorClassifier.FromText(text));
    }

    [Fact]
    public void FromText_ReturnsNull_WhenNothingMatches()
    {
        Assert.Null(ErrorClassifier.FromText("connected"));
        Assert.Null(ErrorClassifier.FromText(null));
    }

    [Fact]
    public void FromException_MapsKnownExceptions()
    {
        Assert.Equal(ErrorCode.WrongPassword, ErrorClassifier.FromException(new SshAuthenticationException("Permission denied (password).")));
        Assert.Equal(ErrorCode.FileMissing, ErrorClassifier.FromException(new DirectoryNotFoundException()));
        Assert.Equal(ErrorCode.ConnectionFailed, ErrorClassifier.FromException(new SocketException()));
        Assert.Equal(ErrorCode.DependencyMissing, ErrorClassifier.FromException(new Win32Exception(2)));
        Assert.Equal(ErrorCode.WrongPassword, ErrorClassifier.FromException(new AuthenticationException()));
        Assert.Equal(ErrorCode.HandlerCrashed, ErrorClassifier.FromException(new InvalidOperationException(), ErrorCode.HandlerCrashed));
    }

    [Fact]
    public void OfficeNotInstalled_IsDependencyMissing()
    {
        var e = Assert.Throws<DllNotFoundException>(() => OfficeHelpers.Start("Ghosts.NotInstalled.Application", "NONE", out _));
        Assert.Equal(ErrorCode.DependencyMissing, ErrorClassifier.FromException(e, ErrorCode.HandlerCrashed));
    }

    // command-line-args must be a list: a plain string makes every browser's driver setup throw before anything is
    // started, on any machine, so the failed start must reach the server, not only app.log.
    [Theory]
    [InlineData(HandlerType.BrowserChrome, "Chrome")]
    [InlineData(HandlerType.BrowserEdge, "Edge")]
    [InlineData(HandlerType.BrowserFirefox, "Firefox")]
    public async Task Browser_ThatCannotStart_IsReportedToTheServer(HandlerType type, string name)
    {
        var target = ErrorLog($"browser-start-{name}");
        Program.Configuration ??= new ClientConfiguration(); // Firefox reads its install location from it first
        var handler = new TimelineHandler
        {
            HandlerType = type,
            HandlerArgs = new Dictionary<string, object> { ["command-line-args"] = "not-a-list" },
            TimeLineEvents = new List<TimelineEvent>()
        };
        var timeline = new Timeline { Id = Guid.NewGuid() };
        using var cts = new CancellationTokenSource();
        BaseHandler browser = type switch
        {
            HandlerType.BrowserChrome => new BrowserChrome(timeline, handler, cts.Token),
            HandlerType.BrowserEdge => new BrowserEdge(timeline, handler, cts.Token),
            _ => new BrowserFirefox(timeline, handler, cts.Token)
        };

        // after a failed start RunOnce waits FailureDelay; cancelling ends that wait
        var run = Task.Run(browser.Run);
        SpinWait.SpinUntil(() => SentErrors(target, timeline.Id.ToString()).Length > 0, TimeSpan.FromSeconds(60));
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10)); // also fails the test if Run crashed or ignored the cancel

        var error = Assert.Single(SentErrors(target, timeline.Id.ToString()));
        Assert.Equal(type.ToString(), error.Handler);
        Assert.StartsWith($"{name} could not start: ", error.Message);
        Assert.Contains("JArray instance expected", error.Message); // failed on the bad setting, not on a missing browser
    }

    [Fact]
    public void ShouldSendError_SendsOnce_WhenHandlersFailAtTheSameTime()
    {
        var key = Guid.NewGuid().ToString();
        var now = DateTime.UtcNow;
        var sent = 0;

        Parallel.For(0, 64, _ => { if (BaseHandler.ShouldSendError(key, now)) Interlocked.Increment(ref sent); });

        Assert.Equal(1, sent);
    }

    [Fact]
    public void ShouldSendError_ThrottlesSameKey()
    {
        var key = Guid.NewGuid().ToString();
        var now = DateTime.UtcNow;

        Assert.True(BaseHandler.ShouldSendError(key, now));
        Assert.False(BaseHandler.ShouldSendError(key, now.AddMinutes(1)));
        Assert.True(BaseHandler.ShouldSendError(key, now + BaseHandler.ErrorThrottle));
        Assert.True(BaseHandler.ShouldSendError(Guid.NewGuid().ToString(), now));
    }

    [Fact]
    public void ReportError_CarriesTheCurrentTimelineId()
    {
        var target = ErrorLog("report-error-timeline");
        var timelineId = Guid.NewGuid();
        var handler = Guid.NewGuid().ToString();
        BaseHandler.CurrentTimelineId.Value = timelineId;

        BaseHandler.ReportError(handler, ErrorCode.FileMissing, "missing");

        Assert.Equal(timelineId, SentErrors(target, handler).Single().TimelineId);
    }

    [Fact]
    public void ReportError_LeavesTimelineIdOut_WhenNoTimelineIsRunning()
    {
        var target = ErrorLog("report-error-no-timeline");
        var handler = Guid.NewGuid().ToString();
        BaseHandler.CurrentTimelineId.Value = Guid.Empty;

        BaseHandler.ReportError(handler, ErrorCode.FileMissing, "missing");

        var line = target.Logs.Single(l => l.Contains(handler));
        Assert.DoesNotContain("TimelineId", line);
    }

    [Fact]
    public void ReportError_SendsTheSameErrorOncePerTimeline()
    {
        var target = ErrorLog("report-error-throttle");
        var handler = Guid.NewGuid().ToString();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        BaseHandler.CurrentTimelineId.Value = first;
        BaseHandler.ReportError(handler, ErrorCode.WrongPassword, "denied", "host");
        BaseHandler.ReportError(handler, ErrorCode.WrongPassword, "denied", "host");
        BaseHandler.CurrentTimelineId.Value = second;
        BaseHandler.ReportError(handler, ErrorCode.WrongPassword, "denied", "host");

        Assert.Equal([first, second], SentErrors(target, handler).Select(e => e.TimelineId!.Value));
    }

    private const string Header = " USERNAME              SESSIONNAME        ID  STATE   IDLE TIME  LOGON TIME\r\n";

    [Fact]
    public void SessionWatch_ActiveConsoleSession_IsFine()
    {
        Assert.Null(SessionWatch.Check(Header + ">ghosts                console             1  Active      none   11/25/2026 9:00 AM\r\n"));
    }

    [Fact]
    public void SessionWatch_DisconnectedSession_WithOtherUser_IsTakenOver()
    {
        var problem = SessionWatch.Check(Header +
            ">ghosts                                    1  Disc        5   11/25/2026 9:00 AM\r\n" +
            " blueteam              rdp-tcp#3           2  Active      .   11/25/2026 9:30 AM\r\n");
        Assert.Equal("Agent session is Disc, active user: blueteam", problem);
    }

    [Fact]
    public void SessionWatch_DisconnectedSession_AloneAfterRdpStart_IsFine()
    {
        Assert.Null(SessionWatch.Check(Header + ">administrator                             2  Disc       19   12/1/2026 11:02 AM\r\n"));
    }

    [Fact]
    public void SessionWatch_ReconnectedOverRdp_IsFine()
    {
        // an orchestrator that starts the client over RDP reconnects to the agent's own session on every start, under a new rdp-tcp#N name
        Assert.Null(SessionWatch.Check(Header + ">administrator         rdp-tcp#2           2  Active      .   12/1/2026 11:02 AM\r\n"));
    }

    // Run() sets the timeline before RunOnce(), so a crash in a fresh async flow is reported with its timeline.
    [Fact]
    public async Task Run_ReportsACrashWithItsTimelineId()
    {
        var target = ErrorLog("run-crash-timeline");
        var timelineId = Guid.NewGuid();
        var message = Guid.NewGuid().ToString();
        var handler = new TimelineHandler { HandlerType = HandlerType.Clicks, TimeLineEvents = new List<TimelineEvent>() };
        var sut = new CrashingHandler(new Timeline { Id = timelineId }, handler, message);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(sut.Run));

        Assert.Equal(timelineId, SentErrors(target, message).Single().TimelineId);
    }

    // Run() is synchronous: once it returns, an error in its caller's flow is not the finished timeline's.
    [Fact]
    public void ReportError_AfterRunReturns_LeavesTheFinishedTimelineOut()
    {
        var target = ErrorLog("after-run-timeline");
        var handler = Guid.NewGuid().ToString();
        var timeline = new TimelineHandler { HandlerType = HandlerType.Clicks, TimeLineEvents = new List<TimelineEvent>() };
        BaseHandler.CurrentTimelineId.Value = Guid.Empty;
        Assert.Throws<InvalidOperationException>(() => new CrashingHandler(new Timeline { Id = Guid.NewGuid() }, timeline, "crash").Run());

        BaseHandler.ReportError(handler, ErrorCode.FileMissing, "after the run");

        Assert.Null(SentErrors(target, handler).Single().TimelineId);
    }

    private sealed class CrashingHandler(Timeline timeline, TimelineHandler handler, string message)
        : BaseHandler(timeline, handler, CancellationToken.None)
    {
        protected override Task RunOnce() => throw new InvalidOperationException(message);
    }

    private static MemoryTarget ErrorLog(string name)
    {
        var target = new MemoryTarget(name) { Layout = "${message}" };
        var config = LogManager.Configuration ?? new LoggingConfiguration();
        config.AddRuleForAllLevels(target, "TIMELINE");
        LogManager.Configuration = config;
        return target;
    }

    private static ResultError[] SentErrors(MemoryTarget target, string handler) =>
        target.Logs.Where(l => l.StartsWith("ERROR|") && l.Contains(handler))
            .Select(l => JsonConvert.DeserializeObject<ResultError>(l.Split('|', 3)[2])).ToArray();
}
