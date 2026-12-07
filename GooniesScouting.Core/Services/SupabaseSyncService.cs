using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;

namespace GooniesScouting.Core.Services;

public sealed record SyncResult(bool Success, int RecordsAffected, string Message);

public sealed class SupabaseSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly LocalDatabaseService _database;

    public SupabaseSyncService(HttpClient httpClient, LocalDatabaseService database)
    {
        _httpClient = httpClient;
        _database = database;
    }

    /// <summary>
    /// Normalizes a user-provided Supabase URL (whether base project URL, /rest/v1, or full table URL)
    /// into {origin}/rest/v1/match_records to avoid PostgREST PGRST125 invalid path errors.
    /// </summary>
    public static string BuildMatchRecordsEndpoint(string supabaseUrl)
    {
        var trimmed = supabaseUrl.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            var path = uri.AbsolutePath.TrimEnd('/');
            var restIdx = path.IndexOf("/rest/v1", StringComparison.OrdinalIgnoreCase);
            var basePath = restIdx >= 0 ? path[..restIdx] : path;
            return $"{uri.Scheme}://{uri.Authority}{basePath}/rest/v1/match_records";
        }

        return $"{trimmed.TrimEnd('/')}/rest/v1/match_records";
    }

    /// <summary>
    /// Idempotently bulk-upserts all unsynced local SQLite MatchScoutRecords to Supabase PostgREST
    /// (public.match_records) with Prefer: resolution=merge-duplicates.
    /// </summary>
    public async Task<SyncResult> PushUnsyncedRecordsAsync(
        string supabaseUrl,
        string anonKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
        {
            return new SyncResult(false, 0, "Configure Supabase URL and Anon Key in Settings to sync.");
        }

        var unsynced = await _database.GetUnsyncedRecordsAsync().ConfigureAwait(false);
        if (unsynced.Count == 0)
        {
            return new SyncResult(true, 0, "All local match records are already synced.");
        }

        var dtos = unsynced.Select(SupabaseMatchDto.FromLocalRecord).ToList();
        var endpoint = BuildMatchRecordsEndpoint(supabaseUrl);
        var payloadJson = JsonSerializer.Serialize(dtos, JsonOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.TryAddWithoutValidation("apikey", anonKey.Trim());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey.Trim());
        request.Headers.TryAddWithoutValidation("Prefer", "resolution=merge-duplicates");
        request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

        try
        {
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var snippet = body.Length > 200 ? body[..200] + "..." : body;
                return new SyncResult(false, 0, $"Supabase push failed ({(int)response.StatusCode}) at {endpoint}: {snippet}");
            }

            await _database.MarkRecordsSyncedAsync(unsynced.Select(r => r.RecordId)).ConfigureAwait(false);

            var settings = await _database.GetSettingsAsync().ConfigureAwait(false);
            settings.LastSyncUtc = DateTime.UtcNow;
            await _database.SaveSettingsAsync(settings).ConfigureAwait(false);

            return new SyncResult(true, unsynced.Count, $"Synced {unsynced.Count} match record(s) to Supabase.");
        }
        catch (Exception ex)
        {
            return new SyncResult(false, 0, $"Supabase unreachable: {ex.Message}");
        }
    }

    /// <summary>
    /// Pulls all match records for the specified event_key from Supabase PostgREST and merges them into SQLite.
    /// </summary>
    public async Task<SyncResult> PullEventRecordsAsync(
        string supabaseUrl,
        string anonKey,
        string eventKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(supabaseUrl) || string.IsNullOrWhiteSpace(anonKey))
        {
            return new SyncResult(false, 0, "Configure Supabase URL and Anon Key in Settings to pull data.");
        }

        var baseEndpoint = BuildMatchRecordsEndpoint(supabaseUrl);
        var query = string.IsNullOrWhiteSpace(eventKey)
            ? "?select=*"
            : $"?event_key=eq.{Uri.EscapeDataString(eventKey.Trim())}&select=*";

        using var request = new HttpRequestMessage(HttpMethod.Get, baseEndpoint + query);
        request.Headers.TryAddWithoutValidation("apikey", anonKey.Trim());
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey.Trim());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        try
        {
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var snippet = body.Length > 200 ? body[..200] + "..." : body;
                return new SyncResult(false, 0, $"Supabase pull failed ({(int)response.StatusCode}) at {baseEndpoint}: {snippet}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var dtos = await JsonSerializer.DeserializeAsync<List<SupabaseMatchDto>>(stream, JsonOptions, ct)
                .ConfigureAwait(false) ?? new List<SupabaseMatchDto>();

            var localRecords = dtos.Select(d => d.ToLocalRecord(isSynced: true)).ToList();
            var merged = await _database.MergeRemoteRecordsAsync(localRecords, markAsSynced: true).ConfigureAwait(false);

            var settings = await _database.GetSettingsAsync().ConfigureAwait(false);
            settings.LastSyncUtc = DateTime.UtcNow;
            await _database.SaveSettingsAsync(settings).ConfigureAwait(false);

            return new SyncResult(true, merged, $"Pulled {dtos.Count} cloud record(s) ({merged} new/updated locally).");
        }
        catch (Exception ex)
        {
            return new SyncResult(false, 0, $"Supabase pull failed: {ex.Message}");
        }
    }
}
