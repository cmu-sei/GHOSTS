// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Ghosts.Client.Universal.timelineManager;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

public class DirectoryListenerTests
{
    [Fact]
    public void DroppedTimeline_AfterGarbageCollection_IsProcessed()
    {
        Directory.CreateDirectory(ListenerManager._in);
        Directory.CreateDirectory(ListenerManager._out);
        StartListener();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var name = $"{Guid.NewGuid()}.json";
        var dropped = Path.Combine(ListenerManager._in, name);
        try
        {
            File.WriteAllText(dropped, "{\"TimeLineHandlers\":[]}");

            Assert.True(
                SpinWait.SpinUntil(() => Directory.GetFiles(ListenerManager._out, $"*{name}").Length == 1, TimeSpan.FromSeconds(10)),
                "The dropped timeline was not picked up");
        }
        finally
        {
            File.Delete(dropped);
            foreach (var file in Directory.GetFiles(ListenerManager._out, $"*{name}"))
                File.Delete(file);
        }
    }

    // Not inlined, so the test's stack frame can't keep the listener alive
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartListener() => _ = new DirectoryListener();
}
