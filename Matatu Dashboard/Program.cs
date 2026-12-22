using Matatu_Dashboard.Services;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddMemoryCache();
builder.Services.AddControllersWithViews();
builder.Services.Configure<BusinessCentralDashboardOptions>(builder.Configuration.GetSection("BusinessCentral"));
builder.Services.AddScoped<BusinessCentralDashboardService>();

// KMOS is a separate NAV instance - its own options section and service, sharing nothing
// with the CityServices dashboard service above.
builder.Services.Configure<KmosOptions>(builder.Configuration.GetSection("Kmos"));
builder.Services.AddScoped<KmosDashboardService>();

// EmbaShuttleService (Embakasi Shuttle) is a third NAV instance on main.trimline.co.ke (ODataV4 over HTTPS on 1168).
builder.Services.Configure<EmbakasiOptions>(builder.Configuration.GetSection("Embakasi"));
builder.Services.AddScoped<EmbakasiDashboardService>();
builder.Services.AddSingleton<EmbakasiAuthService>();
builder.Services.AddScoped<EmbakasiPaymentsService>();

builder.Services.AddHostedService<ShareDashboardWarmService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");

    // Deliberately NO UseHsts(): HSTS applies to the whole host, not just this port. Sending it
    // from the dashboard pinned every browser that opened it to HTTPS on services.trimline.co.ke,
    // which broke the plain-HTTP services on that machine (the :8093 binding itself, and the
    // Business Central OData endpoints on :9992/:9993) for 30 days with a redirect to an HTTP-only
    // port - the browser then fails with ERR_SSL_PROTOCOL_ERROR. The redirect below still sends
    // visitors to the HTTPS copy of this site.
}

// Plain HTTP is redirected to HTTPS - except the ACME challenge path, whose certificate does
// not exist yet (redirecting it guarantees validation fails and no certificate is ever issued).
//
// UseHttpsRedirection() cannot be used here: the site is published on two https bindings
// (443 for cityhoppa.trimline.co.ke, 8094 for services.trimline.co.ke), so the framework
// reports "Cannot determine the https port ... multiple values were found" and every plain
// HTTP request returns 500. The port map makes the pairing explicit and configurable.
var httpPortMap = builder.Configuration.GetSection("HttpRedirection:PortMap")
    .Get<Dictionary<string, int>>() ?? new Dictionary<string, int>();

// Ports listed here are served over plain HTTP (e.g. the Embakasi dashboard on main:4017,
// which sits next to the other plain-HTTP sites on that server).
var skipHttpsPorts = builder.Configuration.GetSection("HttpRedirection:SkipPorts").Get<int[]>() ?? Array.Empty<int>();

// Skipped in Development: the local preview runs plain HTTP on localhost, and the redirect
// would bounce it to an https port nothing is listening on.
if (!app.Environment.IsDevelopment())
{
    app.Use(async (context, next) =>
    {
        if (!context.Request.IsHttps
            && !context.Request.Path.StartsWithSegments("/.well-known")
            && !skipHttpsPorts.Contains(context.Request.Host.Port ?? 80))
        {
            var requestPort = context.Request.Host.Port ?? 80;
            var httpsPort = httpPortMap.TryGetValue(requestPort.ToString(), out var mapped) ? mapped : 443;
            var host = context.Request.Host.Host;
            var authority = httpsPort == 443 ? host : $"{host}:{httpsPort}";

            context.Response.Redirect($"https://{authority}{context.Request.Path}{context.Request.QueryString}", permanent: false);
            return;
        }

        await next();
    });
}

app.UseRouting();

app.UseAuthorization();

// Serve raw files (e.g. APK downloads) from wwwroot with correct MIME type
// ACME HTTP-01 challenges are extension-less files in .well-known/acme-challenge, and the
// static file handler refuses anything it has no MIME mapping for - which made every
// certificate validation come back 404. Scope the exception to .well-known only.
var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var acmePath = Path.Combine(webRoot, ".well-known");

// PhysicalFileProvider needs the folder to exist, and win-acme deletes it after a run.
try { Directory.CreateDirectory(acmePath); }
catch (Exception ex) { app.Logger.LogWarning(ex, "Could not create the ACME challenge folder at {Path}.", acmePath); }

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(acmePath),
    RequestPath = "/.well-known",
    ServeUnknownFileTypes = true,
    DefaultContentType = "text/plain"
});

var staticProvider = new FileExtensionContentTypeProvider();
staticProvider.Mappings[".apk"] = "application/vnd.android.package-archive";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = staticProvider });

app.MapStaticAssets();

app.MapControllerRoute(
    name: "share-root",
    pattern: "",
    defaults: new { controller = "Home", action = "Share" });

app.MapControllerRoute(
    name: "share-root-range",
    pattern: "{range:regex(^(today|yesterday|week|month)$)}",
    defaults: new { controller = "Home", action = "Share" });

app.MapControllerRoute(
    name: "share",
    pattern: "d/{range?}",
    defaults: new { controller = "Home", action = "Share" });

app.MapControllerRoute(
    name: "fuel",
    pattern: "fuel/{range?}",
    defaults: new { controller = "Home", action = "Fuel" });

app.MapControllerRoute(
    name: "fuelsummary",
    pattern: "fuelsummary/{range?}",
    defaults: new { controller = "Home", action = "FuelSummary" });

app.MapControllerRoute(
    name: "dispatchsummary",
    pattern: "dispatchsummary/{range?}",
    defaults: new { controller = "Home", action = "DispatchSummary" });

app.MapControllerRoute(
    name: "loading",
    pattern: "loading/{range?}",
    defaults: new { controller = "Home", action = "Loading" });

app.MapControllerRoute(
    name: "loading-vehicles",
    pattern: "loading/vehicles/{range?}",
    defaults: new { controller = "Home", action = "LoadingVehicles" });

app.MapControllerRoute(
    name: "admin",
    pattern: "admin/{action=Index}/{id?}",
    defaults: new { controller = "Home" });

app.MapControllerRoute(
    name: "kmos",
    pattern: "kmos/{range?}",
    defaults: new { controller = "Kmos", action = "Index" });

app.MapControllerRoute(
    name: "embakasi-login",
    pattern: "embakasi/login",
    defaults: new { controller = "EmbakasiPayments", action = "Login" });

app.MapControllerRoute(
    name: "embakasi-payments",
    pattern: "embakasi/payments/{action=Index}/{id?}",
    defaults: new { controller = "EmbakasiPayments", action = "Index" });

app.MapControllerRoute(
    name: "embakasi-rolecenter",
    pattern: "embakasi/rolecenter",
    defaults: new { controller = "Embakasi", action = "RoleCenter" });

app.MapControllerRoute(
    name: "embakasi-daily-csv",
    pattern: "embakasi/daily.csv",
    defaults: new { controller = "Embakasi", action = "DailyCsv" });

app.MapControllerRoute(
    name: "embakasi",
    pattern: "embakasi/{range?}",
    defaults: new { controller = "Embakasi", action = "Index" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
