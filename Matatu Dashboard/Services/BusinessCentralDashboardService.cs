using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Matatu_Dashboard.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Matatu_Dashboard.Services;

public sealed class BusinessCentralDashboardService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> CacheLocks = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] TypeFieldCandidates = [
        "Type",
        "Transaction_Type",
        "Transaction Type",
        "Transtype",
        "Trans Type",
        "Trans_Type",
        "Type_Summary",
        "Entry_Type",
        "Fuel_Type"
    ];

    private static readonly string[] AgentFieldCandidates = [
        "Agent",
        "Agent_Code",
        "Agent_No",
        "Fuel_Agent",
        "Agent Name",
        "Agent_Name",
        "Created_By",
        "User_ID",
        "User Id"
    ];

    private static readonly string[] AccountFieldCandidates = [
        "Account_No",
        "Account No",
        "Account_Name",
        "Account Name",
        "Customer_No",
        "Customer_Name",
        "Customer Name"
    ];

    private static readonly string[] DocumentFieldCandidates = [
        "Document_No",
        "Document No",
        "Document",
        "Doc_No"
    ];

    private static readonly string[] ReferenceFieldCandidates = [
        "OTTN",
        "Reference_No",
        "Reference No",
        "Receipt_No",
        "Receipt No"
    ];

    private static readonly string[] PreferredSummaryFields = [
        "Mpesa",
        "Cash",
        "Offload",
        "Operation",
        "Management",
        "Daily_Contribution",
        "Fuel_Amount",
        "Cost",
        "Quantity",
        "Qty",
        "Litres",
        "Ltrs"
    ];

    private static readonly string[] AmountFieldCandidates = [
        "Amount_Paid",
        "Amount",
        "Transaction_Amount",
        "Total_Amount",
        "Net_Amount",
        "Credit_Amount",
        "Debit_Amount",
        "Fuel_Amount",
        "Cost"
    ];

    private static readonly string[] TotalLitresFieldCandidates = [
        "Total_Litres",
        "Total Litres",
        "TotalLitres",
        "Litres",
        "Ltrs",
        "Quantity",
        "Qty"
    ];

    private static readonly string[] DateFieldCandidates = [
        "Transaction_Date",
        "Posting_Date",
        "Date",
        "Created_At",
        "Created_Date",
        "Document_Date"
    ];

    // The transactions feed carries the true posting moment in Transaction_Time (UTC). The date
    // field alone collapses every row to midnight, so the flow chart needs this to plot a day.
    private static readonly string[] TimeFieldCandidates = [
        "Transaction_Time",
        "Time_Posted",
        "Creation_time",
        "Time"
    ];

    private static readonly string[] VehicleFieldCandidates = [
        "Loan_No",
        "Vehicle_Number",
        "Vehicle_No",
        "Vehicle No",
        "Vehicle",
        "Fleet_No",
        "Registration_No"
    ];

    private readonly BusinessCentralDashboardOptions _options;
    private readonly IMemoryCache _cache;
    private readonly ILogger<BusinessCentralDashboardService> _logger;

    public BusinessCentralDashboardService(
        IOptions<BusinessCentralDashboardOptions> options,
        IMemoryCache cache,
        ILogger<BusinessCentralDashboardService> logger)
    {
        _options = options.Value;
        _cache = cache;
        _logger = logger;
    }

    public async Task<BusinessCentralDashboardViewModel> GetDashboardAsync(string? range, CancellationToken cancellationToken = default)
    {
        return await GetOrCreateDashboardAsync(range, transactionsOnly: false, cancellationToken);
    }

    public async Task<BusinessCentralDashboardViewModel> GetShareDashboardAsync(string? range, CancellationToken cancellationToken = default)
    {
        return await GetOrCreateDashboardAsync(range, transactionsOnly: true, cancellationToken);
    }

    public async Task WarmShareDashboardAsync(IEnumerable<string>? ranges = null, CancellationToken cancellationToken = default)
    {
        var normalizedRanges = (ranges ?? ["today"])
            .Select(NormalizeRange)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var range in normalizedRanges)
        {
            await GetOrCreateDashboardAsync(range, transactionsOnly: true, cancellationToken);
        }
    }

    /// <summary>
    /// A single configured source as a dashboard section.
    ///
    /// <paramref name="fullRows"/> is for the reports that must show every record they loaded
    /// (Trip Book builds one row per trip); without it a section carries only the first
    /// <see cref="BusinessCentralDashboardOptions.MaxRows"/> rows meant for on-screen tables.
    /// </summary>
    public async Task<DashboardSectionViewModel> GetSourceSectionAsync(string sourceName, string? range, CancellationToken cancellationToken = default, bool fullRows = false)
    {
        var selectedRange = NormalizeRange(range);
        var cacheKey = $"section:{NormalizeSourceName(sourceName)}:{selectedRange}:{(fullRows ? "all" : "first")}";

        if (_cache.TryGetValue<DashboardSectionViewModel>(cacheKey, out var cachedSection) && cachedSection is not null)
        {
            return cachedSection;
        }

        var cacheLock = CacheLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue<DashboardSectionViewModel>(cacheKey, out cachedSection) && cachedSection is not null)
            {
                return cachedSection;
            }

            var section = await BuildSourceSectionAsync(sourceName, selectedRange, cancellationToken, fullRows);
            if (_options.SectionCacheSeconds > 0)
            {
                _cache.Set(cacheKey, section, TimeSpan.FromSeconds(_options.SectionCacheSeconds));
            }
            return section;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    /// <summary>
    /// Loading performance at the geofenced loading points: how often vehicles arrived, found the
    /// bay full and had to go round, versus trips that loaded normally.
    /// </summary>
    public async Task<LoadingTripsViewModel> GetLoadingTripsAsync(string? range, CancellationToken cancellationToken = default)
    {
        var selectedRange = NormalizeRange(range);
        var cacheKey = $"loading:{selectedRange}";

        if (_cache.TryGetValue<LoadingTripsViewModel>(cacheKey, out var cachedModel) && cachedModel is not null)
        {
            return cachedModel;
        }

        var cacheLock = CacheLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue<LoadingTripsViewModel>(cacheKey, out cachedModel) && cachedModel is not null)
            {
                return cachedModel;
            }

            var model = await BuildLoadingTripsAsync(selectedRange, cancellationToken);
            _cache.Set(cacheKey, model, TimeSpan.FromSeconds(Math.Max(5, _options.CacheSeconds)));
            return model;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    /// <summary>
    /// Vehicle-by-vehicle detail behind the loading screen: every arrival at a loading point with
    /// the times attached, so the client can follow one unit's day instead of one percentage.
    /// </summary>
    public async Task<LoadingVehicleTripsViewModel> GetLoadingVehicleTripsAsync(
        string? range,
        string? vehicle,
        bool loadsOnly,
        CancellationToken cancellationToken = default)
    {
        var selectedRange = NormalizeRange(range);
        var (_, description) = BuildLoadingRequest(selectedRange);
        var (items, error) = await LoadLoadingItemsAsync(selectedRange, cancellationToken);

        if (items is null)
        {
            return new LoadingVehicleTripsViewModel
            {
                Range = selectedRange,
                RetrievedAt = DateTime.Now,
                FilterDescription = description,
                SelectedVehicle = vehicle,
                LoadsOnly = loadsOnly,
                ErrorMessage = error
            };
        }

        var scope = await GetLoadingVehicleScopeAsync(cancellationToken);
        items = await FilterLoadingItemsAsync(items, scope);
        if (scope is not null)
        {
            description = $"{description} · {scope.Description}";
        }

        var detail = LoadingTripsBuilder.BuildVehicleTrips(items, selectedRange, DateTime.Now, description, vehicle, loadsOnly);
        detail.Truncated = items.Count >= MaxLoadingItems;
        await ApplyFleetNumbersAsync(detail, cancellationToken);
        return detail;
    }

    /// <summary>
    /// Adds the depot's fleet number to each row. Depot staff know units by fleet number, not by
    /// plate, so the picker is hard to use without it. A failure here must not break the page.
    /// </summary>
    private async Task ApplyFleetNumbersAsync(LoadingVehicleTripsViewModel model, CancellationToken cancellationToken)
    {
        var fleets = await GetVehicleFleetsAsync(cancellationToken);
        if (fleets.Count == 0)
        {
            return;
        }

        foreach (var row in model.Vehicles)
        {
            if (fleets.TryGetValue(row.Vehicle, out var fleet))
            {
                row.Fleet = fleet;
            }
        }

        foreach (var row in model.TripRows)
        {
            if (fleets.TryGetValue(row.Vehicle, out var fleet))
            {
                row.Fleet = fleet;
            }
        }
    }

    /// <summary>Vehicle number to fleet number, read once and cached - it changes rarely.</summary>
    private async Task<Dictionary<string, string>> GetVehicleFleetsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "vehicle-fleets";
        if (_cache.TryGetValue<Dictionary<string, string>>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var empty = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return empty;
        }

        try
        {
            var baseUrl = string.IsNullOrWhiteSpace(_options.VehiclesUrl) ? DefaultVehiclesUrl : _options.VehiclesUrl;
            var requestUrl = $"{baseUrl}?$select=Vehicle_Number,Fleet_No&$orderby=Vehicle_Number";

            using var handler = new HttpClientHandler
            {
                PreAuthenticate = true,
                UseDefaultCredentials = _options.UseDefaultCredentials
            };

            handler.Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(requestUrl);

            using var httpClient = new HttpClient(handler);
            var items = await LoadAllItemsAsync(httpClient, requestUrl, cancellationToken, 5000);

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var vehicle = GetStringValue(item, "Vehicle_Number");
                var fleet = GetStringValue(item, "Fleet_No");

                if (!string.IsNullOrWhiteSpace(vehicle) && !string.IsNullOrWhiteSpace(fleet))
                {
                    map[vehicle.Trim()] = fleet.Trim();
                }
            }

            _logger.LogInformation("Loaded {Count} vehicle/fleet numbers.", map.Count);
            _cache.Set(cacheKey, map, TimeSpan.FromSeconds(Math.Max(300, _options.ShareCacheSeconds)));
            return map;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load vehicle fleet numbers; the vehicle picker will show plates only.");
            return empty;
        }
    }

    /// <summary>
    /// Vehicle number to seating capacity ("51 Seater"), read once and cached.
    /// Route Targets are keyed by capacity, so the trip report needs it to show
    /// the target that actually applies to the vehicle.
    /// </summary>
    public async Task<Dictionary<string, string>> GetVehicleCapacitiesAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "vehicle-capacities";
        if (_cache.TryGetValue<Dictionary<string, string>>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var empty = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return empty;
        }

        try
        {
            var baseUrl = string.IsNullOrWhiteSpace(_options.VehiclesUrl) ? DefaultVehiclesUrl : _options.VehiclesUrl;
            var requestUrl = $"{baseUrl}?$select=Vehicle_Number,Vehicle_Type&$orderby=Vehicle_Number";

            using var handler = new HttpClientHandler
            {
                PreAuthenticate = true,
                UseDefaultCredentials = _options.UseDefaultCredentials
            };

            handler.Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(requestUrl);

            using var httpClient = new HttpClient(handler);
            var items = await LoadAllItemsAsync(httpClient, requestUrl, cancellationToken, 5000);

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var vehicle = GetStringValue(item, "Vehicle_Number");
                // BC returns the option caption, sometimes padded (" 37 Seater").
                var capacity = GetStringValue(item, "Vehicle_Type")?.Trim() ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(vehicle) && capacity.Length > 0)
                {
                    map[vehicle.Trim()] = capacity;
                }
            }

            _logger.LogInformation("Loaded {Count} vehicle capacities.", map.Count);
            _cache.Set(cacheKey, map, TimeSpan.FromSeconds(Math.Max(300, _options.ShareCacheSeconds)));
            return map;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load vehicle capacities; the trip report will not show them.");
            return empty;
        }
    }

    private async Task<LoadingTripsViewModel> BuildLoadingTripsAsync(string selectedRange, CancellationToken cancellationToken)
    {
        var (_, description) = BuildLoadingRequest(selectedRange);
        var (items, error) = await LoadLoadingItemsAsync(selectedRange, cancellationToken);

        if (items is null)
        {
            return new LoadingTripsViewModel
            {
                Range = selectedRange,
                RetrievedAt = DateTime.Now,
                FilterDescription = description,
                ErrorMessage = error
            };
        }

        var scope = await GetLoadingVehicleScopeAsync(cancellationToken);
        items = await FilterLoadingItemsAsync(items, scope);
        if (scope is not null)
        {
            description = $"{description} · {scope.Description}";
        }

        var summary = LoadingTripsBuilder.Build(items, selectedRange, DateTime.Now, description);
        summary.Truncated = items.Count >= MaxLoadingItems;
        summary.Comparison = await BuildLoadingsComparisonAsync(
            summary.LoadsByVehicle, summary.LoadsByVehicleDetail, selectedRange, scope, cancellationToken);
        return summary;
    }

    /// <summary>
    /// Loadings the tracker counted beside the trips booked on the waybill, per
    /// vehicle. A difference either way is what the desk chases: a load nobody
    /// wrote down, or a written trip the tracker never saw.
    /// </summary>
    private async Task<List<LoadingComparisonRow>> BuildLoadingsComparisonAsync(
        IReadOnlyDictionary<string, int> loadsByVehicle,
        IReadOnlyDictionary<string, List<LoadingLoadRow>> loadsDetailByVehicle,
        string selectedRange,
        LoadingVehicleScope? scope,
        CancellationToken cancellationToken)
    {
        var rows = new List<LoadingComparisonRow>();

        try
        {
            var waybillsTask = GetSourceSectionAsync("Waybill", selectedRange, cancellationToken, fullRows: true);
            var tripsTask = GetSourceSectionAsync("Waybill Trip", selectedRange, cancellationToken, fullRows: true);
            await Task.WhenAll(waybillsTask, tripsTask);
            var waybills = await waybillsTask;
            var trips = await tripsTask;
            var fleets = await GetVehicleFleetsAsync(cancellationToken);

            // Plates are written differently in the two systems ("KBV 283R" in
            // BC, "KBV283R" in the tracker), so both sides are matched on
            // letters and digits only.
            var vehicleByEntry = new Dictionary<int, string>();
            foreach (var waybill in waybills.Rows)
            {
                var entry = WaybillReport.Whole(waybill, "Entry_No");
                var vehicle = WaybillReport.Value(waybill, "Vehicle_No").Trim();
                if (entry > 0 && vehicle.Length > 0) vehicleByEntry.TryAdd(entry, vehicle);
            }

            var tripsByPlate = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var tripDetailByPlate = new Dictionary<string, List<LoadingComparisonTrip>>(StringComparer.OrdinalIgnoreCase);
            var displayPlate = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var trip in trips.Rows)
            {
                var entry = WaybillReport.Whole(trip, "Weign_Bridge_id");
                if (!vehicleByEntry.TryGetValue(entry, out var vehicle)) continue;
                var key = PlateKey(vehicle);

                // Another company's vehicle: the loading screen is scoped, so its trips are too.
                if (scope is not null && scope.Plates.Count > 0 && !scope.Plates.Contains(key)) continue;

                tripsByPlate[key] = tripsByPlate.TryGetValue(key, out var count) ? count + 1 : 1;
                displayPlate.TryAdd(key, vehicle);

                if (!tripDetailByPlate.TryGetValue(key, out var list))
                {
                    list = [];
                    tripDetailByPlate[key] = list;
                }
                list.Add(new LoadingComparisonTrip
                {
                    Entry = entry,
                    TripNo = WaybillReport.Whole(trip, "Trip_No"),
                    From = WaybillReport.Value(trip, "From", "-"),
                    Description = WaybillReport.Value(trip, "Description", string.Empty),
                    Departure = WaybillReport.Clock(WaybillReport.Value(trip, "From_Time")),
                    Arrival = WaybillReport.Clock(WaybillReport.Value(trip, "To_Time")),
                    Pax = WaybillReport.Whole(trip, "Pax_No"),
                    Fare = WaybillReport.Number(trip, "Fare_Amount"),
                    Total = WaybillReport.Number(trip, "Total"),
                    Received = TripTargetReport.Collected(trip),
                    Status = WaybillReport.TripStatus(trip),
                    SortKey = ClockMinutes(WaybillReport.Clock(WaybillReport.Value(trip, "From_Time")),
                        WaybillReport.Clock(WaybillReport.Value(trip, "To_Time")))
                });
            }

            var loadsByPlate = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in loadsByVehicle)
            {
                var key = PlateKey(pair.Key);
                if (key.Length == 0) continue;
                loadsByPlate[key] = loadsByPlate.TryGetValue(key, out var count) ? count + pair.Value : pair.Value;
                displayPlate.TryAdd(key, pair.Key);
            }

            // The loads themselves, so the drill-down can show when the tracker saw them.
            var loadsDetailByPlate = new Dictionary<string, List<LoadingComparisonLoad>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in loadsDetailByVehicle)
            {
                var key = PlateKey(pair.Key);
                if (key.Length == 0) continue;
                if (!loadsDetailByPlate.TryGetValue(key, out var list))
                {
                    list = [];
                    loadsDetailByPlate[key] = list;
                }

                list.AddRange(pair.Value.Select(load => new LoadingComparisonLoad
                {
                    LoadingPoint = load.LoadingPoint,
                    Departed = load.Departed.ToString("HH:mm"),
                    InBay = $"{load.MinutesInBay:0.#} min",
                    SortKey = load.Departed.Hour * 60 + load.Departed.Minute,
                    Tip = $"Arrived {load.Arrived:HH:mm} · loaded {load.LoadedAt:HH:mm} · left {load.Departed:HH:mm}"
                          + (load.WaitMinutes > 0 ? $" · waited {load.WaitMinutes:0} min" : string.Empty)
                }));
            }

            var fleetByPlate = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in fleets)
            {
                fleetByPlate.TryAdd(PlateKey(pair.Key), pair.Value);
            }

            var plates = loadsByPlate.Keys
                .Union(tripsByPlate.Keys, StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => int.TryParse(fleetByPlate.TryGetValue(p, out var fleetText) ? fleetText.Trim() : string.Empty, out var fleet) ? fleet : int.MaxValue)
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase);

            foreach (var plate in plates)
            {
                rows.Add(new LoadingComparisonRow
                {
                    Vehicle = displayPlate.TryGetValue(plate, out var shown) ? shown : plate,
                    Fleet = fleetByPlate.TryGetValue(plate, out var fleet) ? fleet : string.Empty,
                    Loadings = loadsByPlate.TryGetValue(plate, out var loads) ? loads : 0,
                    Trips = tripsByPlate.TryGetValue(plate, out var tripCount) ? tripCount : 0,
                    TripsDetail = tripDetailByPlate.TryGetValue(plate, out var detail)
                        ? detail.OrderBy(t => t.Entry).ThenBy(t => t.TripNo).ToList()
                        : [],
                    LoadsDetail = loadsDetailByPlate.TryGetValue(plate, out var loadDetail)
                        ? loadDetail.OrderBy(load => load.SortKey).ToList()
                        : []
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not compare tracker loadings with waybill trips.");
        }

        return rows;
    }

    /// <summary>Letters and digits only, upper-cased: "KBV 283R" and "KBV283R" match.</summary>
    internal static string PlateKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var buffer = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c)) buffer.Append(char.ToUpperInvariant(c));
        }
        return buffer.ToString();
    }

    /// <summary>
    /// The fleet the loading screens cover: every VehiclesBasics unit whose Code is the configured
    /// company code. Null means no filter - the screens then show every device the tracker saw.
    /// </summary>
    private async Task<LoadingVehicleScope?> GetLoadingVehicleScopeAsync(CancellationToken cancellationToken)
    {
        var code = (_options.LoadingVehicleCode ?? string.Empty).Trim();
        if (code.Length == 0)
        {
            return null;
        }

        var cacheKey = $"loading-vehicle-scope:{code}";
        if (_cache.TryGetValue<LoadingVehicleScope>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return null;
        }

        try
        {
            var baseUrl = string.IsNullOrWhiteSpace(_options.VehiclesUrl) ? DefaultVehiclesUrl : _options.VehiclesUrl;
            var filter = Uri.EscapeDataString($"Code eq '{code.Replace("'", "''")}'");
            var requestUrl = $"{baseUrl}?$select=Vehicle_Number,Code,Name&$filter={filter}";

            using var handler = new HttpClientHandler
            {
                PreAuthenticate = true,
                UseDefaultCredentials = _options.UseDefaultCredentials
            };

            handler.Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(requestUrl);

            using var httpClient = new HttpClient(handler);
            var items = await LoadAllItemsAsync(httpClient, requestUrl, cancellationToken, 5000);

            var plates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var label = string.Empty;
            foreach (var item in items)
            {
                var vehicle = GetStringValue(item, "Vehicle_Number");
                if (!string.IsNullOrWhiteSpace(vehicle))
                {
                    plates.Add(PlateKey(vehicle));
                }

                if (label.Length == 0)
                {
                    label = GetStringValue(item, "Name")?.Trim() ?? string.Empty;
                }
            }

            var scope = new LoadingVehicleScope(plates, label, code);
            _logger.LogInformation("Loading screens scoped to {Count} vehicles of code {Code}.", plates.Count, code);
            _cache.Set(cacheKey, scope, TimeSpan.FromSeconds(Math.Max(300, _options.ShareCacheSeconds)));
            return scope;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the vehicles of code {Code}; the loading screens will show every vehicle.", code);
            return null;
        }
    }

    /// <summary>Drops tracker events for vehicles outside the loading screens' company.</summary>
    private async Task<List<JsonElement>> FilterLoadingItemsAsync(List<JsonElement> items, LoadingVehicleScope? scope)
    {
        if (scope is null || scope.Plates.Count == 0)
        {
            return items;
        }

        var filtered = items
            .Where(item => scope.Plates.Contains(PlateKey(GetStringValue(item, "Vehicle_No"))))
            .ToList();

        if (filtered.Count != items.Count)
        {
            _logger.LogInformation(
                "Loading screens: kept {Kept} of {Total} tracker events ({Scope}).",
                filtered.Count, items.Count, scope.Description);
        }

        return filtered;
    }

    /// <summary>The fleet the loading screens are scoped to, plus a label for the page subtitle.</summary>
    public sealed record LoadingVehicleScope(HashSet<string> Plates, string Label, string Code)
    {
        public string Description => Label.Length > 0 ? $"{Label} vehicles only" : $"vehicles with code {Code} only";
    }

    /// <summary>
    /// The company scope every report can share: the plates of VehiclesBasics rows whose
    /// Code matches <c>BusinessCentral:LoadingVehicleCode</c>. Null means no filter.
    /// </summary>
    public Task<LoadingVehicleScope?> GetVehicleScopeAsync(CancellationToken cancellationToken = default)
        => GetLoadingVehicleScopeAsync(cancellationToken);

    /// <summary>
    /// Minutes past midnight of a "HH:mm" clock, so tracker loads and waybill trips can be
    /// interleaved. Falls back to the second clock, then to last place.
    /// </summary>
    private static int ClockMinutes(params string?[] clocks)
    {
        foreach (var clock in clocks)
        {
            if (string.IsNullOrWhiteSpace(clock) || clock == "-") continue;
            if (TimeSpan.TryParse(clock, System.Globalization.CultureInfo.InvariantCulture, out var span))
            {
                return (int)Math.Round(span.TotalMinutes);
            }
        }

        return int.MaxValue;
    }

    /// <summary>
    /// Raw fence alerts for a range, cached. The summary and the vehicle detail page both read
    /// from here, so a range is only ever fetched once per cache window however many times the
    /// user switches between the two screens.
    /// </summary>
    private async Task<(List<JsonElement>? Items, string? Error)> LoadLoadingItemsAsync(
        string selectedRange,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return (null, "Business Central credentials are missing in appsettings.json.");
        }

        var cacheKey = $"loading-items:{selectedRange}";
        if (_cache.TryGetValue<List<JsonElement>>(cacheKey, out var cached) && cached is not null)
        {
            return (cached, null);
        }

        var cacheLock = CacheLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue<List<JsonElement>>(cacheKey, out cached) && cached is not null)
            {
                return (cached, null);
            }

            var (requestUrl, _) = BuildLoadingRequest(selectedRange);

            using var handler = new HttpClientHandler
            {
                PreAuthenticate = true,
                UseDefaultCredentials = _options.UseDefaultCredentials
            };

            handler.Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(requestUrl);

            using var httpClient = new HttpClient(handler);
            var items = await LoadAllItemsAsync(httpClient, requestUrl, cancellationToken, MaxLoadingItems);
            _cache.Set(cacheKey, items, TimeSpan.FromSeconds(Math.Max(5, _options.CacheSeconds)));
            return (items, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load loading performance data for {Range}", selectedRange);
            return (null, ex.Message);
        }
        finally
        {
            cacheLock.Release();
        }
    }

    private (string Url, string Description) BuildLoadingRequest(string selectedRange)
    {
        var baseUrl = string.IsNullOrWhiteSpace(_options.ProtrackAlertsUrl) ? DefaultProtrackAlertsUrl : _options.ProtrackAlertsUrl;
        var (start, endExclusive) = ResolveLoadingRange(selectedRange);
        var timeZone = LoadingTripsBuilder.DisplayTimeZone;

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(start, DateTimeKind.Unspecified), timeZone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(endExclusive, DateTimeKind.Unspecified), timeZone);

        // Only fence entries/exits matter here, and the window bounds keep a week or month query bounded.
        var filter = $"(Alarm_Type eq 5 or Alarm_Type eq 6) and GPS_Date_Time ge {startUtc:yyyy-MM-ddTHH:mm:ssZ} " +
                     $"and GPS_Date_Time lt {endUtc:yyyy-MM-ddTHH:mm:ssZ}";
        var url = $"{baseUrl}?$filter={Uri.EscapeDataString(filter)}" +
                  "&$select=IMEI,Vehicle_No,Alarm_Type,Geofence_Name,GPS_Date_Time&$orderby=Entry_No";

        return (url, BuildFilterDescription(selectedRange, start, endExclusive.AddDays(-1)));
    }

    private static string BuildFilterDescription(string selectedRange, DateTime start, DateTime end)
    {
        return selectedRange switch
        {
            "yesterday" => $"Loading activity for yesterday ({start:dd MMM yyyy})",
            "week" => $"Loading activity {start:dd MMM} - {end:dd MMM yyyy}",
            "month" => $"Loading activity {start:dd MMM} - {end:dd MMM yyyy}",
            _ when DateTime.TryParseExact(selectedRange, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                => $"Loading activity on {start:dd MMM yyyy}",
            _ when TryParseExplicitRange(selectedRange, out _, out _)
                => $"Loading activity {start:dd MMM} - {end.AddDays(-1):dd MMM yyyy}",
            _ => $"Loading activity today ({start:dd MMM yyyy})"
        };
    }

    /// <summary>Local-day range for the selector, with an exclusive end so "today" is a full day.</summary>
    private static (DateTime Start, DateTime EndExclusive) ResolveLoadingRange(string selectedRange)
    {
        if (DateTime.TryParseExact(selectedRange, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var specificDate))
        {
            return (specificDate.Date, specificDate.Date.AddDays(1));
        }

        if (TryParseExplicitRange(selectedRange, out var spanStart, out var spanEnd))
        {
            return (spanStart, spanEnd.AddDays(1));
        }

        var today = DateTime.Today;
        return selectedRange switch
        {
            "yesterday" => (today.AddDays(-1), today),
            "week" => (today.AddDays(-(((int)today.DayOfWeek + 6) % 7)), today.AddDays(1)),
            "month" => (new DateTime(today.Year, today.Month, 1), today.AddDays(1)),
            _ => (today, today.AddDays(1))
        };
    }

    private async Task<BusinessCentralDashboardViewModel> GetOrCreateDashboardAsync(string? range, bool transactionsOnly, CancellationToken cancellationToken)
    {
        var selectedRange = NormalizeRange(range);
        var cacheKey = CreateCacheKey(selectedRange, transactionsOnly);

        if (_cache.TryGetValue<BusinessCentralDashboardViewModel>(cacheKey, out var cachedModel) && cachedModel is not null)
        {
            return cachedModel;
        }

        var cacheLock = CacheLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue<BusinessCentralDashboardViewModel>(cacheKey, out cachedModel) && cachedModel is not null)
            {
                return cachedModel;
            }

            var cacheSeconds = transactionsOnly ? _options.ShareCacheSeconds : _options.CacheSeconds;
            var model = await BuildDashboardAsync(selectedRange, transactionsOnly, cancellationToken);
            _cache.Set(cacheKey, model, TimeSpan.FromSeconds(Math.Max(5, cacheSeconds)));
            return model;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    private async Task<DashboardSectionViewModel> BuildSourceSectionAsync(string sourceName, string selectedRange, CancellationToken cancellationToken, bool fullRows = false)
    {
        var sectionTitle = GetSectionDisplayTitle(sourceName);

        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return new DashboardSectionViewModel
            {
                Title = sectionTitle,
                ErrorMessage = "Business Central credentials are missing in appsettings.json."
            };
        }

        var source = _options.Sources.FirstOrDefault(candidate => string.Equals(NormalizeSourceName(candidate.Name), NormalizeSourceName(sourceName), StringComparison.OrdinalIgnoreCase));
        if (source is null)
        {
            return new DashboardSectionViewModel
            {
                Title = sectionTitle,
                ErrorMessage = $"The {sectionTitle} source is not configured."
            };
        }

        return await BuildSectionAsync(source, selectedRange, cancellationToken, source.MaxItemsToLoad, fullRows);
    }

    private async Task<BusinessCentralDashboardViewModel> BuildDashboardAsync(string selectedRange, bool transactionsOnly, CancellationToken cancellationToken)
    {
        var model = new BusinessCentralDashboardViewModel
        {
            RetrievedAt = DateTime.Now,
            SelectedRange = selectedRange
        };

        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            model.ErrorMessage = "Business Central credentials are missing in appsettings.json.";
            return model;
        }

        if (_options.Sources.Count == 0)
        {
            model.ErrorMessage = "No Business Central dashboard sources are configured.";
            return model;
        }

        var sources = _options.Sources
            .Where(source => !transactionsOnly || string.Equals(source.Name, "Transactions", StringComparison.OrdinalIgnoreCase))
            .OrderBy(source => !string.Equals(source.Name, "Transactions", StringComparison.OrdinalIgnoreCase))
            .ThenBy(source => source.Name)
            .ToList();

        if (sources.Count == 0)
        {
            model.ErrorMessage = transactionsOnly
                ? "Transactions source is not configured for the public dashboard."
                : "No Business Central dashboard sources are configured.";
            return model;
        }

        var sections = await Task.WhenAll(sources.Select(source => BuildSectionAsync(source, selectedRange, cancellationToken, source.MaxItemsToLoad)));
        model.Sections.AddRange(sections);

        // Loading performance rides along with the dashboard (same range, its own cache), so the
        // queueing picture is on the page instead of a separate report nobody opens.
        model.Loading = await GetLoadingTripsAsync(selectedRange, cancellationToken);

        // The top strip always shows the same rolling seven days, whatever range is selected, so
        // "is this week better than last week" is answerable without changing filters.
        model.Flow = await GetTypeFlowAsync(cancellationToken);

        return model;
    }

    private static string CreateCacheKey(string selectedRange, bool transactionsOnly)
    {
        return $"dashboard:{(transactionsOnly ? "share" : "full")}:{selectedRange}";
    }

    private async Task<DashboardSectionViewModel> BuildSectionAsync(BusinessCentralDashboardSourceOptions source, string selectedRange, CancellationToken cancellationToken, int? maxItemsToLoad = null, bool fullRows = false)
    {
        var requestUrl = BuildRequestUrl(source, selectedRange);
        var section = new DashboardSectionViewModel
        {
            Title = GetSectionDisplayTitle(source.Name),
            ServiceUrl = requestUrl,
            FilterDescription = BuildFilterDescription(source, selectedRange)
        };

        try
        {
            using var handler = new HttpClientHandler
            {
                PreAuthenticate = true,
                UseDefaultCredentials = _options.UseDefaultCredentials
            };

            handler.Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(requestUrl);

            using var httpClient = new HttpClient(handler);
            var items = await LoadAllItemsAsync(httpClient, requestUrl, cancellationToken, maxItemsToLoad);
            var columns = items
                .SelectMany(GetPropertyNames)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            section.TotalRecords = items.Count;
            section.Columns = columns;
            section.Rows = (fullRows ? items : items.Take(Math.Max(1, _options.MaxRows)))
                .Select(item => CreateRow(item, columns))
                .ToList();

            BuildMetrics(section, items);
            BuildCharts(section, items);
            BuildHighlights(section, items);
            BuildManagement(section, items, selectedRange);
        }
        catch (Exception ex)
        {
            section.ErrorMessage = ex.Message;
            _logger.LogError(ex, "Failed to load dashboard section {Section}", source.Name);
        }

        return section;
    }

    private async Task<List<JsonElement>> LoadAllItemsAsync(HttpClient httpClient, string requestUrl, CancellationToken cancellationToken, int? maxItemsToLoad = null)
    {
        var items = new List<JsonElement>();
        string? nextUrl = requestUrl;
        var maxItems = Math.Max(0, maxItemsToLoad ?? 0);

        while (!string.IsNullOrWhiteSpace(nextUrl))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, nextUrl);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.TryAddWithoutValidation("Prefer", $"odata.maxpagesize={Math.Max(1, _options.PageSize)}");

            using var response = await httpClient.SendAsync(request, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Business Central request failed for {Url}: {StatusCode} {Payload}", nextUrl, response.StatusCode, payload);
                throw new InvalidOperationException($"Business Central returned {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("Business Central response did not contain an OData value array.");
            }

            var pageItems = valueElement.EnumerateArray().Select(item => item.Clone()).ToList();
            if (maxItems > 0)
            {
                var remaining = maxItems - items.Count;
                if (remaining <= 0)
                {
                    break;
                }

                if (pageItems.Count > remaining)
                {
                    pageItems = pageItems.Take(remaining).ToList();
                }
            }

            items.AddRange(pageItems);

            if (maxItems > 0 && items.Count >= maxItems)
            {
                break;
            }

            nextUrl = document.RootElement.TryGetProperty("@odata.nextLink", out var nextLinkElement)
                ? nextLinkElement.GetString()
                : null;
        }

        return items;
    }

    private static IEnumerable<string> GetPropertyNames(JsonElement item)
    {
        foreach (var property in item.EnumerateObject())
        {
            yield return property.Name;
        }
    }

    private static void BuildCharts(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        if (IsTransactionsSection(section))
        {
            AddTopVehiclesChart(section, items);
            AddChart(section, items, TypeFieldCandidates, "Type Summary", "type");
            AddChart(section, items, AgentFieldCandidates, "Agent Summary", "agent");
            AddTopAgentsChart(section, items);
            AddBiggestAmountsChart(section, items);
            AddDailyCollectionsTrendChart(section, items);
            return;
        }

        if (!IsFuelSection(section))
        {
            return;
        }

        AddTopVehiclesChart(section, items);
        AddChart(section, items, AgentFieldCandidates, "Fuel Agent Summary", "fuel-agent");
        AddChart(section, items, TypeFieldCandidates, "Fuel Type Summary", "fuel-type");
        AddBiggestAmountsChart(section, items, "Highest Fuel Payments", "fuel-biggest-amounts");
        AddDailyCollectionsTrendChart(section, items, "Fuel Spend Trend", "fuel-daily-trend");
    }

    private static void AddChart(
        DashboardSectionViewModel section,
        IReadOnlyCollection<JsonElement> items,
        IEnumerable<string> candidates,
        string title,
        string idSuffix)
    {
        var fieldName = FindBestGroupingField(items, candidates, idSuffix);
        if (fieldName is null)
        {
            return;
        }

        var summary = BuildCountSummary(items, fieldName);
        if (summary.Count == 0)
        {
            return;
        }

        section.Charts.Add(new DashboardChartViewModel
        {
            Id = $"{section.Title}-{idSuffix}".Replace(' ', '-').ToLowerInvariant(),
            Title = title,
            Type = "doughnut",
            Labels = summary.Select(item => item.Label).ToList(),
            Values = summary.Select(item => item.Value).ToList()
        });
    }

    private static void AddDailyCollectionsTrendChart(
        DashboardSectionViewModel section,
        IReadOnlyCollection<JsonElement> items,
        string title = "Daily Collections Trend",
        string idSuffix = "daily-trend")
    {
        var dateField = FindFirstMatchingField(items, DateFieldCandidates);
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);

        if (dateField is null || amountField is null)
        {
            return;
        }

        var trend = items
            .Where(item => item.TryGetProperty(dateField, out _))
            .Select(item => new
            {
                Date = ParseDate(item.GetProperty(dateField).ToString()),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => item.Date.HasValue && item.Amount > 0)
            .GroupBy(item => item.Date!.Value.Date)
            .Select(group => new
            {
                Date = group.Key,
                Amount = group.Sum(item => item.Amount)
            })
            .OrderBy(item => item.Date)
            .ToList();

        if (trend.Count <= 1)
        {
            return;
        }

        section.Charts.Add(new DashboardChartViewModel
        {
            Id = $"{section.Title}-{idSuffix}".Replace(' ', '-').ToLowerInvariant(),
            Title = title,
            Type = "line",
            Labels = trend.Select(item => item.Date.ToString("dd MMM")).ToList(),
            Values = trend.Select(item => Convert.ToInt32(Math.Round(item.Amount, MidpointRounding.AwayFromZero))).ToList()
        });
    }

    private static void AddTopVehiclesChart(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        var vehicleField = FindVehicleField(section, items);
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);

        if (vehicleField is null || amountField is null)
        {
            return;
        }

        var topVehicles = items
            .Where(item => item.TryGetProperty(vehicleField, out _))
            .Select(item => new
            {
                Vehicle = item.GetProperty(vehicleField).ToString(),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.Vehicle) && item.Amount > 0)
            .GroupBy(item => item.Vehicle!, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Vehicle = group.Key,
                Amount = group.Sum(item => item.Amount)
            })
            .OrderByDescending(item => item.Amount)
            .Take(5)
            .ToList();

        if (topVehicles.Count == 0)
        {
            return;
        }

        section.Charts.Add(new DashboardChartViewModel
        {
            Id = $"{section.Title}-top-vehicles".Replace(' ', '-').ToLowerInvariant(),
            Title = "Top 5 Vehicles by Collection",
            Type = "bar",
            Labels = topVehicles.Select(item => item.Vehicle).ToList(),
            Values = topVehicles.Select(item => Convert.ToInt32(Math.Round(item.Amount, MidpointRounding.AwayFromZero))).ToList()
        });
    }

    private static void AddTopAgentsChart(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        var agentField = FindBestGroupingField(items, AgentFieldCandidates, "agent");
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);

        if (agentField is null || amountField is null)
        {
            return;
        }

        var topAgents = items
            .Where(item => item.TryGetProperty(agentField, out _))
            .Select(item => new
            {
                Agent = item.GetProperty(agentField).ToString(),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.Agent) && item.Amount > 0)
            .GroupBy(item => item.Agent!, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Agent = group.Key,
                Amount = group.Sum(item => item.Amount)
            })
            .OrderByDescending(item => item.Amount)
            .Take(5)
            .ToList();

        if (topAgents.Count == 0)
        {
            return;
        }

        section.Charts.Add(new DashboardChartViewModel
        {
            Id = $"{section.Title}-top-agents".Replace(' ', '-').ToLowerInvariant(),
            Title = "Top 5 Agents by Collection",
            Type = "bar",
            Labels = topAgents.Select(item => item.Agent).ToList(),
            Values = topAgents.Select(item => Convert.ToInt32(Math.Round(item.Amount, MidpointRounding.AwayFromZero))).ToList()
        });
    }

    private static void AddBiggestAmountsChart(
        DashboardSectionViewModel section,
        IReadOnlyCollection<JsonElement> items,
        string title = "Biggest Amounts",
        string idSuffix = "biggest-amounts")
    {
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);
        if (amountField is null)
        {
            return;
        }

        var labelField = FindFirstMatchingField(items, VehicleFieldCandidates)
            ?? FindBestGroupingField(items, AgentFieldCandidates, "agent")
            ?? FindBestGroupingField(items, TypeFieldCandidates, "type");

        var biggestAmounts = items
            .Select((item, index) => new SummaryCountItem(BuildAmountLabel(item, labelField, index), Convert.ToInt32(Math.Round(GetAmount(item, amountField), MidpointRounding.AwayFromZero))))
            .Where(item => item.Value > 0)
            .OrderByDescending(item => item.Value)
            .Take(7)
            .ToList();

        if (biggestAmounts.Count == 0)
        {
            return;
        }

        section.Charts.Add(new DashboardChartViewModel
        {
            Id = $"{section.Title}-{idSuffix}".Replace(' ', '-').ToLowerInvariant(),
            Title = title,
            Type = "bar",
            Labels = biggestAmounts.Select(item => item.Label).ToList(),
            Values = biggestAmounts.Select(item => item.Value).ToList()
        });
    }

    private static Dictionary<string, string> CreateRow(JsonElement item, IEnumerable<string> columns)
    {
        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var column in columns)
        {
            row[column] = item.TryGetProperty(column, out var value) ? FormatValue(value) : string.Empty;
        }

        return row;
    }

    private static string FormatValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Null => string.Empty,
            JsonValueKind.String when DateTime.TryParse(value.GetString(), out var date) => date.ToString("dd MMM yyyy HH:mm"),
            JsonValueKind.String => value.GetString() ?? string.Empty,
            _ => value.ToString()
        };
    }

    private static void BuildMetrics(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        if (IsFuelSection(section))
        {
            BuildFuelMetrics(section, items);
            return;
        }

        section.Metrics.Add(new DashboardMetricViewModel
        {
            Label = "Records",
            Value = items.Count.ToString("N0", CultureInfo.InvariantCulture)
        });

        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);
        if (amountField is not null)
        {
            var amounts = GetAmounts(items, amountField).ToList();

            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = amountField,
                Value = amounts.Sum().ToString("N2", CultureInfo.InvariantCulture)
            });

            if (amounts.Count != 0)
            {
                section.Metrics.Add(new DashboardMetricViewModel
                {
                    Label = "Biggest Amount",
                    Value = amounts.Max().ToString("N2", CultureInfo.InvariantCulture)
                });

                section.Metrics.Add(new DashboardMetricViewModel
                {
                    Label = "Average Amount",
                    Value = amounts.Average().ToString("N2", CultureInfo.InvariantCulture)
                });
            }
        }

        var vehicleField = FindVehicleField(section, items);
        if (vehicleField is not null && IsTransactionsSection(section))
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Total Vehicles",
                Value = CountDistinct(items, vehicleField).ToString("N0", CultureInfo.InvariantCulture)
            });
        }

        var dateField = FindFirstMatchingField(items, DateFieldCandidates);
        var latestDate = dateField is null ? null : GetLatestDate(items, dateField);
        if (latestDate.HasValue)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Latest Date",
                Value = latestDate.Value.ToString("dd MMM yyyy")
            });
        }

        foreach (var field in PreferredSummaryFields)
        {
            if (section.Metrics.Any(metric => string.Equals(metric.Label, field, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (FindFirstMatchingField(items, [field]) is null)
            {
                continue;
            }

            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = FormatMetricLabel(field),
                Value = SumField(items, field).ToString("N2", CultureInfo.InvariantCulture)
            });
        }

        if (section.Metrics.Count > 6)
        {
            section.Metrics = section.Metrics.Take(6).ToList();
        }
    }

    private static void BuildFuelMetrics(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        section.Metrics.Add(new DashboardMetricViewModel
        {
            Label = "Records",
            Value = items.Count.ToString("N0", CultureInfo.InvariantCulture)
        });

        var totalPaidField = FindFirstMatchingField(items, ["Amount_Paid", "Amount Paid", "AmountPaid"])
            ?? FindFirstMatchingField(items, AmountFieldCandidates);
        var totalLitresField = FindFirstMatchingField(items, TotalLitresFieldCandidates);
        var managementField = FindFirstMatchingField(items, ["Management", "Management Amount", "Management_Amount"]);
        var fallbackSummaryField = FindFirstMatchingField(items, ["Offload", "Balance"]);

        var totalPaid = totalPaidField is null ? 0 : SumField(items, totalPaidField);
        var totalLitres = totalLitresField is null ? 0 : SumField(items, totalLitresField);

        if (totalPaidField is not null)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Total Paid",
                Value = totalPaid.ToString("N2", CultureInfo.InvariantCulture),
                Note = "Sum of paid fuel value in the current slice."
            });
        }

        if (totalLitresField is not null)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Total Litres",
                Value = totalLitres.ToString("N2", CultureInfo.InvariantCulture),
                Note = "Sum of total litres in the current fuel slice."
            });
        }

        if (totalPaidField is not null && totalLitresField is not null)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Total From Offload",
                Value = (totalLitres - totalPaid).ToString("N2", CultureInfo.InvariantCulture),
                Note = "Calculated as total litres minus total paid."
            });
        }

        var dateField = FindFirstMatchingField(items, DateFieldCandidates);
        var latestDate = dateField is null ? null : GetLatestDate(items, dateField);
        if (latestDate.HasValue)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Latest Date",
                Value = latestDate.Value.ToString("dd MMM yyyy")
            });
        }

        if (managementField is not null)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = "Management",
                Value = SumField(items, managementField).ToString("N2", CultureInfo.InvariantCulture)
            });
        }
        else if (fallbackSummaryField is not null)
        {
            section.Metrics.Add(new DashboardMetricViewModel
            {
                Label = FormatMetricLabel(fallbackSummaryField),
                Value = SumField(items, fallbackSummaryField).ToString("N2", CultureInfo.InvariantCulture)
            });
        }

        if (section.Metrics.Count > 6)
        {
            section.Metrics = section.Metrics.Take(6).ToList();
        }
    }

    private static void BuildHighlights(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        if (IsTransactionsSection(section))
        {
            BuildTransactionHighlights(section, items);
            return;
        }

        if (!IsFuelSection(section))
        {
            return;
        }

        BuildFuelHighlights(section, items);
    }

    private static void BuildTransactionHighlights(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);
        if (amountField is null)
        {
            return;
        }

        var vehicleField = FindVehicleField(section, items);
        var agentField = FindBestGroupingField(items, AgentFieldCandidates, "agent");

        if (vehicleField is not null)
        {
            var topVehicle = items
                .Where(item => item.TryGetProperty(vehicleField, out _))
                .Select(item => new
                {
                    Vehicle = item.GetProperty(vehicleField).ToString(),
                    Amount = GetAmount(item, amountField)
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Vehicle) && item.Amount > 0)
                .GroupBy(item => item.Vehicle!, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Vehicle = group.Key,
                    Amount = group.Sum(item => item.Amount)
                })
                .OrderByDescending(item => item.Amount)
                .FirstOrDefault();

            if (topVehicle is not null)
            {
                section.Highlights.Add(new DashboardHighlightViewModel
                {
                    Label = "Top Vehicle",
                    Title = topVehicle.Vehicle,
                    Value = topVehicle.Amount.ToString("N2", CultureInfo.InvariantCulture)
                });
            }
        }

        var topItems = items
            .Select((item, index) => new
            {
                Index = index,
                Amount = GetAmount(item, amountField),
                Vehicle = GetStringValue(item, vehicleField),
                Agent = GetStringValue(item, agentField)
            })
            .Where(item => item.Amount > 0)
            .OrderByDescending(item => item.Amount)
            .Take(3)
            .ToList();

        for (var i = 0; i < topItems.Count; i++)
        {
            var topItem = topItems[i];
            section.Highlights.Add(new DashboardHighlightViewModel
            {
                Label = i switch
                {
                    0 => "Highest",
                    1 => "Second",
                    _ => "Third"
                },
                Title = FirstNonEmpty(topItem.Vehicle, topItem.Agent, $"Record #{topItem.Index + 1}"),
                Value = topItem.Amount.ToString("N2", CultureInfo.InvariantCulture)
            });
        }
    }

    private static void BuildFuelHighlights(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items)
    {
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);
        if (amountField is null)
        {
            return;
        }

        var vehicleField = FindVehicleField(section, items);
        var typeField = FindBestGroupingField(items, TypeFieldCandidates, "type");
        if (vehicleField is not null)
        {
            var topVehicle = items
                .Where(item => item.TryGetProperty(vehicleField, out _))
                .Select(item => new
                {
                    Vehicle = item.GetProperty(vehicleField).ToString(),
                    Amount = GetAmount(item, amountField)
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Vehicle) && item.Amount > 0)
                .GroupBy(item => item.Vehicle!, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Vehicle = group.Key,
                    Amount = group.Sum(item => item.Amount)
                })
                .OrderByDescending(item => item.Amount)
                .FirstOrDefault();

            if (topVehicle is not null)
            {
                section.Highlights.Add(new DashboardHighlightViewModel
                {
                    Label = "Top Vehicle",
                    Title = topVehicle.Vehicle,
                    Value = topVehicle.Amount.ToString("N2", CultureInfo.InvariantCulture)
                });
            }
        }
        else if (typeField is not null)
        {
            var topType = items
                .Where(item => item.TryGetProperty(typeField, out _))
                .Select(item => new
                {
                    Type = item.GetProperty(typeField).ToString(),
                    Amount = GetAmount(item, amountField)
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Type) && item.Amount > 0)
                .GroupBy(item => item.Type!, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Type = group.Key,
                    Amount = group.Sum(item => item.Amount)
                })
                .OrderByDescending(item => item.Amount)
                .FirstOrDefault();

            if (topType is not null)
            {
                section.Highlights.Add(new DashboardHighlightViewModel
                {
                    Label = "Top Fuel Type",
                    Title = topType.Type,
                    Value = topType.Amount.ToString("N2", CultureInfo.InvariantCulture)
                });
            }
        }

        var topItems = items
            .Select((item, index) => new
            {
                Index = index,
                Amount = GetAmount(item, amountField),
                Type = GetStringValue(item, typeField)
            })
            .Where(item => item.Amount > 0)
            .OrderByDescending(item => item.Amount)
            .Take(2)
            .ToList();

        for (var i = 0; i < topItems.Count; i++)
        {
            var topItem = topItems[i];
            section.Highlights.Add(new DashboardHighlightViewModel
            {
                Label = i == 0 ? "Highest Entry" : "Second Entry",
                Title = FirstNonEmpty(topItem.Type, $"Fuel Record #{topItem.Index + 1}"),
                Value = topItem.Amount.ToString("N2", CultureInfo.InvariantCulture)
            });
        }
    }

    private static void BuildManagement(DashboardSectionViewModel section, IReadOnlyCollection<JsonElement> items, string selectedRange)
    {
        if (!IsTransactionsSection(section))
        {
            return;
        }

        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);
        var dateField = FindFirstMatchingField(items, DateFieldCandidates);
        var vehicleField = FindVehicleField(section, items);
        var agentField = FindBestGroupingField(items, AgentFieldCandidates, "agent");
        var typeField = FindFirstMatchingField(items, TypeFieldCandidates);
        var accountField = FindFirstMatchingField(items, AccountFieldCandidates);
        var documentField = FindFirstMatchingField(items, DocumentFieldCandidates);
        var referenceField = FindFirstMatchingField(items, ReferenceFieldCandidates);

        var topMatatus = BuildAmountRankings(items, vehicleField, amountField, take: 5, descending: true);
        var bottomMatatus = BuildAmountRankings(items, vehicleField, amountField, take: 5, descending: false);
        var agentPerformance = BuildAgentPerformance(items, agentField, amountField, take: 5);

        section.Management = new TransactionManagementViewModel
        {
            Overview = BuildManagementOverview(section, items, amountField, vehicleField, agentPerformance),
            CollectionsTrendChart = BuildCollectionsTrendChart(section, items, dateField, amountField, selectedRange),
            TopMatatusChart = BuildRankingChart(section, topMatatus.Take(8).ToList(), "Top Matatus by Collection", "management-top-matatus"),
            AgentPerformanceChart = BuildAgentPerformanceChart(section, agentPerformance),
            TypeMixChart = BuildTypeMixChart(section, items, typeField, amountField),
            TopMatatus = topMatatus
                .Select(item => new ManagementRankingItemViewModel
                {
                    Label = item.Key,
                    Value = item.TotalAmount.ToString("N2", CultureInfo.InvariantCulture),
                    Note = $"{item.Count:N0} transaction(s)"
                })
                .ToList(),
            BottomMatatus = bottomMatatus
                .Select(item => new ManagementRankingItemViewModel
                {
                    Label = item.Key,
                    Value = item.TotalAmount.ToString("N2", CultureInfo.InvariantCulture),
                    Note = $"{item.Count:N0} transaction(s)"
                })
                .ToList(),
            AgentPerformance = agentPerformance
                .Select(item => new AgentPerformanceItemViewModel
                {
                    Agent = item.Key,
                    TotalAmount = item.TotalAmount.ToString("N2", CultureInfo.InvariantCulture),
                    TransactionCount = item.Count.ToString("N0", CultureInfo.InvariantCulture),
                    AverageTicket = item.AverageAmount.ToString("N2", CultureInfo.InvariantCulture)
                })
                .ToList(),
            Exceptions = BuildManagementExceptions(items, amountField, vehicleField, agentField, accountField, documentField, referenceField),
            RecentTransactions = BuildRecentTransactions(items, dateField, vehicleField, agentField, typeField, amountField, accountField, documentField)
        };
    }

    private static List<DashboardMetricViewModel> BuildManagementOverview(
        DashboardSectionViewModel section,
        IReadOnlyCollection<JsonElement> items,
        string? amountField,
        string? vehicleField,
        IReadOnlyList<RankingAmountItem> agentPerformance)
    {
        var totalAmount = amountField is null ? 0 : GetAmounts(items, amountField).Sum();
        var totalVehicles = string.IsNullOrWhiteSpace(vehicleField) ? 0 : CountDistinct(items, vehicleField);
        var averagePerVehicle = totalVehicles == 0 ? 0 : totalAmount / totalVehicles;
        var largestItem = amountField is null
            ? null
            : items
                .Select(item => new
                {
                    Amount = GetAmount(item, amountField),
                    Vehicle = GetStringValue(item, vehicleField),
                    Agent = GetStringValue(item, FindBestGroupingField(items, AgentFieldCandidates, "agent"))
                })
                .Where(item => item.Amount > 0)
                .OrderByDescending(item => item.Amount)
                .FirstOrDefault();

        var topAgent = agentPerformance.FirstOrDefault();

        return new List<DashboardMetricViewModel>
        {
            new()
            {
                Label = "Total Collections",
                Value = totalAmount.ToString("N2", CultureInfo.InvariantCulture),
                Note = section.FilterDescription ?? "Current filtered period"
            },
            new()
            {
                Label = "Active Matatus",
                Value = totalVehicles.ToString("N0", CultureInfo.InvariantCulture),
                Note = "Distinct units posting collections"
            },
            new()
            {
                Label = "Avg / Matatu",
                Value = averagePerVehicle.ToString("N2", CultureInfo.InvariantCulture),
                Note = "Collection efficiency per active matatu"
            },
            new()
            {
                Label = "Transactions",
                Value = items.Count.ToString("N0", CultureInfo.InvariantCulture),
                Note = "Loaded filtered transaction count"
            },
            new()
            {
                Label = "Top Agent",
                Value = topAgent?.Key ?? "N/A",
                Note = topAgent is null
                    ? "No agent data available"
                    : topAgent.TotalAmount.ToString("N2", CultureInfo.InvariantCulture)
            },
            new()
            {
                Label = "Largest Ticket",
                Value = largestItem?.Amount.ToString("N2", CultureInfo.InvariantCulture) ?? "0.00",
                Note = FirstNonEmpty(largestItem?.Vehicle, largestItem?.Agent, "No transaction label")
            }
        };
    }

    /// <summary>
    /// Rolling seven-day flow by transaction type for the strip at the top of the board. Kept
    /// independent of the selected range so the same seven days are always on screen, and each
    /// stream carries the previous seven days so the movement is a comparison, not just a shape.
    /// </summary>
    private async Task<TypeFlowViewModel?> GetTypeFlowAsync(CancellationToken cancellationToken)
    {
        var cacheKey = FlowCacheKey;
        if (_cache.TryGetValue<TypeFlowViewModel>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var cacheLock = CacheLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue<TypeFlowViewModel>(cacheKey, out cached) && cached is not null)
            {
                return cached;
            }

            var flow = await BuildTypeFlowAsync(cancellationToken);
            if (flow is not null)
            {
                _cache.Set(cacheKey, flow, TimeSpan.FromSeconds(Math.Max(300, _options.ShareCacheSeconds)));
            }

            return flow;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    private async Task<TypeFlowViewModel?> BuildTypeFlowAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return null;
        }

        var source = _options.Sources.FirstOrDefault(candidate =>
            string.Equals(NormalizeSourceName(candidate.Name), NormalizeSourceName("Transactions"), StringComparison.OrdinalIgnoreCase));

        if (source is null || string.IsNullOrWhiteSpace(source.DateField))
        {
            return null;
        }

        var today = DateTime.Today;
        var windowStart = today.AddDays(-6);
        var previousStart = windowStart.AddDays(-7);

        try
        {
            using var handler = new HttpClientHandler
            {
                PreAuthenticate = true,
                UseDefaultCredentials = _options.UseDefaultCredentials
            };

            handler.Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(source.Url);

            using var httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };

            List<JsonElement> items;
            try
            {
                items = await LoadAllItemsAsync(httpClient, BuildFlowRequestUrl(source, previousStart, today, slim: true), cancellationToken, MaxFlowItems);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The trimmed $select keeps this two-week pull small; if the page rejects it, ask
                // for whole records rather than losing the strip.
                _logger.LogWarning(ex, "Trimmed transaction pull for the flow strip failed; retrying with all fields.");
                items = await LoadAllItemsAsync(httpClient, BuildFlowRequestUrl(source, previousStart, today, slim: false), cancellationToken, MaxFlowItems);
            }

            return BuildTypeFlowModel(items, windowStart, today, previousStart);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not build the seven-day type flow strip; it will be omitted.");
            return null;
        }
    }

    private static string BuildFlowRequestUrl(BusinessCentralDashboardSourceOptions source, DateTime start, DateTime end, bool slim)
    {
        var separator = source.Url.Contains('?') ? "&" : "?";
        var filter = $"{source.DateField} ge {start:yyyy-MM-dd} and {source.DateField} le {end:yyyy-MM-dd}";
        var url = $"{source.Url}{separator}$filter={Uri.EscapeDataString(filter)}";

        if (slim)
        {
            url += $"&$select={Uri.EscapeDataString($"{source.DateField},Transaction_Time,Type,Amount,Loan_No")}";
        }

        return url;
    }

    private static TypeFlowViewModel? BuildTypeFlowModel(
        List<JsonElement> items,
        DateTime windowStart,
        DateTime today,
        DateTime previousStart)
    {
        var amountField = FindFirstMatchingField(items, AmountFieldCandidates);
        var typeField = FindFirstMatchingField(items, TypeFieldCandidates);
        var timeField = FindFirstMatchingField(items, TimeFieldCandidates);
        var dateField = FindFirstMatchingField(items, DateFieldCandidates);
        var vehicleField = FindFirstMatchingField(items, VehicleFieldCandidates);

        if (string.IsNullOrWhiteSpace(amountField) || string.IsNullOrWhiteSpace(typeField))
        {
            return null;
        }

        var days = Enumerable.Range(0, 7).Select(offset => windowStart.AddDays(offset)).ToList();
        var dayIndex = days
            .Select((day, index) => (day, index))
            .ToDictionary(entry => entry.day, entry => entry.index);

        var current = new List<(int Day, string Type, decimal Amount)>();
        var currentTotals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var previousTotals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var vehiclesByDay = days.Select(_ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).ToList();

        foreach (var item in items)
        {
            var type = item.TryGetProperty(typeField, out var typeValue) ? typeValue.ToString() : null;
            if (string.IsNullOrWhiteSpace(type))
            {
                continue;
            }

            var amount = GetAmount(item, amountField);
            if (amount <= 0)
            {
                continue;
            }

            var moment = ResolveMoment(item, timeField, dateField);
            if (moment is null)
            {
                continue;
            }

            var day = moment.Value.Date;

            if (dayIndex.TryGetValue(day, out var column))
            {
                current.Add((column, type!, amount));
                currentTotals[type!] = currentTotals.GetValueOrDefault(type!) + amount;

                // Distinct units that actually collected something that day - the second axis on
                // the strip, so a day's money can be read against the fleet that produced it.
                if (!string.IsNullOrWhiteSpace(vehicleField))
                {
                    var vehicle = GetStringValue(item, vehicleField)?.Trim();
                    if (!string.IsNullOrWhiteSpace(vehicle) && vehicle != "-")
                    {
                        vehiclesByDay[column].Add(vehicle);
                    }
                }
            }
            else if (day >= previousStart && day < windowStart)
            {
                previousTotals[type!] = previousTotals.GetValueOrDefault(type!) + amount;
            }
        }

        if (current.Count == 0)
        {
            return null;
        }

        var ranked = currentTotals
            .OrderByDescending(entry => entry.Value)
            .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Key)
            .ToList();

        const int maxSeries = 6;
        var hasOthers = ranked.Count > maxSeries;
        var names = hasOthers
            ? ranked.Take(maxSeries).Append("Others").ToList()
            : ranked;

        // Accumulate in decimals so per-row rounding never drifts a band up or down.
        var matrix = names
            .Select(_ => Enumerable.Repeat(0m, days.Count).ToList())
            .ToList();
        var positions = names
            .Select((name, index) => (name, index))
            .ToDictionary(entry => entry.name, entry => entry.index, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in current)
        {
            if (!positions.TryGetValue(entry.Type, out var row))
            {
                if (!positions.TryGetValue("Others", out row))
                {
                    continue;
                }
            }

            matrix[row][entry.Day] += entry.Amount;
        }

        var series = names
            .Select((name, row) => new ChartSeriesViewModel
            {
                Name = name,
                Values = matrix[row]
                    .Select(value => Convert.ToInt32(Math.Round(value, MidpointRounding.AwayFromZero)))
                    .ToList()
            })
            .ToList();

        var streams = names
            .Select((name, row) =>
            {
                var previous = string.Equals(name, "Others", StringComparison.OrdinalIgnoreCase) && hasOthers
                    ? ranked.Skip(maxSeries).Sum(other => previousTotals.GetValueOrDefault(other))
                    : previousTotals.GetValueOrDefault(name);

                return new TypeFlowStreamViewModel
                {
                    Name = name,
                    CurrentAmount = matrix[row].Sum(),
                    PreviousAmount = previous
                };
            })
            .ToList();

        return new TypeFlowViewModel
        {
            WindowStart = windowStart,
            WindowEnd = today,
            Streams = streams,
            Chart = new DashboardChartViewModel
            {
                Id = FlowChartId,
                Title = "Transaction Flow by Type",
                Type = "typetrend",
                Labels = days.Select(day => day.ToString("ddd dd")).ToList(),
                Values = Enumerable.Range(0, days.Count)
                    .Select(column => series.Sum(item => item.Values[column]))
                    .ToList(),
                Series = series,
                OverlayName = "Distinct vehicles",
                OverlayValues = vehiclesByDay.Select(set => set.Count).ToList()
            }
        };
    }

    /// <summary>
    /// Best timestamp for a row: the real posting moment when the feed carries one (Transaction_Time
    /// is UTC), otherwise the date field. Keeps the flow chart honest for feeds that only publish a date.
    /// </summary>
    private static DateTime? ResolveMoment(JsonElement item, string? timeField, string? dateField)
    {
        if (!string.IsNullOrWhiteSpace(timeField) && item.TryGetProperty(timeField, out var timeValue))
        {
            var raw = timeValue.ValueKind == JsonValueKind.String ? timeValue.GetString() : timeValue.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var offset))
            {
                return TimeZoneInfo.ConvertTime(offset, LoadingTripsBuilder.DisplayTimeZone).DateTime;
            }
        }

        if (!string.IsNullOrWhiteSpace(dateField) && item.TryGetProperty(dateField, out var dateValue))
        {
            var raw = dateValue.ValueKind == JsonValueKind.String ? dateValue.GetString() : dateValue.ToString();
            return ParseDate(raw);
        }

        return null;
    }

    private static DashboardChartViewModel? BuildCollectionsTrendChart(
        DashboardSectionViewModel section,
        IReadOnlyCollection<JsonElement> items,
        string? dateField,
        string? amountField,
        string selectedRange)
    {
        if (string.IsNullOrWhiteSpace(dateField) || string.IsNullOrWhiteSpace(amountField))
        {
            return null;
        }

        var parsed = items
            .Where(item => item.TryGetProperty(dateField, out _))
            .Select(item => new
            {
                Date = ParseDate(item.GetProperty(dateField).ToString()),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => item.Date.HasValue && item.Amount > 0)
            .Select(item => new { item.Date!.Value, item.Amount })
            .ToList();

        if (parsed.Count == 0)
        {
            return null;
        }

        var daily = parsed
            .GroupBy(item => item.Value.Date)
            .Select(group => new { Label = group.Key.ToString("dd MMM"), Sort = group.Key, Amount = group.Sum(item => item.Amount) })
            .OrderBy(item => item.Sort)
            .ToList();

        if (daily.Count > 1)
        {
            return new DashboardChartViewModel
            {
                Id = BuildChartId(section, "management-trend"),
                Title = "Collections Trend",
                Type = "line",
                Labels = daily.Select(item => item.Label).ToList(),
                Values = daily.Select(item => Convert.ToInt32(Math.Round(item.Amount, MidpointRounding.AwayFromZero))).ToList()
            };
        }

        var hourly = parsed
            .GroupBy(item => new DateTime(item.Value.Year, item.Value.Month, item.Value.Day, item.Value.Hour, 0, 0))
            .Select(group => new { Label = group.Key.ToString("HH:mm"), Sort = group.Key, Amount = group.Sum(item => item.Amount) })
            .OrderBy(item => item.Sort)
            .ToList();

        if (hourly.Count > 1)
        {
            return new DashboardChartViewModel
            {
                Id = BuildChartId(section, "management-pace"),
                Title = string.Equals(selectedRange, "yesterday", StringComparison.OrdinalIgnoreCase)
                    ? "Collections Pace Yesterday"
                    : "Collections Pace Today",
                Type = "line",
                Labels = hourly.Select(item => item.Label).ToList(),
                Values = hourly.Select(item => Convert.ToInt32(Math.Round(item.Amount, MidpointRounding.AwayFromZero))).ToList()
            };
        }

        return null;
    }

    private static DashboardChartViewModel? BuildRankingChart(
        DashboardSectionViewModel section,
        IReadOnlyList<RankingAmountItem> rankings,
        string title,
        string idSuffix)
    {
        if (rankings.Count == 0)
        {
            return null;
        }

        return new DashboardChartViewModel
        {
            Id = BuildChartId(section, idSuffix),
            Title = title,
            Type = "bar",
            Labels = rankings.Select(item => item.Key).ToList(),
            Values = rankings.Select(item => Convert.ToInt32(Math.Round(item.TotalAmount, MidpointRounding.AwayFromZero))).ToList()
        };
    }

    private static DashboardChartViewModel? BuildAgentPerformanceChart(
        DashboardSectionViewModel section,
        IReadOnlyList<RankingAmountItem> agentPerformance)
    {
        return BuildRankingChart(section, agentPerformance.Take(6).ToList(), "Agent Performance", "management-agent-performance");
    }

    private static DashboardChartViewModel? BuildTypeMixChart(
        DashboardSectionViewModel section,
        IReadOnlyCollection<JsonElement> items,
        string? typeField,
        string? amountField)
    {
        if (string.IsNullOrWhiteSpace(typeField) || string.IsNullOrWhiteSpace(amountField))
        {
            return null;
        }

        var groups = items
            .Where(item => item.TryGetProperty(typeField, out _))
            .Select(item => new
            {
                Type = item.GetProperty(typeField).ToString(),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.Type) && item.Amount > 0)
            .GroupBy(item => item.Type!, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RankingAmountItem(group.Key, group.Sum(item => item.Amount), group.Count()))
            .OrderByDescending(item => item.TotalAmount)
            .ToList();

        if (groups.Count == 0)
        {
            return null;
        }

        if (groups.Count > 6)
        {
            groups = groups.Take(5)
                .Append(new RankingAmountItem("Others", groups.Skip(5).Sum(item => item.TotalAmount), groups.Skip(5).Sum(item => item.Count)))
                .ToList();
        }

        return new DashboardChartViewModel
        {
            Id = BuildChartId(section, "management-type-mix"),
            Title = "Collection Mix by Type",
            Type = "doughnut",
            Labels = groups.Select(item => item.Key).ToList(),
            Values = groups.Select(item => Convert.ToInt32(Math.Round(item.TotalAmount, MidpointRounding.AwayFromZero))).ToList()
        };
    }

    private static List<ManagementExceptionViewModel> BuildManagementExceptions(
        IReadOnlyCollection<JsonElement> items,
        string? amountField,
        string? vehicleField,
        string? agentField,
        string? accountField,
        string? documentField,
        string? referenceField)
    {
        var exceptions = new List<ManagementExceptionViewModel>();

        if (!string.IsNullOrWhiteSpace(amountField))
        {
            var amounts = items.Select(item => GetAmount(item, amountField)).Where(amount => amount > 0).ToList();
            if (amounts.Count > 0)
            {
                var averageAmount = amounts.Average();
                var threshold = Math.Max(averageAmount * 2.5m, 2500m);
                var highValueCount = amounts.Count(amount => amount >= threshold);
                if (highValueCount > 0)
                {
                    exceptions.Add(new ManagementExceptionViewModel
                    {
                        Severity = "high",
                        Title = "High-value tickets",
                        Value = highValueCount.ToString("N0", CultureInfo.InvariantCulture),
                        Detail = $"Threshold {threshold:N2}; peak {amounts.Max():N2}"
                    });
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(agentField))
        {
            var missingAgents = items.Count(item => string.IsNullOrWhiteSpace(GetStringValue(item, agentField)));
            if (missingAgents > 0)
            {
                exceptions.Add(new ManagementExceptionViewModel
                {
                    Severity = "medium",
                    Title = "Missing agent attribution",
                    Value = missingAgents.ToString("N0", CultureInfo.InvariantCulture),
                    Detail = "Transactions posted without agent code"
                });
            }
        }

        AddDuplicateException(exceptions, items, documentField, "Duplicate document numbers", "high");
        AddDuplicateException(exceptions, items, referenceField, "Duplicate OTTN / references", "medium");

        if (!string.IsNullOrWhiteSpace(vehicleField))
        {
            var lowActivityCount = items
                .Where(item => item.TryGetProperty(vehicleField, out _))
                .Select(item => item.GetProperty(vehicleField).ToString())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .GroupBy(value => value!, StringComparer.OrdinalIgnoreCase)
                .Count(group => group.Count() == 1);

            if (lowActivityCount > 0)
            {
                exceptions.Add(new ManagementExceptionViewModel
                {
                    Severity = "low",
                    Title = "Low-activity matatus",
                    Value = lowActivityCount.ToString("N0", CultureInfo.InvariantCulture),
                    Detail = "Matatus with a single transaction in the selected period"
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(accountField) && !string.IsNullOrWhiteSpace(amountField))
        {
            var totalsByAccount = items
                .Where(item => item.TryGetProperty(accountField, out _))
                .Select(item => new
                {
                    Account = item.GetProperty(accountField).ToString(),
                    Amount = GetAmount(item, amountField)
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Account) && item.Amount > 0)
                .GroupBy(item => item.Account!, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.Sum(item => item.Amount))
                .OrderByDescending(amount => amount)
                .ToList();

            var grandTotal = totalsByAccount.Sum();
            if (grandTotal > 0 && totalsByAccount.Count > 0)
            {
                var topThreeShare = totalsByAccount.Take(3).Sum() / grandTotal * 100m;
                exceptions.Add(new ManagementExceptionViewModel
                {
                    Severity = topThreeShare >= 45m ? "high" : "medium",
                    Title = "Account concentration",
                    Value = $"{topThreeShare:N1}%",
                    Detail = "Share of collections contributed by top 3 accounts"
                });
            }
        }

        return exceptions.Take(4).ToList();
    }

    private static void AddDuplicateException(
        ICollection<ManagementExceptionViewModel> exceptions,
        IEnumerable<JsonElement> items,
        string? fieldName,
        string title,
        string severity)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            return;
        }

        var duplicates = items
            .Where(item => item.TryGetProperty(fieldName, out _))
            .Select(item => item.GetProperty(fieldName).ToString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .GroupBy(value => value!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count())
            .ToList();

        if (duplicates.Count == 0)
        {
            return;
        }

        var topDuplicate = duplicates.First();
        exceptions.Add(new ManagementExceptionViewModel
        {
            Severity = severity,
            Title = title,
            Value = duplicates.Count.ToString("N0", CultureInfo.InvariantCulture),
            Detail = $"Top duplicate {topDuplicate.Key} appears {topDuplicate.Count()} times"
        });
    }

    private static List<Dictionary<string, string>> BuildRecentTransactions(
        IReadOnlyCollection<JsonElement> items,
        string? dateField,
        string? vehicleField,
        string? agentField,
        string? typeField,
        string? amountField,
        string? accountField,
        string? documentField)
    {
        var ordered = items
            .Select(item => new
            {
                Item = item,
                Date = string.IsNullOrWhiteSpace(dateField) ? null : ParseDate(GetStringValue(item, dateField))
            })
            .OrderByDescending(item => item.Date ?? DateTime.MinValue)
            .Take(6)
            .ToList();

        return ordered
            .Select(entry => new Dictionary<string, string>
            {
                ["Date"] = entry.Date?.ToString("dd MMM HH:mm") ?? string.Empty,
                ["Matatu"] = FirstNonEmpty(GetStringValue(entry.Item, vehicleField), "-"),
                ["Agent"] = FirstNonEmpty(GetStringValue(entry.Item, agentField), "-"),
                ["Type"] = FirstNonEmpty(GetStringValue(entry.Item, typeField), "-"),
                ["Amount"] = string.IsNullOrWhiteSpace(amountField)
                    ? "0.00"
                    : GetAmount(entry.Item, amountField).ToString("N2", CultureInfo.InvariantCulture),
                ["Account"] = FirstNonEmpty(GetStringValue(entry.Item, accountField), "-"),
                ["Document"] = FirstNonEmpty(GetStringValue(entry.Item, documentField), "-")
            })
            .ToList();
    }

    private static List<RankingAmountItem> BuildAmountRankings(
        IEnumerable<JsonElement> items,
        string? fieldName,
        string? amountField,
        int take,
        bool descending)
    {
        if (string.IsNullOrWhiteSpace(fieldName) || string.IsNullOrWhiteSpace(amountField))
        {
            return [];
        }

        var grouped = items
            .Where(item => item.TryGetProperty(fieldName, out _))
            .Select(item => new
            {
                Key = item.GetProperty(fieldName).ToString(),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.Key) && item.Amount > 0)
            .GroupBy(item => item.Key!, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RankingAmountItem(group.Key, group.Sum(item => item.Amount), group.Count()))
            .ToList();

        return (descending
                ? grouped.OrderByDescending(item => item.TotalAmount).ThenBy(item => item.Key)
                : grouped.OrderBy(item => item.TotalAmount).ThenBy(item => item.Key))
            .Take(take)
            .ToList();
    }

    private static List<RankingAmountItem> BuildAgentPerformance(
        IEnumerable<JsonElement> items,
        string? agentField,
        string? amountField,
        int take)
    {
        if (string.IsNullOrWhiteSpace(agentField) || string.IsNullOrWhiteSpace(amountField))
        {
            return [];
        }

        return items
            .Where(item => item.TryGetProperty(agentField, out _))
            .Select(item => new
            {
                Agent = item.GetProperty(agentField).ToString(),
                Amount = GetAmount(item, amountField)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.Agent) && item.Amount > 0)
            .GroupBy(item => item.Agent!, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RankingAmountItem(group.Key, group.Sum(item => item.Amount), group.Count()))
            .OrderByDescending(item => item.TotalAmount)
            .ThenBy(item => item.Key)
            .Take(take)
            .ToList();
    }

    private static string BuildChartId(DashboardSectionViewModel section, string suffix)
    {
        return $"{section.Title}-{suffix}".Replace(' ', '-').ToLowerInvariant();
    }

    /// <summary>Entity set used when the loading screen has no explicit URL configured.</summary>
    private const string DefaultProtrackAlertsUrl = "http://services.trimline.co.ke:9993/CityServices/ODataV4/Company('Mbranch')/ProTrack_Alerts";
    private const string DefaultVehiclesUrl = "http://services.trimline.co.ke:9993/CityServices/ODataV4/Company('Mbranch')/VehiclesBasics";

    /// <summary>Ceiling on fence rows pulled for the loading screen, so a month view stays bounded.</summary>
    private const int MaxLoadingItems = 45000;

    /// <summary>Ceiling on transaction rows pulled for the top strip: two weeks of collections.</summary>
    private const int MaxFlowItems = 40000;

    private const string FlowCacheKey = "flow:type:last7";
    private const string FlowChartId = "flow-type-last7";

    private static string BuildRequestUrl(BusinessCentralDashboardSourceOptions source, string selectedRange)
    {
        if (string.IsNullOrWhiteSpace(source.DateField))
        {
            return source.Url;
        }

        var range = GetRangeDates(source, selectedRange);
        if (range is null)
        {
            return source.Url;
        }

        var separator = source.Url.Contains('?') ? "&" : "?";
        var filterExpression = $"{source.DateField} ge {range.Value.Start:yyyy-MM-dd} and {source.DateField} le {range.Value.End:yyyy-MM-dd}";
        var filter = $"$filter={Uri.EscapeDataString(filterExpression)}";
        return $"{source.Url}{separator}{filter}";
    }

    private static string? BuildFilterDescription(BusinessCentralDashboardSourceOptions source, string selectedRange)
    {
        var range = GetRangeDates(source, selectedRange);
        if (range is null)
        {
            return null;
        }

        return selectedRange switch
        {
            "yesterday" => $"Filtered to yesterday ({range.Value.Start:dd MMM yyyy})",
            "week" => $"Filtered to this week ({range.Value.Start:dd MMM} - {range.Value.End:dd MMM})",
            "month" => $"Filtered to this month ({range.Value.Start:dd MMM} - {range.Value.End:dd MMM})",
            _ when TryParseExplicitRange(selectedRange, out _, out _)
                => $"Filtered to {range.Value.Start:dd MMM} - {range.Value.End:dd MMM yyyy}",
            _ => $"Filtered to today ({range.Value.Start:dd MMM yyyy})"
        };
    }

    private static (DateTime Start, DateTime End)? GetRangeDates(BusinessCentralDashboardSourceOptions source, string selectedRange)
    {
        if (string.IsNullOrWhiteSpace(source.DateField))
        {
            return null;
        }

        // Handle specific date: yyyy-MM-dd
        if (DateTime.TryParseExact(selectedRange, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var specificDate))
        {
            return (specificDate, specificDate);
        }

        // Handle an explicit from..to span
        if (TryParseExplicitRange(selectedRange, out var spanStart, out var spanEnd))
        {
            return (spanStart, spanEnd);
        }

        var today = DateTime.Today;
        var yesterday = today.AddDays(-1);
        return selectedRange switch
        {
            "week" => (today.AddDays(-((7 + (int)today.DayOfWeek - (int)DayOfWeek.Monday) % 7)), today),
            "month" => (new DateTime(today.Year, today.Month, 1), today),
            "yesterday" => (yesterday, yesterday),
            "today" => (today, today),
            _ when source.FilterToToday => (today, today),
            _ => null
        };
    }

    private static string NormalizeRange(string? range)
    {
        if (string.IsNullOrWhiteSpace(range)) return "today";

        var trimmed = range.Trim();
        // Allow specific date: yyyy-MM-dd
        if (DateTime.TryParseExact(trimmed, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _))
        {
            return trimmed;
        }
        // Allow an explicit span: yyyy-MM-dd..yyyy-MM-dd
        if (TryParseExplicitRange(trimmed, out _, out _))
        {
            return trimmed;
        }
        return trimmed.ToLowerInvariant() switch
        {
            "yesterday" => "yesterday",
            "week" => "week",
            "month" => "month",
            _ => "today"
        };
    }

    /// <summary>
    /// "yyyy-MM-dd..yyyy-MM-dd" - an inclusive span picked on screen. Returned swapped dates in
    /// order, so a visitor who picks them backwards still gets a sensible window.
    /// </summary>
    private static bool TryParseExplicitRange(string? selectedRange, out DateTime start, out DateTime end)
    {
        start = default;
        end = default;

        var text = (selectedRange ?? string.Empty).Trim();
        var split = text.IndexOf("..", StringComparison.Ordinal);
        if (split <= 0 || split + 2 >= text.Length) return false;

        if (!DateTime.TryParseExact(text[..split], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)) return false;
        if (!DateTime.TryParseExact(text[(split + 2)..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)) return false;

        if (to < from) (from, to) = (to, from);
        start = from.Date;
        end = to.Date;
        return true;
    }

    private static string FormatMetricLabel(string fieldName)
    {
        return fieldName.Replace('_', ' ');
    }

    private static decimal GetAmount(JsonElement item, string fieldName)
    {
        if (!item.TryGetProperty(fieldName, out var value))
        {
            return 0;
        }

        var raw = value.ToString();
        if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) ||
            decimal.TryParse(raw, NumberStyles.Any, CultureInfo.CurrentCulture, out amount))
        {
            return amount;
        }

        return 0;
    }

    private static DateTime? ParseDate(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        return DateTime.TryParse(rawValue, out var parsed) ? parsed : null;
    }

    private static IEnumerable<decimal> GetAmounts(IEnumerable<JsonElement> items, string fieldName)
    {
        return items
            .Select(item => GetAmount(item, fieldName))
            .Where(amount => amount > 0);
    }

    private static string BuildAmountLabel(JsonElement item, string? labelField, int index)
    {
        var primary = GetStringValue(item, labelField);
        var backup = FirstNonEmpty(
            GetStringValue(item, FindBestPropertyName(item, VehicleFieldCandidates)),
            GetStringValue(item, FindBestPropertyName(item, AgentFieldCandidates)),
            $"Record #{index + 1}");

        return FirstNonEmpty(primary, backup, $"Record #{index + 1}");
    }

    private static string? FindVehicleField(DashboardSectionViewModel section, IEnumerable<JsonElement> items)
    {
        if (IsTransactionsSection(section))
        {
            var transactionVehicleField = FindFirstMatchingField(items, ["Loan_No"]);
            if (!string.IsNullOrWhiteSpace(transactionVehicleField))
            {
                return transactionVehicleField;
            }
        }

        return FindFirstMatchingField(items, VehicleFieldCandidates);
    }

    private static string? FindBestPropertyName(JsonElement item, IEnumerable<string> candidates)
    {
        var properties = item.EnumerateObject().Select(property => property.Name).ToList();
        return candidates.FirstOrDefault(candidate => properties.Contains(candidate, StringComparer.OrdinalIgnoreCase));
    }

    private static string? GetStringValue(JsonElement item, string? fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName) || !item.TryGetProperty(fieldName, out var value))
        {
            return null;
        }

        var text = value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    private static string? FindBestGroupingField(IEnumerable<JsonElement> items, IEnumerable<string> candidates, string groupingKind)
    {
        var exact = FindFirstMatchingField(items, candidates);
        if (!string.IsNullOrWhiteSpace(exact))
        {
            return exact;
        }

        var fields = items
            .SelectMany(GetPropertyNames)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var keywordMatches = groupingKind switch
        {
            "type" => fields.Where(field => ContainsAnyToken(field, "type", "trans", "entry")),
            "agent" => fields.Where(field => ContainsAnyToken(field, "agent", "user", "createdby", "creator")),
            _ => []
        };

        return keywordMatches
            .OrderBy(field => field.Length)
            .FirstOrDefault();
    }

    private static bool ContainsAnyToken(string fieldName, params string[] tokens)
    {
        var normalized = NormalizeFieldName(fieldName);
        return tokens.Any(token => normalized.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeFieldName(string fieldName)
    {
        return fieldName
            .Replace("_", string.Empty)
            .Replace(" ", string.Empty)
            .Replace("-", string.Empty);
    }

    private static bool IsTransactionsSection(DashboardSectionViewModel section)
    {
        return string.Equals(section.Title, "Transactions", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFuelSection(DashboardSectionViewModel section)
    {
        return IsFuelSourceName(section.Title);
    }

    private static bool IsFuelSourceName(string? sourceName)
    {
        return string.Equals(NormalizeSourceName(sourceName ?? string.Empty), "depotfuel", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetSectionDisplayTitle(string sourceName)
    {
        return IsFuelSourceName(sourceName) ? "Depot Fuel" : sourceName;
    }

    private static string NormalizeSourceName(string sourceName)
    {
        return NormalizeFieldName(sourceName)
            .Replace("deport", "depot", StringComparison.OrdinalIgnoreCase);
    }

    private static List<SummaryCountItem> BuildCountSummary(IEnumerable<JsonElement> items, string fieldName)
    {
        var groups = items
            .Where(item => item.TryGetProperty(fieldName, out _))
            .Select(item => item.GetProperty(fieldName).ToString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .GroupBy(value => value!, StringComparer.OrdinalIgnoreCase)
            .Select(group => new SummaryCountItem(group.Key, group.Count()))
            .OrderByDescending(item => item.Value)
            .ThenBy(item => item.Label)
            .ToList();

        if (groups.Count <= 6)
        {
            return groups;
        }

        var top = groups.Take(5).ToList();
        top.Add(new SummaryCountItem("Others", groups.Skip(5).Sum(item => item.Value)));
        return top;
    }

    private static string? FindFirstMatchingField(IEnumerable<JsonElement> items, IEnumerable<string> candidates)
    {
        var fields = items
            .SelectMany(GetPropertyNames)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return candidates.FirstOrDefault(fields.Contains);
    }

    private static decimal SumField(IEnumerable<JsonElement> items, string fieldName)
    {
        return GetAmounts(items, fieldName).Sum();
    }

    private static int CountDistinct(IEnumerable<JsonElement> items, string fieldName)
    {
        return items
            .Where(item => item.TryGetProperty(fieldName, out _))
            .Select(item => item.GetProperty(fieldName).ToString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
    }

    private static DateTime? GetLatestDate(IEnumerable<JsonElement> items, string fieldName)
    {
        var dates = items
            .Where(item => item.TryGetProperty(fieldName, out _))
            .Select(item => item.GetProperty(fieldName).ToString())
            .Select(value => DateTime.TryParse(value, out var parsed) ? parsed : (DateTime?)null)
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToList();

        return dates.Count == 0 ? null : dates.Max();
    }

    private CredentialCache CreateCredentialCache(string url)
    {
        var uri = new Uri(url);
        var credential = string.IsNullOrWhiteSpace(_options.Domain)
            ? new NetworkCredential(_options.Username, _options.Password)
            : new NetworkCredential(_options.Username, _options.Password, _options.Domain);

        var cache = new CredentialCache
        {
            { uri, "Negotiate", credential },
            { uri, "NTLM", credential }
        };

        return cache;
    }

    private sealed record SummaryCountItem(string Label, int Value);
    private sealed record RankingAmountItem(string Key, decimal TotalAmount, int Count)
    {
        public decimal AverageAmount => Count == 0 ? 0 : TotalAmount / Count;
    }
}

public sealed class BusinessCentralDashboardOptions
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? Domain { get; set; }
    public bool UseDefaultCredentials { get; set; }
    public int PageSize { get; set; } = 1000;
    public int CacheSeconds { get; set; } = 60;
    public int ShareCacheSeconds { get; set; } = 300;
    public int SectionCacheSeconds { get; set; } = 15;
    public bool EnableSharePrewarm { get; set; } = true;
    public int ShareWarmLeadSeconds { get; set; } = 60;
    public List<string> ShareWarmRanges { get; set; } = ["today", "yesterday"];
    public int MaxRows { get; set; } = 100;

    /// <summary>
    /// OData V4 entity set holding the geofence alarms (ProTrack_Alerts). Used by the loading
    /// performance screen; kept out of <see cref="Sources"/> so it does not appear as a raw
    /// table section on the main dashboard.
    /// </summary>
    public string ProtrackAlertsUrl { get; set; } = "http://services.trimline.co.ke:9993/CityServices/ODataV4/Company('Mbranch')/ProTrack_Alerts";

    /// <summary>
    /// VehiclesBasics, used only to show the fleet number next to a plate on the loading screens.
    /// </summary>
    public string VehiclesUrl { get; set; } = "http://services.trimline.co.ke:9993/CityServices/ODataV4/Company('Mbranch')/VehiclesBasics";

    /// <summary>
    /// VehiclesBasics Code of the company the loading screens belong to. The tracker reports every
    /// device it sees, so the depot screen is scoped to its own fleet (364 = City Hopper Limited).
    /// Leave empty to show every vehicle the tracker saw.
    /// </summary>
    public string LoadingVehicleCode { get; set; } = "364";

    public List<BusinessCentralDashboardSourceOptions> Sources { get; set; } = [];
}

public sealed class BusinessCentralDashboardSourceOptions
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool FilterToToday { get; set; }
    public string? DateField { get; set; }
    public int? MaxItemsToLoad { get; set; }
}
