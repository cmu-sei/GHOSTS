// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Client.Universal.Handlers;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Handlers;

public class WordHandlerTests
{
    [Fact]
    public void JitteredDelayAfter_IsDelayAfterPlusOrMinusJitter()
    {
        for (var i = 0; i < 100; i++)
        {
            Assert.InRange(Word.JitteredDelayAfter(10000, 20), 8000, 12000);
        }
    }
}
