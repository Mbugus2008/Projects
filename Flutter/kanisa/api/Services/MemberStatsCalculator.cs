using KanisaApi.Contracts;

namespace KanisaApi.Services;

/// <summary>Builds the member aggregates used by the dashboard (same figures as the BC role centre).</summary>
public static class MemberStatsCalculator
{
    public const string NoDistrict = "NO DISTRICT";

    public static MemberStatsDto Build(IReadOnlyList<CustomerDto> members)
    {
        var withNumber = members.Where(m => !string.IsNullOrWhiteSpace(m.No)).ToList();
        var total = withNumber.Count;

        var districts = withNumber
            .GroupBy(m => string.IsNullOrWhiteSpace(m.DistrictCode) ? NoDistrict : m.DistrictCode!.Trim())
            .Select(g => new DimensionCountDto
            {
                Code = g.Key,
                Count = g.Count(),
                Percentage = total == 0 ? 0 : Math.Round(g.Count() * 100.0 / total, 1)
            })
            .OrderByDescending(d => d.Count)
            .ThenBy(d => d.Code)
            .ToList();

        var unassigned = districts.FirstOrDefault(d => d.Code == NoDistrict)?.Count ?? 0;

        return new MemberStatsDto
        {
            TotalMembers = total,
            TotalInDistricts = total - unassigned,
            UnassignedDistrict = unassigned,
            Districts = districts,
            GeneratedAt = DateTimeOffset.UtcNow
        };
    }
}
