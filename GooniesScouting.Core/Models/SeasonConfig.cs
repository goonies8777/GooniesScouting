using System.Text.Json.Serialization;

namespace GooniesScouting.Core.Models;

public sealed class SeasonConfig
{
    [JsonPropertyName("seasonKey")]
    public string SeasonKey { get; set; } = "2526";

    [JsonPropertyName("gameName")]
    public string GameName { get; set; } = "DECODE";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("phases")]
    public List<SeasonPhase> Phases { get; set; } = new();
}

public sealed class SeasonPhase
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("elements")]
    public List<ScoutElementConfig> Elements { get; set; } = new();
}

public sealed class ScoutElementConfig
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Supported values: "Counter", "Boolean", "Selector", "Text".
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "Counter";

    /// <summary>
    /// Optional point value per count (Counter) or when true (Boolean).
    /// </summary>
    [JsonPropertyName("points")]
    public double? Points { get; set; }

    [JsonPropertyName("min")]
    public int? Min { get; set; }

    [JsonPropertyName("max")]
    public int? Max { get; set; }

    [JsonPropertyName("options")]
    public List<string>? Options { get; set; }

    /// <summary>
    /// Optional per-option point mapping for "Selector" elements.
    /// </summary>
    [JsonPropertyName("optionPoints")]
    public Dictionary<string, double>? OptionPoints { get; set; }

    [JsonPropertyName("placeholder")]
    public string? Placeholder { get; set; }
}
