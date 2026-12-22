using System.Globalization;
using Matatu_Dashboard.Models;

namespace Matatu_Dashboard.Services;

public sealed class HiresRow
{
    public string Date { get; init; } = string.Empty;
    public string Vehicle { get; init; } = string.Empty;
    public string Fleet { get; init; } = string.Empty;
    public string Client { get; init; } = string.Empty;
    public string HireType { get; init; } = string.Empty;
    public string Destination { get; init; } = string.Empty;
    public string Driver { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal Km { get; init; }
    public bool Paid { get; init; }
    public int Entry { get; init; }
}

public sealed class HiresSlice
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public decimal Amount { get; init; }
    public double Share { get; init; }
}

public sealed class HiresReport
{
    public string Range { get; init; } = "today";
    public DateTime RetrievedAt { get; init; }
    public string? FilterDescription { get; init; }
    public string? ErrorMessage { get; init; }

    public int HireCount { get; init; }
    public decimal TotalRevenue { get; init; }
    public decimal PaidRevenue { get; init; }
    public decimal UnpaidRevenue => TotalRevenue - PaidRevenue;
    public int UnpaidCount { get; init; }
    public int PaidCount => HireCount - UnpaidCount;
    public decimal AveragePerHire => HireCount == 0 ? 0 : TotalRevenue / HireCount;
    public int VehiclesUsed { get; init; }
    public decimal TotalKm { get; init; }

    public List<HiresRow> Rows { get; init; } = [];
    public List<HiresSlice> ByClient { get; init; } = [];
    public List<HiresSlice> ByType { get; init; } = [];
    public List<HiresSlice> ByVehicle { get; init; } = [];

    /// <summary>
    /// Hires share the depot-sheet shape rather than the transactions one: one row is one
    /// booking, dated by Start_Date, and the money is the booking amount rather than a payment.
    /// </summary>
    public static HiresReport Build(
        DashboardSectionViewModel section,
        string range,
        DateTime retrievedAt,
        int breakdownSize = 6)
    {
        var report = new HiresReport
        {
            Range = range,
            RetrievedAt = retrievedAt,
            FilterDescription = section.FilterDescription,
            ErrorMessage = section.ErrorMessage
        };

        if (section.ErrorMessage is not null || section.Rows.Count == 0)
        {
            return report;
        }

        var rows = section.Rows.Select(Parse).ToList();
        var total = rows.Sum(row => row.Amount);

        return new HiresReport
        {
            Range = range,
            RetrievedAt = retrievedAt,
            FilterDescription = section.FilterDescription,
            HireCount = rows.Count,
            TotalRevenue = total,
            PaidRevenue = rows.Where(row => row.Paid).Sum(row => row.Amount),
            UnpaidCount = rows.Count(row => !row.Paid),
            VehiclesUsed = rows.Select(row => row.Vehicle)
                .Where(vehicle => !string.IsNullOrWhiteSpace(vehicle))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(),
            TotalKm = rows.Sum(row => row.Km),
            Rows = rows
                .OrderByDescending(row => row.Date, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(row => row.Entry)
                .ToList(),
            ByClient = Slice(rows, row => row.Client, total, breakdownSize),
            ByType = Slice(rows, row => row.HireType, total, breakdownSize),
            ByVehicle = Slice(rows, row => row.Vehicle, total, breakdownSize)
        };
    }

    private static List<HiresSlice> Slice(
        IEnumerable<HiresRow> rows,
        Func<HiresRow, string> key,
        decimal total,
        int size)
    {
        var groups = rows
            .GroupBy(row => Blank(key(row)) is { Length: > 0 } value ? value : "Unspecified",
                     StringComparer.OrdinalIgnoreCase)
            .Select(group => new HiresSlice
            {
                Label = group.Key,
                Count = group.Count(),
                Amount = group.Sum(row => row.Amount),
                Share = total == 0 ? 0 : (double)(group.Sum(row => row.Amount) / total)
            })
            .OrderByDescending(item => item.Amount)
            .ToList();

        if (groups.Count <= size)
        {
            return groups;
        }

        var top = groups.Take(size - 1).ToList();
        var rest = groups.Skip(size - 1).ToList();
        top.Add(new HiresSlice
        {
            Label = $"Other ({rest.Count})",
            Count = rest.Sum(item => item.Count),
            Amount = rest.Sum(item => item.Amount),
            Share = total == 0 ? 0 : (double)(rest.Sum(item => item.Amount) / total)
        });
        return top;
    }

    private static HiresRow Parse(Dictionary<string, string> row)
    {
        var start = Date(row, "Start_Date");
        return new HiresRow
        {
            Date = start,
            Vehicle = Value(row, "Vehicle_No"),
            Fleet = Value(row, "Fleet_No"),
            Client = Value(row, "Client_Name") is { Length: > 0 } name ? name : Value(row, "Client"),
            HireType = Value(row, "Hire_Type"),
            Destination = Value(row, "Destination"),
            Driver = Value(row, "Driver"),
            Department = Value(row, "Department"),
            Amount = Money(row, "Amount"),
            Km = Money(row, "Km"),
            Paid = bool.TryParse(Value(row, "Paid"), out var paid) && paid,
            Entry = int.TryParse(Value(row, "Entry"), out var entry) ? entry : 0
        };
    }

    private static string Date(Dictionary<string, string> row, string column)
    {
        var raw = Value(row, column);
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return raw.Length > 10 ? raw[..10] : raw;
    }

    private static decimal Money(Dictionary<string, string> row, string column)
    {
        return decimal.TryParse(Value(row, column), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    /// <summary>BC varies the column spelling between pages, so try the common aliases.</summary>
    private static string Value(Dictionary<string, string> row, params string[] columns)
    {
        foreach (var column in columns)
        {
            foreach (var pair in row)
            {
                if (string.Equals(pair.Key, column, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(pair.Value) && pair.Value != "-")
                {
                    return pair.Value.Trim();
                }
            }
        }

        return string.Empty;
    }

    private static string Blank(string? value) => value?.Trim() ?? string.Empty;
}
