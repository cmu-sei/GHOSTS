// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ghosts.Api.Infrastructure.Chronicle;

// GHOSTS's own reading of Chronicle spec 0.4: only the parts it reads and writes. Ranger's Chronicle library can't be
// referenced (GHOSTS's image build sees only this repo), so these mirror its JSON, not its types.

/// <summary>Chronicle:Url and Chronicle:ApiKey. With no Url the link is off.</summary>
public class ChronicleOptions
{
    public const string Section = "Chronicle";

    /// <summary>The Chronicle API's address, such as http://localhost:5285. Empty turns the link off.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>An API key from Chronicle's Authorization:ApiKeys, sent as a bearer token. Its name is the author of what GHOSTS publishes.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public bool Enabled => !string.IsNullOrWhiteSpace(Url);
}

/// <summary>Chronicle's JSON: camelCase, enumerations as camelCase strings, nulls left out.</summary>
public static class ChronicleWire
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>The app GHOSTS publishes as.</summary>
    public const string App = "ghosts";

    /// <summary>
    /// The audience GHOSTS reads as: designer, which sees everything. Mission Control marks some scenario types' events
    /// designer-only (an individual lab's), and GHOSTS must see an event to carry it out. Its key's Integration role gives
    /// it that rung, which publishing assignments into the As Built takes anyway.
    /// </summary>
    public const string Audience = "designer";
}

/// <summary>One record, as the list and the stream of records send it.</summary>
public record ChronicleSummary(string Id, string Name, string Role = "scenario", List<string> SeededFrom = null, bool Archived = false)
{
    public bool IsExecution => Role == "execution";

    /// <summary>An execution's scenario record; null for a scenario.</summary>
    public string ScenarioId => IsExecution ? SeededFrom?.FirstOrDefault() : null;
}

/// <summary>Who made a change.</summary>
public record ChronicleAuthor(string App, string Actor = null, string Via = "app");

/// <summary>One change to a record. The item is kept as JSON: GHOSTS reads only the kinds it cares about.</summary>
public record ChronicleEntry(
    Guid Id,
    string ChronicleId,
    long? Sequence,
    DateTimeOffset RecordedAt,
    string Part,
    string Kind,
    string Op,
    string ItemId,
    JsonElement? Item = null,
    Guid? Revises = null,
    ChronicleAuthor Author = null,
    string Reason = null);

/// <summary>A whole record, as an audience sees it.</summary>
public record ChronicleRecordView(
    string Id,
    string Name,
    string Role = "scenario",
    string Description = null,
    List<string> SeededFrom = null,
    List<JsonElement> World = null,
    List<JsonElement> Intent = null,
    List<JsonElement> AsBuilt = null,
    List<JsonElement> AsRun = null,
    List<ChronicleEntry> History = null)
{
    public bool IsExecution => Role == "execution";

    /// <summary>The last entry this view holds.</summary>
    public long LastSequence => History?.Max(e => e.Sequence) ?? 0;

    public List<PlannedEventItem> PlannedEvents => Of<PlannedEventItem>(Intent, "plannedEvent");
    public List<AssignmentItem> Assignments => Of<AssignmentItem>(AsBuilt, "assignment");
    /// <summary>The scenario's people, the same in every execution of it.</summary>
    public List<PersonaItem> Personas => Of<PersonaItem>(World, "persona");

    /// <summary>
    /// The scenario's personas and the members GHOSTS made up for this execution's pools (As Built): everyone an event
    /// of this record can be from or to. The model is told of <see cref="Personas"/> only, which every execution has.
    /// </summary>
    public List<PersonaItem> Cast => Personas.Concat(Of<PersonaItem>(AsBuilt, "persona")).ToList();
    public List<PersonaPoolItem> PersonaPools => Of<PersonaPoolItem>(World, "personaPool");
    public List<OrganizationItem> Organizations => Readable<OrganizationItem>(World, "organization");
    public List<ServiceItem> Services => Readable<ServiceItem>(World, "service");
    public List<RealizationItem> Realizations => Readable<RealizationItem>(AsBuilt, "realization");
    public List<MilestoneItem> Milestones => Of<MilestoneItem>(AsRun, "milestone");

    /// <summary>The planned events GHOSTS carries out: those with a confirmed assignment by ghosts.</summary>
    public Dictionary<string, AssignmentItem> OursToCarryOut =>
        Assignments.Where(a => a.By == ChronicleWire.App && a.State == "confirmed" && a.Of != null)
            .GroupBy(a => a.Of).ToDictionary(g => g.Key, g => g.First());

    public static List<T> Of<T>(List<JsonElement> part, string kind) =>
        (part ?? []).Where(i => KindOf(i) == kind).Select(i => i.Deserialize<T>(ChronicleWire.Options)).ToList();

    /// <summary>
    /// The items of a kind GHOSTS reads only to fill in who an NPC is and where it sits. Other apps write them, so one
    /// that is not in the shape GHOSTS expects is passed over, not allowed to make the whole record unreadable.
    /// </summary>
    private static List<T> Readable<T>(List<JsonElement> part, string kind) where T : class =>
        (part ?? []).Where(i => KindOf(i) == kind).Select(i =>
        {
            try
            {
                return i.Deserialize<T>(ChronicleWire.Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }).Where(i => i != null).ToList();

    public static string KindOf(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty("kind", out var k) ? k.GetString() : null;
}

/// <summary>A planned event: a row of the timeline.</summary>
public record PlannedEventItem(
    string Id,
    string Title,
    string Phase = null,
    [property: JsonConverter(typeof(OffsetConverter))] TimeSpan? Offset = null,
    PlannedInject Inject = null,
    string ExpectedResponse = null,
    JsonElement? Cyber = null,
    JsonElement? Influence = null,
    List<string> After = null,
    string Condition = null)
{
    /// <summary>
    /// Why GHOSTS, which schedules by offset only, leaves it unscheduled, in words for a person; null when it has a
    /// time GHOSTS can keep. With no offset it would happen at the start, before whatever it waits on; one before the
    /// start, or that can't be read, is refused.
    /// </summary>
    public string Unscheduled => Offset == null ? ChronicleMatching.NoTime : Offset < TimeSpan.Zero ? ChronicleMatching.BadTime : null;

    /// <summary>When GHOSTS carries it out: the whole minute at or before its offset, as "T+5m". Null when it is unscheduled.</summary>
    public string Time => Offset is { } offset && offset >= TimeSpan.Zero ? $"T+{(long)offset.TotalMinutes}m" : null;
}

/// <summary>
/// A planned event's offset: a TimeSpan as Chronicle writes one, such as 01:40:00 or 1.02:00:00. Anything else reads as
/// a time before the start, which is refused, so one unreadable offset neither stops the record being read nor is
/// taken for the start. .NET reads more than Chronicle writes ("00:00:." is zero to it), so the offset must also be
/// in the form Chronicle's schema gives.
/// </summary>
public partial class OffsetConverter : JsonConverter<TimeSpan>
{
    [GeneratedRegex(@"^([0-9]+\.)?[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?\z")]
    private static partial Regex Form();

    public override TimeSpan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } text && Form().IsMatch(text)
            && TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out var offset))
            return offset;
        reader.Skip();
        return TimeSpan.MinValue;
    }

    public override void Write(Utf8JsonWriter writer, TimeSpan value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("c", CultureInfo.InvariantCulture));
}

/// <summary>A planned event's message for people.</summary>
public record PlannedInject(string Channel, string From = null, List<string> To = null, string Content = null);

/// <summary>An app's statement that it will carry out a planned event.</summary>
public record AssignmentItem(string Id, string Of, string By, string How = null, string Reference = null, string State = null);

/// <summary>Start, pause, resume or end.</summary>
public record MilestoneItem(string Id, string Type, DateTimeOffset At, string Note = null);

/// <summary>A person of the scenario: who they are, who they work for, and their account on each service.</summary>
public record PersonaItem(string Id, string Name, string Role = null, string PoolId = null, string OrganizationId = null,
    string Description = null, [property: JsonPropertyName("accounts")] JsonElement? AccountsJson = null, string Origin = null)
{
    /// <summary>The accounts that name a service and a username; anything else in the list is passed over, so it never stops the persona being read.</summary>
    [JsonIgnore]
    public List<PersonaAccount> Accounts => AccountsJson is { ValueKind: JsonValueKind.Array } list
        ? list.EnumerateArray()
            .Select(a => new PersonaAccount(ChronicleMatching.Text(a, "serviceId"), ChronicleMatching.Text(a, "username")))
            .Where(a => a.Username != null).ToList()
        : [];
}

/// <summary>A persona's account on one service; the username may be a whole address.</summary>
public record PersonaAccount(string ServiceId, string Username);

/// <summary>Many people described once. GHOSTS makes up the members its personas don't already fill.</summary>
public record PersonaPoolItem(string Id, string Name, string Role = null, int Count = 0, string OrganizationId = null, string Description = null);

public record OrganizationItem(string Id, string Name);

/// <summary>What a World host became on the range: the builder's identifiers for it (hostname, roles, pool).</summary>
public record RealizationItem(string Id, string Of = null, Dictionary<string, JsonElement> Identifiers = null)
{
    /// <summary>An identifier that is text; null when the realization has none of that name, or it is something else.</summary>
    public string Identifier(string name) =>
        Identifiers != null && Identifiers.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public record ServiceItem(string Id, string Name = null, string ServiceType = null, string Address = null);
