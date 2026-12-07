using GooniesScouting.Core.Models;
using SQLite;

namespace GooniesScouting.Core.Data;

public sealed class LocalDatabaseService
{
    private readonly string _databasePath;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private SQLiteAsyncConnection? _connection;

    public LocalDatabaseService(string? databasePath = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GooniesScouting");
            Directory.CreateDirectory(appDataDir);
            _databasePath = Path.Combine(appDataDir, "goonies_scout.db3");
        }
        else
        {
            var dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _databasePath = databasePath;
        }
    }

    public string DatabasePath => _databasePath;

    private async Task<SQLiteAsyncConnection> GetConnectionAsync()
    {
        if (_connection is not null)
        {
            return _connection;
        }

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is not null)
            {
                return _connection;
            }

            SQLitePCL.Batteries_V2.Init();

            var flags = SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache;
            var conn = new SQLiteAsyncConnection(_databasePath, flags);

            await conn.CreateTableAsync<MatchScoutRecord>().ConfigureAwait(false);
            await conn.CreateTableAsync<CachedEvent>().ConfigureAwait(false);
            await conn.CreateTableAsync<CachedEventTeam>().ConfigureAwait(false);
            await conn.CreateTableAsync<CachedMatch>().ConfigureAwait(false);
            await conn.CreateTableAsync<CachedMatchParticipant>().ConfigureAwait(false);
            await conn.CreateTableAsync<AppSettingsRecord>().ConfigureAwait(false);

            _connection = conn;
            return _connection;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task InitializeAsync()
    {
        _ = await GetConnectionAsync().ConfigureAwait(false);
    }

    // --- Match Scout Records ---

    public async Task SaveMatchRecordAsync(MatchScoutRecord record)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        if (record.RecordId == Guid.Empty)
        {
            record.RecordId = Guid.NewGuid();
        }

        record.UpdatedAtUtc = DateTime.UtcNow;
        await conn.InsertOrReplaceAsync(record).ConfigureAwait(false);
    }

    public async Task<List<MatchScoutRecord>> GetMatchRecordsForEventAsync(string eventKey)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(eventKey))
        {
            return await conn.Table<MatchScoutRecord>()
                .OrderByDescending(r => r.UpdatedAtUtc)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        return await conn.Table<MatchScoutRecord>()
            .Where(r => r.EventKey == eventKey)
            .OrderByDescending(r => r.UpdatedAtUtc)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    public async Task<List<MatchScoutRecord>> GetAllMatchRecordsAsync()
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.Table<MatchScoutRecord>()
            .OrderByDescending(r => r.UpdatedAtUtc)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    public async Task<List<MatchScoutRecord>> GetUnsyncedRecordsAsync()
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.Table<MatchScoutRecord>()
            .Where(r => !r.IsSynced)
            .OrderBy(r => r.UpdatedAtUtc)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    public async Task<int> GetUnsyncedCountAsync()
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.Table<MatchScoutRecord>()
            .Where(r => !r.IsSynced)
            .CountAsync()
            .ConfigureAwait(false);
    }

    public async Task MarkRecordsSyncedAsync(IEnumerable<Guid> recordIds)
    {
        var idList = recordIds.Distinct().ToList();
        if (idList.Count == 0)
        {
            return;
        }

        var conn = await GetConnectionAsync().ConfigureAwait(false);
        await conn.RunInTransactionAsync(syncConn =>
        {
            foreach (var id in idList)
            {
                var existing = syncConn.Find<MatchScoutRecord>(id);
                if (existing is not null)
                {
                    existing.IsSynced = true;
                    syncConn.Update(existing);
                }
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Merges remote (Supabase or QR-imported) records into local SQLite without clobbering newer unsynced local edits.
    /// Returns the number of records inserted or updated.
    /// </summary>
    public async Task<int> MergeRemoteRecordsAsync(IEnumerable<MatchScoutRecord> remoteRecords, bool markAsSynced = true)
    {
        var list = remoteRecords.ToList();
        if (list.Count == 0)
        {
            return 0;
        }

        var conn = await GetConnectionAsync().ConfigureAwait(false);
        var changed = 0;

        await conn.RunInTransactionAsync(syncConn =>
        {
            foreach (var remote in list)
            {
                if (remote.RecordId == Guid.Empty)
                {
                    continue;
                }

                var existing = syncConn.Find<MatchScoutRecord>(remote.RecordId);
                if (existing is null)
                {
                    remote.IsSynced = markAsSynced;
                    syncConn.Insert(remote);
                    changed++;
                }
                else if (remote.UpdatedAtUtc > existing.UpdatedAtUtc || (existing.IsSynced && remote.UpdatedAtUtc >= existing.UpdatedAtUtc))
                {
                    remote.IsSynced = markAsSynced;
                    syncConn.Update(remote);
                    changed++;
                }
            }
        }).ConfigureAwait(false);

        return changed;
    }

    // --- Cached TOA Event Data ---

    public async Task CacheEventDataAsync(
        CachedEvent eventInfo,
        IEnumerable<CachedEventTeam> teams,
        IEnumerable<CachedMatch> matches,
        IEnumerable<CachedMatchParticipant> participants)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        var eventKey = eventInfo.EventKey;
        var teamList = teams.ToList();
        var matchList = matches.ToList();
        var participantList = participants.ToList();

        await conn.RunInTransactionAsync(syncConn =>
        {
            eventInfo.IsMatchDataCached = true;
            syncConn.InsertOrReplace(eventInfo);

            syncConn.Execute("DELETE FROM cached_event_teams WHERE EventKey = ?", eventKey);
            syncConn.Execute("DELETE FROM cached_matches WHERE EventKey = ?", eventKey);
            syncConn.Execute("DELETE FROM cached_match_participants WHERE EventKey = ?", eventKey);

            syncConn.InsertAll(teamList);
            syncConn.InsertAll(matchList);
            syncConn.InsertAll(participantList);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves available TOA events into the local SQLite directory while preserving IsMatchDataCached
    /// for events whose teams and match schedules have already been downloaded.
    /// </summary>
    public async Task UpsertEventDirectoryAsync(IEnumerable<CachedEvent> events)
    {
        var list = events.Where(e => !string.IsNullOrWhiteSpace(e.EventKey)).ToList();
        if (list.Count == 0)
        {
            return;
        }

        var conn = await GetConnectionAsync().ConfigureAwait(false);
        await conn.RunInTransactionAsync(syncConn =>
        {
            foreach (var evt in list)
            {
                var existing = syncConn.Find<CachedEvent>(evt.EventKey);
                if (existing is not null)
                {
                    evt.IsMatchDataCached = existing.IsMatchDataCached || evt.IsMatchDataCached;
                    if (string.IsNullOrWhiteSpace(evt.RegionKey))
                    {
                        evt.RegionKey = existing.RegionKey;
                    }
                }

                syncConn.InsertOrReplace(evt);
            }
        }).ConfigureAwait(false);
    }

    public async Task<List<CachedEvent>> GetAvailableEventsAsync(string? regionKey = null)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        var all = await conn.Table<CachedEvent>().ToListAsync().ConfigureAwait(false);

        var normalizedRegion = regionKey?.Trim();
        IEnumerable<CachedEvent> filtered = all;
        if (!string.IsNullOrWhiteSpace(normalizedRegion))
        {
            filtered = all.Where(e => MatchesRegion(e, normalizedRegion));
        }

        return filtered
            .OrderByDescending(e => e.SeasonKey, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(e => e.StartDate, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.EventName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool MatchesRegion(CachedEvent evt, string regionKey)
    {
        if (string.Equals(evt.RegionKey?.Trim(), regionKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var parts = evt.EventKey.Split('-');
        return parts.Length >= 2 && string.Equals(parts[1], regionKey, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<CachedEvent?> GetCachedEventAsync(string eventKey)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.FindAsync<CachedEvent>(eventKey).ConfigureAwait(false);
    }

    public async Task<List<CachedEvent>> GetCachedEventsAsync()
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.Table<CachedEvent>()
            .OrderByDescending(e => e.CachedAtUtc)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    public async Task<List<CachedEventTeam>> GetCachedTeamsAsync(string eventKey)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.Table<CachedEventTeam>()
            .Where(t => t.EventKey == eventKey)
            .OrderBy(t => t.TeamNumber)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    public async Task<List<CachedMatch>> GetCachedMatchesAsync(string eventKey)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        var matches = await conn.Table<CachedMatch>()
            .Where(m => m.EventKey == eventKey)
            .ToListAsync()
            .ConfigureAwait(false);

        return matches
            .OrderBy(m => m.TournamentLevel)
            .ThenBy(m => m.MatchNumber)
            .ThenBy(m => m.MatchKey, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<List<CachedMatchParticipant>> GetMatchParticipantsAsync(string matchKey)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        var participants = await conn.Table<CachedMatchParticipant>()
            .Where(p => p.MatchKey == matchKey)
            .ToListAsync()
            .ConfigureAwait(false);

        return participants
            .OrderBy(p => p.Alliance, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Station)
            .ToList();
    }

    public async Task<List<CachedMatchParticipant>> GetEventParticipantsAsync(string eventKey)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        return await conn.Table<CachedMatchParticipant>()
            .Where(p => p.EventKey == eventKey)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    // --- App Settings ---

    public async Task<AppSettingsRecord> GetSettingsAsync()
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        var settings = await conn.FindAsync<AppSettingsRecord>(1).ConfigureAwait(false);
        if (settings is not null)
        {
            return settings;
        }

        settings = new AppSettingsRecord();
        await conn.InsertOrReplaceAsync(settings).ConfigureAwait(false);
        return settings;
    }

    public async Task SaveSettingsAsync(AppSettingsRecord settings)
    {
        var conn = await GetConnectionAsync().ConfigureAwait(false);
        settings.Id = 1;
        await conn.InsertOrReplaceAsync(settings).ConfigureAwait(false);
    }

    public async Task CloseAsync()
    {
        if (_connection is not null)
        {
            await _connection.CloseAsync().ConfigureAwait(false);
            _connection = null;
        }
    }
}
