using Matatu_Dashboard.Models;

namespace Matatu_Dashboard.Services;

/// <summary>Vehicle, fleet and date an entry (day book) belongs to.</summary>
public sealed record TripTargetEntryInfo(string Vehicle, string Fleet, string Date);

/// <summary>
/// One vehicle's day: what it should have made, what it made, what BC expects.
/// [Routes] lists the routes it ran ("40", "46 - KENCOM · 34A").
/// </summary>
public sealed record TripTargetVehicleRow(
    string Vehicle,
    string Fleet,
    string Date,
    string Routes,
    string Capacity,
    int Trips,
    int Passengers,
    decimal TripTarget,
    decimal Collected,
    decimal RouteTarget,
    decimal RuleTarget,
    int TripsWithRouteTarget);

/// <summary>
/// Target vs collected vs route target, per trip and rolled up per vehicle.
///
/// Waybill trips carry no date of their own, so they are matched to the
/// waybills in range through Weign_Bridge_id, exactly like the waybill
/// summary — the two pages never disagree about which trips are in view.
///
/// Two route figures are reported side by side:
///   * [RouteTarget] — the To n From Target stored on the trip;
///   * [RuleTarget]  — what BC's Route Targets say for that route AND the
///     vehicle's capacity. They differ when BC's own trigger recalculates the
///     stored field (it sums every capacity for the route).
/// </summary>
public sealed class TripTargetReport
{
    public List<FuelSummaryTile> Tiles { get; init; } = [];

    /// <summary>One roll-up row per vehicle (and day).</summary>
    public List<TripTargetVehicleRow> Vehicles { get; init; } = [];

    /// <summary>The trips behind the numbers.</summary>
    public List<Dictionary<string, string>> Trips { get; init; } = [];

    /// <summary>Entry number → vehicle/fleet/date, for the trip table.</summary>
    public IReadOnlyDictionary<int, TripTargetEntryInfo> Entries { get; init; }
        = new Dictionary<int, TripTargetEntryInfo>();

    /// <summary>Vehicle number → seating capacity caption ("51 Seater").</summary>
    public IReadOnlyDictionary<string, string> CapacityByVehicle { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The trips behind one vehicle row, for the drill-down.</summary>
    public List<Dictionary<string, string>> TripsFor(TripTargetVehicleRow row)
        => Trips
            .Where(trip =>
            {
                var entry = WaybillReport.Whole(trip, "Weign_Bridge_id");
                if (!Entries.TryGetValue(entry, out var info)) return false;
                return string.Equals(info.Vehicle, row.Vehicle, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(info.Date, row.Date, StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

    /// <summary>"ROUTE|CAPACITY" → target from BC's Route Targets page.</summary>
    public IReadOnlyDictionary<string, decimal> Rules { get; init; }
        = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

    public string Range { get; init; } = "today";

    public DateTime RetrievedAt { get; init; } = DateTime.Now;

    /// <summary>The trip's own target: passengers × fare.</summary>
    public static decimal TripTarget(Dictionary<string, string> trip)
        => WaybillReport.Number(trip, "Total");

    /// <summary>
    /// Money the trip actually brought in. The stamped Amount Received wins;
    /// trips settled before the app started recording it fall back to the
    /// M-Pesa + cash split, so old days are not reported as zero.
    /// </summary>
    public static decimal Collected(Dictionary<string, string> trip)
    {
        var received = WaybillReport.Number(trip, "Amount_Received");
        if (received > 0) return received;
        return WaybillReport.Number(trip, "Mpesa_Amount") +
               WaybillReport.Number(trip, "Cash_amount");
    }

    /// <summary>The To n From Target stored on the trip (0 = none).</summary>
    public static decimal RouteTarget(Dictionary<string, string> trip)
        => WaybillReport.Number(trip, "To_n_From_Target");

    /// <summary>Capacity of the vehicle that ran [trip] ("51 Seater"), or "".</summary>
    public string CapacityFor(Dictionary<string, string> trip)
    {
        var entry = WaybillReport.Whole(trip, "Weign_Bridge_id");
        if (!Entries.TryGetValue(entry, out var info)) return string.Empty;
        return CapacityByVehicle.TryGetValue(info.Vehicle, out var capacity) ? capacity : string.Empty;
    }

    /// <summary>
    /// BC's Route Targets figure for the trip's route and the vehicle's
    /// capacity — the capacity-specific target, not the route-wide sum.
    /// </summary>
    public decimal RuleTarget(Dictionary<string, string> trip)
    {
        var route = WaybillReport.Value(trip, "From").Trim();
        if (route.Length == 0) return 0;
        var capacity = CapacityFor(trip);
        if (capacity.Length == 0) return 0;
        return Rules.TryGetValue(Key(route, capacity), out var target) ? target : 0;
    }

    internal static string Key(string route, string capacity)
        => $"{Normalise(route)}|{Normalise(capacity)}";

    /// <summary>
    /// Letters and digits only, upper-cased: "46 AMBASSADOR" and "46AMBASSADOR"
    /// (what a trip written before the route was normalised carries) must find
    /// the same rule, and BC's option captions arrive padded (" 37 Seater").
    /// </summary>
    private static string Normalise(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var buffer = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c)) buffer.Append(char.ToUpperInvariant(c));
        }
        return buffer.ToString();
    }
}

public static class TripTargetReportBuilder
{
    public static TripTargetReport Build(
        DashboardSectionViewModel waybills,
        DashboardSectionViewModel? trips,
        DashboardSectionViewModel? routeTargets,
        IReadOnlyDictionary<string, string> capacityByVehicle,
        string range,
        DateTime retrievedAt)
    {
        var waybillRows = waybills.Rows;

        // Only trips whose waybill is in range belong on this page.
        var entries = new Dictionary<int, TripTargetEntryInfo>();
        foreach (var waybill in waybillRows)
        {
            var entry = WaybillReport.Whole(waybill, "Entry_No");
            if (entry <= 0) continue;
            var date = WaybillReport.Value(waybill, "Date", "-");
            entries.TryAdd(entry, new TripTargetEntryInfo(
                WaybillReport.Value(waybill, "Vehicle_No", "-"),
                WaybillReport.Value(waybill, "Fleet_No", "-"),
                date.Length > 10 ? date[..10] : date));
        }

        var tripRows = (trips?.Rows ?? [])
            .Where(trip => entries.ContainsKey(WaybillReport.Whole(trip, "Weign_Bridge_id")))
            .ToList();

        // Route Targets keyed by route + capacity, the way they are maintained.
        var rules = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in routeTargets?.Rows ?? [])
        {
            var route = WaybillReport.Value(row, "Route").Trim();
            var capacity = WaybillReport.Value(row, "Capacity").Trim();
            if (route.Length == 0 || capacity.Length == 0) continue;
            rules[TripTargetReport.Key(route, capacity)] = WaybillReport.Number(row, "Target");
        }

        var report = new TripTargetReport
        {
            Entries = entries,
            CapacityByVehicle = capacityByVehicle,
            Rules = rules,
            Range = range,
            RetrievedAt = retrievedAt
        };

        var tripTarget = tripRows.Sum(TripTargetReport.TripTarget);
        var collected = tripRows.Sum(TripTargetReport.Collected);
        var routeTarget = tripRows.Sum(TripTargetReport.RouteTarget);

        // A route target only says something about the trips that have one.
        var withRouteTarget = tripRows
            .Where(trip => TripTargetReport.RouteTarget(trip) > 0)
            .ToList();
        var routeCollected = withRouteTarget.Sum(TripTargetReport.Collected);
        var routeMissing = tripRows.Count - withRouteTarget.Count;

        var tripVariance = collected - tripTarget;
        var routeVariance = routeCollected - routeTarget;
        var ruleTarget = tripRows.Sum(report.RuleTarget);
        var ruleTrips = tripRows.Where(trip => report.RuleTarget(trip) > 0).ToList();
        var ruleVariance = ruleTrips.Sum(TripTargetReport.Collected) - ruleTarget;

        var tiles = new List<FuelSummaryTile>
        {
            new("Trips", tripRows.Count.ToString("N0"), string.Empty),
            new("Passengers", tripRows.Sum(t => WaybillReport.Whole(t, "Pax_No")).ToString("N0"), string.Empty),
            new("Trip Target", tripTarget.ToString("N0"), "blue"),
            new("Collected", collected.ToString("N0"), string.Empty),
            new("vs Trip Target", tripVariance.ToString("N0"), tripVariance < 0 ? "red" : string.Empty),
            new("Route Target (rule)", ruleTarget.ToString("N0"), "blue"),
            new("vs Route Target", ruleVariance.ToString("N0"), ruleVariance < 0 ? "red" : string.Empty)
        };

        var vehicleRows = tripRows
            .GroupBy(trip =>
            {
                var entry = WaybillReport.Whole(trip, "Weign_Bridge_id");
                return entries.TryGetValue(entry, out var info)
                    ? $"{info.Vehicle}|{info.Date}"
                    : "-|-";
            })
            .Select(group =>
            {
                var entry = WaybillReport.Whole(group.First(), "Weign_Bridge_id");
                var info = entries.TryGetValue(entry, out var found)
                    ? found
                    : new TripTargetEntryInfo("-", "-", "-");
                var capacity = capacityByVehicle.TryGetValue(info.Vehicle, out var cap) ? cap : string.Empty;
                return new TripTargetVehicleRow(
                    info.Vehicle,
                    info.Fleet,
                    info.Date,
                    string.Join(" · ", group
                        .Select(t => WaybillReport.Value(t, "From", "-").Trim())
                        .Where(r => r.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)),
                    capacity,
                    group.Count(),
                    group.Sum(t => WaybillReport.Whole(t, "Pax_No")),
                    group.Sum(TripTargetReport.TripTarget),
                    group.Sum(TripTargetReport.Collected),
                    group.Sum(TripTargetReport.RouteTarget),
                    group.Sum(report.RuleTarget),
                    group.Count(t => report.RuleTarget(t) > 0));
            })
            .OrderBy(row => int.TryParse(row.Fleet.Trim(), out var fleet) ? fleet : int.MaxValue)
            .ThenBy(row => row.Fleet, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Vehicle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        report.Vehicles.AddRange(vehicleRows);
        report.Tiles.AddRange(tiles);
        report.Trips.AddRange(tripRows
            .OrderBy(trip => WaybillReport.Whole(trip, "Weign_Bridge_id"))
            .ThenBy(trip => WaybillReport.Whole(trip, "Trip_No")));

        return report;
    }
}
