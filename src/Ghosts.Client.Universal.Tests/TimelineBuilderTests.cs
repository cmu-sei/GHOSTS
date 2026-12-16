using System.IO;
using Ghosts.Domain.Code;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

public class TimelineBuilderTests
{
    [Fact]
    public void GetTimeline_KeepsJsonIndentedWhenItAddsAnId()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
        try
        {
            File.WriteAllText(path, "{\n  \"Status\": \"Run\",\n  \"TimeLineHandlers\": []\n}");

            var timeline = TimelineBuilder.GetTimeline(path);

            Assert.NotNull(timeline);
            Assert.Contains("\n  \"Id\": \"" + timeline.Id + "\"", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
