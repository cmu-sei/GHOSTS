// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using Ghosts.Client.Universal.Handlers;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class PrintHandlerTests
{
    // The print verb only takes effect through the Windows shell
    [Fact]
    public void PrintStartInfo_UsesThePrintVerbThroughTheShellOnWindows()
    {
        var info = Print.PrintStartInfo("report.txt");

        Assert.Equal("print", info.Verb);
        Assert.Equal("report.txt", info.FileName);
        Assert.Equal(OperatingSystem.IsWindows(), info.UseShellExecute);
    }
}
