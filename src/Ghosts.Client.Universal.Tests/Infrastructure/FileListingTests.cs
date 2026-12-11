// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using Ghosts.Client.Infrastructure;
using Ghosts.Domain;
using Ghosts.Domain.Code;
using Xunit;

namespace Ghosts.Client.Universal.Tests.Infrastructure;

[Collection("File listing")]
public class FileListingTests : IDisposable
{
    private static readonly string Listing = ApplicationDetails.InstanceFiles.FilesCreated;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ghosts-tests-{Guid.NewGuid():N}");
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public FileListingTests()
    {
        Directory.CreateDirectory(ApplicationDetails.InstanceFiles.Path);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        Directory.Delete(_root, true);
    }

    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private string NewFile(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, name);
        return path;
    }

    [Fact]
    public void Add_WhenListingMissing_RecordsEntry()
    {
        File.Delete(Listing);
        var path = NewFile("new.docx");

        FileListing.Add(path, HandlerType.Word, Timeout());

        Assert.Contains(File.ReadAllLines(Listing), l => l.EndsWith($"|{HandlerType.Word}|{path}"));
    }

    [Fact]
    public void GetFileCount_ReadsEntriesWrittenUnderAnotherCulture()
    {
        CultureInfo.CurrentCulture = new CultureInfo("en-US");
        var before = FileListing.GetFileCount(HandlerType.PowerPoint, 1);

        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        FileListing.Add(NewFile("deck.pptx"), HandlerType.PowerPoint, Timeout());

        CultureInfo.CurrentCulture = new CultureInfo("en-US");
        Assert.Equal(before + 1, FileListing.GetFileCount(HandlerType.PowerPoint, 1));
    }

    [Fact]
    public void FlushList_DeletesExpiredFiles_AndKeepsRecentOnes()
    {
        var expired = NewFile("expired.xlsx");
        var legacy = NewFile("legacy.xlsx");
        var recent = NewFile("recent.xlsx");
        var unparseable = $"not-a-date|{HandlerType.Excel}|{Path.Combine(_root, "missing.xlsx")}";
        var old = DateTime.UtcNow.AddHours(-48);

        FileListing.Add(recent, HandlerType.Excel, Timeout());
        File.AppendAllLines(Listing, [
            unparseable,
            $"{old.ToString("o", CultureInfo.InvariantCulture)}|{HandlerType.Excel}|{expired}",
            $"{old}|{HandlerType.Excel}|{legacy}"
        ]);

        // Program is internal to the client
        var property = typeof(FileListing).Assembly.GetType("Ghosts.Client.Universal.Program")!
            .GetProperty("Configuration", BindingFlags.NonPublic | BindingFlags.Static)!;
        var configuration = property.GetValue(null);
        property.SetValue(null, new ClientConfiguration { OfficeDocsMaxAgeInHours = 24 });
        try
        {
            FileListing.FlushList();
        }
        finally
        {
            property.SetValue(null, configuration);
        }

        Assert.False(File.Exists(expired));
        Assert.False(File.Exists(legacy));
        Assert.True(File.Exists(recent));

        var lines = File.ReadAllLines(Listing);
        Assert.DoesNotContain(lines, l => l.EndsWith(expired) || l.EndsWith(legacy) || l == unparseable);
        Assert.Contains(lines, l => l.EndsWith(recent));
    }
}

[CollectionDefinition("File listing", DisableParallelization = true)]
public class FileListingCollection { }
