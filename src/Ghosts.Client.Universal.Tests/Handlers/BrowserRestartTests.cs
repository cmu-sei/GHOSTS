// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using Moq;
using OpenQA.Selenium;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class BrowserRestartTests
{
    private class TestBrowser(Timeline timeline, TimelineHandler handler, CancellationToken token)
        : BaseBrowserHandler(timeline, handler, token)
    {
        protected override Task RunOnce() => Task.CompletedTask;

        public void NewBrowser() => PrepareNewBrowser();
    }

    private static TimelineHandler CreateHandler(int actionsBeforeRestart)
    {
        return new TimelineHandler
        {
            HandlerType = HandlerType.BrowserFirefox,
            Loop = true,
            HandlerArgs = new Dictionary<string, object> { ["actions-before-restart"] = actionsBeforeRestart },
            TimeLineEvents = new List<TimelineEvent>
            {
                new() { Command = "random", CommandArgs = new List<object> { "http://example.com/" }, DelayAfter = 0, DelayBefore = 0 }
            }
        };
    }

    private static (TestBrowser browser, Mock<INavigation> navigation) CreateBrowser(TimelineHandler handler)
    {
        var navigation = new Mock<INavigation>();
        var driver = new Mock<IWebDriver>();
        driver.Setup(d => d.CurrentWindowHandle).Returns("window");
        driver.Setup(d => d.Navigate()).Returns(navigation.Object);

        var browser = new TestBrowser(new Timeline { Id = Guid.NewGuid() }, handler, CancellationToken.None) { Driver = driver.Object };
        return (browser, navigation);
    }

    // random browses until a restart is requested, so returning at all means one was
    [Fact]
    public void Random_StopsForRestart_OnceActionsExceedThreshold()
    {
        var handler = CreateHandler(2);
        var (browser, navigation) = CreateBrowser(handler);

        browser.ExecuteEvents(handler);

        navigation.Verify(n => n.GoToUrl(It.IsAny<Uri>()), Times.Exactly(3));
    }

    // A rebuilt browser starts a fresh action count rather than restarting after every action
    [Fact]
    public void PrepareNewBrowser_ResetsActionCount()
    {
        var handler = CreateHandler(2);
        var (browser, navigation) = CreateBrowser(handler);
        browser.ExecuteEvents(handler);

        browser.NewBrowser();
        browser.ExecuteEvents(handler);

        navigation.Verify(n => n.GoToUrl(It.IsAny<Uri>()), Times.Exactly(6));
    }
}
