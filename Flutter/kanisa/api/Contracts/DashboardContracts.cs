using System.Text.Json.Serialization;

namespace KanisaApi.Contracts;

/// <summary>
/// Aggregates that mirror the "Member Statistics" / "District Membership" tiles of the
/// Business Central role centre. Computed from the Customers page — no extra BC objects.
/// </summary>
public sealed class MemberStatsDto
{
    [JsonPropertyName("totalMembers")]
    public int TotalMembers { get; set; }

    [JsonPropertyName("totalInDistricts")]
    public int TotalInDistricts { get; set; }

    [JsonPropertyName("unassignedDistrict")]
    public int UnassignedDistrict { get; set; }

    [JsonPropertyName("districts")]
    public List<DimensionCountDto> Districts { get; set; } = [];

    [JsonPropertyName("generatedAt")]
    public DateTimeOffset GeneratedAt { get; set; }
}

public sealed class DimensionCountDto
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("count")]
    public int Count { get; set; }

    [JsonPropertyName("percentage")]
    public double Percentage { get; set; }
}
