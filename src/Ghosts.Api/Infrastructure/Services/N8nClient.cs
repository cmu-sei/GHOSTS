// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NLog;

namespace Ghosts.Api.Infrastructure.Services;

/// <summary>
/// Imports a workflow into n8n through its public API: N8N_API_URL (the workflows collection, such as
/// http://n8n:5678/api/v1/workflows) with N8N_API_KEY, as the rest of GHOSTS reaches n8n.
/// </summary>
public class N8nClient(HttpClient http)
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public string ApiUrl { get; init; } = N8nConfig.GetApiUrl();
    public string ApiKey { get; init; } = N8nConfig.GetApiKey();

    /// <summary>
    /// Creates the workflow (only its name, nodes, connections and settings, which is all n8n's API takes) and
    /// activates it, so its webhook answers. Returns its n8n id.
    /// </summary>
    public async Task<string> ImportAsync(string workflowJson, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ApiUrl) || string.IsNullOrEmpty(ApiKey))
            throw new InvalidOperationException("N8N_API_URL or N8N_API_KEY is not set, so the workflow cannot be imported into n8n.");

        var workflow = JsonNode.Parse(workflowJson)!.AsObject();
        var body = new JsonObject
        {
            ["name"] = workflow["name"]?.DeepClone(),
            ["nodes"] = workflow["nodes"]?.DeepClone(),
            ["connections"] = workflow["connections"]?.DeepClone(),
            ["settings"] = workflow["settings"]?.DeepClone() ?? new JsonObject { ["executionOrder"] = "v1" }
        };

        var created = await SendAsync(HttpMethod.Post, ApiUrl.TrimEnd('/'), body.ToJsonString(), ct);
        var id = JsonNode.Parse(created)?["id"]?.ToString()
                 ?? throw new HttpRequestException("n8n created the workflow but did not say its id.");

        // The scheduler activates an inactive workflow when it fires it, so a failed activation here is not fatal.
        try
        {
            await SendAsync(HttpMethod.Post, $"{ApiUrl.TrimEnd('/')}/{id}/activate", null, ct);
        }
        catch (HttpRequestException ex)
        {
            _log.Warn($"Imported workflow {id} into n8n but could not activate it: {ex.Message}");
        }
        return id;
    }

    private async Task<string> SendAsync(HttpMethod method, string url, string json, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-N8N-API-KEY", ApiKey);
        request.Headers.Add("accept", "application/json");
        if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"n8n answered {(int)response.StatusCode} to {method} {url}: {text}");
        return text;
    }
}
