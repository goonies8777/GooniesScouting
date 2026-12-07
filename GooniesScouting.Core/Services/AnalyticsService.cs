using GooniesScouting.Core.Models;

namespace GooniesScouting.Core.Services;

public sealed class AnalyticsService
{
    private static readonly string[] NegativeMetricKeywords =
    {
        "miss", "drop", "foul", "penalt", "disable", "brownout", "broke", "stall"
    };

    public static bool IsNegativeMetric(ScoutElementConfig element)
    {
        var haystack = $"{element.Id} {element.Label}".ToLowerInvariant();
        return NegativeMetricKeywords.Any(k => haystack.Contains(k, StringComparison.Ordinal));
    }

    public List<MetricOption> GetAvailableMetrics(SeasonConfig seasonConfig)
    {
        var options = new List<MetricOption>();
        foreach (var phase in seasonConfig.Phases)
        {
            foreach (var element in phase.Elements)
            {
                if (string.Equals(element.Type, "Text", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                options.Add(new MetricOption(
                    element.Id,
                    phase.Id,
                    phase.Name,
                    element.Label,
                    element.Type,
                    IsNegativeMetric(element)));
            }
        }

        return options;
    }

    /// <summary>
    /// Computes per-team capability statistics across every phase and element in season_config.json,
    /// independent of alliance score calculation.
    /// </summary>
    public List<TeamCapabilityProfile> ComputeTeamCapabilities(
        IEnumerable<MatchScoutRecord> records,
        SeasonConfig seasonConfig,
        IEnumerable<CachedEventTeam> cachedTeams,
        string? sortByElementId = null)
    {
        var teamNames = cachedTeams
            .GroupBy(t => t.TeamNumber)
            .ToDictionary(g => g.Key, g => g.First().TeamName);

        var profiles = new List<TeamCapabilityProfile>();

        foreach (var group in records.GroupBy(r => r.TeamNumber))
        {
            var teamNum = group.Key;
            var teamRecords = group.OrderBy(r => r.UpdatedAtUtc).ToList();
            var parsedRecords = teamRecords
                .Select(r => (Record: r, Metrics: MetricsJsonHelper.DeserializeMetrics(r.MetricsJson)))
                .ToList();

            var teamName = teamNames.TryGetValue(teamNum, out var found)
                ? found
                : (teamNum == 8777 ? "The Goonies" : $"Team {teamNum}");

            var profile = new TeamCapabilityProfile
            {
                TeamNumber = teamNum,
                TeamName = teamName,
                MatchesPlayed = teamRecords.Count
            };

            foreach (var phase in seasonConfig.Phases)
            {
                var phaseSummary = new PhaseCapabilitySummary
                {
                    PhaseId = phase.Id,
                    PhaseName = phase.Name
                };

                var quickParts = new List<string>();

                foreach (var element in phase.Elements)
                {
                    var type = element.Type.Trim().ToLowerInvariant();
                    if (type == "text")
                    {
                        foreach (var item in parsedRecords)
                        {
                            if (item.Metrics.TryGetValue(element.Id, out var rawNote) && rawNote is not null)
                            {
                                var text = rawNote.ToString()?.Trim();
                                if (!string.IsNullOrWhiteSpace(text))
                                {
                                    profile.Notes.Add(new MatchNoteEntry
                                    {
                                        MatchKey = item.Record.MatchKey,
                                        ScouterName = item.Record.ScouterName,
                                        Note = text,
                                        UpdatedAtUtc = item.Record.UpdatedAtUtc
                                    });
                                }
                            }
                        }

                        continue;
                    }

                    var stat = ComputeElementStat(phase, element, parsedRecords);
                    phaseSummary.Elements.Add(stat);
                    profile.ElementStatsById[element.Id] = stat;

                    // Categorize robot capabilities ("What it can do", "Not observed", and "Risks")
                    if (stat.IsNegativeMetric)
                    {
                        if (stat.CapabilityStatus == "RISK")
                        {
                            var riskText = type == "boolean"
                                ? $"{ShortenLabel(element.Label)}: {stat.SuccessRatePercent:F0}%"
                                : $"{ShortenLabel(element.Label)}: {stat.Average:F1}/m";
                            profile.RiskFlags.Add(riskText);
                        }
                    }
                    else
                    {
                        if (stat.CapabilityStatus is "CAN DO" or "PARTIAL")
                        {
                            var capText = type switch
                            {
                                "counter" => $"{ShortenLabel(element.Label)}: {stat.Average:F1}/m (max {stat.Max:0.#})",
                                "boolean" => $"{ShortenLabel(element.Label)}: {stat.SuccessRatePercent:F0}%",
                                "selector" => $"{ShortenLabel(element.Label)}: {stat.TopOption}",
                                _ => ShortenLabel(element.Label)
                            };
                            profile.DemonstratedCapabilities.Add(capText);

                            if (quickParts.Count < 3)
                            {
                                var compact = type switch
                                {
                                    "counter" => $"{ShortenLabel(element.Label)} {stat.Average:F1}",
                                    "boolean" => $"{ShortenLabel(element.Label)} {stat.SuccessRatePercent:F0}%",
                                    "selector" => $"{ShortenLabel(element.Label)} {stat.TopOption}",
                                    _ => ShortenLabel(element.Label)
                                };
                                quickParts.Add(compact);
                            }
                        }
                        else
                        {
                            profile.NotObservedCapabilities.Add(ShortenLabel(element.Label));
                        }
                    }
                }

                phaseSummary.QuickSummary = quickParts.Count > 0
                    ? string.Join(" · ", quickParts)
                    : "None observed";

                profile.Phases.Add(phaseSummary);

                var phaseKey = $"{phase.Id} {phase.Name}".ToLowerInvariant();
                if (phaseKey.Contains("auto"))
                {
                    profile.AutoSummary = phaseSummary.QuickSummary;
                }
                else if (phaseKey.Contains("end"))
                {
                    profile.EndgameSummary = phaseSummary.QuickSummary;
                }
                else
                {
                    profile.TeleOpSummary = phaseSummary.QuickSummary;
                }
            }

            profile.ReliabilityDisplay = profile.RiskFlags.Count == 0
                ? "Clean"
                : string.Join(" · ", profile.RiskFlags.Take(2));

            profiles.Add(profile);
        }

        // Apply selected comparison metric & sort
        var availableMetrics = GetAvailableMetrics(seasonConfig);
        var activeMetricId = !string.IsNullOrWhiteSpace(sortByElementId)
            ? sortByElementId
            : availableMetrics.FirstOrDefault(m => !m.IsNegativeMetric && string.Equals(m.ElementType, "Counter", StringComparison.OrdinalIgnoreCase))?.ElementId
              ?? availableMetrics.FirstOrDefault()?.ElementId;

        var activeMetric = availableMetrics.FirstOrDefault(m =>
            string.Equals(m.ElementId, activeMetricId, StringComparison.OrdinalIgnoreCase));

        foreach (var profile in profiles)
        {
            if (activeMetric is not null && profile.ElementStatsById.TryGetValue(activeMetric.ElementId, out var stat))
            {
                profile.SelectedMetricPrimary = stat.PrimaryStatDisplay;
                profile.SelectedMetricRange = stat.SecondaryStatDisplay;
                profile.SelectedMetricSortValue = stat.ChartValue;
            }
            else
            {
                profile.SelectedMetricPrimary = $"{profile.DemonstratedCapabilities.Count} capabilities";
                profile.SelectedMetricRange = $"{profile.MatchesPlayed} matches";
                profile.SelectedMetricSortValue = profile.DemonstratedCapabilities.Count;
            }
        }

        var ordered = (activeMetric?.IsNegativeMetric == true
                ? profiles.OrderBy(p => p.SelectedMetricSortValue)
                : profiles.OrderByDescending(p => p.SelectedMetricSortValue))
            .ThenByDescending(p => p.DemonstratedCapabilities.Count)
            .ThenBy(p => p.TeamNumber)
            .ToList();

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Rank = i + 1;
        }

        return ordered;
    }

    private static ElementStatSummary ComputeElementStat(
        SeasonPhase phase,
        ScoutElementConfig element,
        List<(MatchScoutRecord Record, Dictionary<string, object?> Metrics)> parsedRecords)
    {
        var count = parsedRecords.Count;
        var isNegative = IsNegativeMetric(element);
        var type = element.Type.Trim().ToLowerInvariant();

        var stat = new ElementStatSummary
        {
            ElementId = element.Id,
            PhaseId = phase.Id,
            PhaseName = phase.Name,
            Label = element.Label,
            ElementType = element.Type,
            IsNegativeMetric = isNegative,
            MatchesEvaluated = count
        };

        if (count == 0)
        {
            return stat;
        }

        switch (type)
        {
            case "counter":
            {
                var values = parsedRecords.Select(r =>
                    r.Metrics.TryGetValue(element.Id, out var v)
                        ? SeasonConfigService.ConvertToDouble(v)
                        : 0.0).ToList();

                var avg = values.Average();
                var max = values.Max();
                var min = values.Min();
                var total = values.Sum();
                var variance = values.Average(v => Math.Pow(v - avg, 2));
                var stdDev = Math.Sqrt(variance);
                var activeMatches = values.Count(v => v > 0);
                var activePct = Math.Round(100.0 * activeMatches / count, 0);

                stat.Average = Math.Round(avg, 1);
                stat.Max = Math.Round(max, 1);
                stat.Min = Math.Round(min, 1);
                stat.Total = Math.Round(total, 1);
                stat.StdDev = Math.Round(stdDev, 1);
                stat.ActiveMatchesCount = activeMatches;
                stat.ActiveRatePercent = activePct;
                stat.ChartValue = stat.Average;
                stat.ChartMaxValue = stat.Max;
                stat.PrimaryStatDisplay = $"{stat.Average:F1} / match";
                stat.SecondaryStatDisplay = $"Max {stat.Max:0.#} · Min {stat.Min:0.#} · ±{stat.StdDev:F1} ({activeMatches}/{count} matches)";

                if (isNegative)
                {
                    stat.CapabilityStatus = activeMatches == 0 ? "CLEAN" : "RISK";
                }
                else
                {
                    stat.CapabilityStatus = activeMatches == 0
                        ? "NONE"
                        : activePct >= 50 ? "CAN DO" : "PARTIAL";
                }

                break;
            }

            case "boolean":
            {
                var trueCount = parsedRecords.Count(r =>
                    r.Metrics.TryGetValue(element.Id, out var v) && SeasonConfigService.ConvertToBool(v));
                var rate = Math.Round(100.0 * trueCount / count, 0);

                stat.TrueCount = trueCount;
                stat.ActiveMatchesCount = trueCount;
                stat.SuccessRatePercent = rate;
                stat.ActiveRatePercent = rate;
                stat.Average = rate;
                stat.ChartValue = rate;
                stat.PrimaryStatDisplay = $"{rate:F0}% ({trueCount}/{count})";
                stat.SecondaryStatDisplay = trueCount == count
                    ? "Observed every match"
                    : trueCount > 0 ? $"Observed in {trueCount} of {count} matches" : "Not observed";

                if (isNegative)
                {
                    stat.CapabilityStatus = trueCount == 0 ? "CLEAN" : "RISK";
                }
                else
                {
                    stat.CapabilityStatus = trueCount == 0
                        ? "NONE"
                        : rate >= 67 ? "CAN DO" : "PARTIAL";
                }

                break;
            }

            case "selector":
            {
                var optionList = element.Options is { Count: > 0 }
                    ? element.Options
                    : new List<string> { "None", "Low", "Medium", "High" };

                var baselineOption = optionList[0];
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                foreach (var r in parsedRecords)
                {
                    var selected = r.Metrics.TryGetValue(element.Id, out var v) && !string.IsNullOrWhiteSpace(v?.ToString())
                        ? v!.ToString()!.Trim()
                        : baselineOption;

                    counts[selected] = counts.TryGetValue(selected, out var c) ? c + 1 : 1;
                }

                var nonBaselineCount = counts
                    .Where(kvp => !string.Equals(kvp.Key, baselineOption, StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(kvp.Key, "None", StringComparison.OrdinalIgnoreCase))
                    .Sum(kvp => kvp.Value);

                var activePct = Math.Round(100.0 * nonBaselineCount / count, 0);
                var topOpt = counts
                    .OrderByDescending(kvp => kvp.Value)
                    .ThenBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
                    .First().Key;

                stat.OptionCounts = counts;
                stat.TopOption = topOpt;
                stat.ActiveMatchesCount = nonBaselineCount;
                stat.ActiveRatePercent = activePct;
                stat.ChartValue = activePct;
                stat.PrimaryStatDisplay = $"{topOpt} ({activePct:F0}% active)";
                stat.SecondaryStatDisplay = string.Join(" · ", counts
                    .OrderByDescending(kvp => kvp.Value)
                    .Select(kvp => $"{kvp.Key}: {kvp.Value}"));

                stat.CapabilityStatus = nonBaselineCount == 0
                    ? "NONE"
                    : activePct >= 50 ? "CAN DO" : "PARTIAL";
                break;
            }
        }

        return stat;
    }

    private static string ShortenLabel(string label)
    {
        var cleaned = label
            .Replace("(Volume)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(Swarm RP)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(Pollinator RP)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(5 pts to Opp)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(20 pts to Opp)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        return cleaned.Length <= 28 ? cleaned : cleaned[..27].TrimEnd() + "…";
    }
}
