using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Ghosts.Domain.Code;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

public class UserAgentManagerTests
{
    [Fact]
    public void GetEntries_IgnoresBlankLines()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "\r\n \nGHOSTS-Strict-UA/1.0\r\n\r\n");
            var entries = (IEnumerable<string>)typeof(UserAgentManager)
                .GetMethod("GetEntries", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { path })!;

            Assert.Equal(new[] { "GHOSTS-Strict-UA/1.0" }, entries);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("edge")]
    [InlineData("firefox")]
    public void GetBrowserSpecific_ReadsTheCorrespondingBrowserList(string browser)
    {
        var expected = File.ReadAllLines(Path.Combine(ApplicationDetails.UserAgents.Path, browser + ".txt"));

        var actual = UserAgentManager.GetBrowserSpecific(browser);
        Assert.False(string.IsNullOrWhiteSpace(actual));
        Assert.Contains(actual, expected);
    }
}
