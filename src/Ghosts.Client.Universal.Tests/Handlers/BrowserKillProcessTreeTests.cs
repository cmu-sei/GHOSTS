// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Domain;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class BrowserKillProcessTreeTests
{
    [Fact]
    public void KillProcessTree_KillsTheProcessAndItsChildren()
    {
        // stands in for a browser left running after Driver.Quit() failed: a parent with a child process
        using var parent = Process.Start(OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd", "/c ping -n 60 127.0.0.1")
            : new ProcessStartInfo("sh", "-c \"sleep 60; true\""));
        var child = ChildOf(parent!.Id);

        BaseBrowserHandler.KillProcessTree(parent.Id, BaseBrowserHandler.GetProcessStartTime(parent.Id));

        Assert.True(parent.WaitForExit(5000));
        Assert.True(child.WaitForExit(5000));
    }

    [Fact]
    public void KillProcessTree_ToleratesNoProcessAndOneThatExited()
    {
        // stands in for a browser that Driver.Quit() closed: identified while running, gone by cleanup
        using var exited = StartLongRunning();
        var started = BaseBrowserHandler.GetProcessStartTime(exited.Id);
        Assert.NotNull(started);
        exited.Kill(true);
        exited.WaitForExit();

        Assert.Null(BaseBrowserHandler.GetProcessStartTime(null));
        Assert.Null(BaseBrowserHandler.GetProcessStartTime(exited.Id));
        BaseBrowserHandler.KillProcessTree(null, null);
        BaseBrowserHandler.KillProcessTree(exited.Id, started);
    }

    [Fact]
    public void KillBrowserProcess_KillsTheProcessIdentifiedWhenItsIdWasSet()
    {
        using var browserProcess = StartLongRunning();
        try
        {
            var browser = new TestBrowser(new Timeline(), new TimelineHandler(), CancellationToken.None) { ProcessId = browserProcess.Id };

            browser.KillBrowserProcess();

            Assert.True(browserProcess.WaitForExit(5000));
            Assert.Null(browser.ProcessId);
        }
        finally
        {
            browserProcess.Kill(true);
        }
    }

    [Fact]
    public void KillProcessTree_LeavesAProcessThatReusedTheId()
    {
        // stands in for an unrelated process given the browser's id after the browser exited: same id, different start time
        using var unrelated = StartLongRunning();
        try
        {
            var browserStarted = BaseBrowserHandler.GetProcessStartTime(unrelated.Id)!.Value.AddMinutes(-5);

            BaseBrowserHandler.KillProcessTree(unrelated.Id, browserStarted);
            BaseBrowserHandler.KillProcessTree(unrelated.Id, null); //identity never captured

            Assert.False(unrelated.WaitForExit(500));
        }
        finally
        {
            unrelated.Kill(true);
        }
    }

    private class TestBrowser(Timeline timeline, TimelineHandler handler, CancellationToken token)
        : BaseBrowserHandler(timeline, handler, token)
    {
        protected override Task RunOnce() => Task.CompletedTask;
    }

    private static Process StartLongRunning() => Process.Start(OperatingSystem.IsWindows()
        ? new ProcessStartInfo("cmd", "/c ping -n 60 127.0.0.1")
        : new ProcessStartInfo("sleep", "60"))!;

    private static Process ChildOf(int parentId)
    {
        for (var i = 0; i < 50; i++)
        {
            var childId = ProcessManager.GetChildPids(parentId).FirstOrDefault();
            if (childId != 0) return Process.GetProcessById(childId);
            Thread.Sleep(100);
        }
        throw new TimeoutException("the child process did not start");
    }
}
