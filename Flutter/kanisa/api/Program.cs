using KanisaApi.Configuration;
using KanisaApi.Infrastructure;
using KanisaApi.Services;
using Microsoft.Extensions.Options;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Local overrides (BC / M-Pesa credentials). Git-ignored — never commit secrets.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.Services.Configure<KanisaOptions>(builder.Configuration.GetSection(KanisaOptions.SectionName));
builder.Services.Configure<MpesaOptions>(builder.Configuration.GetSection(MpesaOptions.SectionName));

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        // Every DTO carries explicit [JsonPropertyName] attributes so the payload keeps
        // the exact casing the Flutter app parses (a mix of Pascal and camel case).
        options.JsonSerializerOptions.PropertyNamingPolicy = null;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

builder.Services.AddScoped<TenantContext>();
builder.Services.AddSingleton<IStkTransactionStore, FileStkTransactionStore>();

// Business Central gateway: "Stub" (in-memory sample data) or "Soap" (generated clients).
var bcProvider = builder.Configuration[$"{KanisaOptions.SectionName}:Provider"] ?? "Stub";
if (string.Equals(bcProvider, "Soap", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<NavSoapClient>();
    builder.Services.AddScoped<IBusinessCentralGateway, SoapBusinessCentralGateway>();
}
else
{
    builder.Services.AddScoped<IBusinessCentralGateway, StubBusinessCentralGateway>();
}

// M-Pesa gateway: "Stub" (simulated settlement) or "Daraja" (real Safaricom calls).
var mpesaMode = builder.Configuration[$"{MpesaOptions.SectionName}:Mode"] ?? "Stub";
if (string.Equals(mpesaMode, "Daraja", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<IMpesaGateway, DarajaMpesaGateway>();
}
else
{
    builder.Services.AddSingleton<IMpesaGateway, StubMpesaGateway>();
}

var app = builder.Build();

// Static site (index / status / docs) plus the wwwroot used by win-acme for the http-01
// challenge (<contentroot>\wwwroot\.well-known\acme-challenge).
// UseDefaultFiles maps "/" to index.html. No HTTPS redirect on purpose: it would break
// ACME validation before a certificate exists.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseMiddleware<TenantResolutionMiddleware>();
app.MapControllers();

// Let's Encrypt http-01 (win-acme writes the token under wwwroot\.well-known\acme-challenge).
// Served explicitly so IIS never has to handle dot-segments or extensionless files.
app.MapGet("/.well-known/acme-challenge/{token}", (string token, IWebHostEnvironment env) =>
{
    var fileName = Path.GetFileName(token);
    var file = Path.Combine(env.ContentRootPath, "wwwroot", ".well-known", "acme-challenge", fileName);
    return File.Exists(file)
        ? Microsoft.AspNetCore.Http.Results.File(file, "text/plain")
        : Microsoft.AspNetCore.Http.Results.NotFound();
});

app.MapGet("/api/health", (TenantContext tenant, IConfiguration config) =>
    Microsoft.AspNetCore.Http.Results.Ok(new
    {
        status = "ok",
        tenant = tenant.Name,
        company = tenant.Tenant?.CompanyName,
        bcProvider = config[$"{KanisaOptions.SectionName}:Provider"] ?? "Stub",
        mpesaMode = config[$"{MpesaOptions.SectionName}:Mode"] ?? "Stub",
        serverTimeUtc = DateTimeOffset.UtcNow
    }));

app.Run();
