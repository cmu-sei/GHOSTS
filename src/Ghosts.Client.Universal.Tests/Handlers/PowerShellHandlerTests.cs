// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.IO;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

[Collection("TIMELINE log")] // runs alone: it changes PATH, as the fake-CLI tests in this collection do
public class PowerShellHandlerTests
{
    // On Linux and macOS the handler starts pwsh, which reads the command from standard input.
    // A stand-in pwsh that echoes its input shows which program ran.
    [Fact]
    public void ProcessCommand_StartsPwsh_OnLinux()
    {
        if (!OperatingSystem.IsLinux()) return; //puts a stand-in pwsh first on PATH
        var folder = Directory.CreateTempSubdirectory().FullName;
        var pwsh = Path.Combine(folder, "pwsh");
        File.WriteAllText(pwsh, "#!/bin/sh\ncat\n");
        File.SetUnixFileMode(pwsh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{folder}{Path.PathSeparator}{path}");
        try
        {
            var output = PowerShell.ProcessCommand("Get-Date", CancellationToken.None, out var processId);

            Assert.Equal("Get-Date", output.Trim());
            Assert.NotNull(processId);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            Directory.Delete(folder, true);
        }
    }
}
