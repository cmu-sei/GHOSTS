// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace Ghosts.Api.Infrastructure.Chronicle;

/// <summary>A call to Chronicle that failed: its status (0 when it didn't answer) and its problem code, such as ID_TAKEN.</summary>
public class ChronicleException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

/// <summary>
/// GHOSTS's client for the Chronicle API: the stream of records, a record's entries as server-sent events, a record as
/// GHOSTS reads it (as a designer), and publishing an entry. Every call carries Chronicle:ApiKey as a bearer token.
/// </summary>
public class ChronicleClient(HttpClient http, IOptions<ChronicleOptions> options)
{
    /// <summary>
    /// How long a stream may go without an event (Chronicle sends a heartbeat every 15 seconds) before it is taken as
    /// dead. Only the wait for the next event counts, not the time the caller takes to handle one.
    /// </summary>
    public TimeSpan StreamIdleTimeout { get; init; } = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The records GHOSTS may see, then <c>ready</c>, then each new record, as (event type, data).</summary>
    public IAsyncEnumerable<SseItem<string>> RecordsAsync(CancellationToken ct) => StreamAsync("api/chronicles/stream", ct);

    /// <summary>A record's entries after <paramref name="after"/>, then <c>ready</c>, then each new entry.</summary>
    public IAsyncEnumerable<SseItem<string>> EntriesAsync(string chronicleId, long after, CancellationToken ct) =>
        StreamAsync($"api/chronicles/{Uri.EscapeDataString(chronicleId)}/entries/stream?audience={ChronicleWire.Audience}&after={after}", ct);

    /// <summary>The record as <see cref="ChronicleWire.Audience"/> sees it.</summary>
    public async Task<ChronicleRecordView> GetRecordAsync(string chronicleId, CancellationToken ct)
    {
        var text = await SendAsync(HttpMethod.Get, $"api/chronicles/{Uri.EscapeDataString(chronicleId)}?audience={ChronicleWire.Audience}", null, ct);
        return JsonSerializer.Deserialize<ChronicleRecordView>(text, ChronicleWire.Options);
    }

    /// <summary>
    /// Publishes an entry. True when it is stored (or was stored before, by its id); false when its item id is taken
    /// already (409 ID_TAKEN), which for GHOSTS's own derived ids means it was published before.
    /// </summary>
    public async Task<bool> PublishAsync(string chronicleId, object entry, CancellationToken ct)
    {
        try
        {
            await SendAsync(HttpMethod.Post, $"api/chronicles/{Uri.EscapeDataString(chronicleId)}/entries", entry, ct);
            return true;
        }
        catch (ChronicleException e) when (e.Code == "ID_TAKEN")
        {
            return false;
        }
    }

    private Uri Address(string path) => new(new Uri(options.Value.Url.TrimEnd('/') + "/"), path);

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, Address(path));
        if (!string.IsNullOrEmpty(options.Value.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ApiKey);
        return request;
    }

    private async Task<string> SendAsync(HttpMethod method, string path, object body, CancellationToken ct)
    {
        using var request = Request(method, path);
        if (body != null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, ChronicleWire.Options), Encoding.UTF8, "application/json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CallTimeout);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ChronicleException(0, "UNREACHABLE", $"Chronicle at {options.Value.Url} did not answer: {ex.Message}");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return text;
            throw new ChronicleException((int)response.StatusCode, Code(text), $"Chronicle answered {(int)response.StatusCode} to {method} {path}: {text}");
        }
    }

    /// <summary>A problem+json body's code, such as ID_TAKEN or NOT_FOUND.</summary>
    private static string Code(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The events of one connection, until it ends. A connection quiet for longer than <see cref="StreamIdleTimeout"/> throws TimeoutException.</summary>
    private async IAsyncEnumerable<SseItem<string>> StreamAsync(string path, [EnumeratorCancellation] CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(StreamIdleTimeout);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Chronicle did not answer {path}");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new ChronicleException((int)response.StatusCode, response.StatusCode == HttpStatusCode.NotFound ? "NOT_FOUND" : null,
                    $"Chronicle answered {(int)response.StatusCode} to GET {path}");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await using var events = SseParser.Create(stream).EnumerateAsync(idle.Token).GetAsyncEnumerator(idle.Token);
            while (true)
            {
                idle.CancelAfter(StreamIdleTimeout);
                bool more;
                try
                {
                    more = await events.MoveNextAsync();
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException($"Chronicle's {path} was quiet for {StreamIdleTimeout.TotalSeconds:F0}s");
                }
                if (!more) yield break;
                // The clock stops while the caller handles the event: matching and drafting can take minutes.
                idle.CancelAfter(Timeout.InfiniteTimeSpan);
                yield return events.Current;
            }
        }
    }
}
