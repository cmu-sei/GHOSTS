using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ghosts.Pandora.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ghosts.Pandora.Tests;

public class LoremGenerationTests
{
    private readonly DataFormatGenerationService _service = new(NullLogger<DataFormatGenerationService>.Instance);

    [Fact]
    public void Script_UsesDistinctIdentifiersAndAQuotedStringLiteral()
    {
        var script = _service.GenerateScript();
        var variable = Regex.Match(script, @"var (\w+) = (.+);");
        var function = Regex.Match(script, @"function (\w+)\(\)");

        Assert.True(variable.Success);
        Assert.True(function.Success);
        Assert.NotEqual(variable.Groups[1].Value, function.Groups[1].Value);
        using var literal = JsonDocument.Parse(variable.Groups[2].Value);
        Assert.False(string.IsNullOrWhiteSpace(literal.RootElement.GetString()));
        Assert.Contains($"console.log({variable.Groups[1].Value});", script);
        Assert.Contains($"{function.Groups[1].Value}();", script);
    }

    [Fact]
    public void Stylesheets_UseVariedValidSelectorNames()
    {
        var selectors = Enumerable.Range(0, 100).Select(_ => _service.GenerateStylesheet())
            .Select(css => Regex.Matches(css, @"(?m)^[.#]([a-z]+) \{")
                .Select(m => m.Groups[1].Value).ToArray()).ToArray();

        Assert.All(selectors, names => Assert.Equal(2, names.Length));
        Assert.True(selectors.Select(names => names[0]).Distinct().Count() > 10);
        Assert.True(selectors.Select(names => names[1]).Distinct().Count() > 10);
    }

    [Fact]
    public void IsoLabels_VaryAndPreserveTheAsciiFieldUnderTurkishCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var service = new BinaryGenerationService(NullLogger<BinaryGenerationService>.Instance);
            var labels = Enumerable.Range(0, 30).Select(_ =>
            {
                var iso = service.GenerateIso();
                Assert.Equal("CD001", Encoding.ASCII.GetString(iso, 32769, 5));
                var label = Encoding.ASCII.GetString(iso, 32808, 32);
                Assert.Matches(@"^[A-Z]+ +$", label);
                Assert.All(iso[32840..32848], value => Assert.Equal((byte)0, value));
                return label;
            }).ToArray();
            Assert.True(labels.Distinct().Count() > 5);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
