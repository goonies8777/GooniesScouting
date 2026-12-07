using GooniesScouting.Core.Data;

namespace GooniesScouting.Core.Services;

public sealed record SyncStatusSnapshot(
    bool IsOnline,
    int UnsyncedCount,
    bool IsSyncing,
    DateTime? LastSyncUtc,
    string StatusMessage);

public sealed class BackgroundSyncManager : IDisposable
{
    private readonly LocalDatabaseService _database;
    private readonly SupabaseSyncService _supabaseSync;
    private readonly ConnectivityService _connectivity;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private Task? _loopTask;

    public SyncStatusSnapshot LatestStatus { get; private set; } =
        new(false, 0, false, null, "Initializing...");

    public event EventHandler<SyncStatusSnapshot>? StatusChanged;

    public BackgroundSyncManager(
        LocalDatabaseService database,
        SupabaseSyncService supabaseSync,
        ConnectivityService connectivity)
    {
        _database = database;
        _supabaseSync = supabaseSync;
        _connectivity = connectivity;
        _connectivity.ConnectivityChanged += OnConnectivityChanged;
    }

    public void Start()
    {
        if (_loopTask is not null)
        {
            return;
        }

        _loopTask = Task.Run(() => RunPeriodicLoopAsync(_cts.Token));
    }

    private void OnConnectivityChanged(object? sender, bool isOnline)
    {
        _ = Task.Run(async () =>
        {
            await RefreshStatusAsync().ConfigureAwait(false);
            if (isOnline)
            {
                await TrySyncAsync().ConfigureAwait(false);
            }
        });
    }

    private async Task RunPeriodicLoopAsync(CancellationToken ct)
    {
        await RefreshStatusAsync().ConfigureAwait(false);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await TrySyncAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown.
        }
    }

    public async Task RefreshStatusAsync(string? overrideMessage = null)
    {
        var isOnline = _connectivity.IsOnline;
        var unsynced = await _database.GetUnsyncedCountAsync().ConfigureAwait(false);
        var settings = await _database.GetSettingsAsync().ConfigureAwait(false);

        var message = overrideMessage ?? (unsynced == 0
            ? (isOnline ? "Synced" : "Offline · Queue Clear")
            : (isOnline ? $"{unsynced} Queued" : $"Offline · {unsynced} Queued"));

        Publish(new SyncStatusSnapshot(isOnline, unsynced, false, settings.LastSyncUtc, message));
    }

    public async Task<SyncResult> TrySyncAsync(CancellationToken ct = default)
    {
        if (!await _syncLock.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new SyncResult(false, 0, "Sync already in progress.");
        }

        try
        {
            var isOnline = _connectivity.IsOnline;
            var unsynced = await _database.GetUnsyncedCountAsync().ConfigureAwait(false);
            var settings = await _database.GetSettingsAsync().ConfigureAwait(false);

            if (!isOnline)
            {
                var msg = unsynced > 0 ? $"Offline · {unsynced} Queued" : "Offline";
                Publish(new SyncStatusSnapshot(false, unsynced, false, settings.LastSyncUtc, msg));
                return new SyncResult(false, 0, "Device is offline. Records remain safely queued in SQLite.");
            }

            if (unsynced == 0)
            {
                Publish(new SyncStatusSnapshot(true, 0, false, settings.LastSyncUtc, "Synced"));
                return new SyncResult(true, 0, "All local records are already synced.");
            }

            if (string.IsNullOrWhiteSpace(settings.SupabaseUrl) || string.IsNullOrWhiteSpace(settings.SupabaseAnonKey))
            {
                Publish(new SyncStatusSnapshot(true, unsynced, false, settings.LastSyncUtc, $"{unsynced} Queued (No Cloud Key)"));
                return new SyncResult(false, 0, "Configure Supabase URL and Anon Key in Settings.");
            }

            Publish(new SyncStatusSnapshot(true, unsynced, true, settings.LastSyncUtc, $"Syncing {unsynced}..."));

            var result = await _supabaseSync.PushUnsyncedRecordsAsync(settings.SupabaseUrl, settings.SupabaseAnonKey, ct)
                .ConfigureAwait(false);

            var remaining = await _database.GetUnsyncedCountAsync().ConfigureAwait(false);
            var updatedSettings = await _database.GetSettingsAsync().ConfigureAwait(false);
            var finalMessage = result.Success && remaining == 0
                ? "Synced"
                : remaining > 0 ? $"{remaining} Queued" : result.Message;

            Publish(new SyncStatusSnapshot(_connectivity.IsOnline, remaining, false, updatedSettings.LastSyncUtc, finalMessage));
            return result;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private void Publish(SyncStatusSnapshot snapshot)
    {
        LatestStatus = snapshot;
        StatusChanged?.Invoke(this, snapshot);
    }

    public void Dispose()
    {
        _connectivity.ConnectivityChanged -= OnConnectivityChanged;
        _cts.Cancel();
        _cts.Dispose();
        _syncLock.Dispose();
    }
}
