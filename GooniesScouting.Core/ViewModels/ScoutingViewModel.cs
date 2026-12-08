using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;
using GooniesScouting.Core.Services;

namespace GooniesScouting.Core.ViewModels;

public sealed partial class ScoutPhaseTabViewModel : ObservableObject
{
    private readonly Action<ScoutPhaseTabViewModel> _onSelect;

    public string Id { get; }
    public string Name { get; }
    public int Index { get; }
    public ObservableCollection<ScoutElementViewModel> Elements { get; }

    [ObservableProperty]
    private bool _isSelected;

    public IBrush BackgroundBrush => IsSelected
        ? new SolidColorBrush(Color.Parse("#5B2C83"))
        : new SolidColorBrush(Color.Parse("#222634"));

    public IBrush BorderBrush => IsSelected
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : new SolidColorBrush(Color.Parse("#2E3446"));

    public IBrush ForegroundBrush => IsSelected
        ? new SolidColorBrush(Color.Parse("#F8FAFC"))
        : new SolidColorBrush(Color.Parse("#94A3B8"));

    public ScoutPhaseTabViewModel(
        string id,
        string name,
        int index,
        IEnumerable<ScoutElementViewModel> elements,
        Action<ScoutPhaseTabViewModel> onSelect)
    {
        Id = id;
        Name = name;
        Index = index;
        Elements = new ObservableCollection<ScoutElementViewModel>(elements);
        _onSelect = onSelect;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(BackgroundBrush));
        OnPropertyChanged(nameof(BorderBrush));
        OnPropertyChanged(nameof(ForegroundBrush));
    }

    [RelayCommand]
    private void Select() => _onSelect(this);
}

public sealed partial class ScoutingViewModel : ObservableObject
{
    private readonly LocalDatabaseService _database;
    private readonly SeasonConfigService _seasonConfigService;
    private readonly BackgroundSyncManager _syncManager;
    private readonly Func<string, string, int, Task<MatchSelectionContext?>> _advanceMatchCallback;
    private readonly Func<Task> _onRecordSavedCallback;
    private readonly Action _navigateToSetup;

    /// <summary>
    /// Live state dictionary updated by all dynamically rendered controls, keyed by each element's id.
    /// </summary>
    public Dictionary<string, object?> Metrics { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private bool _hasActiveMatch;

    [ObservableProperty]
    private string _eventKey = string.Empty;

    [ObservableProperty]
    private string _matchKey = string.Empty;

    [ObservableProperty]
    private string _matchName = "No Match Selected";

    [ObservableProperty]
    private int _teamNumber;

    [ObservableProperty]
    private string _teamName = string.Empty;

    [ObservableProperty]
    private string _alliance = "Red";

    [ObservableProperty]
    private int _stationSlot = 1;

    [ObservableProperty]
    private string _scouterName = string.Empty;

    [ObservableProperty]
    private int _autoActionsCount;

    [ObservableProperty]
    private int _teleOpActionsCount;

    [ObservableProperty]
    private int _endgameActionsCount;

    [ObservableProperty]
    private int _loggedActionsCount;

    [ObservableProperty]
    private string _saveBannerMessage = string.Empty;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private ScoutPhaseTabViewModel? _selectedPhase;

    public ObservableCollection<ScoutPhaseTabViewModel> Phases { get; } = new();

    public bool HasSaveBanner => !string.IsNullOrWhiteSpace(SaveBannerMessage);
    public bool IsTeam8777 => TeamNumber == 8777;
    public string AllianceLabel => $"{Alliance.ToUpperInvariant()} ALLIANCE · SLOT {StationSlot}";
    public string SeasonHeaderBadge => $"{_seasonConfigService.CurrentConfig.SeasonKey} {_seasonConfigService.CurrentConfig.GameName}";

    public IBrush AllianceBannerBrush => string.Equals(Alliance, "Red", StringComparison.OrdinalIgnoreCase)
        ? new SolidColorBrush(Color.Parse("#DC2626"))
        : new SolidColorBrush(Color.Parse("#2563EB"));

    public IBrush AllianceBannerTintBrush => string.Equals(Alliance, "Red", StringComparison.OrdinalIgnoreCase)
        ? new SolidColorBrush(Color.Parse("#3B1419"))
        : new SolidColorBrush(Color.Parse("#132347"));

    public ResponsiveLayoutState Layout { get; }

    public bool CanGoPreviousPhase => SelectedPhase is not null && SelectedPhase.Index > 0;
    public bool CanGoNextPhase => SelectedPhase is not null && SelectedPhase.Index < Phases.Count - 1;

    public ScoutingViewModel(
        LocalDatabaseService database,
        SeasonConfigService seasonConfigService,
        BackgroundSyncManager syncManager,
        Func<string, string, int, Task<MatchSelectionContext?>> advanceMatchCallback,
        Func<Task> onRecordSavedCallback,
        Action navigateToSetup,
        ResponsiveLayoutState? layout = null)
    {
        _database = database;
        _seasonConfigService = seasonConfigService;
        _syncManager = syncManager;
        _advanceMatchCallback = advanceMatchCallback;
        _onRecordSavedCallback = onRecordSavedCallback;
        _navigateToSetup = navigateToSetup;
        Layout = layout ?? new ResponsiveLayoutState();

        _seasonConfigService.ConfigUpdated += (_, _) =>
        {
            OnPropertyChanged(nameof(SeasonHeaderBadge));
            if (HasActiveMatch)
            {
                BuildDynamicForm();
            }
        };
    }

    public void LoadMatch(MatchSelectionContext context, string? bannerMessage = null)
    {
        EventKey = context.EventKey;
        MatchKey = context.MatchKey;
        MatchName = context.MatchName;
        TeamNumber = context.TeamNumber;
        TeamName = context.TeamName;
        Alliance = context.Alliance;
        StationSlot = context.StationSlot;
        ScouterName = context.ScouterName;
        HasActiveMatch = true;
        SaveBannerMessage = bannerMessage ?? string.Empty;

        OnPropertyChanged(nameof(IsTeam8777));
        OnPropertyChanged(nameof(AllianceLabel));
        OnPropertyChanged(nameof(AllianceBannerBrush));
        OnPropertyChanged(nameof(AllianceBannerTintBrush));
        OnPropertyChanged(nameof(SeasonHeaderBadge));

        Metrics = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        BuildDynamicForm();
        RecalculateActivity();
    }

    partial void OnSaveBannerMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasSaveBanner));
    }

    partial void OnSelectedPhaseChanged(ScoutPhaseTabViewModel? value)
    {
        OnPropertyChanged(nameof(CanGoPreviousPhase));
        OnPropertyChanged(nameof(CanGoNextPhase));
    }

    private void BuildDynamicForm()
    {
        Phases.Clear();
        var config = _seasonConfigService.CurrentConfig;

        for (var i = 0; i < config.Phases.Count; i++)
        {
            var phase = config.Phases[i];
            var elementVms = phase.Elements.Select(e =>
                new ScoutElementViewModel(e, Metrics, Alliance, RecalculateActivity));

            var phaseTab = new ScoutPhaseTabViewModel(
                phase.Id,
                phase.Name,
                i,
                elementVms,
                SelectPhase);
            Phases.Add(phaseTab);
        }

        if (Phases.Count > 0)
        {
            SelectPhase(Phases[0]);
        }
    }

    private void SelectPhase(ScoutPhaseTabViewModel phase)
    {
        foreach (var p in Phases)
        {
            p.IsSelected = ReferenceEquals(p, phase);
        }

        SelectedPhase = phase;
    }

    private void RecalculateActivity()
    {
        var autoCount = 0;
        var teleOpCount = 0;
        var endgameCount = 0;

        foreach (var phase in _seasonConfigService.CurrentConfig.Phases)
        {
            var phaseCount = 0;
            foreach (var element in phase.Elements)
            {
                if (!Metrics.TryGetValue(element.Id, out var raw) || raw is null)
                {
                    continue;
                }

                var type = element.Type.Trim().ToLowerInvariant();
                switch (type)
                {
                    case "counter":
                        phaseCount += Math.Max(0, (int)Math.Round(SeasonConfigService.ConvertToDouble(raw)));
                        break;
                    case "boolean":
                        if (SeasonConfigService.ConvertToBool(raw)) phaseCount++;
                        break;
                    case "selector":
                        var val = raw.ToString()?.Trim();
                        var baseline = element.Options?.FirstOrDefault() ?? "None";
                        if (!string.IsNullOrWhiteSpace(val) &&
                            !string.Equals(val, baseline, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(val, "None", StringComparison.OrdinalIgnoreCase))
                        {
                            phaseCount++;
                        }

                        break;
                    case "text":
                        if (!string.IsNullOrWhiteSpace(raw.ToString())) phaseCount++;
                        break;
                }
            }

            var key = $"{phase.Id} {phase.Name}".ToLowerInvariant();
            if (key.Contains("auto"))
                autoCount += phaseCount;
            else if (key.Contains("end"))
                endgameCount += phaseCount;
            else
                teleOpCount += phaseCount;
        }

        AutoActionsCount = autoCount;
        TeleOpActionsCount = teleOpCount;
        EndgameActionsCount = endgameCount;
        LoggedActionsCount = autoCount + teleOpCount + endgameCount;
    }

    [RelayCommand]
    private void PreviousPhase()
    {
        if (SelectedPhase is not null && SelectedPhase.Index > 0)
        {
            SelectPhase(Phases[SelectedPhase.Index - 1]);
        }
    }

    [RelayCommand]
    private void NextPhase()
    {
        if (SelectedPhase is not null && SelectedPhase.Index + 1 < Phases.Count)
        {
            SelectPhase(Phases[SelectedPhase.Index + 1]);
        }
    }

    [RelayCommand]
    private void ResetForm()
    {
        if (!HasActiveMatch) return;
        Metrics = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        BuildDynamicForm();
        RecalculateActivity();
        SaveBannerMessage = "Form reset to defaults.";
    }

    [RelayCommand]
    private void BackToSetup()
    {
        _navigateToSetup();
    }

    [RelayCommand]
    private async Task SaveMatchAsync()
    {
        if (!HasActiveMatch || IsSaving)
        {
            return;
        }

        IsSaving = true;
        try
        {
            var record = new MatchScoutRecord
            {
                RecordId = Guid.NewGuid(),
                EventKey = EventKey,
                MatchKey = MatchKey,
                TeamNumber = TeamNumber,
                Alliance = Alliance,
                ScouterName = string.IsNullOrWhiteSpace(ScouterName) ? "Goonies Scouter" : ScouterName,
                MetricsJson = MetricsJsonHelper.SerializeMetrics(Metrics),
                UpdatedAtUtc = DateTime.UtcNow,
                IsSynced = false
            };

            await _database.SaveMatchRecordAsync(record);

            var savedSummary = $"Saved {MatchName} · Team #{TeamNumber} ({LoggedActionsCount} actions logged) to SQLite.";

            // Opportunistic background sync (non-blocking)
            _ = Task.Run(async () =>
            {
                await _syncManager.RefreshStatusAsync();
                await _syncManager.TrySyncAsync();
            });

            await _onRecordSavedCallback();

            // Advance automatically to the next qualification match in the same alliance slot
            var nextContext = await _advanceMatchCallback(MatchKey, Alliance, StationSlot);
            if (nextContext is not null)
            {
                LoadMatch(nextContext, $"{savedSummary} Ready for {nextContext.MatchName} · Team #{nextContext.TeamNumber}.");
            }
            else
            {
                SaveBannerMessage = $"{savedSummary} End of cached schedule reached.";
                Metrics = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                BuildDynamicForm();
                RecalculateActivity();
            }
        }
        finally
        {
            IsSaving = false;
        }
    }
}
