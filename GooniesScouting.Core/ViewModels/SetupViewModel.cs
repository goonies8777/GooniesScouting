using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;
using GooniesScouting.Core.Services;

namespace GooniesScouting.Core.ViewModels;

public sealed partial class MatchScheduleItemViewModel : ObservableObject
{
    private readonly Func<MatchScheduleItemViewModel, Task> _onSelect;

    public CachedMatch Match { get; }
    public string MatchKey => Match.MatchKey;
    public string MatchName => Match.MatchName;
    public int MatchNumber => Match.MatchNumber;
    public string ScheduledTime => string.IsNullOrWhiteSpace(Match.ScheduledTime) ? "Scheduled" : Match.ScheduledTime;
    public string RedSummary { get; }
    public string BlueSummary { get; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private int _scoutedRecordsCount;

    public bool HasScoutedRecords => ScoutedRecordsCount > 0;
    public string ScoutedBadgeText => $"{ScoutedRecordsCount} scouted";

    public IBrush RowBackground => IsSelected
        ? new SolidColorBrush(Color.Parse("#2E1447"))
        : new SolidColorBrush(Color.Parse("#222634"));

    public IBrush RowBorder => IsSelected
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : new SolidColorBrush(Color.Parse("#2E3446"));

    public MatchScheduleItemViewModel(
        CachedMatch match,
        string redSummary,
        string blueSummary,
        int scoutedCount,
        Func<MatchScheduleItemViewModel, Task> onSelect)
    {
        Match = match;
        RedSummary = redSummary;
        BlueSummary = blueSummary;
        _scoutedRecordsCount = scoutedCount;
        _onSelect = onSelect;
    }

    [RelayCommand]
    private Task SelectAsync() => _onSelect(this);

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorder));
    }

    partial void OnScoutedRecordsCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasScoutedRecords));
        OnPropertyChanged(nameof(ScoutedBadgeText));
    }
}

public sealed partial class AllianceTeamButtonViewModel : ObservableObject
{
    private readonly Action<AllianceTeamButtonViewModel> _onSelect;

    public int TeamNumber { get; }
    public string TeamName { get; }
    public string Alliance { get; }
    public int StationSlot { get; }
    public bool IsTeam8777 => TeamNumber == 8777;
    public bool AlreadyScouted { get; }

    public string StationLabel => $"{Alliance.ToUpperInvariant()} {StationSlot}";

    [ObservableProperty]
    private bool _isSelected;

    public IBrush BackgroundBrush
    {
        get
        {
            var isRed = string.Equals(Alliance, "Red", StringComparison.OrdinalIgnoreCase);
            if (IsSelected)
            {
                return new SolidColorBrush(Color.Parse(isRed ? "#DC2626" : "#2563EB"));
            }

            return new SolidColorBrush(Color.Parse(isRed ? "#3B1419" : "#132347"));
        }
    }

    public IBrush BorderBrush
    {
        get
        {
            var isRed = string.Equals(Alliance, "Red", StringComparison.OrdinalIgnoreCase);
            if (IsSelected)
            {
                return new SolidColorBrush(Color.Parse("#F5B82E"));
            }

            return new SolidColorBrush(Color.Parse(isRed ? "#DC2626" : "#2563EB"));
        }
    }

    public AllianceTeamButtonViewModel(
        int teamNumber,
        string teamName,
        string alliance,
        int stationSlot,
        bool alreadyScouted,
        Action<AllianceTeamButtonViewModel> onSelect)
    {
        TeamNumber = teamNumber;
        TeamName = teamName;
        Alliance = alliance;
        StationSlot = stationSlot;
        AlreadyScouted = alreadyScouted;
        _onSelect = onSelect;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(BackgroundBrush));
        OnPropertyChanged(nameof(BorderBrush));
    }

    [RelayCommand]
    private void Select() => _onSelect(this);
}

public sealed record EventOptionViewModel(
    string EventKey,
    string EventName,
    string RegionKey,
    string SeasonKey,
    string StartDate,
    bool IsMatchDataCached)
{
    public string DisplayName => string.IsNullOrWhiteSpace(EventName) ? EventKey : EventName;
    public override string ToString() => DisplayName;
}

public sealed record MatchSelectionContext(
    string EventKey,
    string MatchKey,
    string MatchName,
    int TeamNumber,
    string TeamName,
    string Alliance,
    int StationSlot,
    string ScouterName);

public sealed partial class SetupViewModel : ObservableObject
{
    private readonly LocalDatabaseService _database;
    private readonly ToaApiService _toaApi;
    private readonly SeasonConfigService _seasonConfig;
    private readonly ConnectivityService _connectivity;
    private readonly Action<MatchSelectionContext> _onStartScouting;
    private readonly Func<Task> _onSettingsOrDataChanged;

    private List<MatchScheduleItemViewModel> _allMatches = new();
    private Dictionary<int, string> _teamNames = new();
    private bool _isUpdatingEventList;

    [ObservableProperty]
    private string _eventKey = "2526-FIM-CMP1";

    [ObservableProperty]
    private string _regionKey = string.Empty;

    [ObservableProperty]
    private EventOptionViewModel? _selectedEventOption;

    [ObservableProperty]
    private string _scouterName = string.Empty;

    [ObservableProperty]
    private string _toaApiKey = string.Empty;

    [ObservableProperty]
    private string _toaAppOrigin = "GooniesScouting-8777";

    [ObservableProperty]
    private string _supabaseUrl = string.Empty;

    [ObservableProperty]
    private string _supabaseAnonKey = string.Empty;

    [ObservableProperty]
    private string _seasonConfigUrl = string.Empty;

    [ObservableProperty]
    private bool _isSettingsOpen;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Enter an Event Key to cache from TOA, or load the offline sample event.";

    [ObservableProperty]
    private string _cachedEventBanner = "No event cached yet";

    [ObservableProperty]
    private string _configSourceText = string.Empty;

    [ObservableProperty]
    private string _matchFilterText = string.Empty;

    [ObservableProperty]
    private MatchScheduleItemViewModel? _selectedMatch;

    [ObservableProperty]
    private AllianceTeamButtonViewModel? _selectedTeamButton;

    public ObservableCollection<EventOptionViewModel> AvailableEvents { get; } = new();
    public ObservableCollection<MatchScheduleItemViewModel> FilteredMatches { get; } = new();
    public ObservableCollection<AllianceTeamButtonViewModel> RedAllianceTeams { get; } = new();
    public ObservableCollection<AllianceTeamButtonViewModel> BlueAllianceTeams { get; } = new();

    public string EventSelectorLabel => string.IsNullOrWhiteSpace(RegionKey)
        ? "TOA EVENT (ALL REGIONS)"
        : $"TOA EVENT (REGION: {RegionKey.Trim().ToUpperInvariant()})";

    public string EventPlaceholderText => AvailableEvents.Count > 0
        ? "Select an event..."
        : "Configure TOA API Key in Settings or load Sample Event";

    public bool HasSelectedTeam => SelectedMatch is not null && SelectedTeamButton is not null;

    public ResponsiveLayoutState Layout { get; }

    public string StartScoutingButtonText => HasSelectedTeam
        ? $"START SCOUTING #{SelectedTeamButton!.TeamNumber} ({SelectedTeamButton.Alliance.ToUpperInvariant()}) →"
        : "SELECT A ROBOT ABOVE TO SCOUT";

    public SetupViewModel(
        LocalDatabaseService database,
        ToaApiService toaApi,
        SeasonConfigService seasonConfig,
        ConnectivityService connectivity,
        Action<MatchSelectionContext> onStartScouting,
        Func<Task> onSettingsOrDataChanged,
        ResponsiveLayoutState? layout = null)
    {
        _database = database;
        _toaApi = toaApi;
        _seasonConfig = seasonConfig;
        _connectivity = connectivity;
        _onStartScouting = onStartScouting;
        _onSettingsOrDataChanged = onSettingsOrDataChanged;
        Layout = layout ?? new ResponsiveLayoutState();
    }

    public async Task InitializeAsync()
    {
        var settings = await _database.GetSettingsAsync();
        EventKey = string.IsNullOrWhiteSpace(settings.EventKey) ? "2526-FIM-CMP1" : settings.EventKey;
        RegionKey = settings.RegionKey ?? string.Empty;
        ScouterName = settings.ScouterName;
        ToaApiKey = settings.ToaApiKey;
        ToaAppOrigin = string.IsNullOrWhiteSpace(settings.ToaAppOrigin) ? "GooniesScouting-8777" : settings.ToaAppOrigin;
        SupabaseUrl = settings.SupabaseUrl;
        SupabaseAnonKey = settings.SupabaseAnonKey;
        SeasonConfigUrl = settings.SeasonConfigUrl;
        ConfigSourceText = _seasonConfig.ConfigSourceDescription;

        await LoadAvailableEventsFromCacheAsync();

        if (_connectivity.IsOnline && !string.IsNullOrWhiteSpace(ToaApiKey))
        {
            await RefreshAvailableEventsFromToaAsync();
        }

        await LoadCachedScheduleAsync();
    }

    partial void OnRegionKeyChanged(string value)
    {
        OnPropertyChanged(nameof(EventSelectorLabel));
    }

    partial void OnSelectedEventOptionChanged(EventOptionViewModel? value)
    {
        if (_isUpdatingEventList || value is null)
        {
            return;
        }

        if (!string.Equals(EventKey, value.EventKey, StringComparison.OrdinalIgnoreCase))
        {
            EventKey = value.EventKey;
            _ = HandleEventSelectionChangedAsync();
        }
    }

    private async Task HandleEventSelectionChangedAsync()
    {
        await PersistSettingsAsync();
        await LoadCachedScheduleAsync();
        await _onSettingsOrDataChanged();
    }

    partial void OnMatchFilterTextChanged(string value)
    {
        ApplyMatchFilter();
    }

    partial void OnSelectedTeamButtonChanged(AllianceTeamButtonViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedTeam));
        OnPropertyChanged(nameof(StartScoutingButtonText));
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        IsBusy = true;
        try
        {
            await PersistSettingsAsync();
            await _seasonConfig.LoadConfigAsync(SeasonConfigUrl, _connectivity.IsOnline);
            ConfigSourceText = _seasonConfig.ConfigSourceDescription;
            IsSettingsOpen = false;

            if (_connectivity.IsOnline && !string.IsNullOrWhiteSpace(ToaApiKey))
            {
                await RefreshAvailableEventsFromToaAsync();
            }
            else
            {
                await LoadAvailableEventsFromCacheAsync();
                StatusMessage = $"Settings saved · Config: {ConfigSourceText}";
            }

            await LoadCachedScheduleAsync();
            await _onSettingsOrDataChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshEventsAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            await PersistSettingsAsync();
            if (!_connectivity.IsOnline)
            {
                await LoadAvailableEventsFromCacheAsync();
                StatusMessage = $"Offline mode: showing {AvailableEvents.Count} cached event(s).";
                return;
            }

            await RefreshAvailableEventsFromToaAsync();
            await LoadCachedScheduleAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoadCacheEventAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (SelectedEventOption is not null)
            {
                EventKey = SelectedEventOption.EventKey;
            }

            await PersistSettingsAsync();

            if (string.IsNullOrWhiteSpace(EventKey))
            {
                StatusMessage = "Select an event from the dropdown first (or refresh events from TOA).";
                return;
            }

            if (!_connectivity.IsOnline)
            {
                await LoadCachedScheduleAsync();
                StatusMessage = _allMatches.Count > 0
                    ? $"Offline mode: loaded {_allMatches.Count} cached match(es) for {SelectedEventOption?.DisplayName ?? EventKey} from SQLite."
                    : "Device is offline and no cached matches exist for the selected event.";
                return;
            }

            var displayLabel = SelectedEventOption?.DisplayName ?? EventKey;
            StatusMessage = $"Downloading {displayLabel} from The Orange Alliance...";
            var result = await _toaApi.FetchAndCacheEventAsync(EventKey, ToaApiKey, ToaAppOrigin);
            StatusMessage = result.Message;

            if (result.Success)
            {
                await LoadAvailableEventsFromCacheAsync();
                await LoadCachedScheduleAsync();
                await _onSettingsOrDataChanged();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoadSampleEventAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var region = string.IsNullOrWhiteSpace(RegionKey) ? "FIM" : RegionKey.Trim().ToUpperInvariant();
            var key = $"2526-{region}-CMP1";
            EventKey = key;
            await PersistSettingsAsync();

            var result = await _toaApi.SeedSampleEventAsync(key);
            StatusMessage = result.Message;
            await LoadAvailableEventsFromCacheAsync();
            await LoadCachedScheduleAsync();
            await _onSettingsOrDataChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAvailableEventsFromToaAsync()
    {
        var regionLabel = string.IsNullOrWhiteSpace(RegionKey) ? "all regions" : RegionKey.Trim().ToUpperInvariant();
        StatusMessage = $"Fetching available TOA events ({regionLabel})...";

        var result = await _toaApi.FetchAndCacheAvailableEventsAsync(
            ToaApiKey,
            ToaAppOrigin,
            RegionKey,
            _seasonConfig.CurrentConfig.SeasonKey);

        PopulateAvailableEvents(result.Events);
        StatusMessage = result.Message;
    }

    private async Task LoadAvailableEventsFromCacheAsync()
    {
        var events = await _database.GetAvailableEventsAsync(RegionKey);
        PopulateAvailableEvents(events);
    }

    private void PopulateAvailableEvents(List<CachedEvent> events)
    {
        _isUpdatingEventList = true;
        try
        {
            AvailableEvents.Clear();
            foreach (var evt in events)
            {
                AvailableEvents.Add(new EventOptionViewModel(
                    evt.EventKey,
                    evt.EventName,
                    evt.RegionKey,
                    evt.SeasonKey,
                    evt.StartDate,
                    evt.IsMatchDataCached));
            }

            var matching = AvailableEvents.FirstOrDefault(e =>
                string.Equals(e.EventKey, EventKey, StringComparison.OrdinalIgnoreCase))
                ?? AvailableEvents.FirstOrDefault();

            SelectedEventOption = matching;
            if (matching is not null)
            {
                EventKey = matching.EventKey;
            }

            OnPropertyChanged(nameof(EventPlaceholderText));
        }
        finally
        {
            _isUpdatingEventList = false;
        }
    }

    [RelayCommand]
    private async Task SelectMatchAsync(MatchScheduleItemViewModel? item)
    {
        if (item is null) return;

        foreach (var m in _allMatches)
        {
            m.IsSelected = ReferenceEquals(m, item);
        }

        SelectedMatch = item;
        SelectedTeamButton = null;
        await PopulateAllianceButtonsAsync(item.MatchKey);
    }

    [RelayCommand]
    private async Task StartScoutingAsync()
    {
        if (SelectedMatch is null || SelectedTeamButton is null)
        {
            StatusMessage = "Select a match and tap a Red or Blue robot first.";
            return;
        }

        await PersistSettingsAsync();

        var context = new MatchSelectionContext(
            EventKey.Trim(),
            SelectedMatch.MatchKey,
            SelectedMatch.MatchName,
            SelectedTeamButton.TeamNumber,
            SelectedTeamButton.TeamName,
            SelectedTeamButton.Alliance,
            SelectedTeamButton.StationSlot,
            string.IsNullOrWhiteSpace(ScouterName) ? "Goonies Scouter" : ScouterName.Trim());

        _onStartScouting(context);
    }

    public async Task LoadCachedScheduleAsync()
    {
        var key = EventKey.Trim();
        var cachedEvent = await _database.GetCachedEventAsync(key);
        var teams = await _database.GetCachedTeamsAsync(key);
        var matches = await _database.GetCachedMatchesAsync(key);
        var participants = await _database.GetEventParticipantsAsync(key);
        var records = await _database.GetMatchRecordsForEventAsync(key);

        _teamNames = teams.ToDictionary(t => t.TeamNumber, t => t.TeamName);

        var participantsByMatch = participants
            .GroupBy(p => p.MatchKey)
            .ToDictionary(g => g.Key, g => g.ToList());

        var recordCountByMatch = records
            .GroupBy(r => r.MatchKey)
            .ToDictionary(g => g.Key, g => g.Count());

        if (cachedEvent is not null && (cachedEvent.IsMatchDataCached || matches.Count > 0 || teams.Count > 0))
        {
            CachedEventBanner = $"{cachedEvent.EventName} · {teams.Count} Teams · {matches.Count} Matches (Offline Ready)";
        }
        else if (SelectedEventOption is not null)
        {
            CachedEventBanner = $"{SelectedEventOption.DisplayName} — tap 'Load / Cache Event (TOA)' to download teams & matches";
        }
        else
        {
            CachedEventBanner = "No event selected — refresh TOA events or load Sample Event";
        }

        var previouslySelectedKey = SelectedMatch?.MatchKey;
        _allMatches = new List<MatchScheduleItemViewModel>(matches.Count);

        foreach (var m in matches)
        {
            participantsByMatch.TryGetValue(m.MatchKey, out var mp);
            mp ??= new List<CachedMatchParticipant>();

            var red = string.Join(" · ", mp
                .Where(p => string.Equals(p.Alliance, "Red", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Station)
                .Select(p => p.TeamNumber));

            var blue = string.Join(" · ", mp
                .Where(p => string.Equals(p.Alliance, "Blue", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Station)
                .Select(p => p.TeamNumber));

            recordCountByMatch.TryGetValue(m.MatchKey, out var scoutedCount);
            _allMatches.Add(new MatchScheduleItemViewModel(
                m,
                string.IsNullOrEmpty(red) ? "TBD" : red,
                string.IsNullOrEmpty(blue) ? "TBD" : blue,
                scoutedCount,
                SelectMatchAsync));
        }

        ApplyMatchFilter();

        var matchToSelect = _allMatches.FirstOrDefault(m => m.MatchKey == previouslySelectedKey)
                            ?? _allMatches.FirstOrDefault();

        if (matchToSelect is not null)
        {
            await SelectMatchAsync(matchToSelect);
        }
        else
        {
            SelectedMatch = null;
            RedAllianceTeams.Clear();
            BlueAllianceTeams.Clear();
            SelectedTeamButton = null;
        }
    }

    private void ApplyMatchFilter()
    {
        FilteredMatches.Clear();
        var filter = MatchFilterText.Trim();
        var query = string.IsNullOrEmpty(filter)
            ? _allMatches
            : _allMatches.Where(m =>
                m.MatchName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                m.RedSummary.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                m.BlueSummary.Contains(filter, StringComparison.OrdinalIgnoreCase));

        foreach (var item in query)
        {
            FilteredMatches.Add(item);
        }
    }

    private async Task PopulateAllianceButtonsAsync(string matchKey)
    {
        RedAllianceTeams.Clear();
        BlueAllianceTeams.Clear();

        var participants = await _database.GetMatchParticipantsAsync(matchKey);
        var existingRecords = await _database.GetMatchRecordsForEventAsync(EventKey.Trim());
        var scoutedTeamsInMatch = existingRecords
            .Where(r => r.MatchKey == matchKey)
            .Select(r => r.TeamNumber)
            .ToHashSet();

        foreach (var p in participants.Where(x => string.Equals(x.Alliance, "Red", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Station))
        {
            var name = _teamNames.TryGetValue(p.TeamNumber, out var n) ? n : $"Team {p.TeamNumber}";
            RedAllianceTeams.Add(new AllianceTeamButtonViewModel(
                p.TeamNumber,
                name,
                "Red",
                p.StationSlot,
                scoutedTeamsInMatch.Contains(p.TeamNumber),
                OnTeamButtonTapped));
        }

        foreach (var p in participants.Where(x => string.Equals(x.Alliance, "Blue", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Station))
        {
            var name = _teamNames.TryGetValue(p.TeamNumber, out var n) ? n : $"Team {p.TeamNumber}";
            BlueAllianceTeams.Add(new AllianceTeamButtonViewModel(
                p.TeamNumber,
                name,
                "Blue",
                p.StationSlot,
                scoutedTeamsInMatch.Contains(p.TeamNumber),
                OnTeamButtonTapped));
        }
    }

    private void OnTeamButtonTapped(AllianceTeamButtonViewModel tapped)
    {
        foreach (var btn in RedAllianceTeams)
        {
            btn.IsSelected = ReferenceEquals(btn, tapped);
        }

        foreach (var btn in BlueAllianceTeams)
        {
            btn.IsSelected = ReferenceEquals(btn, tapped);
        }

        SelectedTeamButton = tapped;
    }

    /// <summary>
    /// Called after saving a match to seamlessly advance to the next qualification match and same alliance slot.
    /// </summary>
    public async Task<MatchSelectionContext?> AdvanceToNextMatchAsync(
        string completedMatchKey,
        string preferredAlliance,
        int preferredSlot)
    {
        await LoadCachedScheduleAsync();

        var idx = _allMatches.FindIndex(m => m.MatchKey == completedMatchKey);
        if (idx < 0 || idx + 1 >= _allMatches.Count)
        {
            return null;
        }

        var nextMatch = _allMatches[idx + 1];
        await SelectMatchAsync(nextMatch);

        var alliancePool = string.Equals(preferredAlliance, "Red", StringComparison.OrdinalIgnoreCase)
            ? RedAllianceTeams
            : BlueAllianceTeams;

        var nextRobot = alliancePool.FirstOrDefault(t => t.StationSlot == preferredSlot)
                        ?? alliancePool.FirstOrDefault();

        if (nextRobot is null)
        {
            return null;
        }

        OnTeamButtonTapped(nextRobot);

        return new MatchSelectionContext(
            EventKey.Trim(),
            nextMatch.MatchKey,
            nextMatch.MatchName,
            nextRobot.TeamNumber,
            nextRobot.TeamName,
            nextRobot.Alliance,
            nextRobot.StationSlot,
            string.IsNullOrWhiteSpace(ScouterName) ? "Goonies Scouter" : ScouterName.Trim());
    }

    private async Task PersistSettingsAsync()
    {
        var current = await _database.GetSettingsAsync();
        current.EventKey = EventKey.Trim();
        current.RegionKey = RegionKey.Trim().ToUpperInvariant();
        current.ScouterName = ScouterName.Trim();
        current.ToaApiKey = ToaApiKey.Trim();
        current.ToaAppOrigin = string.IsNullOrWhiteSpace(ToaAppOrigin) ? "GooniesScouting-8777" : ToaAppOrigin.Trim();
        current.SupabaseUrl = SupabaseUrl.Trim();
        current.SupabaseAnonKey = SupabaseAnonKey.Trim();
        current.SeasonConfigUrl = SeasonConfigUrl.Trim();
        await _database.SaveSettingsAsync(current);
    }
}
