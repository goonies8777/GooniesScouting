using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Services;

namespace GooniesScouting.Core.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly LocalDatabaseService _database;
    private readonly ConnectivityService _connectivity;
    private readonly SeasonConfigService _seasonConfig;
    private readonly ToaApiService _toaApi;
    private readonly SupabaseSyncService _supabaseSync;
    private readonly BackgroundSyncManager _syncManager;
    private readonly QrTransferService _qrTransfer;
    private readonly AnalyticsService _analytics;

    public ResponsiveLayoutState Layout { get; } = new();
    public SetupViewModel SetupVm { get; }
    public ScoutingViewModel ScoutingVm { get; }
    public SyncAnalyticsViewModel AnalyticsVm { get; }

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private bool _isOnline;

    [ObservableProperty]
    private int _unsyncedCount;

    [ObservableProperty]
    private string _syncBadgeText = "Initializing...";

    [ObservableProperty]
    private string _seasonBadgeText = "2627 · BIOBUZZ";

    public bool IsSetupActive => SelectedTabIndex == 0;
    public bool IsScoutActive => SelectedTabIndex == 1;
    public bool IsAnalyticsActive => SelectedTabIndex == 2;

    public IBrush SyncDotBrush => IsOnline && UnsyncedCount == 0
        ? new SolidColorBrush(Color.Parse("#10B981"))
        : new SolidColorBrush(Color.Parse("#F59E0B"));

    public IBrush SyncPillBorderBrush => IsOnline && UnsyncedCount == 0
        ? new SolidColorBrush(Color.Parse("#10B981"))
        : new SolidColorBrush(Color.Parse("#F59E0B"));

    public IBrush SetupTabBackground => IsSetupActive
        ? new SolidColorBrush(Color.Parse("#2E1447"))
        : Brushes.Transparent;

    public IBrush SetupTabBorder => IsSetupActive
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : Brushes.Transparent;

    public IBrush ScoutTabBackground => IsScoutActive
        ? new SolidColorBrush(Color.Parse("#2E1447"))
        : Brushes.Transparent;

    public IBrush ScoutTabBorder => IsScoutActive
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : Brushes.Transparent;

    public IBrush AnalyticsTabBackground => IsAnalyticsActive
        ? new SolidColorBrush(Color.Parse("#2E1447"))
        : Brushes.Transparent;

    public IBrush AnalyticsTabBorder => IsAnalyticsActive
        ? new SolidColorBrush(Color.Parse("#F5B82E"))
        : Brushes.Transparent;

    public MainViewModel()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _database = new LocalDatabaseService();
        _connectivity = new ConnectivityService();
        _seasonConfig = new SeasonConfigService(_httpClient);
        _toaApi = new ToaApiService(_httpClient, _database);
        _supabaseSync = new SupabaseSyncService(_httpClient, _database);
        _syncManager = new BackgroundSyncManager(_database, _supabaseSync, _connectivity);
        _qrTransfer = new QrTransferService();
        _analytics = new AnalyticsService();

        AnalyticsVm = new SyncAnalyticsViewModel(
            _database,
            _supabaseSync,
            _syncManager,
            _seasonConfig,
            _qrTransfer,
            _analytics,
            Layout);

        SetupVm = new SetupViewModel(
            _database,
            _toaApi,
            _seasonConfig,
            _connectivity,
            OnStartScoutingFromSetup,
            OnDataOrSettingsChangedAsync,
            Layout);

        ScoutingVm = new ScoutingViewModel(
            _database,
            _seasonConfig,
            _syncManager,
            (matchKey, alliance, slot) => SetupVm.AdvanceToNextMatchAsync(matchKey, alliance, slot),
            () => AnalyticsVm.RefreshAsync(),
            () => SelectedTabIndex = 0,
            Layout);

        _syncManager.StatusChanged += OnSyncStatusChanged;
        _seasonConfig.ConfigUpdated += (_, cfg) =>
        {
            Dispatcher.UIThread.Post(() => SeasonBadgeText = $"{cfg.SeasonKey} · {cfg.GameName}");
        };
    }

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        var settings = await _database.GetSettingsAsync();

        var cfg = await _seasonConfig.LoadConfigAsync(settings.SeasonConfigUrl, _connectivity.IsOnline);
        SeasonBadgeText = $"{cfg.SeasonKey} · {cfg.GameName}";

        await SetupVm.InitializeAsync();
        await AnalyticsVm.RefreshAsync();

        _syncManager.Start();
        await _syncManager.RefreshStatusAsync();
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsSetupActive));
        OnPropertyChanged(nameof(IsScoutActive));
        OnPropertyChanged(nameof(IsAnalyticsActive));
        OnPropertyChanged(nameof(SetupTabBackground));
        OnPropertyChanged(nameof(SetupTabBorder));
        OnPropertyChanged(nameof(ScoutTabBackground));
        OnPropertyChanged(nameof(ScoutTabBorder));
        OnPropertyChanged(nameof(AnalyticsTabBackground));
        OnPropertyChanged(nameof(AnalyticsTabBorder));

        if (value == 2)
        {
            _ = AnalyticsVm.RefreshAsync();
        }
    }

    partial void OnIsOnlineChanged(bool value)
    {
        OnPropertyChanged(nameof(SyncDotBrush));
        OnPropertyChanged(nameof(SyncPillBorderBrush));
    }

    partial void OnUnsyncedCountChanged(int value)
    {
        OnPropertyChanged(nameof(SyncDotBrush));
        OnPropertyChanged(nameof(SyncPillBorderBrush));
    }

    [RelayCommand]
    private void SelectSetupTab() => SelectedTabIndex = 0;

    [RelayCommand]
    private void SelectScoutTab() => SelectedTabIndex = 1;

    [RelayCommand]
    private void SelectAnalyticsTab() => SelectedTabIndex = 2;

    private void OnStartScoutingFromSetup(MatchSelectionContext context)
    {
        ScoutingVm.LoadMatch(context);
        SelectedTabIndex = 1;
    }

    private async Task OnDataOrSettingsChangedAsync()
    {
        await _syncManager.RefreshStatusAsync();
        await AnalyticsVm.RefreshAsync();
    }

    private void OnSyncStatusChanged(object? sender, SyncStatusSnapshot snapshot)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsOnline = snapshot.IsOnline;
            UnsyncedCount = snapshot.UnsyncedCount;
            SyncBadgeText = snapshot.StatusMessage;
        });
    }

    public void Dispose()
    {
        _syncManager.StatusChanged -= OnSyncStatusChanged;
        _syncManager.Dispose();
        _connectivity.Dispose();
        _httpClient.Dispose();
    }
}
