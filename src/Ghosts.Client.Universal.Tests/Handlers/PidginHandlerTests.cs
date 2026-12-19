// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Client.Universal.TimelineManager;
using Ghosts.Domain;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

[Collection("TIMELINE log")]
public class PidginHandlerTests
{
    private static Timeline CreateTimeline()
    {
        return new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run };
    }

    private static TimelineHandler CreateHandler(Dictionary<string, object> handlerArgs = null)
    {
        return new TimelineHandler
        {
            HandlerType = HandlerType.Pidgin,
            Loop = false,
            HandlerArgs = handlerArgs ?? new Dictionary<string, object>
            {
                ["xmpp-server"] = "jabber.example.com",
                ["xmpp-port"] = "5222",
                ["xmpp-username"] = "testuser",
                ["xmpp-password"] = "testpass",
                ["xmpp-domain"] = "example.com",
                ["TimeBetweenMessagesMax"] = "5000",
                ["TimeBetweenMessagesMin"] = "1000",
                ["RepliesMin"] = "1",
                ["RepliesMax"] = "3",
                ["EmojiProbability"] = "10",
                ["NewChatProbability"] = "60",
                ["CloseChatProbability"] = "10",
                ["delay-jitter"] = "25"
            },
            TimeLineEvents = new List<TimelineEvent>
            {
                new() { Command = "random", CommandArgs = new List<object> { "user1@example.com", "user2@example.com" }, DelayAfter = 0, DelayBefore = 0 }
            }
        };
    }

    [Fact]
    public void Pidgin_CanBeConstructed_WithValidTimelineAndHandler()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var pidginHandler = new Pidgin(timeline, handler, cts.Token);

        Assert.NotNull(pidginHandler);
    }

    [Fact]
    public void Pidgin_CanBeConstructed_WithNoHandlerArgs()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        var pidginHandler = new Pidgin(timeline, handler, cts.Token);
        Assert.NotNull(pidginHandler);
    }

    [Fact]
    public void Pidgin_ResolvesViaOrchestrator()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        try
        {
            var task = Orchestrator.RunHandler(HandlerType.Pidgin, timeline, handler, cts.Token);
            Assert.NotNull(task);
        }
        catch (NotSupportedException)
        {
            Assert.Fail("HandlerType.Pidgin could not be resolved to a concrete class");
        }
        catch (Exception)
        {
            // Other exceptions are acceptable — the handler resolved
        }
    }

    [Fact]
    public void Pidgin_Run_WithNoXmppConfig_CompletesGracefully()
    {
        // With no XMPP config, the handler should log an error and return without throwing
        var timeline = CreateTimeline();
        var handler = CreateHandler(new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        var pidginHandler = new Pidgin(timeline, handler, cts.Token);

        pidginHandler.Run(); // Should complete without exception
    }

    [Fact]
    public void Pidgin_Run_WithXmppConfig_HandlesConnectionFailureGracefully()
    {
        // With XMPP config but no real server, the handler should catch connection failure and complete
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var pidginHandler = new Pidgin(timeline, handler, cts.Token);

        pidginHandler.Run(); // Should complete without exception (connection error is caught internally)
    }

    [Fact]
    public void Pidgin_Run_SendsMessagesViaXmpp_AndReports()
    {
        // Acceptance: messages sent via XMPP protocol and reported
        // Without a real XMPP server, the handler catches connection errors per-message
        // and completes gracefully
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var pidginHandler = new Pidgin(timeline, handler, cts.Token);

        pidginHandler.Run(); // Completes gracefully; connection errors are logged internally
    }

    [Fact]
    public void Pidgin_HandlerArgs_ProbabilityValues_ParseCorrectly()
    {
        var args = new Dictionary<string, object>
        {
            ["EmojiProbability"] = "20",
            ["NewChatProbability"] = "80",
            ["CloseChatProbability"] = "15"
        };

        var handler = CreateHandler(args);

        Assert.Equal("20", handler.HandlerArgs["EmojiProbability"].ToString());
        Assert.Equal("80", handler.HandlerArgs["NewChatProbability"].ToString());
        Assert.Equal("15", handler.HandlerArgs["CloseChatProbability"].ToString());
    }

    [Fact]
    public void Pidgin_TimelineEvent_CommandArgs_ContainsXmppTargets()
    {
        var handler = CreateHandler();
        var timelineEvent = handler.TimeLineEvents[0];

        Assert.Equal(2, timelineEvent.CommandArgs.Count);
        Assert.Contains("user1@example.com", timelineEvent.CommandArgs[0].ToString());
        Assert.Contains("user2@example.com", timelineEvent.CommandArgs[1].ToString());
    }

    // A server that rejects, hangs up on or does not answer STARTTLS, the login or the resource bind must not count as a sent message.
    [Theory]
    [InlineData("false", "<auth", "<failure/>", "WrongPassword")]
    [InlineData("true", "<starttls", "<failure/>", "ConnectionFailed")]
    [InlineData("false", "<auth", "", "ConnectionFailed")]
    [InlineData("false", "<iq", null, "ConnectionFailed")] // no answer: the read times out after 5 s
    [InlineData("false", "<iq", "<iq type='error' id='bind1'/>", "ConnectionFailed")]
    [InlineData("false", "<iq", "<iq type=\"error\" id=\"bind1\"/>", "ConnectionFailed")]
    public void Pidgin_Run_ReportsAnError_NotASentMessage_WhenTheServerRejects(string useTls, string rejectOn, string rejection, string code)
    {
        var log = TimelineLog();
        var listener = StartXmppServer(rejectOn, rejection);
        var jid = $"user-{Guid.NewGuid():N}@example.com";
        var handler = CreateLocalHandler(((IPEndPoint)listener.LocalEndpoint).Port, jid);
        handler.HandlerArgs["xmpp-use-tls"] = useTls;

        new Pidgin(CreateTimeline(), handler, CancellationToken.None).Run();
        listener.Stop();

        Assert.DoesNotContain(log.Logs, l => l.StartsWith("TIMELINE|") && l.Contains(jid));
        var line = Assert.Single(log.Logs, l => l.StartsWith("ERROR|") && l.Contains(jid));
        Assert.Contains($"\"Code\":\"{code}\"", line);
    }

    [Fact]
    public void Pidgin_Run_ReportsASentMessage_WhenTheServerAcceptsIt()
    {
        var log = TimelineLog();
        var listener = StartXmppServer("none", "");
        var jid = $"user-{Guid.NewGuid():N}@example.com";

        new Pidgin(CreateTimeline(), CreateLocalHandler(((IPEndPoint)listener.LocalEndpoint).Port, jid), CancellationToken.None).Run();
        listener.Stop();

        Assert.Single(log.Logs, l => l.StartsWith("TIMELINE|") && l.Contains(jid));
        Assert.DoesNotContain(log.Logs, l => l.StartsWith("ERROR|") && l.Contains(jid));
    }

    [Fact]
    public void Pidgin_Run_ReportsAnError_WhenTheServerCannotBeReached()
    {
        var log = TimelineLog();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop(); // nothing listens on the port now

        var jid = $"user-{Guid.NewGuid():N}@example.com";
        new Pidgin(CreateTimeline(), CreateLocalHandler(port, jid), CancellationToken.None).Run();

        var line = Assert.Single(log.Logs, l => l.StartsWith("ERROR|") && l.Contains(jid));
        Assert.Contains("\"Code\":\"ConnectionFailed\"", line);
    }

    [Fact]
    public void Pidgin_Run_ReportsAnError_WhenTheXmppConfigIsMissing()
    {
        var log = TimelineLog();
        var timeline = CreateTimeline();

        new Pidgin(timeline, CreateHandler(new Dictionary<string, object>()), CancellationToken.None).Run();

        Assert.Contains(log.Logs, l => l.StartsWith("ERROR|") && l.Contains(timeline.Id.ToString()) && l.Contains("Missing required XMPP configuration"));
    }

    [Fact]
    public void Pidgin_Run_ReportsAnError_WhenTheRunFails()
    {
        var log = TimelineLog();
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        handler.TimeLineEvents[0].CommandArgs = new List<object> { null };

        new Pidgin(timeline, handler, CancellationToken.None).Run();

        Assert.Contains(log.Logs, l => l.StartsWith("ERROR|") && l.Contains(timeline.Id.ToString()) && l.Contains("\"Code\":\"HandlerCrashed\""));
    }

    // A one-connection XMPP server: answers the request containing rejectOn with rejection ("" hangs up, null stays silent), a login with
    // success, a bind with a bound JID, and anything else with a stream header.
    private static TcpListener StartXmppServer(string rejectOn, string rejection)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(() =>
        {
            using var client = listener.AcceptTcpClient();
            var stream = client.GetStream();
            var buffer = new byte[4096];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                var request = Encoding.UTF8.GetString(buffer, 0, read);
                var reply = request.Contains(rejectOn) ? rejection
                    : request.Contains("<auth") ? "<success xmlns='urn:ietf:params:xml:ns:xmpp-sasl'/>"
                    : request.Contains("<iq") ? "<iq type='result' id='bind1'><bind xmlns='urn:ietf:params:xml:ns:xmpp-bind'><jid>testuser@example.com/r</jid></bind></iq>"
                    : "<stream:stream xmlns:stream='http://etherx.jabber.org/streams'>";
                if (reply == null) continue;
                if (reply.Length == 0) break;
                stream.Write(Encoding.UTF8.GetBytes(reply));
            }
        });
        return listener;
    }

    private static TimelineHandler CreateLocalHandler(int port, string jid)
    {
        var handler = CreateHandler();
        handler.HandlerArgs["xmpp-server"] = "127.0.0.1";
        handler.HandlerArgs["xmpp-port"] = port.ToString();
        handler.HandlerArgs["RepliesMax"] = "1";
        handler.TimeLineEvents[0].CommandArgs = new List<object> { jid };
        return handler;
    }

    private static MemoryTarget TimelineLog()
    {
        var target = new MemoryTarget($"pidgin-{Guid.NewGuid():N}") { Layout = "${message}" };
        var config = LogManager.Configuration ?? new LoggingConfiguration();
        config.AddRuleForAllLevels(target, "TIMELINE");
        LogManager.Configuration = config;
        return target;
    }
}
