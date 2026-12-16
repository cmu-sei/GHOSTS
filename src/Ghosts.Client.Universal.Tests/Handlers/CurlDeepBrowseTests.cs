// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        // every page links to the other one, so a browse that re-enters itself never stops
        using var site = new Site(path => path == "/" ? "/next" : "/", absoluteLinks);

        await RunCurl(site.Url + "/", depthMin: 1, depthMax: 2);

        Assert.Equal(new[] { "/", "/next" }, site.Requested);
    }

    // A link from a fetched page reaches curl as one URL: escaped spaces do not become extra arguments
    // (here an output file), and brackets are not expanded as a curl glob.
    [Theory]
    [InlineData("/a%20-o%20curl-deep-browse-test.out")]
    [InlineData("/g[1-2]")]
    public async Task Run_PassesAFollowedLinkToCurlAsOneUrl(string link)
    {
        using var site = new Site(path => path == "/" ? link : null);

        try
        {
            await RunCurl(site.Url + "/", depthMin: 1, depthMax: 2);

            Assert.Equal(new[] { "/", link }, site.Requested);
            Assert.False(File.Exists("curl-deep-browse-test.out"));
        }
        finally
        {
            File.Delete("curl-deep-browse-test.out");
        }
    }

    // A followed URL that holds "-A" ("%41" unescapes to "A") still gets the handler's user agent, not curl's own.
    [Fact]
    public async Task Run_SendsTheUserAgentForAFollowedLinkThatHoldsDashA()
    {
        using var site = new Site(path => path == "/" ? "/x-%41" : null);

        await RunCurl(site.Url + "/", depthMin: 1, depthMax: 2);

        Assert.Equal(new[] { "/", "/x-A" }, site.Requested);
        Assert.DoesNotContain(site.UserAgents, agent => agent.StartsWith("curl/"));
    }

    // A command that is not a bare URL gives no site to browse on: its page's links are not followed,
    // and in particular not resolved against the site of the command before it.
    [Fact]
    public async Task Run_DoesNotBrowseOnFromACommandThatIsNotABareUrl()
    {
        using var first = new Site(path => path == "/" ? "/next" : null);
        using var second = new Site(path => path == "/" ? "/other" : null, absoluteLinks: false);

        await RunCurl(first.Url + "/", depthMin: 1, depthMax: 2, $"-s {second.Url}/");

        Assert.Equal(new[] { "/", "/next" }, first.Requested);
        Assert.Equal(new[] { "/" }, second.Requested);
    }

    // A depth range given the wrong way round still lets the event's other commands run.
    [Fact]
    public async Task Run_RunsTheOtherCommands_WhenDepthMinIsAboveDepthMax()
    {
        using var site = new Site(path => path == "/" ? "/next" : null);

        await RunCurl(site.Url + "/", depthMin: 1, depthMax: 0, site.Url + "/second");

        Assert.Equal(new[] { "/", "/next", "/second" }, site.Requested);
    }

    private static async Task RunCurl(string command, int depthMin, int depthMax, params object[] commandArgs)
    {
        var handler = new TimelineHandler
        {
            HandlerType = HandlerType.Curl,
            Loop = false,
            HandlerArgs = new Dictionary<string, object> { ["stickiness"] = 100, ["stickiness-depth-min"] = depthMin, ["stickiness-depth-max"] = depthMax },
            TimeLineEvents = new List<TimelineEvent> { new() { Command = command, CommandArgs = commandArgs.ToList() } }
        };
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => new Curl(new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run }, handler, cts.Token).Run());

        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(15))) == run;
        cts.Cancel();

        Assert.True(finished, "Curl was still browsing after 15 seconds");
        await run; // a handler failure fails the test
    }

    /// <summary>
    /// A local web server whose pages each have the one link linkFor(path) gives, or none for null. Links are
    /// absolute on this site, or the path alone when absoluteLinks is false. Requested holds the raw request paths,
    /// and UserAgents the User-Agent of each request.
    /// </summary>
    private sealed class Site : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly ConcurrentQueue<string> _requested = new();
        private readonly ConcurrentQueue<string> _userAgents = new();

        public string Url { get; }
        public string[] Requested => _requested.ToArray();
        public string[] UserAgents => _userAgents.ToArray();

        public Site(Func<string, string> linkFor, bool absoluteLinks = true)
        {
            Url = $"http://localhost:{FreePort()}";
            _listener.Prefixes.Add($"{Url}/");
            _listener.Start();
            Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try { context = await _listener.GetContextAsync(); }
                    catch (Exception) { return; }
                    var path = context.Request.RawUrl!;
                    _requested.Enqueue(path);
                    _userAgents.Enqueue(context.Request.UserAgent ?? "");
                    var link = linkFor(path);
                    var body = link == null ? "end" : $"<a href=\"{(absoluteLinks ? Url : "")}{link}\">next</a>";
                    var page = Encoding.UTF8.GetBytes($"<html><body>{body}</body></html>");
                    context.Response.ContentType = "text/html";
                    await context.Response.OutputStream.WriteAsync(page);
                    context.Response.Close();
                }
            });
        }

        public void Dispose() => _listener.Close();

        private static int FreePort()
        {
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            return port;
        }
    }
}
