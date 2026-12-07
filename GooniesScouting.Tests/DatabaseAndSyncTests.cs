using System.Net;
using System.Text;
using System.Text.Json;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;
using GooniesScouting.Core.Services;
using Xunit;

namespace GooniesScouting.Tests;

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

    public List<HttpRequestMessage> Requests { get; } = new();
    public List<string?> RequestBodies { get; } = new();

    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        _handler = handler;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken);
        RequestBodies.Add(body);
        return _handler(request);
    }
}

public sealed class DatabaseAndSyncTests : IAsyncLifetime
{
    private readonly string _tempDbPath;
    private readonly LocalDatabaseService _db;

    public DatabaseAndSyncTests()
    {
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"goonies_test_{Guid.NewGuid():N}.db3");
        _db = new LocalDatabaseService(_tempDbPath);
    }

    public Task InitializeAsync() => _db.InitializeAsync();

    public async Task DisposeAsync()
    {
        await _db.CloseAsync();
        if (File.Exists(_tempDbPath))
        {
            File.Delete(_tempDbPath);
        }
    }

    [Fact]
    public async Task SaveAndMarkSynced_PersistsOfflineQueueCorrectly()
    {
        var metrics = new Dictionary<string, object?>
        {
            ["auto_leave"] = true,
            ["auto_artifacts_high"] = 2,
            ["endgame_ascent"] = "High",
            ["match_notes"] = "Fast intake"
        };

        var record = new MatchScoutRecord
        {
            RecordId = Guid.NewGuid(),
            EventKey = "2526-FIM-CMP1",
            MatchKey = "2526-FIM-CMP1-Q001-1",
            TeamNumber = 8777,
            Alliance = "Red",
            ScouterName = "Alex",
            MetricsJson = MetricsJsonHelper.SerializeMetrics(metrics),
            IsSynced = false
        };

        await _db.SaveMatchRecordAsync(record);

        Assert.Equal(1, await _db.GetUnsyncedCountAsync());
        var fetched = await _db.GetMatchRecordsForEventAsync("2526-FIM-CMP1");
        Assert.Single(fetched);
        Assert.Equal(8777, fetched[0].TeamNumber);

        await _db.MarkRecordsSyncedAsync(new[] { record.RecordId });
        Assert.Equal(0, await _db.GetUnsyncedCountAsync());
    }

    [Fact]
    public async Task SupabasePush_SendsNativeJsonbMetricsAndRequiredHeaders()
    {
        var recordId = Guid.NewGuid();
        var record = new MatchScoutRecord
        {
            RecordId = recordId,
            EventKey = "2526-FIM-CMP1",
            MatchKey = "2526-FIM-CMP1-Q001-1",
            TeamNumber = 8777,
            Alliance = "Blue",
            ScouterName = "Jordan",
            MetricsJson = """{"auto_leave":true,"auto_artifacts_high":3,"endgame_ascent":"High"}""",
            IsSynced = false
        };
        await _db.SaveMatchRecordAsync(record);

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("[]", Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var syncService = new SupabaseSyncService(http, _db);

        var result = await syncService.PushUnsyncedRecordsAsync("https://demo.supabase.co", "test-anon-key");

        Assert.True(result.Success);
        Assert.Equal(1, result.RecordsAffected);
        Assert.Equal(0, await _db.GetUnsyncedCountAsync());

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://demo.supabase.co/rest/v1/match_records", req.RequestUri!.ToString());
        Assert.Equal("test-anon-key", req.Headers.GetValues("apikey").Single());
        Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
        Assert.Equal("test-anon-key", req.Headers.Authorization?.Parameter);
        Assert.Equal("resolution=merge-duplicates", req.Headers.GetValues("Prefer").Single());

        // Verify metrics is serialized as a native JSON object (jsonb), NOT an escaped JSON string.
        var sentJson = handler.RequestBodies.Single()!;
        using var doc = JsonDocument.Parse(sentJson);
        var first = doc.RootElement[0];
        Assert.Equal(JsonValueKind.Object, first.GetProperty("metrics").ValueKind);
        Assert.True(first.GetProperty("metrics").GetProperty("auto_leave").GetBoolean());
        Assert.Equal(3, first.GetProperty("metrics").GetProperty("auto_artifacts_high").GetInt32());
        Assert.Equal("High", first.GetProperty("metrics").GetProperty("endgame_ascent").GetString());
    }

    [Fact]
    public async Task SupabasePull_MergesEventRecordsIntoSqlite()
    {
        var remoteId = Guid.NewGuid();
        var remotePayload = $$"""
        [
          {
            "record_id": "{{remoteId}}",
            "event_key": "2526-FIM-CMP1",
            "match_key": "2526-FIM-CMP1-Q005-1",
            "team_number": 8777,
            "alliance": "Red",
            "scouter_name": "LeadScout",
            "metrics": { "auto_leave": true, "teleop_artifacts_high": 7 },
            "updated_at_utc": "2026-12-07T16:00:00Z"
          }
        ]
        """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(remotePayload, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var syncService = new SupabaseSyncService(http, _db);

        var result = await syncService.PullEventRecordsAsync("https://demo.supabase.co", "test-anon-key", "2526-FIM-CMP1");

        Assert.True(result.Success);
        Assert.Equal(1, result.RecordsAffected);

        var req = Assert.Single(handler.Requests);
        Assert.Equal("https://demo.supabase.co/rest/v1/match_records?event_key=eq.2526-FIM-CMP1&select=*", req.RequestUri!.ToString());

        var stored = await _db.GetMatchRecordsForEventAsync("2526-FIM-CMP1");
        Assert.Single(stored);
        Assert.True(stored[0].IsSynced);
        Assert.Equal(8777, stored[0].TeamNumber);
    }

    [Theory]
    [InlineData("https://demo.supabase.co", "https://demo.supabase.co/rest/v1/match_records")]
    [InlineData("https://demo.supabase.co/", "https://demo.supabase.co/rest/v1/match_records")]
    [InlineData("https://demo.supabase.co/rest/v1", "https://demo.supabase.co/rest/v1/match_records")]
    [InlineData("https://demo.supabase.co/rest/v1/", "https://demo.supabase.co/rest/v1/match_records")]
    [InlineData("https://demo.supabase.co/rest/v1/match_records", "https://demo.supabase.co/rest/v1/match_records")]
    [InlineData("demo.supabase.co", "https://demo.supabase.co/rest/v1/match_records")]
    public void BuildMatchRecordsEndpoint_NormalizesCommonSupabaseUrls(string input, string expected)
    {
        Assert.Equal(expected, SupabaseSyncService.BuildMatchRecordsEndpoint(input));
    }
}
