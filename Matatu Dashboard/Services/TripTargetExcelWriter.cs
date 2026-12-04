namespace Matatu_Dashboard.Services;

/// <summary>
/// Trip target workbook: the per-vehicle roll-up, then every trip with its
/// target, what it collected, and the route target that applies to the
/// vehicle's capacity.
/// </summary>
public static class TripTargetExcelWriter
{
    private const int MaxWidth = 44;
    private const int MinWidth = 10;

    public static byte[] Build(TripTargetReport report)
        => XlsxWriter.Create([VehicleSheet(report), TripSheet(report)]);

    private static XlsxSheet VehicleSheet(TripTargetReport report)
    {
        string[] columns =
        [
            "Date", "Vehicle", "Fleet", "From", "Capacity", "Trips", "Passengers",
            "Trip Target", "Collected", "Variance",
            "Route Target", "vs Route Target"
        ];

        var rows = new List<List<XlsxCell>>();

        foreach (var tile in report.Tiles)
        {
            rows.Add(
            [
                XlsxCell.OfText(tile.Label, XlsxStyle.Bold),
                XlsxCell.OfText(tile.Value, XlsxStyle.Bold)
            ]);
        }

        if (rows.Count > 0) rows.Add([XlsxCell.Empty()]);

        rows.Add(columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList());
        var headerRow = rows.Count;

        foreach (var vehicle in report.Vehicles)
        {
            rows.Add(
            [
                XlsxCell.OfText(vehicle.Date),
                XlsxCell.OfText(vehicle.Vehicle),
                XlsxCell.OfText(vehicle.Fleet),
                XlsxCell.OfText(vehicle.Routes),
                XlsxCell.OfText(vehicle.Capacity),
                XlsxCell.OfNumber(vehicle.Trips),
                XlsxCell.OfNumber(vehicle.Passengers),
                XlsxCell.OfNumber(vehicle.TripTarget, XlsxStyle.Money),
                XlsxCell.OfNumber(vehicle.Collected, XlsxStyle.Money),
                XlsxCell.OfNumber(vehicle.Collected - vehicle.TripTarget, XlsxStyle.Money),
                XlsxCell.OfNumber(vehicle.RuleTarget, XlsxStyle.Money),
                XlsxCell.OfNumber(
                    vehicle.TripsWithRouteTarget == 0 ? 0 : vehicle.Collected - vehicle.RuleTarget,
                    XlsxStyle.Money)
            ]);
        }

        return new XlsxSheet
        {
            Name = "By vehicle",
            Rows = rows,
            ColumnWidths = columns
                .Select(c => Math.Clamp(Math.Max(c.Length, 6) + 2.0, MinWidth, MaxWidth))
                .ToArray(),
            FreezeRows = headerRow
        };
    }

    private static XlsxSheet TripSheet(TripTargetReport report)
    {
        string[] columns =
        [
            "Date", "Vehicle", "Fleet", "Capacity", "Entry", "Trip", "From", "Description",
            "Departure", "Arrival", "Pax", "Fare", "Trip Target", "Collected",
            "Variance", "Route Target", "vs Route Target", "Stored Target", "Status"
        ];

        var rows = new List<List<XlsxCell>>
        {
            columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList()
        };

        foreach (var trip in report.Trips)
        {
            var entry = WaybillReport.Whole(trip, "Weign_Bridge_id");
            var info = report.Entries.TryGetValue(entry, out var found)
                ? found
                : new TripTargetEntryInfo("-", "-", "-");
            var target = TripTargetReport.TripTarget(trip);
            var collected = TripTargetReport.Collected(trip);
            var ruleTarget = report.RuleTarget(trip);
            var storedTarget = TripTargetReport.RouteTarget(trip);

            rows.Add(
            [
                XlsxCell.OfText(info.Date),
                XlsxCell.OfText(info.Vehicle),
                XlsxCell.OfText(info.Fleet),
                XlsxCell.OfText(report.CapacityFor(trip)),
                XlsxCell.OfNumber(entry),
                XlsxCell.OfNumber(WaybillReport.Whole(trip, "Trip_No")),
                XlsxCell.OfText(WaybillReport.Value(trip, "From", "-")),
                XlsxCell.OfText(WaybillReport.Value(trip, "Description", "-")),
                XlsxCell.OfText(WaybillReport.Clock(WaybillReport.Value(trip, "From_Time"))),
                XlsxCell.OfText(WaybillReport.Clock(WaybillReport.Value(trip, "To_Time"))),
                XlsxCell.OfNumber(WaybillReport.Whole(trip, "Pax_No")),
                XlsxCell.OfNumber(WaybillReport.Number(trip, "Fare_Amount"), XlsxStyle.Money),
                XlsxCell.OfNumber(target, XlsxStyle.Money),
                XlsxCell.OfNumber(collected, XlsxStyle.Money),
                XlsxCell.OfNumber(collected - target, XlsxStyle.Money),
                XlsxCell.OfText(ruleTarget > 0 ? ruleTarget.ToString("N0") : "-"),
                XlsxCell.OfText(ruleTarget > 0 ? (collected - ruleTarget).ToString("N0") : "-"),
                XlsxCell.OfText(storedTarget > 0 ? storedTarget.ToString("N0") : "-"),
                XlsxCell.OfText(WaybillReport.TripStatus(trip))
            ]);
        }

        return new XlsxSheet
        {
            Name = "Trips",
            Rows = rows,
            ColumnWidths = columns
                .Select(c => Math.Clamp(Math.Max(c.Length, 6) + 2.0, MinWidth, MaxWidth))
                .ToArray(),
            FreezeRows = 1
        };
    }
}
