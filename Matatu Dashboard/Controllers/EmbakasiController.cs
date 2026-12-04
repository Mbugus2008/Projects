using Matatu_Dashboard.Services;
using Microsoft.AspNetCore.Mvc;

namespace Matatu_Dashboard.Controllers;

/// <summary>
/// Embakasi Shuttle dashboard - reads the EmbaShuttle NAV instance on main.trimline.co.ke over
/// ODataV4 (port 1158). Kept in its own controller and options section so the CityServices and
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
}
