// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Collections.Generic;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using OpenQA.Selenium.Chromium;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class BrowserBlockSettingsTests
{
    [Fact]
    public void ChromeGetOptions_BlockImagesAndScripts_BlocksThemInTheProfile()
    {
        AssertBlocksImagesAndScripts(BrowserChrome.GetOptions(BlockingHandler()), "goog:chromeOptions");
    }

    [Fact]
    public void EdgeGetOptions_BlockImagesAndScripts_BlocksThemInTheProfile()
    {
        AssertBlocksImagesAndScripts(BrowserEdge.GetOptions(BlockingHandler()), "ms:edgeOptions");
    }

    private static TimelineHandler BlockingHandler() => new()
    {
        HandlerType = HandlerType.BrowserChrome,
        HandlerArgs = new Dictionary<string, object> { ["blockimages"] = "true", ["blockscripts"] = "true" }
    };

    // Chromium reads content settings from the profile's preferences ("prefs"), not from Local State, and 2 means block
    private static void AssertBlocksImagesAndScripts(ChromiumOptions options, string capability)
    {
        var settings = (Dictionary<string, object>)options.ToCapabilities().GetCapability(capability);
        var prefs = (Dictionary<string, object>)settings["prefs"];

        Assert.Equal(2, prefs["profile.managed_default_content_settings.images"]);
        Assert.Equal(2, prefs["profile.managed_default_content_settings.javascript"]);
    }
}
