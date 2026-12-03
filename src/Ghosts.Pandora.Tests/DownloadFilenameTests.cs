using System.Text.RegularExpressions;
using Ghosts.Pandora.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ghosts.Pandora.Tests;

public class DownloadFilenameTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".pdf")]
    [InlineData(".docx")]
    [InlineData(".xlsx")]
    [InlineData(".csv")]
    [InlineData(".json")]
    [InlineData(".txt")]
    [InlineData(".html")]
    public void Names_UseVariedLoremWordsAndKeepTheExtension(string extension)
    {
        var names = Enumerable.Range(0, 100).Select(_ => ContentGenerationHelper.GenerateRandomName(extension)).ToList();

        Assert.All(names, name =>
        {
            Assert.Matches(@"^[a-z]+_[a-z]+" + Regex.Escape(extension) + "$", name);
        });
        Assert.True(names.Distinct().Count() > 20);
    }

    [Fact]
    public void Html_DownloadLinksUseVariedLoremWordsAndKeepTheirPatterns()
    {
        var service = new DataFormatGenerationService(NullLogger<DataFormatGenerationService>.Instance);
        var links = Enumerable.Range(0, 100)
            .SelectMany(_ => Regex.Matches(service.GenerateHtml(), "href=\"(/[^\"]+\\.(?:pdf|xlsx|docx|json))\""))
            .Select(m => m.Groups[1].Value).ToList();

        foreach (var (extension, pattern) in new[]
        {
            (".pdf", @"^[a-z]+(?:-report)?\.pdf$"),
            (".xlsx", @"^[a-z]+-data\.xlsx$"),
            (".docx", @"^[a-z]+-document\.docx$"),
            (".json", @"^[a-z]+\.json$")
        })
        {
            var downloads = links.Where(p => p.EndsWith(extension) && p != "/api/data.json").ToList();
            Assert.True(downloads.Distinct().Count() > 10);
            Assert.All(downloads, path => Assert.Matches(pattern, Path.GetFileName(path)));
        }
    }
}
