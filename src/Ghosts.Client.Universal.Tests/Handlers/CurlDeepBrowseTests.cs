// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class CurlDeepBrowseTests
{
    // With stickiness 100 and one loop, Curl fetches the event's page, then follows one link on it, and stops there.
    // A relative link stays on the page's port.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_FollowsOneLinkFromTheFetchedPage_AndStops(bool absoluteLinks)
    {
        var port = FreePort();
        var site = $"http://localhost:{port}";
        var requested = new ConcurrentQueue<string>();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"{site}/");
        listener.Start();
        // every page links to the other one, so a browse that re-enters itself never stops
        var serving = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); }
                catch (Exception) { return; }
                var path = context.Request.Url!.AbsolutePath;
                requested.Enqueue(path);
                var next = path == "/" ? "/next" : "/";
                var page = Encoding.UTF8.GetBytes($"<html><body><a href=\"{(absoluteLinks ? site : "")}{next}\">next</a></body></html>");
                context.Response.ContentType = "text/html";
                await context.Response.OutputStream.WriteAsync(page);
                context.Response.Close();
            }
        });

        var handler = new TimelineHandler
        {
            HandlerType = HandlerType.Curl,
            Loop = false,
            HandlerArgs = new Dictionary<string, object> { ["stickiness"] = 100, ["stickiness-depth-min"] = 1, ["stickiness-depth-max"] = 2 },
            TimeLineEvents = new List<TimelineEvent> { new() { Command = $"{site}/", CommandArgs = new List<object>() } }
        };
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => new Curl(new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run }, handler, cts.Token).Run());

        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(15))) == run;
        cts.Cancel();
        listener.Stop();

        Assert.True(finished, $"Curl was still browsing after {requested.Count} requests");
        Assert.Equal(new[] { "/", "/next" }, requested.ToArray());
    }

    private static int FreePort()
    {
        var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }
}
