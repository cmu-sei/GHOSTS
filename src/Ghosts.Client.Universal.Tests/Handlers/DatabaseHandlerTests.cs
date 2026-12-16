// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using Ghosts.Client.Universal.Handlers;
using Ghosts.Domain;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class DatabaseHandlerTests
{
    [Fact]
    public void Run_QueryProbability_UsesItsOwnValue()
    {
        var db = RunWith(new Dictionary<string, object> { ["delete-probability"] = "10", ["query-probability"] = "40" });

        Assert.Equal(40, db._queryProbability);
        Assert.Equal(10, db._deleteProbability);
    }

    [Fact]
    public void Run_QueryProbability_WithoutDeleteProbability_UsesItsOwnValue()
    {
        var db = RunWith(new Dictionary<string, object> { ["query-probability"] = "40" });

        Assert.Equal(40, db._queryProbability);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("101")]
    public void Run_OutOfRangeProbabilities_FallBackToTheirDefaults(string value)
    {
        var db = RunWith(new Dictionary<string, object>
        {
            ["insert-probability"] = value, ["delete-probability"] = value, ["query-probability"] = value
        });

        Assert.Equal(30, db._insertProbability);
        Assert.Equal(20, db._deleteProbability);
        Assert.Equal(50, db._queryProbability);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Run_BoundaryProbabilities_AreKept(int value)
    {
        var db = RunWith(new Dictionary<string, object>
        {
            ["insert-probability"] = value, ["delete-probability"] = value, ["query-probability"] = value
        });

        Assert.Equal(value, db._insertProbability);
        Assert.Equal(value, db._deleteProbability);
        Assert.Equal(value, db._queryProbability);
    }

    /// <summary>Runs once with valid, empty targets and no events: the HandlerArgs are read and no connection is opened.</summary>
    private static Database RunWith(Dictionary<string, object> handlerArgs)
    {
        handlerArgs["DatabaseTargets"] = "{\"Version\":\"1.0\",\"Data\":{}}";
        var handler = new TimelineHandler
        {
            HandlerType = HandlerType.Database,
            Loop = false,
            HandlerArgs = handlerArgs,
            TimeLineEvents = new List<TimelineEvent>()
        };
        var db = new Database(new Timeline { Id = Guid.NewGuid(), Status = Timeline.TimelineStatus.Run }, handler, CancellationToken.None);
        db.Run();
        return db;
    }
}
