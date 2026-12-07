using SQLite;

namespace GooniesScouting.Core.Models;

[Table("match_scout_records")]
public sealed class MatchScoutRecord
{
    [PrimaryKey]
    public Guid RecordId { get; set; } = Guid.NewGuid();

    [Indexed]
    public string EventKey { get; set; } = string.Empty;

    [Indexed]
    public string MatchKey { get; set; } = string.Empty;

    [Indexed]
    public int TeamNumber { get; set; }

    /// <summary>
    /// "Red" or "Blue"
    /// </summary>
    public string Alliance { get; set; } = "Red";

    public string ScouterName { get; set; } = string.Empty;

    /// <summary>
    /// Serialized Dictionary&lt;string, object&gt; of dynamic season metrics.
    /// </summary>
    public string MetricsJson { get; set; } = "{}";

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    [Indexed]
    public bool IsSynced { get; set; } = false;
}
