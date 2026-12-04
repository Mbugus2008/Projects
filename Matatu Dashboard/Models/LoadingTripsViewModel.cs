namespace Matatu_Dashboard.Models;

/// <summary>
/// Client-facing view of loading activity at the geofenced loading points.
///
/// The language here is deliberately plain, because the audience is the operator, not a
/// technician:
///   * a TRIP is a vehicle that got into the loading bay and actually loaded
///   * a "WENT ROUND" is a vehicle that arrived, found the bay full, drove out of the fence
///     and came back. Those short in/out cycles are real events, not tracking noise.
/// </summary>
public sealed class LoadingTripsViewModel
{
    public string Range { get; set; } = "today";
    public DateTime RetrievedAt { get; set; } = DateTime.Now;
    public string FilterDescription { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }

    /// <summary>Vehicles that loaded: an in/out cycle long enough to be a real loading stop.</summary>
    public int Trips { get; set; }

    /// <summary>Arrivals that could not load and had to go round.</summary>
    public int WentRound { get; set; }

    /// <summary>
    /// Arrivals where the unit stayed inside the fence long enough to load, but then drove out and
    /// came back: it was queueing in the yard, not loading. Counted separately from a round, and
    /// never counted as a completed trip.
    /// </summary>
    public int WaitedInBay { get; set; }

    public int Vehicles { get; set; }
    public int LoadingPoints { get; set; }

    /// <summary>Average times a vehicle had to go round for each load it completed.</summary>
    public double LoopsPerTrip { get; set; }

    /// <summary>Share of vehicles that queued to load and got in on their first attempt.</summary>
    public double LoadedFirstTimePct { get; set; }

    /// <summary>Vehicles that queued and did load - the base for <see cref="LoadedFirstTimePct"/>.</summary>
    public int LoadedVisits { get; set; }

    /// <summary>
    /// Arrivals at a fence that never led to a load - typically a fence the vehicle drives through
    /// rather than a loading bay. Kept out of the queueing figures so they cannot inflate them.
    /// </summary>
    public int PassThroughArrivals { get; set; }

    /// <summary>Average time spent in the bay on a successful load, in minutes.</summary>
    public double AverageLoadingMinutes { get; set; }

    public string? WorstHourLabel { get; set; }
    public double WorstHourPressure { get; set; }
    public string? BestHourLabel { get; set; }
    public double BestHourPressure { get; set; }

    public List<LoadingHourRow> Hours { get; set; } = [];
    public List<LoadingVehicleRow> ProblemVehicles { get; set; } = [];
    public List<LoadingPointRow> LoadingPointRows { get; set; } = [];

    /// <summary>
    /// Tracker loadings next to the trips recorded on the waybill, per vehicle —
    /// a load the tracker saw but the day book does not have (or the other way
    /// round) is the thing the desk chases.
    /// </summary>
    public List<LoadingComparisonRow> Comparison { get; set; } = [];

    /// <summary>Completed loads per vehicle, as seen by the tracker.</summary>
    public Dictionary<string, int> LoadsByVehicle { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The loads behind <see cref="LoadsByVehicle"/>, with the times they happened, so the
    /// comparison drill-down can show the tracker's side next to the waybill trips.
    /// </summary>
    public Dictionary<string, List<LoadingLoadRow>> LoadsByVehicleDetail { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Takeaways { get; set; } = [];

    /// <summary>True when the range held more arrivals than could be read in one pass.</summary>
    public bool Truncated { get; set; }

    public bool HasData => Trips > 0 || WentRound > 0;
}

/// <summary>One hour of the operating day.</summary>
public sealed class LoadingHourRow
{
    public int Hour { get; set; }
    public string Label => $"{Hour:00}:00";
    public int Trips { get; set; }
    public int WentRound { get; set; }

    /// <summary>Arrivals that waited inside the fence and then left without loading.</summary>
    public int Waited { get; set; }

    /// <summary>Share of arrivals this hour that did not end in a load, 0-100.</summary>
    public double PressurePct { get; set; }

    public bool IsWorst { get; set; }
}

public sealed class LoadingVehicleRow
{
    public string Vehicle { get; set; } = string.Empty;
    public int Trips { get; set; }
    public int WentRound { get; set; }
    public int WaitedInBay { get; set; }
    public double PressurePct { get; set; }
    public double AverageLoadingMinutes { get; set; }
}

public sealed class LoadingPointRow
{
    public string Name { get; set; } = string.Empty;
    public int Trips { get; set; }
    public int WentRound { get; set; }

    /// <summary>Arrivals that queued inside the fence before driving out again.</summary>
    public int Waited { get; set; }

    public double SuccessPct { get; set; }
}

/// <summary>One completed load, with the times the tracker recorded (local time).</summary>
public sealed class LoadingLoadRow
{
    public string LoadingPoint { get; set; } = string.Empty;
    public DateTime Arrived { get; set; }
    public DateTime LoadedAt { get; set; }
    public DateTime Departed { get; set; }
    public double MinutesInBay { get; set; }
    public double WaitMinutes { get; set; }
}

/// <summary>One vehicle: loadings the tracker counted vs trips on the waybill.</summary>
public sealed class LoadingComparisonRow
{
    public string Vehicle { get; set; } = string.Empty;
    public string Fleet { get; set; } = string.Empty;

    /// <summary>Completed loads the tracker saw (a stay long enough to load).</summary>
    public int Loadings { get; set; }

    /// <summary>Trips recorded against the vehicle's waybill for the same range.</summary>
    public int Trips { get; set; }

    /// <summary>The trips behind <see cref="Trips"/>, for the drill-down.</summary>
    public List<LoadingComparisonTrip> TripsDetail { get; set; } = [];

    /// <summary>The tracker loads behind <see cref="Loadings"/>, with their times.</summary>
    public List<LoadingComparisonLoad> LoadsDetail { get; set; } = [];

    public int Difference => Loadings - Trips;

    public string Note => Difference switch
    {
        > 0 => "Tracker saw more loads",
        < 0 => "Trips missing on tracker",
        _ => "Match"
    };
}

/// <summary>One waybill trip, as the loading drill-down shows it.</summary>
public sealed class LoadingComparisonTrip
{
    public int Entry { get; set; }
    public int TripNo { get; set; }
    public string From { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Departure { get; set; } = "-";
    public string Arrival { get; set; } = "-";
    public int Pax { get; set; }
    public decimal Fare { get; set; }
    public decimal Total { get; set; }
    public decimal Received { get; set; }
    public string Status { get; set; } = string.Empty;

    /// <summary>Route number and description in one cell: "40 · Ngumo - Town".</summary>
    public string RouteText => string.IsNullOrWhiteSpace(Description) || Description.Equals(From, StringComparison.OrdinalIgnoreCase)
        ? From
        : $"{From} · {Description}";

    /// <summary>Minutes past midnight of the departure, so loads and trips can be read in time order.</summary>
    public int SortKey { get; set; }
}

/// <summary>One tracker load, as the comparison drill-down shows it.</summary>
public sealed class LoadingComparisonLoad
{
    public string LoadingPoint { get; set; } = string.Empty;

    /// <summary>Whether the whole visit is shown when the pointer rests on the row.</summary>
    public string Tip { get; set; } = string.Empty;

    /// <summary>When the vehicle left the bay after loading.</summary>
    public string Departed { get; set; } = "-";

    /// <summary>Minutes spent in the bay on the load.</summary>
    public string InBay { get; set; } = "-";

    /// <summary>Minutes past midnight of <see cref="Departed"/>, used to interleave with the trips.</summary>
    public int SortKey { get; set; }
}
