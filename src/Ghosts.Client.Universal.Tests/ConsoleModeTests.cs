using System;
using System.Runtime.InteropServices;
using System.Reflection;
using Ghosts.Client.Universal.Comms;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

public class ConsoleModeTests
{
    private static readonly Action DisableQuickEdit = typeof(Updates).Assembly
        .GetType("Ghosts.Client.Universal.Program")!
        .GetMethod("DisableQuickEdit", BindingFlags.NonPublic | BindingFlags.Static)!
        .CreateDelegate<Action>();
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int handle);
    [DllImport("kernel32.dll")]
    private static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll")]
    private static extern bool SetConsoleMode(IntPtr handle, uint mode);

    [Fact]
    public void DisableQuickEdit_PreservesOtherConsoleFlags_AndToleratesNoConsole()
    {
        if (!OperatingSystem.IsWindows() || !GetConsoleMode(GetStdHandle(-10), out var original))
        {
            DisableQuickEdit();
            return;
        }

        var handle = GetStdHandle(-10);
        try
        {
            Assert.True(SetConsoleMode(handle, original | 0x00c0));
            DisableQuickEdit();
            Assert.True(GetConsoleMode(handle, out var actual));
            Assert.Equal((original & ~0x0040u) | 0x0080u, actual);
        }
        finally
        {
            SetConsoleMode(handle, original);
        }
    }
}
