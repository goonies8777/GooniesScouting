using System.Text.Json;
using System.Text.Json.Serialization;

namespace GooniesScouting.Core.Models;

/// <summary>
/// DTO mapped to Supabase PostgREST table public.match_records.
/// </summary>
public sealed class SupabaseMatchDto
{
    [JsonPropertyName("record_id")]
    public Guid RecordId { get; set; }

    [JsonPropertyName("event_key")]
    public string EventKey { get; set; } = string.Empty;

    [JsonPropertyName("match_key")]
    public string MatchKey { get; set; } = string.Empty;

    [JsonPropertyName("team_number")]
    public int TeamNumber { get; set; }

    [JsonPropertyName("alliance")]
    public string Alliance { get; set; } = "Red";

    [JsonPropertyName("scouter_name")]
    public string ScouterName { get; set; } = string.Empty;

    /// <summary>
    /// Serialized as a JSON object so PostgreSQL stores it in a native jsonb column.
    /// </summary>
    [JsonPropertyName("metrics")]
    public Dictionary<string, object?> Metrics { get; set; } = new();

    [JsonPropertyName("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; }

    public static SupabaseMatchDto FromLocalRecord(MatchScoutRecord record)
    {
        return new SupabaseMatchDto
        {
            RecordId = record.RecordId,
            EventKey = record.EventKey,
            MatchKey = record.MatchKey,
            TeamNumber = record.TeamNumber,
            Alliance = record.Alliance,
            ScouterName = record.ScouterName,
            Metrics = MetricsJsonHelper.DeserializeMetrics(record.MetricsJson),
            UpdatedAtUtc = DateTime.SpecifyKind(record.UpdatedAtUtc, DateTimeKind.Utc)
        };
    }

    public MatchScoutRecord ToLocalRecord(bool isSynced = true)
    {
        return new MatchScoutRecord
        {
            RecordId = RecordId,
            EventKey = EventKey,
            MatchKey = MatchKey,
            TeamNumber = TeamNumber,
            Alliance = Alliance,
            ScouterName = ScouterName,
            MetricsJson = MetricsJsonHelper.SerializeMetrics(Metrics),
            UpdatedAtUtc = DateTime.SpecifyKind(UpdatedAtUtc, DateTimeKind.Utc),
            IsSynced = isSynced
        };
    }
}

public static class MetricsJsonHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public static string SerializeMetrics(IDictionary<string, object?>? metrics)
    {
        if (metrics is null || metrics.Count == 0)
        {
            return "{}";
        }

        var normalized = new Dictionary<string, object?>(metrics.Count);
        foreach (var kvp in metrics)
        {
            normalized[kvp.Key] = UnwrapJsonElement(kvp.Value);
        }

        return JsonSerializer.Serialize(normalized, JsonOptions);
    }

    public static Dictionary<string, object?> DeserializeMetrics(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, object?>();
        }

        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, JsonOptions);
            if (raw is null)
            {
                return new Dictionary<string, object?>();
            }

            var result = new Dictionary<string, object?>(raw.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in raw)
            {
                result[kvp.Key] = UnwrapJsonElement(kvp.Value);
            }

            return result;
        }
        catch (JsonException)
        {
            return new Dictionary<string, object?>();
        }
    }

    public static object? UnwrapJsonElement(object? value)
    {
        if (value is not JsonElement element)
        {
            return value;
        }

        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var l) ? (object)l : element.GetDouble(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => element.GetRawText()
        };
    }
}
