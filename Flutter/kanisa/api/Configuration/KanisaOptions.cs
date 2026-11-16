namespace KanisaApi.Configuration;

/// <summary>
/// Root "Kanisa" configuration section. Tenants are keyed by the value the mobile app
/// sends in the <see cref="TenantHeader"/> header (the legacy API called this the client).
/// </summary>
public sealed class KanisaOptions
{
    public const string SectionName = "Kanisa";

    /// <summary>"Stub" (in-memory sample data) or "Soap" (generated Business Central clients).</summary>
    public string Provider { get; set; } = "Stub";

    /// <summary>Header the mobile app uses to select the church/company.</summary>
    public string TenantHeader { get; set; } = "X-Client-Identifier";

    public Dictionary<string, TenantOptions> Tenants { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Business Central connection for one church/company.</summary>
public sealed class TenantOptions
{
    public string CompanyName { get; set; } = string.Empty;

    /// <summary>
    /// Base URL of the BC/NAV SOAP company web services without a trailing slash, e.g.
    /// <c>http://195.26.249.217:20248/Kanisaservice/WS/Kirigiti PCEA</c>.
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BaseUrl) &&
        !BaseUrl.Contains("CHANGE-ME", StringComparison.OrdinalIgnoreCase);
}
