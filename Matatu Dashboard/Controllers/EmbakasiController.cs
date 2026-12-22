using System.Globalization;
using System.Text;
using Matatu_Dashboard.Services;
using Microsoft.AspNetCore.Mvc;

namespace Matatu_Dashboard.Controllers;

/// <summary>
/// Embakasi Shuttle dashboard - reads the EmbaShuttleService NAV instance on main.trimline.co.ke
/// over ODataV4 (HTTPS, port 1168). Kept in its own controller and options section so the CityServices and
/// KMOS screens are untouched.
/// </summary>
public class EmbakasiController : Controller
{
    private readonly EmbakasiDashboardService _service;

    public EmbakasiController(EmbakasiDashboardService service)
    {
        _service = service;
    }

    public async Task<IActionResult> Index(string? range, DateTime? from, DateTime? to, string? vehicles, CancellationToken cancellationToken)
    {
        var model = await _service.GetDashboardAsync(range, from, to, vehicles, cancellationToken);
        ViewData["Title"] = "Embakasi Shuttle - Collections";
        ViewData["SelectedRange"] = model.Range;
        return View(model);
    }

    /// <summary>Read-only mirror of the NAV role center (cue values from RoleCenterCues/ParcelCues).</summary>
    public async Task<IActionResult> RoleCenter(CancellationToken cancellationToken)
    {
        var model = await _service.GetRoleCenterAsync(cancellationToken);
        ViewData["Title"] = "Embakasi Shuttle - Role Center";
        return View(model);
    }

    /// <summary>
    /// CSV of the "daily collections by vehicle" table for the same filters as the page:
    /// Date,Vehicle,Savings,Service,Bonus,Legal,Maintenance,Total
    /// </summary>
    public async Task<IActionResult> DailyCsv(string? range, DateTime? from, DateTime? to, string? vehicles, CancellationToken cancellationToken)
    {
        var model = await _service.GetDashboardAsync(range, from, to, vehicles, cancellationToken);
        if (!string.IsNullOrWhiteSpace(model.ErrorMessage))
        {
            return Problem("Could not load EmbaShuttle data: " + model.ErrorMessage);
        }

        var csv = new StringBuilder();
        csv.Append("Date,Vehicle,Savings,Service,Bonus,Legal,Maintenance,Total").Append('\n');
        foreach (var row in model.Daily)
        {
            csv.Append(row.DayLabel).Append(',')
               .Append(CsvText(row.Vehicle)).Append(',')
               .Append(Amount(row.Savings)).Append(',')
               .Append(Amount(row.Service)).Append(',')
               .Append(Amount(row.Bonus)).Append(',')
               .Append(Amount(row.Legal)).Append(',')
               .Append(Amount(row.Maintenance)).Append(',')
               .Append(Amount(row.Total)).Append('\n');
        }

        var fileName = $"embakasi-daily-{model.RangeStart:yyyy-MM-dd}_{model.RangeEnd.AddDays(-1):yyyy-MM-dd}.csv";
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", fileName);
    }

    private static string Amount(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string CsvText(string value) =>
        value.Contains(',') || value.Contains('"') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
