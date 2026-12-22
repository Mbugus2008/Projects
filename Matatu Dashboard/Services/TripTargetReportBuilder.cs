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
    int TripsWithRouteTarget,
    decimal NotCollected,
    int TrackerTrips)
{
    /// <summary>Loads the tracker saw that the waybill has no trip for (negative = booked, not tracked).</summary>
    public int TrackerGap => TrackerTrips - Trips;
}

/// <summary>One vehicle an agent left short.</summary>
public sealed record TripTargetAgentVehicleRow(
    string Vehicle,
    string Fleet,
    int ShortTrips,
    decimal Shortage);

/// <summary>One agent's share of the money that never came in, split by vehicle.</summary>
public sealed record TripTargetAgentRow(
    string Agent,
    int ShortTrips,
    decimal Shortage,
    decimal Worst,
    List<TripTargetAgentVehicleRow> Vehicles);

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

    /// <summary>Who did not collect, worst first - the agents holding the shortfall.</summary>
    public List<TripTargetAgentRow> Agents { get; init; } = [];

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

    /// <summary>
    /// Loads the tracker saw per plate (a fence stay of five minutes or more, then out):
    /// each one is a trip the vehicle actually started.
    /// </summary>
    public IReadOnlyDictionary<string, int> TrackerTripsByPlate { get; init; }
        = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tracker trips for a vehicle, 0 when the tracker saw none.</summary>
    public int TrackedTrips(string vehicle)
        => TrackerTripsByPlate.TryGetValue(BusinessCentralDashboardService.PlateKey(vehicle), out var count)
            ? count
            : 0;

    public string Range { get; init; } = "today";

    public DateTime RetrievedAt { get; init; } = DateTime.Now;

    /// <summary>
    /// The trip's expected money: passengers × fare plus the M-Pesa payments that map to no
    /// seat (the figure the app stores as Expected_Total). Collected is measured against this,
    /// so M-Pesa money taken for passengers the manifest never counted is not read as surplus.
    /// </summary>
    public static decimal TripTarget(Dictionary<string, string> trip)
        => WaybillReport.Number(trip, "Total") + WaybillReport.Number(trip, "Mpesa_Other_Amount");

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

    /// <summary>
    /// Money a closed trip was expected to bring in but did not: fare × pax plus the
    /// M-Pesa amount that maps to no seat, less what was handed in. An open trip owes
    /// nothing yet, and an overpayment reads as zero.
    /// </summary>
    public static decimal NotCollected(Dictionary<string, string> trip)
        => WaybillReport.TripShortage(trip);

    /// <summary>Agent who settled the trip - the one to chase when it is short.</summary>
    public static string NotCollectedBy(Dictionary<string, string> trip)
        => WaybillReport.ShortageAgent(trip);

    /// <summary>Vehicle the trip's waybill belongs to ("-" when the entry is not in range).</summary>
    public string VehicleOf(Dictionary<string, string> trip)
        => Entries.TryGetValue(WaybillReport.Whole(trip, "Weign_Bridge_id"), out var info) ? info.Vehicle : "-";

    /// <summary>Depot fleet number of the vehicle the trip belongs to.</summary>
    public string FleetOf(Dictionary<string, string> trip)
        => Entries.TryGetValue(WaybillReport.Whole(trip, "Weign_Bridge_id"), out var info) ? info.Fleet : "-";

    /// <summary>
    /// The short trips of one agent, optionally narrowed to one of its vehicles -
    /// the second step of the agent drill-down.
    /// </summary>
    public List<Dictionary<string, string>> ShortTripsFor(string agent, string? vehicle = null)
        => Trips
            .Where(trip => NotCollected(trip) > 0
                           && string.Equals(NotCollectedBy(trip), agent, StringComparison.OrdinalIgnoreCase)
                           && (string.IsNullOrEmpty(vehicle) || string.Equals(VehicleOf(trip), vehicle, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(trip => WaybillReport.Whole(trip, "Weign_Bridge_id"))
            .ThenBy(trip => WaybillReport.Whole(trip, "Trip_No"))
            .ToList();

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
        IReadOnlyDictionary<string, int> trackerTripsByPlate,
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
            TrackerTripsByPlate = trackerTripsByPlate,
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
        var notCollected = tripRows.Sum(TripTargetReport.NotCollected);
        // The other side of the ledger: trips that took in more than expected. Shown as its
        // own tile instead of a net figure, so the two are never read as one number.
        var overCollected = tripRows
            .Select(trip => TripTargetReport.Collected(trip) - TripTargetReport.TripTarget(trip))
            .Where(gap => gap > 0.005m)
            .Sum();
        // Summed over the vehicles that appear on the report, so the tile matches the
        // per-vehicle rows below (they are built after this point).
        var trackedTotal = entries.Values
            .Select(info => info.Vehicle)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Sum(report.TrackedTrips);
        var unbooked = trackedTotal - tripRows.Count;

        var tiles = new List<FuelSummaryTile>
        {
            new("Trips", tripRows.Count.ToString("N0"), string.Empty),
            new("Tracker trips", trackedTotal.ToString("N0"), string.Empty),
            new("Not booked", unbooked.ToString("N0"), unbooked > 0 ? "red" : string.Empty),
            new("Passengers", tripRows.Sum(t => WaybillReport.Whole(t, "Pax_No")).ToString("N0"), string.Empty),
            new("Trip Target", tripTarget.ToString("N0"), "blue"),
            new("Collected", collected.ToString("N0"), string.Empty),
            new("Over collected", overCollected.ToString("N0"), string.Empty),
            new("Not collected", notCollected.ToString("N0"), notCollected > 0 ? "red" : string.Empty)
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
                    group.Count(t => report.RuleTarget(t) > 0),
                    group.Sum(TripTargetReport.NotCollected),
                    report.TrackedTrips(info.Vehicle));
            })
            .OrderBy(row => int.TryParse(row.Fleet.Trim(), out var fleet) ? fleet : int.MaxValue)
            .ThenBy(row => row.Fleet, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Vehicle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        report.Vehicles.AddRange(vehicleRows);
        report.Tiles.AddRange(tiles);

        // "Who did not collect": one row per agent (worst first), each split by vehicle so
        // the page can drill from agent to vehicle to the trips behind the shortfall.
        report.Agents.AddRange(tripRows
            .Where(trip => TripTargetReport.NotCollected(trip) > 0)
            .GroupBy(TripTargetReport.NotCollectedBy, StringComparer.OrdinalIgnoreCase)
            .Select(group => new TripTargetAgentRow(
                group.Key,
                group.Count(),
                group.Sum(TripTargetReport.NotCollected),
                group.Max(TripTargetReport.NotCollected),
                group
                    .GroupBy(report.VehicleOf, StringComparer.OrdinalIgnoreCase)
                    .Select(byVehicle => new TripTargetAgentVehicleRow(
                        byVehicle.Key,
                        report.FleetOf(byVehicle.First()),
                        byVehicle.Count(),
                        byVehicle.Sum(TripTargetReport.NotCollected)))
                    .OrderByDescending(row => row.Shortage)
                    .ThenBy(row => row.Vehicle, StringComparer.OrdinalIgnoreCase)
                    .ToList()))
            .OrderByDescending(row => row.Shortage)
            .ThenBy(row => row.Agent, StringComparer.OrdinalIgnoreCase));

        report.Trips.AddRange(tripRows
            .OrderBy(trip => WaybillReport.Whole(trip, "Weign_Bridge_id"))
            .ThenBy(trip => WaybillReport.Whole(trip, "Trip_No")));

        return report;
    }
}
