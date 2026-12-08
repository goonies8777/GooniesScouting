using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;
using GooniesScouting.Core.Services;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace GooniesScouting.Core.ViewModels;

public sealed partial class TeamCapabilityRowViewModel : ObservableObject
{
    private readonly Action<TeamCapabilityRowViewModel> _onSelect;

    public TeamCapabilityProfile Profile { get; }
    public int TeamNumber => Profile.TeamNumber;
    public string TeamName => Profile.TeamName;
    public bool IsTeam8777 => Profile.IsTeam8777;
    public string RankDisplay => Profile.RankDisplay;
    public int MatchesPlayed => Profile.MatchesPlayed;
    public string SelectedMetricPrimary => Profile.SelectedMetricPrimary;
    public string SelectedMetricRange => Profile.SelectedMetricRange;
    public string AutoSummary => Profile.AutoSummary;
    public string TeleOpSummary => Profile.TeleOpSummary;
    public string EndgameSummary => Profile.EndgameSummary;
    public string ReliabilityDisplay => Profile.ReliabilityDisplay;
    public bool HasRiskFlags => Profile.HasRiskFlags;

    [ObservableProperty]
    private bool _isSelected;

    public IBrush RowBackground => IsSelected
        ? new SolidColorBrush(Color.Parse("#2E1447"))
        : new SolidColorBrush(Color.Parse("#0F1117"));

    public IBrush RowBorder => IsSelected
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : new SolidColorBrush(Color.Parse("#2E3446"));

    public IBrush ReliabilityBrush => HasRiskFlags
        ? new SolidColorBrush(Color.Parse("#F59E0B"))
        : new SolidColorBrush(Color.Parse("#10B981"));

    public TeamCapabilityRowViewModel(TeamCapabilityProfile profile, Action<TeamCapabilityRowViewModel> onSelect)
    {
        Profile = profile;
        _onSelect = onSelect;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorder));
    }

    [RelayCommand]
    private void Select() => _onSelect(this);
}

public sealed partial class SyncAnalyticsViewModel : ObservableObject
{
    private readonly LocalDatabaseService _database;
    private readonly SupabaseSyncService _supabaseSync;
    private readonly BackgroundSyncManager _syncManager;
    private readonly SeasonConfigService _seasonConfigService;
    private readonly QrTransferService _qrTransfer;
    private readonly AnalyticsService _analytics;

    private List<MatchScoutRecord> _cachedRecords = new();
    private List<CachedEventTeam> _cachedTeams = new();
    private bool _isUpdatingMetrics;

    [ObservableProperty]
    private int _unsyncedCount;

    [ObservableProperty]
    private int _totalEventRecords;

    [ObservableProperty]
    private string _activeEventKey = string.Empty;

    [ObservableProperty]
    private string _activeEventDisplay = string.Empty;

    [ObservableProperty]
    private string _lastSyncDisplay = "Never synced";

    [ObservableProperty]
    private string _statusMessage = "Ready. All scouted data is persisted locally in SQLite.";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isQrModalOpen;

    [ObservableProperty]
    private Bitmap? _qrCodeBitmap;

    [ObservableProperty]
    private string _qrPayloadText = string.Empty;

    [ObservableProperty]
    private string _qrSummaryText = string.Empty;

    [ObservableProperty]
    private bool _isImportModalOpen;

    [ObservableProperty]
    private string _importPayloadInput = string.Empty;

    [ObservableProperty]
    private MetricOption? _selectedMetric;

    [ObservableProperty]
    private TeamCapabilityProfile? _selectedTeamProfile;

    [ObservableProperty]
    private ISeries[] _chartSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    private Axis[] _xAxes = Array.Empty<Axis>();

    [ObservableProperty]
    private Axis[] _yAxes = Array.Empty<Axis>();

    public ObservableCollection<MetricOption> AvailableMetrics { get; } = new();
    public ObservableCollection<TeamCapabilityRowViewModel> TeamRows { get; } = new();

    public bool HasTeams => TeamRows.Count > 0;
    public bool HasNoTeams => TeamRows.Count == 0;
    public bool HasSelectedTeam => SelectedTeamProfile is not null;

    public string SelectedMetricColumnHeader => SelectedMetric?.Label ?? "KEY METRIC";
    public string ChartLegendPrimary => SelectedMetric is null ? "Avg"
        : string.Equals(SelectedMetric.ElementType, "Counter", StringComparison.OrdinalIgnoreCase)
            ? "Avg / Match"
            : "Observed Rate %";
    public bool ShowSecondaryChartLegend =>
        SelectedMetric is not null && string.Equals(SelectedMetric.ElementType, "Counter", StringComparison.OrdinalIgnoreCase);

    public ResponsiveLayoutState Layout { get; }

    public SyncAnalyticsViewModel(
        LocalDatabaseService database,
        SupabaseSyncService supabaseSync,
        BackgroundSyncManager syncManager,
        SeasonConfigService seasonConfigService,
        QrTransferService qrTransfer,
        AnalyticsService analytics,
        ResponsiveLayoutState? layout = null)
    {
        _database = database;
        _supabaseSync = supabaseSync;
        _syncManager = syncManager;
        _seasonConfigService = seasonConfigService;
        _qrTransfer = qrTransfer;
        _analytics = analytics;
        Layout = layout ?? new ResponsiveLayoutState();

        ConfigureEmptyChart();
    }

    partial void OnSelectedMetricChanged(MetricOption? value)
    {
        OnPropertyChanged(nameof(SelectedMetricColumnHeader));
        OnPropertyChanged(nameof(ChartLegendPrimary));
        OnPropertyChanged(nameof(ShowSecondaryChartLegend));

        if (!_isUpdatingMetrics && value is not null)
        {
            RebuildCapabilitiesAndCharts();
        }
    }

    partial void OnSelectedTeamProfileChanged(TeamCapabilityProfile? value)
    {
        OnPropertyChanged(nameof(HasSelectedTeam));
    }

    public async Task RefreshAsync()
    {
        var settings = await _database.GetSettingsAsync();
        ActiveEventKey = settings.EventKey;

        var cachedEvent = await _database.GetCachedEventAsync(ActiveEventKey);
        ActiveEventDisplay = !string.IsNullOrWhiteSpace(cachedEvent?.EventName)
            ? cachedEvent!.EventName
            : ActiveEventKey;

        UnsyncedCount = await _database.GetUnsyncedCountAsync();
        LastSyncDisplay = settings.LastSyncUtc is null
            ? "Never synced"
            : $"Last sync: {settings.LastSyncUtc.Value.ToLocalTime():MMM d, h:mm tt}";

        _cachedRecords = await _database.GetMatchRecordsForEventAsync(ActiveEventKey);
        TotalEventRecords = _cachedRecords.Count;
        _cachedTeams = await _database.GetCachedTeamsAsync(ActiveEventKey);

        SyncMetricOptionsFromConfig();
        RebuildCapabilitiesAndCharts();
    }

    private void SyncMetricOptionsFromConfig()
    {
        _isUpdatingMetrics = true;
        try
        {
            var previousId = SelectedMetric?.ElementId;
            var metrics = _analytics.GetAvailableMetrics(_seasonConfigService.CurrentConfig);

            AvailableMetrics.Clear();
            foreach (var m in metrics)
            {
                AvailableMetrics.Add(m);
            }

            SelectedMetric = AvailableMetrics.FirstOrDefault(m =>
                    string.Equals(m.ElementId, previousId, StringComparison.OrdinalIgnoreCase))
                ?? AvailableMetrics.FirstOrDefault(m =>
                    !m.IsNegativeMetric && string.Equals(m.ElementType, "Counter", StringComparison.OrdinalIgnoreCase))
                ?? AvailableMetrics.FirstOrDefault();

            OnPropertyChanged(nameof(SelectedMetricColumnHeader));
            OnPropertyChanged(nameof(ChartLegendPrimary));
            OnPropertyChanged(nameof(ShowSecondaryChartLegend));
        }
        finally
        {
            _isUpdatingMetrics = false;
        }
    }

    private void RebuildCapabilitiesAndCharts()
    {
        var previousTeamNum = SelectedTeamProfile?.TeamNumber;
        var profiles = _analytics.ComputeTeamCapabilities(
            _cachedRecords,
            _seasonConfigService.CurrentConfig,
            _cachedTeams,
            SelectedMetric?.ElementId);

        TeamRows.Clear();
        foreach (var profile in profiles)
        {
            TeamRows.Add(new TeamCapabilityRowViewModel(profile, OnTeamRowSelected));
        }

        OnPropertyChanged(nameof(HasTeams));
        OnPropertyChanged(nameof(HasNoTeams));

        var rowToSelect = TeamRows.FirstOrDefault(r => r.TeamNumber == previousTeamNum)
                          ?? TeamRows.FirstOrDefault();

        if (rowToSelect is not null)
        {
            OnTeamRowSelected(rowToSelect);
        }
        else
        {
            SelectedTeamProfile = null;
        }

        BuildCharts(profiles);
    }

    private void OnTeamRowSelected(TeamCapabilityRowViewModel selected)
    {
        foreach (var row in TeamRows)
        {
            row.IsSelected = ReferenceEquals(row, selected);
        }

        SelectedTeamProfile = selected.Profile;
    }

    [RelayCommand]
    private async Task SyncAllToCloudAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Pushing unsynced records to Supabase...";
            var result = await _syncManager.TrySyncAsync();
            StatusMessage = result.Message;
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PullEventDataAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var settings = await _database.GetSettingsAsync();
            StatusMessage = $"Pulling cloud records for {ActiveEventDisplay} from Supabase...";
            var result = await _supabaseSync.PullEventRecordsAsync(
                settings.SupabaseUrl,
                settings.SupabaseAnonKey,
                settings.EventKey);
            StatusMessage = result.Message;
            await _syncManager.RefreshStatusAsync();
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task GenerateQrCodeAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var recordsToExport = await _database.GetUnsyncedRecordsAsync();
            var label = "unsynced";
            if (recordsToExport.Count == 0)
            {
                recordsToExport = await _database.GetMatchRecordsForEventAsync(ActiveEventKey);
                label = "event";
            }

            if (recordsToExport.Count == 0)
            {
                StatusMessage = "No local match records to encode into a QR code yet.";
                return;
            }

            var batch = recordsToExport.Take(12).ToList();
            var bundle = _qrTransfer.GenerateQrBundle(batch, pixelsPerModule: 8);

            using var ms = new MemoryStream(bundle.QrPngBytes);
            QrCodeBitmap?.Dispose();
            QrCodeBitmap = new Bitmap(ms);
            QrPayloadText = bundle.EncodedPayload;
            QrSummaryText = $"Encoded {bundle.RecordCount} {label} record(s) · {bundle.CompressedByteLength} chars (GZip + Base64)";
            IsQrModalOpen = true;
            StatusMessage = QrSummaryText;
        }
        catch (Exception ex)
        {
            StatusMessage = $"QR generation failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CloseQrModal() => IsQrModalOpen = false;

    [RelayCommand]
    private void OpenImportModal()
    {
        ImportPayloadInput = string.Empty;
        IsImportModalOpen = true;
    }

    [RelayCommand]
    private void CloseImportModal() => IsImportModalOpen = false;

    [RelayCommand]
    private async Task ImportQrPayloadAsync()
    {
        if (string.IsNullOrWhiteSpace(ImportPayloadInput))
        {
            StatusMessage = "Paste a scanned GS1:... QR payload to import.";
            return;
        }

        IsBusy = true;
        try
        {
            var decoded = _qrTransfer.DecodeRecords(ImportPayloadInput);
            if (decoded.Count == 0)
            {
                StatusMessage = "No records found in the provided QR payload.";
                return;
            }

            var merged = await _database.MergeRemoteRecordsAsync(decoded, markAsSynced: false);
            IsImportModalOpen = false;
            ImportPayloadInput = string.Empty;
            StatusMessage = $"Imported {decoded.Count} record(s) from offline QR transfer ({merged} new/updated).";
            await _syncManager.RefreshStatusAsync();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Invalid QR payload: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ConfigureEmptyChart()
    {
        ChartSeries = Array.Empty<ISeries>();
        XAxes = new[]
        {
            new Axis
            {
                Labels = Array.Empty<string>(),
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                TextSize = 12
            }
        };
        YAxes = new[]
        {
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2E3446")) { StrokeThickness = 1 },
                TextSize = 12
            }
        };
    }

    private void BuildCharts(List<TeamCapabilityProfile> profiles)
    {
        if (profiles.Count == 0 || SelectedMetric is null)
        {
            ConfigureEmptyChart();
            return;
        }

        var topTeams = profiles.Take(10).ToList();
        var labels = topTeams.Select(t => $"#{t.TeamNumber}").ToArray();
        var metricId = SelectedMetric.ElementId;
        var isCounter = string.Equals(SelectedMetric.ElementType, "Counter", StringComparison.OrdinalIgnoreCase);

        if (isCounter)
        {
            var avgValues = topTeams.Select(t =>
                t.ElementStatsById.TryGetValue(metricId, out var s) ? s.Average : 0.0).ToArray();
            var maxValues = topTeams.Select(t =>
                t.ElementStatsById.TryGetValue(metricId, out var s) ? s.Max : 0.0).ToArray();

            var avgColor = SelectedMetric.IsNegativeMetric ? "#F59E0B" : "#F5B82E";
            var maxColor = SelectedMetric.IsNegativeMetric ? "#DC2626" : "#9D65D0";

            ChartSeries = new ISeries[]
            {
                new ColumnSeries<double>
                {
                    Name = "Avg / Match",
                    Values = avgValues,
                    Fill = new SolidColorPaint(SKColor.Parse(avgColor)),
                    MaxBarWidth = 24
                },
                new ColumnSeries<double>
                {
                    Name = "Max",
                    Values = maxValues,
                    Fill = new SolidColorPaint(SKColor.Parse(maxColor)),
                    MaxBarWidth = 24
                }
            };

            YAxes = new[]
            {
                new Axis
                {
                    MinLimit = 0,
                    Name = "Count / Match",
                    NamePaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                    NameTextSize = 12,
                    LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                    SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2E3446")) { StrokeThickness = 1 },
                    TextSize = 12
                }
            };
        }
        else
        {
            var rateValues = topTeams.Select(t =>
                t.ElementStatsById.TryGetValue(metricId, out var s) ? s.ChartValue : 0.0).ToArray();

            var barColor = SelectedMetric.IsNegativeMetric ? "#DC2626" : "#10B981";

            ChartSeries = new ISeries[]
            {
                new ColumnSeries<double>
                {
                    Name = "Observed Rate %",
                    Values = rateValues,
                    Fill = new SolidColorPaint(SKColor.Parse(barColor)),
                    MaxBarWidth = 34
                }
            };

            YAxes = new[]
            {
                new Axis
                {
                    MinLimit = 0,
                    MaxLimit = 100,
                    Name = "Rate (%)",
                    NamePaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                    NameTextSize = 12,
                    LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                    SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#2E3446")) { StrokeThickness = 1 },
                    TextSize = 12
                }
            };
        }

        XAxes = new[]
        {
            new Axis
            {
                Labels = labels,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#F8FAFC")),
                TextSize = 12
            }
        };
    }
}
