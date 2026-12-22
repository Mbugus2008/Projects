using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Matatu_Dashboard.Models;
using Matatu_Dashboard.Services;

namespace Matatu_Dashboard.Controllers;

public class HomeController : Controller
{
    private readonly BusinessCentralDashboardService _dashboardService;

    public HomeController(BusinessCentralDashboardService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    public async Task<IActionResult> Index(string? range, CancellationToken cancellationToken)
    {
        return View(await _dashboardService.GetDashboardAsync(range, cancellationToken));
    }

    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any, NoStore = false)]
    public async Task<IActionResult> Share(string? range, CancellationToken cancellationToken)
    {
        return View(await _dashboardService.GetShareDashboardAsync(range, cancellationToken));
    }

    public async Task<IActionResult> Fuel(string? range, CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Depot Fuel";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = range?.Trim().ToLowerInvariant() switch
        {
            "yesterday" => "yesterday",
            "week" => "week",
            "month" => "month",
            _ => "today"
        };
        return View(await _dashboardService.GetSourceSectionAsync("Deport Fuel", range, cancellationToken));
    }

    public async Task<IActionResult> FuelSummary(string? range, CancellationToken cancellationToken)
    {
        var (depot, summary, selectedRange) = await LoadFuelSummaryAsync(range, cancellationToken);
        ApplyFuelSummaryViewData(selectedRange);
        ViewData["Summary"] = summary;
        return View(depot);
    }

    /// <summary>
    /// Excel export of exactly what the page shows - same shaping, same order.
    ///
    /// A separate path rather than /fuelsummary/export: the page's own
    /// "fuelsummary/{range?}" route would match an "export" segment and the two
    /// would be ambiguous.
    /// </summary>
    [HttpGet("/fuelsummary-export/{range?}")]
    public async Task<IActionResult> FuelSummaryExcel(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildFuelSummaryReportAsync(range, cancellationToken);
        var bytes = FuelSummaryExcelWriter.Build(report);
        var name = $"dispatch-fuel-summary-{report.Range}-{report.RetrievedAt:yyyyMMdd-HHmm}.xlsx";

        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    /// <summary>
    /// Print view of the same page: no tabs or filters, print stylesheet, and
    /// the browser's print dialog on load so it can be saved as PDF.
    /// </summary>
    [HttpGet("/fuelsummary-print/{range?}")]
    public async Task<IActionResult> FuelSummaryPrint(string? range, CancellationToken cancellationToken)
    {
        var (depot, summary, selectedRange) = await LoadFuelSummaryAsync(range, cancellationToken);
        ApplyFuelSummaryViewData(selectedRange);
        ViewData["Summary"] = summary;
        ViewData["PrintMode"] = true;
        return View("FuelSummary", depot);
    }

    /// <summary>
    /// Trip Book: pick a vehicle, see that vehicle's trips for the day and the
    /// settlement that follows from them.
    /// </summary>
    [HttpGet("/tripbook/{range?}")]
    public async Task<IActionResult> TripBook(string? range, CancellationToken cancellationToken)
    {
        var selectedRange = NormalizeRange(range);

        // Depot gives the vehicle list plus each vehicle's management figure,
        // the waybill gives crew/cash and the trips hang off its entry number.
        var depotTask = _dashboardService.GetSourceSectionAsync("Deport Fuel", range, cancellationToken);
        var waybillsTask = _dashboardService.GetSourceSectionAsync("Waybill", range, cancellationToken, fullRows: true);
        var tripsTask = _dashboardService.GetSourceSectionAsync("Waybill Trip", range, cancellationToken, fullRows: true);
        await Task.WhenAll(depotTask, waybillsTask, tripsTask);

        ViewData["Title"] = "Trip Book";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = selectedRange;

        return View(TripBookBuilder.Build(
            await depotTask, await waybillsTask, await tripsTask, selectedRange, DateTime.Now));
    }

    /// <summary>
    /// Loading performance: how often vehicles reach the loading points, find the bay full and
    /// have to go round, versus trips that loaded normally.
    /// </summary>
    [HttpGet("/loading/{range?}")]
    public async Task<IActionResult> Loading(string? range, CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Loading Performance";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = NormalizeRange(range);
        return View(await _dashboardService.GetLoadingTripsAsync(range, cancellationToken));
    }

    /// <summary>Excel export of the loading screen: loadings vs trips, the trips, hours, vehicles and points.</summary>
    [HttpGet("/loading-export/{range?}")]
    public async Task<IActionResult> LoadingExcel(string? range, CancellationToken cancellationToken)
    {
        var model = await _dashboardService.GetLoadingTripsAsync(range, cancellationToken);
        var bytes = LoadingExcelWriter.Build(model);
        var name = $"loading-{model.Range}-{DateTime.Now:yyyyMMdd-HHmm}.xlsx";

        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    /// <summary>
    /// Vehicle-by-vehicle detail behind the loading screen: every arrival at a loading point with
    /// its timings, so a supervisor can follow one unit's day rather than read aggregate numbers.
    /// </summary>
    [HttpGet("/loading/vehicles/{range?}")]
    public async Task<IActionResult> LoadingVehicles(string? range, string? vehicle, bool? loads, CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Loading - Vehicle Detail";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = NormalizeRange(range);
        return View(await _dashboardService.GetLoadingVehicleTripsAsync(range, vehicle, loads ?? true, cancellationToken));
    }

    private async Task<FuelSummaryReport> BuildFuelSummaryReportAsync(
        string? range,
        CancellationToken cancellationToken)
    {
        var (depot, summary, selectedRange) = await LoadFuelSummaryAsync(range, cancellationToken);
        return FuelSummaryReportBuilder.Build(depot, summary, selectedRange, DateTime.Now);
    }

    /// <summary>
    /// Waybill summary: entries in range plus the trips that hang off them.
    /// Served at both /waybillsummary and the short /waybill alias.
    /// </summary>
    [HttpGet("/waybillsummary/{range?}")]
    [HttpGet("/waybill/{range?}")]
    public async Task<IActionResult> WaybillSummary(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildWaybillReportAsync(range, cancellationToken);
        ApplyWaybillViewData(report.Range);
        return View(report);
    }

    [HttpGet("/waybillsummary-export/{range?}")]
    public async Task<IActionResult> WaybillSummaryExcel(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildWaybillReportAsync(range, cancellationToken);
        var bytes = WaybillExcelWriter.Build(report);
        var name = $"waybill-summary-{report.Range}-{report.RetrievedAt:yyyyMMdd-HHmm}.xlsx";

        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    [HttpGet("/waybillsummary-print/{range?}")]
    public async Task<IActionResult> WaybillSummaryPrint(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildWaybillReportAsync(range, cancellationToken);
        ApplyWaybillViewData(report.Range);
        ViewData["PrintMode"] = true;
        return View("WaybillSummary", report);
    }

    private async Task<WaybillReport> BuildWaybillReportAsync(
        string? range,
        CancellationToken cancellationToken)
    {
        // Trips carry no date of their own, so they come back unfiltered and are
        // matched to the in-range waybills by entry number. fullRows: the report
        // needs every row — the display cap would hide most trips.
        var waybillsTask = _dashboardService.GetSourceSectionAsync("Waybill", range, cancellationToken, fullRows: true);
        var tripsTask = _dashboardService.GetSourceSectionAsync("Waybill Trip", range, cancellationToken, fullRows: true);
        await Task.WhenAll(waybillsTask, tripsTask);

        return WaybillReportBuilder.Build(
            await waybillsTask, await tripsTask, NormalizeRange(range), DateTime.Now);
    }

    private void ApplyWaybillViewData(string selectedRange)
    {
        ViewData["Title"] = "Waybill Summary";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = selectedRange;
    }

    /// <summary>
    /// Trip targets: for every trip in range, the trip's own target
    /// (passengers × fare), the money collected and Business Central's Route
    /// Target, with the difference — plus a per-vehicle roll-up.
    /// </summary>
    [HttpGet("/triptargets/{range?}")]
    public async Task<IActionResult> TripTargets(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildTripTargetReportAsync(range, cancellationToken);
        ApplyTripTargetViewData(report.Range);
        return View(report);
    }

    [HttpGet("/triptargets-export/{range?}")]
    public async Task<IActionResult> TripTargetsExcel(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildTripTargetReportAsync(range, cancellationToken);
        var bytes = TripTargetExcelWriter.Build(report);
        var name = $"trip-targets-{report.Range}-{report.RetrievedAt:yyyyMMdd-HHmm}.xlsx";

        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    [HttpGet("/triptargets-print/{range?}")]
    public async Task<IActionResult> TripTargetsPrint(string? range, CancellationToken cancellationToken)
    {
        var report = await BuildTripTargetReportAsync(range, cancellationToken);
        ApplyTripTargetViewData(report.Range);
        ViewData["PrintMode"] = true;
        return View("TripTargets", report);
    }

    private async Task<TripTargetReport> BuildTripTargetReportAsync(
        string? range,
        CancellationToken cancellationToken)
    {
        // Trips carry no date of their own, so they come back unfiltered and are
        // matched to the in-range waybills by entry number (see the builder).
        // Route Targets and vehicle capacities give the capacity-specific target.
        var waybillsTask = _dashboardService.GetSourceSectionAsync("Waybill", range, cancellationToken, fullRows: true);
        var tripsTask = _dashboardService.GetSourceSectionAsync("Waybill Trip", range, cancellationToken, fullRows: true);
        var rulesTask = _dashboardService.GetSourceSectionAsync("Route Target", range, cancellationToken, fullRows: true);
        var capacitiesTask = _dashboardService.GetVehicleCapacitiesAsync(cancellationToken);
        var scopeTask = _dashboardService.GetVehicleScopeAsync(cancellationToken);
        var loadingTask = _dashboardService.GetLoadingTripsAsync(range, cancellationToken);
        await Task.WhenAll(waybillsTask, tripsTask, rulesTask, capacitiesTask, scopeTask, loadingTask);

        var scope = await scopeTask;
        ViewData["VehicleScope"] = scope?.Description;

        // Loads the tracker saw, per plate - each one is a trip the vehicle started.
        var loading = await loadingTask;
        var trackerTrips = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in loading.LoadsByVehicle)
        {
            var plate = BusinessCentralDashboardService.PlateKey(pair.Key);
            if (plate.Length == 0) continue;
            trackerTrips[plate] = trackerTrips.TryGetValue(plate, out var counted) ? counted + pair.Value : pair.Value;
        }

        return TripTargetReportBuilder.Build(
            FilterToVehicleScope(await waybillsTask, scope),
            await tripsTask,
            await rulesTask,
            await capacitiesTask,
            trackerTrips,
            NormalizeRange(range),
            DateTime.Now);
    }

    /// <summary>
    /// Drops waybills of vehicles outside the configured company (VehiclesBasics Code), so the
    /// report covers the depot's own fleet. The trips follow automatically, because the builder
    /// only keeps trips whose entry number survives this filter.
    /// </summary>
    private static DashboardSectionViewModel FilterToVehicleScope(
        DashboardSectionViewModel section,
        BusinessCentralDashboardService.LoadingVehicleScope? scope)
    {
        if (scope is null || scope.Plates.Count == 0)
        {
            return section;
        }

        var rows = section.Rows
            .Where(row => scope.Plates.Contains(
                BusinessCentralDashboardService.PlateKey(WaybillReport.Value(row, "Vehicle_No"))))
            .ToList();

        return new DashboardSectionViewModel
        {
            Title = section.Title,
            ServiceUrl = section.ServiceUrl,
            FilterDescription = section.FilterDescription,
            TotalRecords = rows.Count,
            ErrorMessage = section.ErrorMessage,
            Management = section.Management,
            Metrics = section.Metrics,
            Charts = section.Charts,
            Highlights = section.Highlights,
            Columns = section.Columns,
            Rows = rows
        };
    }

    private void ApplyTripTargetViewData(string selectedRange)
    {
        ViewData["Title"] = "Trip Targets";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = selectedRange;
    }

    /// <summary>
    /// Hires: vehicles hired out for events, jobs and schools - a revenue stream that does not
    /// run through the waybill/settlement path, so it gets its own board.
    /// </summary>
    [HttpGet("/hires/{range?}")]
    public async Task<IActionResult> Hires(string? range, CancellationToken cancellationToken)
    {
        var selectedRange = NormalizeRange(range);

        ViewData["Title"] = "Hires";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = selectedRange;

        // fullRows: the summary needs every booking in range, not the display cap.
        var section = await _dashboardService.GetSourceSectionAsync("Hires", range, cancellationToken, fullRows: true);

        return View(HiresReport.Build(section, selectedRange, DateTime.Now));
    }

    /// <summary>Maps the route segment onto the range names the service expects.</summary>
    private static string NormalizeRange(string? range)
    {
        var rawRange = range?.Trim().ToLowerInvariant();
        return rawRange switch
        {
            "yesterday" => "yesterday",
            "week" => "week",
            "month" => "month",
            null or "" => "today",
            _ => rawRange // keep specific dates as-is
        };
    }

    /// <summary>Loads both sections of the Dispatch &amp; Fuel Summary in parallel.</summary>
    private async Task<(DashboardSectionViewModel Depot, DashboardSectionViewModel Summary, string Range)>
        LoadFuelSummaryAsync(string? range, CancellationToken cancellationToken)
    {
        var selectedRange = NormalizeRange(range);

        var summaryTask = _dashboardService.GetSourceSectionAsync("DisFuel Summary", range, cancellationToken);
        var depotTask = _dashboardService.GetSourceSectionAsync("Deport Fuel", range, cancellationToken);
        await Task.WhenAll(summaryTask, depotTask);

        return (await depotTask, await summaryTask, selectedRange);
    }

    private void ApplyFuelSummaryViewData(string selectedRange)
    {
        ViewData["Title"] = "Dispatch & Fuel Summary";
        ViewData["RetrievedAt"] = DateTime.Now;
        ViewData["SelectedRange"] = selectedRange;
    }

    public async Task<IActionResult> DispatchSummary(string? range, CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Dispatch Summary";
        ViewData["RetrievedAt"] = DateTime.Now;
        var rawRange = range?.Trim().ToLowerInvariant();
        ViewData["SelectedRange"] = rawRange switch
        {
            "yesterday" => "yesterday",
            "week" => "week",
            "month" => "month",
            null or "" => "today",
            _ => rawRange // keep specific dates as-is
        };

        // Load both sections in parallel
        var summaryTask = _dashboardService.GetSourceSectionAsync("DisFuel Summary", range, cancellationToken);
        var depotTask = _dashboardService.GetSourceSectionAsync("Deport Fuel", range, cancellationToken);
        await Task.WhenAll(summaryTask, depotTask);

        ViewData["Summary"] = await summaryTask;
        return View(await depotTask);
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
