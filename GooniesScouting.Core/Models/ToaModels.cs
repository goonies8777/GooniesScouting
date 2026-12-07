using System.Text.Json.Serialization;
using SQLite;

namespace GooniesScouting.Core.Models;

// --- The Orange Alliance (TOA) REST API DTOs ---

public sealed class ToaEvent
{
    [JsonPropertyName("event_key")]
    public string EventKey { get; set; } = string.Empty;

    [JsonPropertyName("season_key")]
    public string SeasonKey { get; set; } = string.Empty;

    [JsonPropertyName("region_key")]
    public string? RegionKey { get; set; }

    [JsonPropertyName("event_name")]
    public string EventName { get; set; } = string.Empty;

    [JsonPropertyName("city")]
    public string? City { get; set; }

    [JsonPropertyName("state_prov")]
    public string? StateProv { get; set; }

    [JsonPropertyName("country")]
    public string? Country { get; set; }

    [JsonPropertyName("start_date")]
    public string? StartDate { get; set; }

    [JsonPropertyName("end_date")]
    public string? EndDate { get; set; }
}

public sealed class ToaTeam
{
    [JsonPropertyName("team_key")]
    public string? TeamKey { get; set; }

    [JsonPropertyName("team_number")]
    public int? TeamNumber { get; set; }

    [JsonPropertyName("team_name_short")]
    public string? TeamNameShort { get; set; }

    [JsonPropertyName("team_name_long")]
    public string? TeamNameLong { get; set; }

    [JsonPropertyName("city")]
    public string? City { get; set; }

    [JsonPropertyName("state_prov")]
    public string? StateProv { get; set; }

    [JsonPropertyName("country")]
    public string? Country { get; set; }
}

public sealed class ToaEventTeam
{
    [JsonPropertyName("event_participant_key")]
    public string? EventParticipantKey { get; set; }

    [JsonPropertyName("event_key")]
    public string? EventKey { get; set; }

    [JsonPropertyName("team_key")]
    public string? TeamKey { get; set; }

    [JsonPropertyName("team_number")]
    public int? TeamNumber { get; set; }

    [JsonPropertyName("team")]
    public ToaTeam? Team { get; set; }

    public int ResolvedTeamNumber =>
        TeamNumber is > 0 ? TeamNumber.Value :
        Team?.TeamNumber is > 0 ? Team.TeamNumber.Value :
        int.TryParse(TeamKey, out var parsed) ? parsed : 0;

    public string ResolvedTeamName =>
        !string.IsNullOrWhiteSpace(Team?.TeamNameShort) ? Team!.TeamNameShort! :
        !string.IsNullOrWhiteSpace(Team?.TeamNameLong) ? Team!.TeamNameLong! :
        $"Team {ResolvedTeamNumber}";
}

public sealed class ToaMatch
{
    [JsonPropertyName("match_key")]
    public string? MatchKey { get; set; }

    [JsonPropertyName("event_key")]
    public string? EventKey { get; set; }

    [JsonPropertyName("tournament_level")]
    public int? TournamentLevel { get; set; }

    [JsonPropertyName("scheduled_time")]
    public string? ScheduledTime { get; set; }

    [JsonPropertyName("match_name")]
    public string? MatchName { get; set; }

    [JsonPropertyName("play_number")]
    public int? PlayNumber { get; set; }

    [JsonPropertyName("field_number")]
    public int? FieldNumber { get; set; }

    [JsonPropertyName("red_score")]
    public int? RedScore { get; set; }

    [JsonPropertyName("blue_score")]
    public int? BlueScore { get; set; }

    [JsonPropertyName("participants")]
    public List<ToaMatchParticipant>? Participants { get; set; }
}

public sealed class ToaMatchParticipant
{
    [JsonPropertyName("match_participant_key")]
    public string? MatchParticipantKey { get; set; }

    [JsonPropertyName("match_key")]
    public string? MatchKey { get; set; }

    [JsonPropertyName("team_key")]
    public string? TeamKey { get; set; }

    [JsonPropertyName("team_number")]
    public int? TeamNumber { get; set; }

    /// <summary>
    /// TOA station codes: 11/12/13 = Red 1/2/3; 21/22/23 = Blue 1/2/3.
    /// </summary>
    [JsonPropertyName("station")]
    public int? Station { get; set; }

    [JsonPropertyName("station_status")]
    public int? StationStatus { get; set; }

    [JsonPropertyName("team")]
    public ToaTeam? Team { get; set; }

    public int ResolvedTeamNumber =>
        TeamNumber is > 0 ? TeamNumber.Value :
        Team?.TeamNumber is > 0 ? Team.TeamNumber.Value :
        int.TryParse(TeamKey, out var parsed) ? parsed : 0;

    public string ResolvedAlliance => (Station ?? 11) is >= 20 and < 30 ? "Blue" : "Red";

    public int ResolvedStationSlot => Station is > 0 ? Station.Value % 10 : 1;
}

// --- SQLite Cached Event Entities ---

[Table("cached_events")]
public sealed class CachedEvent
{
    [PrimaryKey]
    public string EventKey { get; set; } = string.Empty;

    public string SeasonKey { get; set; } = string.Empty;

    [Indexed]
    public string RegionKey { get; set; } = string.Empty;

    public string EventName { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public bool IsMatchDataCached { get; set; }
    public DateTime CachedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("cached_event_teams")]
public sealed class CachedEventTeam
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;

    [Indexed]
    public string EventKey { get; set; } = string.Empty;

    [Indexed]
    public int TeamNumber { get; set; }

    public string TeamName { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
}

[Table("cached_matches")]
public sealed class CachedMatch
{
    [PrimaryKey]
    public string MatchKey { get; set; } = string.Empty;

    [Indexed]
    public string EventKey { get; set; } = string.Empty;

    public string MatchName { get; set; } = string.Empty;
    public int MatchNumber { get; set; }
    public int TournamentLevel { get; set; }
    public string ScheduledTime { get; set; } = string.Empty;
    public int? RedScore { get; set; }
    public int? BlueScore { get; set; }
}

[Table("cached_match_participants")]
public sealed class CachedMatchParticipant
{
    [PrimaryKey]
    public string ParticipantKey { get; set; } = string.Empty;

    [Indexed]
    public string EventKey { get; set; } = string.Empty;

    [Indexed]
    public string MatchKey { get; set; } = string.Empty;

    [Indexed]
    public int TeamNumber { get; set; }

    public string Alliance { get; set; } = "Red";
    public int Station { get; set; }
    public int StationSlot { get; set; }
}

[Table("app_settings")]
public sealed class AppSettingsRecord
{
    [PrimaryKey]
    public int Id { get; set; } = 1;

    public string EventKey { get; set; } = "2526-FIM-CMP1";
    public string RegionKey { get; set; } = string.Empty;
    public string ScouterName { get; set; } = string.Empty;
    public string ToaApiKey { get; set; } = string.Empty;
    public string ToaAppOrigin { get; set; } = "GooniesScouting-8777";
    public string SupabaseUrl { get; set; } = string.Empty;
    public string SupabaseAnonKey { get; set; } = string.Empty;
    public string SeasonConfigUrl { get; set; } = string.Empty;
    public DateTime? LastSyncUtc { get; set; }
}
