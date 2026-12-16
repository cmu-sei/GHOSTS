// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Client.Universal.Infrastructure;
using Ghosts.Domain;
using Ghosts.Domain.Code.Helpers;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Infrastructure;

public class OfficeHelpersTests
{
    // max -1: any document count is over it; max 1000000: no test machine has that many documents
    [Theory]
    [InlineData("{\"HandlerType\": \"Word\", \"HandlerArgs\": {\"workingset\": {\"max\": -1, \"max-age-in-hours\": 72}}}", true)]
    [InlineData("{\"HandlerType\": \"Word\", \"HandlerArgs\": {\"workingset\": {\"max\": 1000000, \"max-age-in-hours\": 72}}}", false)]
    [InlineData("HandlerType: Word\nHandlerArgs:\n  workingset:\n    max: -1\n    max-age-in-hours: 72\n", true)]
    [InlineData("HandlerType: Word\nHandlerArgs:\n  workingset:\n    max: 1000000\n    max-age-in-hours: 72\n", false)]
    public void ShouldOpenExisting_ReadsWorkingsetFromJsonAndYaml(string timelineHandler, bool expected)
    {
        var (handler, _) = ConfigManager.DeserializeConfig<TimelineHandler>(timelineHandler);

        Assert.Equal(expected, OfficeHelpers.ShouldOpenExisting(handler));
    }
}
