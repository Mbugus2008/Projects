using System.Text.Json;
using KanisaApi.Configuration;
using Microsoft.Extensions.Options;

namespace KanisaApi.Infrastructure;

/// <summary>
/// Resolves the tenant from the configured header before controllers run.
/// <para>
/// The legacy S_Mobile API read the same header but stored the result in a static field,
/// so an unknown client produced a NullReferenceException and a bare HTTP 500. Here a
/// missing/unknown client returns a 400 with the same Results envelope the app already
/// understands, which is easier to debug from the mobile side.
/// </para>
/// </summary>
public sealed class TenantResolutionMiddleware
{
    /// <summary>M-Pesa cannot send our tenant header, so the callback route is exempt.</summary>
    private static readonly PathString CallbackPath = new("/api/stkpush");
    private static readonly PathString HealthPath = new("/api/health");

    private readonly RequestDelegate _next;
    private readonly KanisaOptions _options;

    public TenantResolutionMiddleware(RequestDelegate next, IOptions<KanisaOptions> options)
    {
        _next = next;
        _options = options.Value;
    }

    public async Task InvokeAsync(HttpContext context, TenantContext tenantContext)
    {
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api"))
        {
            await _next(context);
            return;
        }

        if (context.Request.Headers.TryGetValue(_options.TenantHeader, out var headerValues))
        {
            var name = headerValues.ToString().Trim();
            if (name.Length > 0 && _options.Tenants.TryGetValue(name, out var tenant))
            {
                tenantContext.Resolve(name, tenant);
            }
        }

        var exempt = tenantContext.IsResolved
                     || CallbackPath.Equals(path)
                     || HealthPath.Equals(path);

        if (!exempt)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json; charset=utf-8";

            var payload = new
            {
                Code = -1,
                Desc = $"Unknown or missing '{_options.TenantHeader}' header. Known clients: "
                       + string.Join(", ", _options.Tenants.Keys)
            };

            await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
            return;
        }

        await _next(context);
    }
}
