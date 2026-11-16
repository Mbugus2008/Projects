using KanisaApi.Configuration;

namespace KanisaApi.Infrastructure;

/// <summary>
/// Per-request church/company, resolved from the tenant header by
/// <see cref="TenantResolutionMiddleware"/>. Replaces the legacy global statics
/// (WebApiApplication.client / currentclient) which leaked state between requests.
/// </summary>
public sealed class TenantContext
{
    public string? Name { get; private set; }

    public TenantOptions? Tenant { get; private set; }

    public bool IsResolved => Tenant is not null;

    public void Resolve(string name, TenantOptions tenant)
    {
        Name = name;
        Tenant = tenant;
    }

    public TenantOptions Require() =>
        Tenant ?? throw new InvalidOperationException("Tenant was not resolved for this request.");
}
