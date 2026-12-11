// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Infrastructure;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Infrastructure;

public class OfficeHelpersShutdownTests
{
    public sealed class FakeOfficeApplication
    {
        public int QuitCalls;
        public void Quit() => QuitCalls++;
    }

    public sealed class BlockedOfficeApplication
    {
        public void Quit() => Thread.Sleep(Timeout.Infinite); // stands in for Quit() waiting on a save prompt
    }

    [Fact]
    public void Shutdown_KillsTheProcess_WhenQuitDoesNotReturn()
    {
        using var process = Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("ping", "-n 60 127.0.0.1") : new ProcessStartInfo("sleep", "60"));

        var shutdown = Task.Run(() => OfficeHelpers.Shutdown(null, new BlockedOfficeApplication(), process!.Id));

        Assert.True(shutdown.Wait(OfficeHelpers.QuitTimeout + TimeSpan.FromSeconds(10)));
        Assert.True(process.WaitForExit(5000));
    }

    [Fact]
    public void Shutdown_QuitsTheApplication()
    {
        var app = new FakeOfficeApplication();

        OfficeHelpers.Shutdown(null, app);

        Assert.Equal(1, app.QuitCalls);
    }

    [Fact]
    public void Shutdown_ToleratesNothingToCloseAndAnApplicationWithoutQuit()
    {
        // A run that failed before Office started, and an object Quit cannot be called on: no exception may escape the finally.
        OfficeHelpers.Shutdown(null, null);
        OfficeHelpers.Shutdown(new object(), new object());
    }

    [Fact]
    public void Shutdown_KillsAProcessThatDidNotQuit()
    {
        // stands in for an Office process stuck on a dialog: it ignores Quit and keeps running
        using var process = Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("ping", "-n 60 127.0.0.1") : new ProcessStartInfo("sleep", "60"));

        OfficeHelpers.Shutdown(null, null, process!.Id);

        Assert.True(process.WaitForExit(5000));
    }
}
