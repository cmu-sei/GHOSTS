// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Client.Universal.Infrastructure;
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

        BaseBrowserHandler.KillProcessTree(parent.Id);

        Assert.True(parent.WaitForExit(5000));
        Assert.True(child.WaitForExit(5000));
    }

    [Fact]
    public void KillProcessTree_ToleratesNoProcessAndOneThatExited()
    {
        using var exited = Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("cmd", "/c exit") : new ProcessStartInfo("true"));
        exited!.WaitForExit();

        BaseBrowserHandler.KillProcessTree(null);
        BaseBrowserHandler.KillProcessTree(exited.Id);
    }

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
