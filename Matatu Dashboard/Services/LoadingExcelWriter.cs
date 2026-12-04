using Matatu_Dashboard.Models;

namespace Matatu_Dashboard.Services;

/// <summary>
/// Loading performance workbook: tracker loadings beside the waybill trips,
/// the trips behind them, then the hour / vehicle / loading-point detail.
/// </summary>
public static class LoadingExcelWriter
{
    private const int MaxWidth = 44;
    private const int MinWidth = 10;

    public static byte[] Build(LoadingTripsViewModel model)
        => XlsxWriter.Create(
        [
            ComparisonSheet(model),
            TripsSheet(model),
            HourSheet(model),
            VehicleSheet(model),
            PointSheet(model)
        ]);

    private static XlsxSheet ComparisonSheet(LoadingTripsViewModel model)
    {
        string[] columns =
            ["Vehicle", "Fleet", "Loadings (tracker)", "Trips (waybill)", "Difference", "What it means"];

        var rows = new List<List<XlsxCell>>
        {
            new() { XlsxCell.OfText("Loading performance", XlsxStyle.Bold), XlsxCell.OfText(model.Range) },
            new() { XlsxCell.OfText("Range", XlsxStyle.Bold), XlsxCell.OfText(model.FilterDescription) },
            new() { XlsxCell.OfText("Tracker loadings", XlsxStyle.Bold), XlsxCell.OfNumber(model.Trips) },
            new() { XlsxCell.OfText("Waybill trips", XlsxStyle.Bold), XlsxCell.OfNumber(model.Comparison.Sum(r => r.Trips)) },
            new() { XlsxCell.OfText("Vehicles", XlsxStyle.Bold), XlsxCell.OfNumber(model.Vehicles) },
            new() { XlsxCell.OfText("Went round", XlsxStyle.Bold), XlsxCell.OfNumber(model.WentRound) },
            new() { XlsxCell.OfText("Waited in bay", XlsxStyle.Bold), XlsxCell.OfNumber(model.WaitedInBay) },
            new(),
            columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList()
        };
        var headerRow = rows.Count;

        foreach (var row in model.Comparison)
        {
            rows.Add(
            [
                XlsxCell.OfText(row.Vehicle),
                XlsxCell.OfText(row.Fleet),
                XlsxCell.OfNumber(row.Loadings),
                XlsxCell.OfNumber(row.Trips),
                XlsxCell.OfNumber(row.Difference),
                XlsxCell.OfText(row.Note)
            ]);
        }

        var totalLoads = model.Comparison.Sum(r => r.Loadings);
        var totalTrips = model.Comparison.Sum(r => r.Trips);
        rows.Add(
        [
            XlsxCell.OfText("All vehicles", XlsxStyle.Bold),
            XlsxCell.Empty(),
            XlsxCell.OfNumber(totalLoads, XlsxStyle.Bold),
            XlsxCell.OfNumber(totalTrips, XlsxStyle.Bold),
            XlsxCell.OfNumber(totalLoads - totalTrips, XlsxStyle.Bold),
            XlsxCell.OfText($"{model.Comparison.Count(r => r.Difference != 0)} vehicle(s) with a gap")
        ]);

        return new XlsxSheet
        {
            Name = "Loadings vs trips",
            Rows = rows,
            ColumnWidths = [18, 8, 18, 16, 11, 26],
            FreezeRows = headerRow
        };
    }

    private static XlsxSheet TripsSheet(LoadingTripsViewModel model)
    {
        string[] columns =
        [
            "Vehicle", "Fleet", "Entry", "Trip", "From", "Route", "Departure", "Arrival",
            "Pax", "Fare", "Total", "Received", "Status"
        ];

        var rows = new List<List<XlsxCell>>
        {
            columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList()
        };

        foreach (var vehicle in model.Comparison)
        {
            foreach (var trip in vehicle.TripsDetail)
            {
                rows.Add(
                [
                    XlsxCell.OfText(vehicle.Vehicle),
                    XlsxCell.OfText(vehicle.Fleet),
                    XlsxCell.OfNumber(trip.Entry),
                    XlsxCell.OfNumber(trip.TripNo),
                    XlsxCell.OfText(trip.From),
                    XlsxCell.OfText(trip.Description),
                    XlsxCell.OfText(trip.Departure),
                    XlsxCell.OfText(trip.Arrival),
                    XlsxCell.OfNumber(trip.Pax),
                    XlsxCell.OfNumber(trip.Fare, XlsxStyle.Money),
                    XlsxCell.OfNumber(trip.Total, XlsxStyle.Money),
                    XlsxCell.OfNumber(trip.Received, XlsxStyle.Money),
                    XlsxCell.OfText(trip.Status)
                ]);
            }
        }

        return new XlsxSheet
        {
            Name = "Waybill trips",
            Rows = rows,
            ColumnWidths = columns
                .Select(c => Math.Clamp(Math.Max(c.Length, 6) + 2.0, MinWidth, MaxWidth))
                .ToArray(),
            FreezeRows = 1
        };
    }

    private static XlsxSheet HourSheet(LoadingTripsViewModel model)
    {
        string[] columns = ["Hour", "Trips", "Went round", "Waited in bay", "Pressure %"];

        var rows = new List<List<XlsxCell>>
        {
            columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList()
        };

        foreach (var hour in model.Hours)
        {
            rows.Add(
            [
                XlsxCell.OfText(hour.Label),
                XlsxCell.OfNumber(hour.Trips),
                XlsxCell.OfNumber(hour.WentRound),
                XlsxCell.OfNumber(hour.Waited),
                XlsxCell.OfNumber(Math.Round((decimal)hour.PressurePct, 1))
            ]);
        }

        return new XlsxSheet
        {
            Name = "By hour",
            Rows = rows,
            ColumnWidths = [10, 8, 12, 14, 12],
            FreezeRows = 1
        };
    }

    private static XlsxSheet VehicleSheet(LoadingTripsViewModel model)
    {
        string[] columns =
            ["Vehicle", "Trips loaded", "Went round", "Waited in bay", "Miss rate %", "Avg time in bay (min)"];

        var rows = new List<List<XlsxCell>>
        {
            columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList()
        };

        foreach (var vehicle in model.ProblemVehicles)
        {
            rows.Add(
            [
                XlsxCell.OfText(vehicle.Vehicle),
                XlsxCell.OfNumber(vehicle.Trips),
                XlsxCell.OfNumber(vehicle.WentRound),
                XlsxCell.OfNumber(vehicle.WaitedInBay),
                XlsxCell.OfNumber(Math.Round((decimal)vehicle.PressurePct, 1)),
                XlsxCell.OfNumber(Math.Round((decimal)vehicle.AverageLoadingMinutes, 1))
            ]);
        }

        return new XlsxSheet
        {
            Name = "Vehicles that struggled",
            Rows = rows,
            ColumnWidths = [18, 12, 12, 14, 12, 20],
            FreezeRows = 1
        };
    }

    private static XlsxSheet PointSheet(LoadingTripsViewModel model)
    {
        string[] columns = ["Loading point", "Trips loaded", "Went round", "Waited in bay", "Success %"];

        var rows = new List<List<XlsxCell>>
        {
            columns.Select(c => XlsxCell.OfText(c, XlsxStyle.Bold)).ToList()
        };

        foreach (var point in model.LoadingPointRows)
        {
            rows.Add(
            [
                XlsxCell.OfText(point.Name),
                XlsxCell.OfNumber(point.Trips),
                XlsxCell.OfNumber(point.WentRound),
                XlsxCell.OfNumber(point.Waited),
                XlsxCell.OfNumber(Math.Round((decimal)point.SuccessPct, 1))
            ]);
        }

        return new XlsxSheet
        {
            Name = "Loading points",
            Rows = rows,
            ColumnWidths = [24, 12, 12, 14, 12],
            FreezeRows = 1
        };
    }
}
