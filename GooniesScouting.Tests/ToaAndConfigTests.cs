using System.Net;
using System.Text;
using GooniesScouting.Core.Data;
using GooniesScouting.Core.Models;
using GooniesScouting.Core.Services;
using Xunit;

namespace GooniesScouting.Tests;

public sealed class ToaAndConfigTests : IAsyncLifetime
{
    private readonly string _tempDbPath;
    private readonly LocalDatabaseService _db;

    public ToaAndConfigTests()
    {
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"goonies_toa_{Guid.NewGuid():N}.db3");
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
    public async Task ToaApiService_DeserializesSingleItemArrayAndCachesEvent()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            Assert.Equal("my-toa-key", req.Headers.GetValues("X-TOA-Key").Single());
            Assert.Equal("GooniesScouting-8777", req.Headers.GetValues("X-Application-Origin").Single());

            var json = path switch
            {
                "/api/event/2526-FIM-CMP1" =>
                    """[{"event_key":"2526-FIM-CMP1","season_key":"2526","event_name":"FIM State Championship","city":"Detroit","state_prov":"MI","country":"USA"}]""",
                "/api/event/2526-FIM-CMP1/teams" =>
                    """[{"event_participant_key":"2526-FIM-CMP1-T1","team_key":"8777","team":{"team_number":8777,"team_name_short":"The Goonies"}},{"event_participant_key":"2526-FIM-CMP1-T2","team_key":"16460","team":{"team_number":16460,"team_name_short":"GEarheads"}}]""",
                "/api/event/2526-FIM-CMP1/matches" =>
                    """[{"match_key":"2526-FIM-CMP1-Q001-1","event_key":"2526-FIM-CMP1","tournament_level":1,"match_name":"Quals 1","play_number":1}]""",
                "/api/event/2526-FIM-CMP1/matches/participants" =>
                    """[{"match_participant_key":"P1","match_key":"2526-FIM-CMP1-Q001-1","team_key":"8777","station":11},{"match_participant_key":"P2","match_key":"2526-FIM-CMP1-Q001-1","team_key":"16460","station":21}]""",
                _ => "[]"
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var toa = new ToaApiService(http, _db);

        var result = await toa.FetchAndCacheEventAsync("2526-FIM-CMP1", "my-toa-key", "GooniesScouting-8777");

        Assert.True(result.Success);
        Assert.Equal(2, result.TeamsCached);
        Assert.Equal(1, result.MatchesCached);
        Assert.Equal(2, result.ParticipantsCached);

        var cachedEvent = await _db.GetCachedEventAsync("2526-FIM-CMP1");
        Assert.NotNull(cachedEvent);
        Assert.Equal("FIM State Championship", cachedEvent!.EventName);

        var participants = await _db.GetMatchParticipantsAsync("2526-FIM-CMP1-Q001-1");
        Assert.Equal(2, participants.Count);
        Assert.Contains(participants, p => p.TeamNumber == 8777 && p.Alliance == "Red" && p.StationSlot == 1);
        Assert.Contains(participants, p => p.TeamNumber == 16460 && p.Alliance == "Blue" && p.StationSlot == 1);
    }

    [Fact]
    public async Task ToaApiService_ToleratesNullAndStringFieldNumbersAndInlineParticipants()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            var json = path switch
            {
                "/api/event/2627-FIM-GWQ" =>
                    """[{"event_key":"2627-FIM-GWQ","season_key":"2627","event_name":"FIM GWQ Qualifier"}]""",
                "/api/event/2627-FIM-GWQ/teams" =>
                    """[{"event_participant_key":"P1","team_key":8777,"team":{"team_number":"8777","team_name_short":"The Goonies"}}]""",
                "/api/event/2627-FIM-GWQ/matches" =>
                    """[{"match_key":"2627-FIM-GWQ-Q001-1","event_key":"2627-FIM-GWQ","tournament_level":"1","match_name":"Quals 1","play_number":null,"field_number":null,"red_score":null,"blue_score":"","participants":[{"match_participant_key":"MP1","team_key":"8777","station":"11","station_status":null}]},{"match_key":"2627-FIM-GWQ-Q002-1","event_key":"2627-FIM-GWQ","tournament_level":1,"match_name":"Quals 2","play_number":"2","field_number":"Field A","participants":[{"match_participant_key":"MP2","team_key":8777,"station":22}]}]""",
                "/api/event/2627-FIM-GWQ/matches/participants" => "[]",
                _ => "[]"
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var toa = new ToaApiService(http, _db);

        var result = await toa.FetchAndCacheEventAsync("2627-FIM-GWQ", "my-toa-key", "GooniesScouting-8777");

        Assert.True(result.Success, result.Message);
        Assert.Equal(1, result.TeamsCached);
        Assert.Equal(2, result.MatchesCached);
        Assert.Equal(2, result.ParticipantsCached);

        var matches = await _db.GetCachedMatchesAsync("2627-FIM-GWQ");
        Assert.Equal(2, matches.Count);
        Assert.Equal(1, matches[0].MatchNumber);
        Assert.Equal(2, matches[1].MatchNumber);
    }

    [Fact]
    public async Task ToaApiService_FetchesAndFiltersAvailableEventsByRegionKey()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            Assert.Contains("region_key=FIM", req.RequestUri!.Query);
            var json = """
            [
              {"event_key":"2627-FIM-GWQ","season_key":"2627","region_key":"FIM","event_name":"FIM GWQ Qualifier","start_date":"2026-12-05"},
              {"event_key":"2627-FIM-CMP1","season_key":"2627","region_key":"FIM","event_name":"FIM State Championship","start_date":"2026-12-12"}
            ]
            """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        // Pre-seed an event from another region to verify local SQLite filtering by RegionKey.
        await _db.UpsertEventDirectoryAsync(new[]
        {
            new CachedEvent
            {
                EventKey = "2627-USTX-CMP",
                SeasonKey = "2627",
                RegionKey = "USTX",
                EventName = "Texas Championship"
            }
        });

        using var http = new HttpClient(handler);
        var toa = new ToaApiService(http, _db);

        var result = await toa.FetchAndCacheAvailableEventsAsync("my-toa-key", "GooniesScouting-8777", regionKey: "FIM");

        Assert.True(result.Success, result.Message);
        Assert.Equal(2, result.Events.Count);
        Assert.All(result.Events, e => Assert.Equal("FIM", e.RegionKey));
        Assert.DoesNotContain(result.Events, e => e.EventKey == "2627-USTX-CMP");

        // Blank region key returns all cached events across regions.
        var allEvents = await _db.GetAvailableEventsAsync(regionKey: null);
        Assert.Equal(3, allEvents.Count);
    }

    [Fact]
    public void SeasonConfig_MatchesBiobuzzSingleRobotCapabilityMetrics()
    {
        var config = SeasonConfigService.CreateDefaultFallbackConfig();
        Assert.Equal("2627", config.SeasonKey);
        Assert.Equal("BIOBUZZ", config.GameName);

        var allIds = config.Phases.SelectMany(p => p.Elements).Select(e => e.Id).ToHashSet();
        Assert.Contains("auto_leave", allIds);
        Assert.Contains("auto_park", allIds);
        Assert.Contains("auto_hive_shots", allIds);
        Assert.Contains("teleop_pollen_hive_shots", allIds);
        Assert.Contains("teleop_nectar_hive_shots", allIds);
        Assert.Contains("teleop_missed_shots", allIds);
        Assert.Contains("endgame_flower_bottom_nectar", allIds);
        Assert.Contains("endgame_flower_elements_owned", allIds);
        Assert.Contains("endgame_robot_park", allIds);
    }

    [Fact]
    public void QrTransferService_CompressesGeneratesPngAndRoundTripsRecords()
    {
        var qr = new QrTransferService();
        var records = new List<MatchScoutRecord>
        {
            new()
            {
                RecordId = Guid.NewGuid(),
                EventKey = "2526-FIM-CMP1",
                MatchKey = "2526-FIM-CMP1-Q001-1",
                TeamNumber = 8777,
                Alliance = "Red",
                ScouterName = "Sam",
                MetricsJson = """{"auto_leave":true,"teleop_artifacts_high":6,"endgame_ascent":"High"}""",
                UpdatedAtUtc = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc),
                IsSynced = false
            }
        };

        var bundle = qr.GenerateQrBundle(records);
        Assert.StartsWith(QrTransferService.PayloadPrefix, bundle.EncodedPayload);
        Assert.True(bundle.QrPngBytes.Length > 100);
        // PNG magic signature bytes
        Assert.Equal(0x89, bundle.QrPngBytes[0]);
        Assert.Equal(0x50, bundle.QrPngBytes[1]);

        var decoded = qr.DecodeRecords(bundle.EncodedPayload);
        Assert.Single(decoded);
        Assert.Equal(records[0].RecordId, decoded[0].RecordId);
        Assert.Equal(8777, decoded[0].TeamNumber);
        var decodedMetrics = MetricsJsonHelper.DeserializeMetrics(decoded[0].MetricsJson);
        Assert.Equal(true, decodedMetrics["auto_leave"]);
        Assert.Equal(6L, decodedMetrics["teleop_artifacts_high"]);
    }

    [Fact]
    public void AnalyticsService_ComputesRobotCapabilityProfilesAcrossPhases()
    {
        var config = SeasonConfigService.CreateDefaultFallbackConfig();
        var analytics = new AnalyticsService();

        var records = new List<MatchScoutRecord>
        {
            new()
            {
                RecordId = Guid.NewGuid(), EventKey = "2627-FIM-GWQ", MatchKey = "Q1", TeamNumber = 8777, ScouterName = "Alex",
                MetricsJson = """{"auto_leave":true,"auto_park":true,"auto_hive_shots":4,"teleop_pollen_hive_shots":8,"teleop_nectar_hive_shots":2,"teleop_missed_shots":1,"teleop_defense":"High","endgame_flower_elements_owned":5,"endgame_robot_park":true,"match_notes":"Fast shooter, reliable flower stacker"}"""
            },
            new()
            {
                RecordId = Guid.NewGuid(), EventKey = "2627-FIM-GWQ", MatchKey = "Q2", TeamNumber = 8777, ScouterName = "Jordan",
                MetricsJson = """{"auto_leave":true,"auto_park":false,"auto_hive_shots":2,"teleop_pollen_hive_shots":6,"teleop_nectar_hive_shots":4,"teleop_missed_shots":0,"teleop_defense":"Medium","endgame_flower_elements_owned":3,"endgame_robot_park":true,"match_notes":"Consistent cycles"}"""
            },
            new()
            {
                RecordId = Guid.NewGuid(), EventKey = "2627-FIM-GWQ", MatchKey = "Q1", TeamNumber = 16460, ScouterName = "Sam",
                MetricsJson = """{"auto_leave":true,"teleop_pollen_hive_shots":3,"teleop_nectar_hive_shots":0,"robot_disabled":true}"""
            }
        };

        var teams = new List<CachedEventTeam>
        {
            new() { Id = "1", EventKey = "2627-FIM-GWQ", TeamNumber = 8777, TeamName = "The Goonies" },
            new() { Id = "2", EventKey = "2627-FIM-GWQ", TeamNumber = 16460, TeamName = "GEarheads" }
        };

        var profiles = analytics.ComputeTeamCapabilities(records, config, teams, sortByElementId: "teleop_pollen_hive_shots");

        Assert.Equal(2, profiles.Count);

        var goonies = profiles[0];
        Assert.Equal(8777, goonies.TeamNumber);
        Assert.Equal(1, goonies.Rank);
        Assert.Equal(2, goonies.MatchesPlayed);
        Assert.True(goonies.IsTeam8777);

        // Verify Pollen & Nectar Hive shot stats independent of points
        var pollenStat = goonies.ElementStatsById["teleop_pollen_hive_shots"];
        Assert.Equal(7.0, pollenStat.Average);
        Assert.Equal(8.0, pollenStat.Max);
        Assert.Equal(6.0, pollenStat.Min);
        Assert.Equal("CAN DO", pollenStat.CapabilityStatus);

        var nectarStat = goonies.ElementStatsById["teleop_nectar_hive_shots"];
        Assert.Equal(3.0, nectarStat.Average);
        Assert.Equal("CAN DO", nectarStat.CapabilityStatus);

        // Verify Auto Leave (100%) and Auto Park (50%)
        Assert.Equal(100.0, goonies.ElementStatsById["auto_leave"].SuccessRatePercent);
        Assert.Equal("CAN DO", goonies.ElementStatsById["auto_leave"].CapabilityStatus);
        Assert.Equal(50.0, goonies.ElementStatsById["auto_park"].SuccessRatePercent);
        Assert.Equal("PARTIAL", goonies.ElementStatsById["auto_park"].CapabilityStatus);

        // Verify Scouter notes captured
        Assert.Equal(2, goonies.Notes.Count);

        // Verify Team 16460 capabilities & disabled risk flag
        var other = profiles[1];
        Assert.Equal(16460, other.TeamNumber);
        Assert.Equal("NONE", other.ElementStatsById["teleop_nectar_hive_shots"].CapabilityStatus);
        Assert.Equal("RISK", other.ElementStatsById["robot_disabled"].CapabilityStatus);
        Assert.True(other.HasRiskFlags);
        Assert.True(other.HasNotObservedCapabilities);
    }
}
