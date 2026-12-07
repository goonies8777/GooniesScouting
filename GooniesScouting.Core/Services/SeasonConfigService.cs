using System.Text.Json;
using Avalonia.Platform;
using GooniesScouting.Core.Models;

namespace GooniesScouting.Core.Services;

public sealed class SeasonConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly HttpClient _httpClient;
    private readonly string _cachePath;

    public SeasonConfig CurrentConfig { get; private set; } = CreateDefaultFallbackConfig();
    public string ConfigSourceDescription { get; private set; } = "Bundled Default (2627 BIOBUZZ)";

    public event EventHandler<SeasonConfig>? ConfigUpdated;

    public SeasonConfigService(HttpClient httpClient, string? cachePath = null)
    {
        _httpClient = httpClient;
        if (string.IsNullOrWhiteSpace(cachePath))
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GooniesScouting");
            Directory.CreateDirectory(dir);
            _cachePath = Path.Combine(dir, "season_config.cached.json");
        }
        else
        {
            _cachePath = cachePath;
        }
    }

    /// <summary>
    /// Loads season_config.json using priority: remote URL (when online &amp; valid) -> local cache -> bundled asset -> code fallback.
    /// </summary>
    public async Task<SeasonConfig> LoadConfigAsync(string? remoteUrl = null, bool isOnline = true, CancellationToken ct = default)
    {
        if (isOnline && !string.IsNullOrWhiteSpace(remoteUrl) && Uri.TryCreate(remoteUrl.Trim(), UriKind.Absolute, out var uri))
        {
            try
            {
                using var response = await _httpClient.GetAsync(uri, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var remoteConfig = ParseAndValidate(json);
                    if (remoteConfig is not null)
                    {
                        await SaveCacheAsync(json, ct).ConfigureAwait(false);
                        CurrentConfig = remoteConfig;
                        ConfigSourceDescription = $"Remote ({remoteConfig.SeasonKey} {remoteConfig.GameName})";
                        ConfigUpdated?.Invoke(this, CurrentConfig);
                        return CurrentConfig;
                    }
                }
            }
            catch
            {
                // Fall through to cached or bundled config when offline or remote unreachable.
            }
        }

        if (File.Exists(_cachePath))
        {
            try
            {
                var cachedJson = await File.ReadAllTextAsync(_cachePath, ct).ConfigureAwait(false);
                var cachedConfig = ParseAndValidate(cachedJson);
                if (cachedConfig is not null)
                {
                    CurrentConfig = cachedConfig;
                    ConfigSourceDescription = $"Cached ({cachedConfig.SeasonKey} {cachedConfig.GameName})";
                    ConfigUpdated?.Invoke(this, CurrentConfig);
                    return CurrentConfig;
                }
            }
            catch
            {
                // Fall through to bundled asset.
            }
        }

        var bundled = LoadBundledAsset();
        if (bundled is not null)
        {
            CurrentConfig = bundled;
            ConfigSourceDescription = $"Bundled ({bundled.SeasonKey} {bundled.GameName})";
            ConfigUpdated?.Invoke(this, CurrentConfig);
            return CurrentConfig;
        }

        CurrentConfig = CreateDefaultFallbackConfig();
        ConfigSourceDescription = $"Default ({CurrentConfig.SeasonKey} {CurrentConfig.GameName})";
        ConfigUpdated?.Invoke(this, CurrentConfig);
        return CurrentConfig;
    }

    public static SeasonConfig? ParseAndValidate(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var config = JsonSerializer.Deserialize<SeasonConfig>(json, JsonOptions);
            if (config is null || config.Phases.Count == 0)
            {
                return null;
            }

            return config;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task SaveCacheAsync(string json, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllTextAsync(_cachePath, json, ct).ConfigureAwait(false);
    }

    private static SeasonConfig? LoadBundledAsset()
    {
        try
        {
            var uri = new Uri("avares://GooniesScouting.Core/Assets/season_config.json");
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using var stream = AssetLoader.Open(uri);
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            return ParseAndValidate(json);
        }
        catch
        {
            return null;
        }
    }

    public static (double AutoPoints, double TeleOpPoints, double EndgamePoints, double TotalPoints) CalculateMatchScore(
        SeasonConfig config,
        IDictionary<string, object?> metrics)
    {
        double autoPts = 0;
        double teleOpPts = 0;
        double endgamePts = 0;

        foreach (var phase in config.Phases)
        {
            double phasePts = 0;
            foreach (var element in phase.Elements)
            {
                if (!metrics.TryGetValue(element.Id, out var rawValue) || rawValue is null)
                {
                    continue;
                }

                var value = MetricsJsonHelper.UnwrapJsonElement(rawValue);
                phasePts += CalculateElementPoints(element, value);
            }

            var key = $"{phase.Id} {phase.Name}".ToLowerInvariant();
            if (key.Contains("auto"))
            {
                autoPts += phasePts;
            }
            else if (key.Contains("end"))
            {
                endgamePts += phasePts;
            }
            else
            {
                teleOpPts += phasePts;
            }
        }

        return (autoPts, teleOpPts, endgamePts, autoPts + teleOpPts + endgamePts);
    }

    public static double CalculateElementPoints(ScoutElementConfig element, object? value)
    {
        if (value is null)
        {
            return 0;
        }

        switch (element.Type.Trim().ToLowerInvariant())
        {
            case "counter":
                if (element.Points is null) return 0;
                var numeric = ConvertToDouble(value);
                return numeric * element.Points.Value;

            case "boolean":
                if (element.Points is null) return 0;
                return ConvertToBool(value) ? element.Points.Value : 0;

            case "selector":
                var selected = value.ToString() ?? string.Empty;
                if (element.OptionPoints is not null)
                {
                    foreach (var kvp in element.OptionPoints)
                    {
                        if (string.Equals(kvp.Key, selected, StringComparison.OrdinalIgnoreCase))
                        {
                            return kvp.Value;
                        }
                    }
                }

                return 0;

            default:
                return 0;
        }
    }

    public static double ConvertToDouble(object? value) => value switch
    {
        null => 0,
        int i => i,
        long l => l,
        double d => d,
        float f => f,
        decimal m => (double)m,
        string s when double.TryParse(s, out var parsed) => parsed,
        _ => 0
    };

    public static bool ConvertToBool(object? value) => value switch
    {
        bool b => b,
        int i => i != 0,
        long l => l != 0,
        string s when bool.TryParse(s, out var parsed) => parsed,
        _ => false
    };

    public static SeasonConfig CreateDefaultFallbackConfig() => new()
    {
        SeasonKey = "2627",
        GameName = "BIOBUZZ",
        Version = "1.0.0",
        Phases = new List<SeasonPhase>
        {
            new()
            {
                Id = "autonomous",
                Name = "Autonomous",
                Elements = new List<ScoutElementConfig>
                {
                    new() { Id = "auto_leave", Label = "Robot Leave (Swarm RP)", Type = "Boolean", Points = 3 },
                    new() { Id = "auto_park", Label = "Robot Park — Auto (Swarm RP)", Type = "Boolean", Points = 5 },
                    new() { Id = "auto_hive_shots", Label = "Pollen Launched into Hive (Volume)", Type = "Counter", Points = 0, Min = 0, Max = 30 }
                }
            },
            new()
            {
                Id = "teleop",
                Name = "TeleOp",
                Elements = new List<ScoutElementConfig>
                {
                    new() { Id = "teleop_pollen_hive_shots", Label = "Pollen Launched into Hive (Volume)", Type = "Counter", Points = 0, Min = 0, Max = 30 },
                    new() { Id = "teleop_nectar_hive_shots", Label = "Nectar Launched into Hive (Volume)", Type = "Counter", Points = 0, Min = 0, Max = 30 },
                    new() { Id = "teleop_garden_elements", Label = "Garden Pollen & Nectar", Type = "Counter", Points = 1, Min = 0, Max = 40 },
                    new() { Id = "teleop_missed_shots", Label = "Missed / Dropped Cycles", Type = "Counter", Points = 0, Min = 0, Max = 30 },
                    new()
                    {
                        Id = "teleop_defense",
                        Label = "Defense Effectiveness",
                        Type = "Selector",
                        Options = new List<string> { "None", "Low", "Medium", "High" }
                    }
                }
            },
            new()
            {
                Id = "endgame",
                Name = "Endgame & Flowers",
                Elements = new List<ScoutElementConfig>
                {
                    new() { Id = "endgame_flower_bottom_nectar", Label = "Flowers: Bottom Nectar Bonus", Type = "Counter", Points = 5, Min = 0, Max = 4 },
                    new() { Id = "endgame_flower_elements_owned", Label = "Pollen Scored In Flowers", Type = "Counter", Points = 2, Min = 0, Max = 40 },
                    new() { Id = "endgame_flowers_owned", Label = "Flowers Owned at Buzzer (Top Nectar)", Type = "Counter", Points = 0, Min = 0, Max = 4 },
                    new() { Id = "endgame_robot_park", Label = "Robot Park — Endgame (Swarm RP)", Type = "Boolean", Points = 5 },
                    new() { Id = "minor_fouls", Label = "Minor Fouls Caused (5 pts to Opp)", Type = "Counter", Points = 0, Min = 0, Max = 15 },
                    new() { Id = "major_fouls", Label = "Major Fouls Caused (20 pts to Opp)", Type = "Counter", Points = 0, Min = 0, Max = 10 },
                    new() { Id = "robot_disabled", Label = "Robot Disabled / Brownout", Type = "Boolean", Points = 0 },
                    new() { Id = "match_notes", Label = "Scouter Match Notes", Type = "Text", Placeholder = "Pollen intake speed, Hive launch accuracy, Flower stacking/flipping, mechanism reliability..." }
                }
            }
        }
    };
}
