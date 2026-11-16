using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Xml.Linq;
using KanisaApi.Configuration;
using KanisaApi.Infrastructure;

namespace KanisaApi.Infrastructure;

/// <summary>Raised when Business Central returns a SOAP fault or a non-success status.</summary>
public sealed class NavSoapException : Exception
{
    public NavSoapException(string message) : base(message)
    {
    }
}

/// <summary>
/// Minimal SOAP 1.1 client for NAV / Business Central page web services.
/// <para>
/// The published pages follow a fixed contract, so hand-written envelopes avoid generating
/// (and shipping) eight large proxy classes: page URL = <c>{BaseUrl}/Page/{Page}</c>,
/// namespace = <c>urn:microsoft-dynamics-schemas/page/{page}</c>, operations
/// Read / ReadMultiple / Create / Update / Delete.
/// </para>
/// <para>
/// Authentication is NTLM with the tenant's Windows/NAV credentials.
/// </para>
/// </summary>
public sealed class NavSoapClient
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new(StringComparer.OrdinalIgnoreCase);

    private readonly TenantContext _tenant;
    private readonly ILogger<NavSoapClient> _logger;

    public NavSoapClient(TenantContext tenant, ILogger<NavSoapClient> logger)
    {
        _tenant = tenant;
        _logger = logger;
    }

    public static string NamespaceFor(string page) =>
        $"urn:microsoft-dynamics-schemas/page/{page.ToLowerInvariant()}";

    public async Task<XElement> ReadMultipleAsync(
        string page,
        IEnumerable<(string Field, string Criteria)> filters,
        int setSize,
        CancellationToken ct)
    {
        var ns = XNamespace.Get(NamespaceFor(page));
        var operation = new XElement(ns + "ReadMultiple",
            filters.Select(f => new XElement(ns + "filter",
                new XElement(ns + "Field", f.Field),
                new XElement(ns + "Criteria", f.Criteria))),
            new XElement(ns + "bookmark", "0"),
            new XElement(ns + "setSize", setSize));

        return await PostAsync(page, "ReadMultiple", operation, ct)
               ?? throw new NavSoapException($"BC {page}/ReadMultiple returned an empty SOAP body");
    }

    /// <summary>Returns null when the record does not exist (NAV answers with an empty body).</summary>
    public async Task<XElement?> ReadAsync(string page, string keyField, string keyValue, CancellationToken ct)
    {
        var ns = XNamespace.Get(NamespaceFor(page));
        var operation = new XElement(ns + "Read", new XElement(ns + keyField, keyValue));
        return await PostAsync(page, "Read", operation, ct);
    }

    public async Task<XElement> CreateAsync(string page, XElement entity, CancellationToken ct)
    {
        var ns = XNamespace.Get(NamespaceFor(page));
        return await PostAsync(page, "Create", new XElement(ns + "Create", entity), ct)
               ?? throw new NavSoapException($"BC {page}/Create returned an empty SOAP body");
    }

    public async Task<XElement> UpdateAsync(string page, XElement entity, CancellationToken ct)
    {
        var ns = XNamespace.Get(NamespaceFor(page));
        return await PostAsync(page, "Update", new XElement(ns + "Update", entity), ct)
               ?? throw new NavSoapException($"BC {page}/Update returned an empty SOAP body");
    }

    public async Task<XElement> DeleteAsync(string page, string key, CancellationToken ct)
    {
        var ns = XNamespace.Get(NamespaceFor(page));
        return await PostAsync(page, "Delete", new XElement(ns + "Delete", new XElement(ns + "Key", key)), ct)
               ?? throw new NavSoapException($"BC {page}/Delete returned an empty SOAP body");
    }

    /// <summary>Entity elements inside a ReadMultiple payload (handles the doubled *_Result wrapper).</summary>
    public static IEnumerable<XElement> Entities(XElement payload, string entityName)
    {
        var scope = payload.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("_Result", StringComparison.Ordinal))
                    ?? payload;
        return scope.Elements().Where(e => e.Name.LocalName == entityName);
    }

    private async Task<XElement?> PostAsync(string page, string operation, XElement body, CancellationToken ct)
    {
        var tenant = _tenant.Require();
        var url = $"{tenant.BaseUrl.TrimEnd('/')}/Page/{page}";
        var action = $"{NamespaceFor(page)}:{operation}";

        var envelope = new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "soap", Soap.NamespaceName),
            new XElement(Soap + "Body", body));

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{action}\"");

        using var response = await GetClient(tenant).SendAsync(request, ct);
        var xml = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("BC {Page}/{Operation} failed ({Status}): {Body}", page, operation, (int)response.StatusCode, Summarize(xml));
            throw new NavSoapException($"BC {page}/{operation} returned {(int)response.StatusCode}: {Summarize(xml)}");
        }

        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (Exception ex)
        {
            throw new NavSoapException($"BC {page}/{operation} returned malformed XML: {ex.Message}");
        }

        var payload = document.Root?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "Body")?
            .Elements().FirstOrDefault();

        if (payload is null)
        {
            // NAV answers Read for an unknown key with HTTP 200 and an empty body.
            return null;
        }

        if (payload.Name.LocalName == "Fault")
        {
            var fault = payload.Elements().FirstOrDefault(e => e.Name.LocalName == "faultstring")?.Value
                        ?? payload.Value;
            throw new NavSoapException($"BC {page}/{operation} fault: {fault}");
        }

        return payload;
    }

    /// <summary>One HttpClient per tenant: NTLM credentials are handler-scoped, not request-scoped.</summary>
    private static HttpClient GetClient(TenantOptions tenant)
    {
        var key = $"{tenant.BaseUrl}|{tenant.Username}|{tenant.Domain}";
        return Clients.GetOrAdd(key, _ =>
        {
            var handler = new HttpClientHandler
            {
                Credentials = new NetworkCredential(
                    tenant.Username,
                    tenant.Password,
                    string.IsNullOrWhiteSpace(tenant.Domain) ? null : tenant.Domain),
                PreAuthenticate = true,
                UseProxy = false
            };

            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(120) };
        });
    }

    private static string Summarize(string xml) =>
        string.IsNullOrWhiteSpace(xml) ? "<empty>" : new string(xml.Take(400).ToArray());
}
