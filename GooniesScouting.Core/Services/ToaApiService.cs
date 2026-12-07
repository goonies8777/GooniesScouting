using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;

namespace GooniesScouting.Core.Services;

/// <summary>
/// Tolerates TOA v3 JSON numeric quirks: null, numbers, numeric strings ("1"), or non-numeric labels ("Field A").
/// </summary>
internal sealed class FlexibleNullableIntConverter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;

            case JsonTokenType.Number:
                if (reader.TryGetInt32(out var i)) return i;
                if (reader.TryGetDouble(out var d)) return (int)Math.Round(d);
                return null;

            case JsonTokenType.String:
                var str = reader.GetString();
                if (string.IsNullOrWhiteSpace(str)) return null;
                if (int.TryParse(str.Trim(), out var parsed)) return parsed;
                // Extract first integer if TOA sends something like "Field 1"
                var match = Regex.Match(str, @"-?\d+");
                return match.Success && int.TryParse(match.Value, out var digits) ? digits : null;

            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
            writer.WriteNumberValue(value.Value);
        else
            writer.WriteNullValue();
    }
}

/// <summary>
/// Tolerates TOA v3 returning a JSON number or boolean where a string (e.g., team_key, scheduled_time) is expected.
/// </summary>
internal sealed class FlexibleStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => reader.TryGetInt64(out var l) ? l.ToString() : reader.GetDouble().ToString(),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            _ => SkipAndReturnNull(ref reader)
        };
    }

    private static string? SkipAndReturnNull(ref Utf8JsonReader reader)
    {
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value);
    }
}

public sealed record ToaCacheResult(
    bool Success,
    string Message,
    int TeamsCached,
    int MatchesCached,
    int ParticipantsCached);

public sealed record ToaEventDirectoryResult(
    bool Success,
    string Message,
    List<CachedEvent> Events);

public sealed partial class ToaApiService
{
    public const string BaseUrl = "https://theorangealliance.org/api/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters =
        {
            new FlexibleNullableIntConverter(),
            new FlexibleStringConverter()
        }
    };

    private readonly HttpClient _httpClient;
    private readonly LocalDatabaseService _database;

    public ToaApiService(HttpClient httpClient, LocalDatabaseService database)
    {
        _httpClient = httpClient;
        _database = database;
    }

    public async Task<ToaEvent?> GetEventAsync(string eventKey, string apiKey, string appOrigin, CancellationToken ct = default)
    {
        return await GetSingleItemAsync<ToaEvent>($"event/{Uri.EscapeDataString(eventKey)}", apiKey, appOrigin, ct)
            .ConfigureAwait(false);
    }

    public async Task<List<ToaEvent>> GetEventsAsync(
        string apiKey,
        string appOrigin,
        string? seasonKey = null,
        string? regionKey = null,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>();
        if (!string.IsNullOrWhiteSpace(seasonKey))
        {
            queryParams.Add($"season_key={Uri.EscapeDataString(seasonKey.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(regionKey))
        {
            queryParams.Add($"region_key={Uri.EscapeDataString(regionKey.Trim())}");
        }

        var endpoint = queryParams.Count > 0 ? $"event?{string.Join("&", queryParams)}" : "event";
        return await GetListAsync<ToaEvent>(endpoint, apiKey, appOrigin, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Fetches available events from TOA (filtered by Region Key when provided) and caches them in SQLite
    /// for offline dropdown selection.
    /// </summary>
    public async Task<ToaEventDirectoryResult> FetchAndCacheAvailableEventsAsync(
        string apiKey,
        string appOrigin,
        string? regionKey = null,
        string? fallbackSeasonKey = null,
        CancellationToken ct = default)
    {
        var normalizedRegion = regionKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var local = await _database.GetAvailableEventsAsync(normalizedRegion).ConfigureAwait(false);
            return new ToaEventDirectoryResult(false, "Configure your TOA API Key in Settings to load live events.", local);
        }

        try
        {
            var currentSeason = ComputeCurrentFtcSeasonKey();
            var fetched = await GetEventsAsync(apiKey, appOrigin, currentSeason, normalizedRegion, ct).ConfigureAwait(false);

            if (fetched.Count == 0 && !string.IsNullOrWhiteSpace(fallbackSeasonKey) &&
                !string.Equals(fallbackSeasonKey.Trim(), currentSeason, StringComparison.OrdinalIgnoreCase))
            {
                fetched = await GetEventsAsync(apiKey, appOrigin, fallbackSeasonKey.Trim(), normalizedRegion, ct).ConfigureAwait(false);
            }

            if (fetched.Count == 0 && !string.IsNullOrWhiteSpace(normalizedRegion))
            {
                fetched = await GetEventsAsync(apiKey, appOrigin, null, normalizedRegion, ct).ConfigureAwait(false);
            }

            var mapped = fetched
                .Where(e => !string.IsNullOrWhiteSpace(e.EventKey))
                .Select(e => new CachedEvent
                {
                    EventKey = e.EventKey.Trim(),
                    SeasonKey = string.IsNullOrWhiteSpace(e.SeasonKey)
                        ? e.EventKey.Split('-').FirstOrDefault() ?? string.Empty
                        : e.SeasonKey.Trim(),
                    RegionKey = !string.IsNullOrWhiteSpace(e.RegionKey)
                        ? e.RegionKey.Trim()
                        : ExtractRegionKey(e.EventKey),
                    EventName = string.IsNullOrWhiteSpace(e.EventName) ? e.EventKey.Trim() : e.EventName.Trim(),
                    Location = string.Join(", ", new[] { e.City, e.StateProv, e.Country }
                        .Where(s => !string.IsNullOrWhiteSpace(s))),
                    StartDate = e.StartDate ?? string.Empty,
                    CachedAtUtc = DateTime.UtcNow
                })
                .ToList();

            await _database.UpsertEventDirectoryAsync(mapped).ConfigureAwait(false);
            var available = await _database.GetAvailableEventsAsync(normalizedRegion).ConfigureAwait(false);

            var regionLabel = string.IsNullOrWhiteSpace(normalizedRegion) ? "all regions" : $"region {normalizedRegion.ToUpperInvariant()}";
            return new ToaEventDirectoryResult(
                true,
                $"Loaded {mapped.Count} available event(s) for {regionLabel}.",
                available);
        }
        catch (Exception ex)
        {
            var local = await _database.GetAvailableEventsAsync(normalizedRegion).ConfigureAwait(false);
            return new ToaEventDirectoryResult(false, $"Could not refresh TOA events: {ex.Message}", local);
        }
    }

    public static string ComputeCurrentFtcSeasonKey(DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var startYear = now.Month >= 9 ? now.Year : now.Year - 1;
        return $"{startYear % 100:D2}{(startYear + 1) % 100:D2}";
    }

    public static string ExtractRegionKey(string? eventKey)
    {
        if (string.IsNullOrWhiteSpace(eventKey))
        {
            return string.Empty;
        }

        var parts = eventKey.Trim().Split('-');
        return parts.Length >= 2 ? parts[1] : string.Empty;
    }

    public async Task<List<ToaEventTeam>> GetEventTeamsAsync(string eventKey, string apiKey, string appOrigin, CancellationToken ct = default)
    {
        return await GetListAsync<ToaEventTeam>($"event/{Uri.EscapeDataString(eventKey)}/teams", apiKey, appOrigin, ct)
            .ConfigureAwait(false);
    }

    public async Task<List<ToaMatch>> GetEventMatchesAsync(string eventKey, string apiKey, string appOrigin, CancellationToken ct = default)
    {
        return await GetListAsync<ToaMatch>($"event/{Uri.EscapeDataString(eventKey)}/matches", apiKey, appOrigin, ct)
            .ConfigureAwait(false);
    }

    public async Task<List<ToaMatchParticipant>> GetEventMatchParticipantsAsync(string eventKey, string apiKey, string appOrigin, CancellationToken ct = default)
    {
        return await GetListAsync<ToaMatchParticipant>($"event/{Uri.EscapeDataString(eventKey)}/matches/participants", apiKey, appOrigin, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// TOA single-item endpoints return a 1-element JSON array rather than a root object.
    /// Deserialize into List&lt;T&gt; and take FirstOrDefault().
    /// </summary>
    public async Task<T?> GetSingleItemAsync<T>(string relativePath, string apiKey, string appOrigin, CancellationToken ct = default)
    {
        var list = await GetListAsync<T>(relativePath, apiKey, appOrigin, ct).ConfigureAwait(false);
        return list.FirstOrDefault();
    }

    private async Task<List<T>> GetListAsync<T>(string relativePath, string apiKey, string appOrigin, CancellationToken ct)
    {
        var url = $"{BaseUrl}{relativePath.TrimStart('/')}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("X-TOA-Key", apiKey.Trim());
        request.Headers.TryAddWithoutValidation("X-Application-Origin", string.IsNullOrWhiteSpace(appOrigin) ? "GooniesScouting-8777" : appOrigin.Trim());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new HttpRequestException(
                $"TOA API {(int)response.StatusCode} ({response.ReasonPhrase}) on '{relativePath}': {Truncate(body, 180)}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var result = await JsonSerializer.DeserializeAsync<List<T>>(stream, JsonOptions, ct).ConfigureAwait(false);
        return result ?? new List<T>();
    }

    /// <summary>
    /// Pre-event caching: fetches event metadata, teams, qualification matches, and match participants
    /// from TOA and stores them into local SQLite for 100% offline venue operation.
    /// </summary>
    public async Task<ToaCacheResult> FetchAndCacheEventAsync(
        string eventKey,
        string apiKey,
        string appOrigin,
        CancellationToken ct = default)
    {
        var normalizedKey = eventKey.Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey))
        {
            return new ToaCacheResult(false, "Enter a TOA Event Key (e.g., 2526-FIM-CMP1).", 0, 0, 0);
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ToaCacheResult(false, "Configure your TOA API Key in Settings before downloading live event data.", 0, 0, 0);
        }

        try
        {
            ToaEvent? toaEvent = null;
            try
            {
                toaEvent = await GetEventAsync(normalizedKey, apiKey, appOrigin, ct).ConfigureAwait(false);
            }
            catch
            {
                // Event metadata is helpful but optional if teams/matches succeed.
            }

            var teams = await GetEventTeamsAsync(normalizedKey, apiKey, appOrigin, ct).ConfigureAwait(false);

            List<ToaMatch> matches;
            try
            {
                matches = await GetEventMatchesAsync(normalizedKey, apiKey, appOrigin, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (ex.Message.Contains("404"))
            {
                // Matches may not be posted on TOA yet before qualification schedule generation.
                matches = new List<ToaMatch>();
            }

            List<ToaMatchParticipant> participants;
            try
            {
                participants = await GetEventMatchParticipantsAsync(normalizedKey, apiKey, appOrigin, ct).ConfigureAwait(false);
            }
            catch
            {
                participants = new List<ToaMatchParticipant>();
            }

            // Fallback to inline participants if the dedicated participants endpoint returned empty.
            if (participants.Count == 0)
            {
                foreach (var match in matches)
                {
                    if (match.Participants is not null)
                    {
                        foreach (var p in match.Participants)
                        {
                            if (string.IsNullOrWhiteSpace(p.MatchKey))
                            {
                                p.MatchKey = match.MatchKey;
                            }

                            participants.Add(p);
                        }
                    }
                }
            }

            var cachedEvent = new CachedEvent
            {
                EventKey = normalizedKey,
                SeasonKey = toaEvent?.SeasonKey ?? normalizedKey.Split('-').FirstOrDefault() ?? string.Empty,
                RegionKey = !string.IsNullOrWhiteSpace(toaEvent?.RegionKey)
                    ? toaEvent!.RegionKey!.Trim()
                    : ExtractRegionKey(normalizedKey),
                EventName = string.IsNullOrWhiteSpace(toaEvent?.EventName) ? normalizedKey : toaEvent!.EventName,
                Location = string.Join(", ", new[] { toaEvent?.City, toaEvent?.StateProv, toaEvent?.Country }
                    .Where(s => !string.IsNullOrWhiteSpace(s))),
                StartDate = toaEvent?.StartDate ?? string.Empty,
                IsMatchDataCached = true,
                CachedAtUtc = DateTime.UtcNow
            };

            var cachedTeams = teams
                .Where(t => t.ResolvedTeamNumber > 0)
                .GroupBy(t => t.ResolvedTeamNumber)
                .Select(g =>
                {
                    var t = g.First();
                    var teamNum = t.ResolvedTeamNumber;
                    return new CachedEventTeam
                    {
                        Id = $"{normalizedKey}:{teamNum}",
                        EventKey = normalizedKey,
                        TeamNumber = teamNum,
                        TeamName = t.ResolvedTeamName,
                        Location = string.Join(", ", new[] { t.Team?.City, t.Team?.StateProv }
                            .Where(s => !string.IsNullOrWhiteSpace(s)))
                    };
                })
                .ToList();

            var cachedMatches = matches
                .Where(m => !string.IsNullOrWhiteSpace(m.MatchKey))
                .Select(m => new CachedMatch
                {
                    MatchKey = m.MatchKey!,
                    EventKey = normalizedKey,
                    MatchName = string.IsNullOrWhiteSpace(m.MatchName) ? m.MatchKey! : m.MatchName!,
                    MatchNumber = ParseMatchNumber(m),
                    TournamentLevel = m.TournamentLevel ?? 1,
                    ScheduledTime = m.ScheduledTime ?? string.Empty,
                    RedScore = m.RedScore,
                    BlueScore = m.BlueScore
                })
                .ToList();

            var cachedParticipants = participants
                .Where(p => !string.IsNullOrWhiteSpace(p.MatchKey) && p.ResolvedTeamNumber > 0)
                .Select(p => new CachedMatchParticipant
                {
                    ParticipantKey = string.IsNullOrWhiteSpace(p.MatchParticipantKey)
                        ? $"{p.MatchKey}:{p.Station ?? 0}:{p.ResolvedTeamNumber}"
                        : p.MatchParticipantKey!,
                    EventKey = normalizedKey,
                    MatchKey = p.MatchKey!,
                    TeamNumber = p.ResolvedTeamNumber,
                    Alliance = p.ResolvedAlliance,
                    Station = p.Station ?? 0,
                    StationSlot = p.ResolvedStationSlot
                })
                .ToList();

            await _database.CacheEventDataAsync(cachedEvent, cachedTeams, cachedMatches, cachedParticipants)
                .ConfigureAwait(false);

            return new ToaCacheResult(
                true,
                $"Cached {cachedEvent.EventName}: {cachedTeams.Count} teams, {cachedMatches.Count} matches, {cachedParticipants.Count} slots.",
                cachedTeams.Count,
                cachedMatches.Count,
                cachedParticipants.Count);
        }
        catch (Exception ex)
        {
            return new ToaCacheResult(false, $"TOA fetch failed: {ex.Message}", 0, 0, 0);
        }
    }

    /// <summary>
    /// Seeds a realistic offline Michigan FTC Championship event (featuring #8777 The Goonies)
    /// into SQLite so teams can practice or demo offline without a live TOA key.
    /// </summary>
    public async Task<ToaCacheResult> SeedSampleEventAsync(string eventKey = "2526-FIM-CMP1")
    {
        var sampleTeams = new (int Number, string Name, string Location)[]
        {
            (8777, "The Goonies", "Woodhaven, MI"),
            (11115, "Gluten Free", "Hollis, NH"),
            (16460, "GEarheads", "Detroit, MI"),
            (18225, "High Definition", "Bellevue, WA"),
            (19411, "Techalongs", "Canton, MI"),
            (21229, "Quality Control", "Novi, MI"),
            (14320, "The Antidote", "Ann Arbor, MI"),
            (12611, "TechNova", "Troy, MI"),
            (9889, "Cruise Control", "Grand Rapids, MI"),
            (7236, "Recharged Green", "Midland, MI"),
            (15892, "Steel Eagles", "Brownstown, MI"),
            (20144, "Quantum Gears", "Dearborn, MI")
        };

        var cachedEvent = new CachedEvent
        {
            EventKey = eventKey,
            SeasonKey = "2526",
            RegionKey = ExtractRegionKey(eventKey),
            EventName = "FIM State Championship — Sample Offline Event",
            Location = "Woodhaven, MI",
            StartDate = "2026-12-07",
            IsMatchDataCached = true,
            CachedAtUtc = DateTime.UtcNow
        };

        var cachedTeams = sampleTeams.Select(t => new CachedEventTeam
        {
            Id = $"{eventKey}:{t.Number}",
            EventKey = eventKey,
            TeamNumber = t.Number,
            TeamName = t.Name,
            Location = t.Location
        }).ToList();

        var cachedMatches = new List<CachedMatch>();
        var cachedParticipants = new List<CachedMatchParticipant>();

        for (var i = 1; i <= 12; i++)
        {
            var matchKey = $"{eventKey}-Q{i:D3}-1";
            cachedMatches.Add(new CachedMatch
            {
                MatchKey = matchKey,
                EventKey = eventKey,
                MatchName = $"Quals {i}",
                MatchNumber = i,
                TournamentLevel = 1,
                ScheduledTime = $"{9 + (i * 8) / 60:D2}:{(i * 8) % 60:D2} AM"
            });

            var r1 = sampleTeams[(i - 1) % sampleTeams.Length].Number;
            var r2 = sampleTeams[(i + 2) % sampleTeams.Length].Number;
            var b1 = sampleTeams[(i + 5) % sampleTeams.Length].Number;
            var b2 = sampleTeams[(i + 8) % sampleTeams.Length].Number;

            var slots = new[]
            {
                (Station: 11, Alliance: "Red", Slot: 1, Team: r1),
                (Station: 12, Alliance: "Red", Slot: 2, Team: r2),
                (Station: 21, Alliance: "Blue", Slot: 1, Team: b1),
                (Station: 22, Alliance: "Blue", Slot: 2, Team: b2)
            };

            foreach (var s in slots)
            {
                cachedParticipants.Add(new CachedMatchParticipant
                {
                    ParticipantKey = $"{matchKey}-{(s.Alliance == "Red" ? "R" : "B")}{s.Slot}",
                    EventKey = eventKey,
                    MatchKey = matchKey,
                    TeamNumber = s.Team,
                    Alliance = s.Alliance,
                    Station = s.Station,
                    StationSlot = s.Slot
                });
            }
        }

        await _database.CacheEventDataAsync(cachedEvent, cachedTeams, cachedMatches, cachedParticipants)
            .ConfigureAwait(false);

        return new ToaCacheResult(
            true,
            $"Loaded sample offline event {eventKey} ({cachedTeams.Count} teams, {cachedMatches.Count} quals).",
            cachedTeams.Count,
            cachedMatches.Count,
            cachedParticipants.Count);
    }

    public static int ParseMatchNumber(ToaMatch match)
    {
        if (!string.IsNullOrWhiteSpace(match.MatchName))
        {
            var m = DigitsRegex().Match(match.MatchName);
            if (m.Success && int.TryParse(m.Value, out var parsedFromName))
            {
                return parsedFromName;
            }
        }

        var keyMatch = MatchKeyNumberRegex().Match(match.MatchKey ?? string.Empty);
        if (keyMatch.Success && int.TryParse(keyMatch.Groups[1].Value, out var parsedFromKey))
        {
            return parsedFromKey;
        }

        return match.PlayNumber ?? 0;
    }

    private static string Truncate(string input, int maxLength)
        => input.Length <= maxLength ? input : input[..maxLength] + "...";

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();

    [GeneratedRegex(@"-Q0*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex MatchKeyNumberRegex();
}
