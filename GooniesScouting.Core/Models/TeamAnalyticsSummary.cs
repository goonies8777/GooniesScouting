using Avalonia.Media;

namespace GooniesScouting.Core.Models;

public sealed record MetricOption(
    string ElementId,
    string PhaseId,
    string PhaseName,
    string Label,
    string ElementType,
    bool IsNegativeMetric)
{
    public string DisplayName => $"{PhaseName} — {Label}";
    public override string ToString() => DisplayName;
}

public sealed class MatchNoteEntry
{
    public string MatchKey { get; set; } = string.Empty;
    public string ScouterName { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public DateTime UpdatedAtUtc { get; set; }

    public string HeaderDisplay => string.IsNullOrWhiteSpace(ScouterName)
        ? MatchKey
        : $"{MatchKey} · {ScouterName}";
}

public sealed class ElementStatSummary
{
    public string ElementId { get; set; } = string.Empty;
    public string PhaseId { get; set; } = string.Empty;
    public string PhaseName { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string ElementType { get; set; } = "Counter";
    public bool IsNegativeMetric { get; set; }

    public int MatchesEvaluated { get; set; }
    public int ActiveMatchesCount { get; set; }
    public double ActiveRatePercent { get; set; }

    // Counter metrics
    public double Average { get; set; }
    public double Max { get; set; }
    public double Min { get; set; }
    public double Total { get; set; }
    public double StdDev { get; set; }

    // Boolean metrics
    public int TrueCount { get; set; }
    public double SuccessRatePercent { get; set; }

    // Selector metrics
    public string TopOption { get; set; } = "None";
    public Dictionary<string, int> OptionCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Normalized comparison value for charting and sorting (Average for Counter, Rate % for Boolean/Selector).
    /// </summary>
    public double ChartValue { get; set; }

    /// <summary>
    /// Secondary comparison value for charting (Max for Counter, null for Boolean/Selector).
    /// </summary>
    public double? ChartMaxValue { get; set; }

    public string PrimaryStatDisplay { get; set; } = "—";
    public string SecondaryStatDisplay { get; set; } = string.Empty;

    /// <summary>
    /// "CAN DO", "PARTIAL", "NONE", "CLEAN", or "RISK".
    /// </summary>
    public string CapabilityStatus { get; set; } = "NONE";

    public IBrush StatusBackgroundBrush => CapabilityStatus switch
    {
        "CAN DO" or "CLEAN" => new SolidColorBrush(Color.Parse("#0D3326")),
        "PARTIAL" => new SolidColorBrush(Color.Parse("#3D2B0D")),
        "RISK" => new SolidColorBrush(Color.Parse("#3B1419")),
        _ => new SolidColorBrush(Color.Parse("#222634"))
    };

    public IBrush StatusBorderBrush => CapabilityStatus switch
    {
        "CAN DO" or "CLEAN" => new SolidColorBrush(Color.Parse("#10B981")),
        "PARTIAL" => new SolidColorBrush(Color.Parse("#F59E0B")),
        "RISK" => new SolidColorBrush(Color.Parse("#DC2626")),
        _ => new SolidColorBrush(Color.Parse("#2E3446"))
    };

    public IBrush StatusForegroundBrush => CapabilityStatus switch
    {
        "CAN DO" or "CLEAN" => new SolidColorBrush(Color.Parse("#10B981")),
        "PARTIAL" => new SolidColorBrush(Color.Parse("#F5B82E")),
        "RISK" => new SolidColorBrush(Color.Parse("#F87171")),
        _ => new SolidColorBrush(Color.Parse("#94A3B8"))
    };
}

public sealed class PhaseCapabilitySummary
{
    public string PhaseId { get; set; } = string.Empty;
    public string PhaseName { get; set; } = string.Empty;
    public List<ElementStatSummary> Elements { get; set; } = new();
    public string QuickSummary { get; set; } = "No activity recorded";
}

public sealed class TeamCapabilityProfile
{
    public int Rank { get; set; }
    public int TeamNumber { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public bool IsTeam8777 => TeamNumber == 8777;
    public int MatchesPlayed { get; set; }

    public List<PhaseCapabilitySummary> Phases { get; set; } = new();
    public Dictionary<string, ElementStatSummary> ElementStatsById { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> DemonstratedCapabilities { get; set; } = new();
    public List<string> NotObservedCapabilities { get; set; } = new();
    public List<string> RiskFlags { get; set; } = new();
    public List<MatchNoteEntry> Notes { get; set; } = new();

    public bool HasDemonstratedCapabilities => DemonstratedCapabilities.Count > 0;
    public bool HasNotObservedCapabilities => NotObservedCapabilities.Count > 0;
    public bool HasRiskFlags => RiskFlags.Count > 0;
    public bool HasNotes => Notes.Count > 0;

    // Columns displayed in the comparison table for the currently selected metric
    public string SelectedMetricPrimary { get; set; } = "—";
    public string SelectedMetricRange { get; set; } = string.Empty;
    public double SelectedMetricSortValue { get; set; }

    public string AutoSummary { get; set; } = "—";
    public string TeleOpSummary { get; set; } = "—";
    public string EndgameSummary { get; set; } = "—";
    public string ReliabilityDisplay { get; set; } = "Clean";

    public string RankDisplay => Rank <= 3 ? $"★ #{Rank}" : $"#{Rank}";
    public string TeamHeaderDisplay => $"#{TeamNumber} {TeamName}";
    public string MatchesPlayedDisplay => MatchesPlayed == 1 ? "1 Match Scouted" : $"{MatchesPlayed} Matches Scouted";
}
