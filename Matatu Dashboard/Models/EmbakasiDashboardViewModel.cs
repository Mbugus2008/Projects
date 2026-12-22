namespace Matatu_Dashboard.Models;

/// <summary>
/// One slice of the "mix by collection type" donut. <see cref="Code"/> is the transaction type
/// code stored on the transaction row (SERVICE, SHARES, BONUS, ...).
/// </summary>
public sealed record EmbakasiSliceViewModel(string Code, string Label, decimal Amount, int Count, string Color);

/// <summary>Expected vs collected for one vehicle over the selected period.</summary>
public sealed class EmbakasiVehicleRowViewModel
{
    public string Vehicle { get; init; } = string.Empty;
    public string VehicleType { get; init; } = string.Empty;
    public int OperatingDays { get; init; }
    public decimal Expected { get; init; }
    public decimal Collected { get; init; }
    public decimal Variance => Collected - Expected;

    /// <summary>Collected / expected, clamped to 0..1 for the coverage bar.</summary>
    public double Coverage => Expected <= 0 ? (Collected > 0 ? 1d : 0d) : Math.Clamp((double)(Collected / Expected), 0d, 1d);
}

/// <summary>One day of the collection pulse strip (last 7 days, whatever the selected range).</summary>
public sealed class EmbakasiPulseDayViewModel
{
    public DateTime Date { get; init; }
    public string Label { get; init; } = string.Empty;
    public string FullLabel { get; init; } = string.Empty;
    public decimal Total { get; init; }
    public IReadOnlyDictionary<string, decimal> ByType { get; init; } = new Dictionary<string, decimal>();
}

/// <summary>A named series used by the pulse chart and its legend.</summary>
public sealed record EmbakasiSeriesViewModel(string Code, string Label, string Color, decimal Total);

/// <summary>
/// One vehicle on one day - the per-type breakdown that reconciles with the BC collection sheet.
/// Savings = SHARES, Service = SERVICE, Bonus = BONUS, Legal = LEGAL, Maintenance = MAINTENANCE.
/// </summary>
public sealed class EmbakasiDailyRowViewModel
{
    public DateTime Date { get; init; }
    public string DayLabel { get; init; } = string.Empty;
    public string Vehicle { get; init; } = string.Empty;
    public decimal Savings { get; init; }
    public decimal Service { get; init; }
    public decimal Bonus { get; init; }
    public decimal Legal { get; init; }
    public decimal Maintenance { get; init; }
    /// <summary>Any collection type outside the five above (Parking, Crew savings, ...).</summary>
    public decimal Other { get; init; }
    public decimal Total { get; init; }
    public int Lines { get; init; }
}

public sealed class EmbakasiDashboardViewModel
{
    public string Range { get; set; } = "today";
    public string RangeLabel { get; set; } = "Today";
    public bool IsCustomRange { get; set; }
    /// <summary>Comma-separated plates the user filtered on (empty = all vehicles).</summary>
    public string VehicleFilter { get; set; } = string.Empty;
    public IReadOnlyList<string> VehiclePlates { get; set; } = Array.Empty<string>();
    /// <summary>Every plate in VehiclesBasics - used for the filter's autocomplete list.</summary>
    public IReadOnlyList<string> KnownVehicles { get; set; } = Array.Empty<string>();
    public DateTime RangeStart { get; set; }
    public DateTime RangeEnd { get; set; }
    public DateTime RetrievedAt { get; set; } = DateTime.Now;
    public string? ErrorMessage { get; set; }
    public bool Truncated { get; set; }
    public string ServiceUrl { get; set; } = string.Empty;

    // ---- headline KPIs -------------------------------------------------
    public decimal CollectedTotal { get; set; }
    /// <summary>SERVICE + SHARES only - the collection types the daily contribution covers (BONUS is extra).</summary>
    public decimal ServiceSavingsTotal { get; set; }
    public decimal ExpectedTotal { get; set; }
    public decimal Variance => ServiceSavingsTotal - ExpectedTotal;
    public int LineItems { get; set; }
    public int DistinctVehicles { get; set; }
    public int ActiveVehicles { get; set; }
    public int OperatingDays { get; set; }

    // ---- mix by collection type ---------------------------------------
    public List<EmbakasiSliceViewModel> TypeMix { get; set; } = new();

    // ---- expected vs collected ----------------------------------------
    public List<EmbakasiVehicleRowViewModel> Vehicles { get; set; } = new();
    public decimal VehiclesCollected => Vehicles.Sum(row => row.Collected);
    public decimal VehiclesExpected => Vehicles.Sum(row => row.Expected);

    // ---- daily collections by vehicle (date x vehicle) -----------------
    public List<EmbakasiDailyRowViewModel> Daily { get; set; } = new();
    public int DailyRowCount { get; set; }
    public bool DailyTruncated { get; set; }
    public decimal DailySavings => Daily.Sum(row => row.Savings);
    public decimal DailyService => Daily.Sum(row => row.Service);
    public decimal DailyBonus => Daily.Sum(row => row.Bonus);
    public decimal DailyLegal => Daily.Sum(row => row.Legal);
    public decimal DailyMaintenance => Daily.Sum(row => row.Maintenance);
    public decimal DailyOther => Daily.Sum(row => row.Other);
    public decimal DailyTotal => Daily.Sum(row => row.Total);

    // ---- collection pulse (always last 7 days) ------------------------
    public List<EmbakasiPulseDayViewModel> Pulse { get; set; } = new();
    public List<EmbakasiSeriesViewModel> PulseSeries { get; set; } = new();
    public decimal PulseTotal => Pulse.Sum(day => day.Total);
    public decimal PulseBest => Pulse.Count == 0 ? 0 : Pulse.Max(day => day.Total);
    public string PulseBestLabel => Pulse.Count == 0 ? "-" : Pulse.OrderByDescending(day => day.Total).First().Label;

    // ---- operations ----------------------------------------------------
    public decimal ExpensesTotal { get; set; }
    public int TripHeaders { get; set; }
    public int CrewFilledHeaders { get; set; }
    public int Crew2FilledHeaders { get; set; }
    public int MembersOnBoard { get; set; }
    /// <summary>Balance of G/L 4020 "Unallocated Bonus" (driver + conductor share with no crew on the header).</summary>
    public decimal UnallocatedCrewBonus { get; set; }

    // ---- bonus split (percentages come from Bonus Share Setup in BC) ----
    public decimal BonusTotal { get; set; }
    public decimal BonusOwnerPercent { get; set; } = 50m;
    public decimal BonusDriverPercent { get; set; } = 20m;
    public decimal BonusConductorPercent { get; set; } = 20m;
    public decimal BonusSaccoPercent { get; set; } = 10m;
    public decimal BonusCrewPercent => BonusDriverPercent + BonusConductorPercent;
    public decimal BonusOwnerShare => BonusTotal * BonusOwnerPercent / 100m;
    public decimal BonusCrewShare => BonusTotal * BonusCrewPercent / 100m;
    public decimal BonusSaccoShare => BonusTotal * BonusSaccoPercent / 100m;
    public int BonusLines { get; set; }

    public double CrewCoverage => TripHeaders <= 0 ? 0 : Math.Round(100d * CrewFilledHeaders / TripHeaders, 1);
    public decimal NetAfterCosts => CollectedTotal - ExpensesTotal;
}
