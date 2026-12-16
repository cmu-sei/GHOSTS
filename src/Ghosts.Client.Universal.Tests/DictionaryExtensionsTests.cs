// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Domain;
using Ghosts.Domain.Code.Helpers;
using Newtonsoft.Json;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

public class DictionaryExtensionsTests
{
    // HandlerArgs as a timeline's JSON gives them: a JSON boolean arrives as a bool, not a string.
    [Theory]
    [InlineData("true", true)]
    [InlineData("\"true\"", true)]
    [InlineData("\"True\"", true)]
    [InlineData("false", false)]
    [InlineData("\"false\"", false)]
    [InlineData("1", false)]
    [InlineData("null", false)]
    public void ContainsKeyWithOption_MatchesTrueWrittenAsABooleanOrAString(string json, bool expected)
    {
        var handler = JsonConvert.DeserializeObject<TimelineHandler>($"{{\"HandlerArgs\": {{\"isheadless\": {json}}}}}");

        Assert.Equal(expected, handler.HandlerArgs.ContainsKeyWithOption("isheadless", "true"));
    }

    // Mqtt turns its subscription off with "enable-subscription": false.
    [Fact]
    public void ContainsKeyWithOption_MatchesFalseWrittenAsABoolean()
    {
        var handler = JsonConvert.DeserializeObject<TimelineHandler>("{\"HandlerArgs\": {\"enable-subscription\": false}}");

        Assert.True(handler.HandlerArgs.ContainsKeyWithOption("enable-subscription", "false"));
    }

    [Fact]
    public void ContainsKeyWithOption_IsFalse_WhenTheKeyIsMissing()
    {
        var handler = JsonConvert.DeserializeObject<TimelineHandler>("{\"HandlerArgs\": {}}");

        Assert.False(handler.HandlerArgs.ContainsKeyWithOption("isheadless", "true"));
    }
}
