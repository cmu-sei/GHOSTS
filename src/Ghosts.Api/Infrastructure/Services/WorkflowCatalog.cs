// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Ghosts.Api.Infrastructure.Services;

/// <summary>
/// What each shipped n8n workflow handles, the inputs it takes and what it does: the "{workflow}.catalog.json" beside
/// each file in configuration/n8n-workflows, embedded in the assembly. Ref is what a timeline item's WorkflowId names
/// (the webhook path); a workflow no event starts has no ref.
/// </summary>
public class WorkflowCatalog
{
    private const string Prefix = "Ghosts.Api.WorkflowCatalog.";
    private const string Suffix = ".catalog.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<WorkflowCatalogEntry> Entries { get; } = Load();

    /// <summary>A shipped workflow's JSON by its file name, such as "GHOSTS Send Email.json"; null when there is no such file.</summary>
    public static string WorkflowJson(string workflow)
    {
        if (workflow == null) return null;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ghosts.Api.Workflows." + workflow);
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static List<WorkflowCatalogEntry> Load()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceNames()
            .Where(r => r.StartsWith(Prefix) && r.EndsWith(Suffix))
            .Order()
            .Select(r =>
            {
                using var stream = assembly.GetManifestResourceStream(r)!;
                var entry = JsonSerializer.Deserialize<WorkflowCatalogEntry>(stream, Options)!;
                return entry with { Workflow = r[Prefix.Length..^Suffix.Length] + ".json" };
            })
            .ToList();
    }
}

/// <summary>One workflow's catalog entry. Workflow is its file in configuration/n8n-workflows; null for a workflow a person approved from a draft.</summary>
public record WorkflowCatalogEntry(
    string Workflow,
    string Ref,
    string Name,
    List<WorkflowHandle> Handles,
    List<WorkflowInput> Inputs,
    string Description);

/// <summary>An event the workflow carries out: its channel (email, chat, social...; none for background activity) and action.</summary>
public record WorkflowHandle(string Channel, string Action);

/// <summary>An input the workflow reads: from the POST body, or executionId from the query string.</summary>
public record WorkflowInput(string Name, bool Required, string Description);
