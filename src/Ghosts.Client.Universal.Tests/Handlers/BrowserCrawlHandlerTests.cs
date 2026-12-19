// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Client.Universal.TimelineManager;
using Ghosts.Domain;
using Moq;
using OpenQA.Selenium;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class BrowserCrawlHandlerTests
{
    private static Timeline CreateTimeline()
    {
        return new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run };
    }

    private static TimelineHandler CreateHandler(HandlerType browserType = HandlerType.BrowserChrome, Dictionary<string, object> handlerArgs = null)
    {
        return new TimelineHandler
        {
            HandlerType = browserType,
            Loop = false,
            HandlerArgs = handlerArgs ?? new Dictionary<string, object>
            {
                ["stickiness"] = "10",
                ["stickiness-depth-min"] = "1",
                ["stickiness-depth-max"] = "3",
                ["crawl-site-depth"] = "2",
                ["crawl-proxy-local-url"] = ""
            },
            TimeLineEvents = new List<TimelineEvent>
            {
                new() { Command = "crawl", CommandArgs = new List<object> { "http://example.com" }, DelayAfter = 0, DelayBefore = 0 }
            }
        };
    }

    [Fact]
    public void BrowserCrawl_CanBeConstructed_WithValidTimelineAndHandler()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var crawlHandler = new BrowserCrawl(timeline, handler, cts.Token);

        Assert.NotNull(crawlHandler);
    }

    [Fact]
    public void BrowserCrawl_CanBeConstructed_WithNoHandlerArgs()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler(handlerArgs: new Dictionary<string, object>());
        var cts = new CancellationTokenSource();

        var crawlHandler = new BrowserCrawl(timeline, handler, cts.Token);
        Assert.NotNull(crawlHandler);
    }

    [Fact]
    public void BrowserCrawl_RunOnce_IteratesEventsAndHandlesErrors()
    {
        // RunOnce iterates timeline events and calls Crawl for each.
        // Without a real browser driver, Crawl will throw, which RunOnce catches gracefully.
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var crawlHandler = new BrowserCrawl(timeline, handler, cts.Token);

        // Should not throw NotImplementedException; errors from missing driver are caught internally
        var exception = Record.Exception(() => crawlHandler.Run());
        Assert.Null(exception);
    }

    [Fact]
    public void BrowserCrawl_HandlerArgs_Stickiness_ParsesCorrectly()
    {
        var args = new Dictionary<string, object>
        {
            ["stickiness"] = "50",
            ["crawl-site-depth"] = "5"
        };
        var handler = CreateHandler(handlerArgs: args);

        Assert.Equal("50", handler.HandlerArgs["stickiness"].ToString());
        Assert.Equal("5", handler.HandlerArgs["crawl-site-depth"].ToString());
    }

    [Fact]
    public void BrowserCrawl_HandlerArgs_DefaultStickiness_IsValid()
    {
        var handler = CreateHandler();

        Assert.True(handler.HandlerArgs.ContainsKey("stickiness"));
        Assert.True(int.TryParse(handler.HandlerArgs["stickiness"].ToString(), out var stickiness));
        Assert.True(stickiness >= 0);
    }

    [Fact]
    public void BrowserCrawl_CrawlMethod_Exists()
    {
        // Verify the internal Crawl method exists for browser handlers to invoke
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var crawlHandler = new BrowserCrawl(timeline, handler, cts.Token);

        var crawlMethod = typeof(BrowserCrawl).GetMethod("Crawl",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(crawlMethod);
    }

    [Fact]
    public void BrowserCrawl_SupportsChrome_AndFirefox()
    {
        // BrowserCrawl's Crawl method switches on HandlerType for driver selection
        var timelineCh = CreateTimeline();
        var handlerCh = CreateHandler(HandlerType.BrowserChrome);
        var cts = new CancellationTokenSource();

        var crawlChrome = new BrowserCrawl(timelineCh, handlerCh, cts.Token);
        Assert.NotNull(crawlChrome);

        var handlerFf = CreateHandler(HandlerType.BrowserFirefox);
        var crawlFirefox = new BrowserCrawl(timelineCh, handlerFf, cts.Token);
        Assert.NotNull(crawlFirefox);
    }

    [Fact]
    public void BrowserCrawl_Driver_InitiallyNull()
    {
        var timeline = CreateTimeline();
        var handler = CreateHandler();
        var cts = new CancellationTokenSource();

        var crawlHandler = new BrowserCrawl(timeline, handler, cts.Token);

        Assert.Null(crawlHandler.Driver);
        Assert.Null(crawlHandler.Js);
    }

    private sealed class CountingBrowser(Timeline timeline, TimelineHandler handler)
        : BaseBrowserHandler(timeline, handler, CancellationToken.None)
    {
        private int _running;
        public int MostAtOnce;
        public int Finished;

        protected override Task RunOnce() => Task.CompletedTask;

        // a crawl that outlasts the 5-second gap between starting two sites
        internal override void LaunchThread(TimelineHandler handler, TimelineEvent timelineEvent, string site)
        {
            var running = Interlocked.Increment(ref _running);
            lock (this) MostAtOnce = Math.Max(MostAtOnce, running);
            Thread.Sleep(TimeSpan.FromSeconds(6));
            Interlocked.Decrement(ref _running);
            Interlocked.Increment(ref Finished);
        }
    }

    [Fact]
    public void ExecuteEvents_Crawl_RunsAtMostCrawlTasksMaximumAtOnce()
    {
        var handler = CreateHandler(handlerArgs: new Dictionary<string, object> { ["crawl-tasks-maximum"] = "1" });
        handler.TimeLineEvents[0].CommandArgs = new List<object> { "http://a.example", "http://b.example" };
        var browser = new CountingBrowser(CreateTimeline(), handler);

        browser.ExecuteEvents(handler);

        Assert.Equal(1, browser.MostAtOnce);
    }

    [Fact]
    public void ExecuteEvents_Crawl_WaitsForCrawlsLeftWhenTheSitesRunOut()
    {
        var handler = CreateHandler(handlerArgs: new Dictionary<string, object> { ["crawl-tasks-maximum"] = "2" });
        var browser = new CountingBrowser(CreateTimeline(), handler);

        browser.ExecuteEvents(handler);

        Assert.Equal(1, browser.Finished);
    }

    // Edge had no case in Crawl, so its driver stayed null and the crawl died on a NullReferenceException.
    // Here no Edge can start, so the crawl must fail starting it instead.
    [Fact]
    public void Crawl_OnEdge_StartsAnEdgeDriver()
    {
        var handler = CreateHandler(HandlerType.BrowserEdge, new Dictionary<string, object> { ["executable-location"] = "/nonexistent/msedge" });
        var crawl = new BrowserCrawl(CreateTimeline(), handler, CancellationToken.None);

        var exception = Record.Exception(() => { crawl.Crawl(handler, handler.TimeLineEvents[0], "http://example.com"); });

        Assert.NotNull(exception);
        Assert.IsNotType<NullReferenceException>(exception);
    }

    // crawl-site-depth defaults to 1, so this crawl ends on the early return after the first page.
    // Command is not a browser type, so Crawl keeps the driver set here.
    [Fact]
    public void Crawl_ReturningEarly_QuitsTheDriver()
    {
        var handler = CreateHandler(HandlerType.Command, new Dictionary<string, object>());
        var driver = new Mock<IWebDriver> { DefaultValue = DefaultValue.Mock };
        var crawl = new BrowserCrawl(CreateTimeline(), handler, CancellationToken.None) { Driver = driver.Object };

        crawl.Crawl(handler, handler.TimeLineEvents[0], "http://example.com");

        driver.Verify(d => d.Quit(), Times.Once);
    }

    [Fact]
    public void Crawl_Failing_QuitsTheDriver()
    {
        var handler = CreateHandler(HandlerType.Command, new Dictionary<string, object>());
        var driver = new Mock<IWebDriver>();
        driver.Setup(d => d.CurrentWindowHandle).Throws(new WebDriverException("browser gone"));
        var crawl = new BrowserCrawl(CreateTimeline(), handler, CancellationToken.None) { Driver = driver.Object };

        var exception = Record.Exception(() => { crawl.Crawl(handler, handler.TimeLineEvents[0], "http://example.com"); });

        Assert.IsType<WebDriverException>(exception);

        driver.Verify(d => d.Quit(), Times.Once);
    }

    [Fact]
    public void Crawl_QuitFailing_KillsTheBrowser()
    {
        var handler = CreateHandler(HandlerType.Command, new Dictionary<string, object>());
        var driver = new Mock<IWebDriver> { DefaultValue = DefaultValue.Mock };
        driver.Setup(d => d.Quit()).Throws(new WebDriverException("driver connection broken"));
        // stands in for the browser the driver started
        using var browser = Process.Start(OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd", "/c ping -n 60 127.0.0.1")
            : new ProcessStartInfo("sleep", "60"));
        var crawl = new BrowserCrawl(CreateTimeline(), handler, CancellationToken.None) { Driver = driver.Object, _processId = browser!.Id };

        Record.Exception(() => { crawl.Crawl(handler, handler.TimeLineEvents[0], "http://example.com"); });

        Assert.True(browser.WaitForExit(5000));
    }
}
