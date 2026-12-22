using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Matatu_Dashboard.Models;
using Microsoft.Extensions.Options;

namespace Matatu_Dashboard.Services;

/// <summary>
/// Bank payments / receipts for the portal.
/// Reads come from the PortalBankPayments / PortalBankPaymentLines page web services (OData v4);
/// every write (create, update, delete, lines, post) goes through the PortalBankPost codeunit
/// over SOAP, so the BC validations, number series and the posting routine run as in BC.
/// All calls are made with the signed-in user's own credentials.
/// </summary>
public sealed class EmbakasiPaymentsService
{
    private const string CodeunitService = "PortalBankPost";
    private static readonly string[] AccountTypeOptions =
    {
        "G/L Account", "Member Account", "Loan Disbursal", "Customer", "Loan Refund",
        "Vendor", "Loan Interest", "Loan Principle", "Bank Account"
    };

    private static readonly ConcurrentDictionary<string, (DateTime At, EmbakasiLookups Lookups)> LookupCache = new();
    private static readonly TimeSpan LookupCacheLife = TimeSpan.FromSeconds(120);

    private readonly EmbakasiOptions _options;
    private readonly ILogger<EmbakasiPaymentsService> _logger;

    public EmbakasiPaymentsService(IOptions<EmbakasiOptions> options, ILogger<EmbakasiPaymentsService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    // ------------------------------------------------------------ reads

    public async Task<List<EmbakasiPaymentRowViewModel>> GetOpenPaymentsAsync(EmbakasiUserSession user, CancellationToken cancellationToken = default)
    {
        const string select = "Document_No,Posting_To,Posting_Type,Account_Type,Member_No,Account_No,Account_Name,Amount," +
                              "Posting_Date,Posting_Description,External_Document_No,Payment_Method,Global_Dimension_1_Code," +
                              "Global_Dimension_2_Code,Motorvehicle_Code,Created_By,Created_On,Posted";

        var url = _options.BaseUrl.TrimEnd('/') + "/PortalBankPayments?$filter=" + Uri.EscapeDataString("Posted eq false") +
                  "&$orderby=" + Uri.EscapeDataString("Posting_Date desc,Created_On desc") +
                  "&$select=" + select + "&$top=500";

        var rows = new List<EmbakasiPaymentRowViewModel>();
        using var handler = EmbakasiHttp.CreateHandler(user.UserName, user.Password, user.Domain);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)) };

        var guard = 0;
        while (!string.IsNullOrWhiteSpace(url) && guard++ < 20)
        {
            using var document = await GetJsonAsync(client, url, cancellationToken);
            if (!document.RootElement.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array)
            {
                break;
            }

            foreach (var item in value.EnumerateArray())
            {
                rows.Add(new EmbakasiPaymentRowViewModel
                {
                    DocumentNo = Str(item, "Document_No"),
                    PostingType = Str(item, "Posting_Type"),
                    PostingDate = ParseDate(item, "Posting_Date"),
                    Amount = Dec(item, "Amount"),
                    AccountType = Str(item, "Account_Type"),
                    AccountNo = Str(item, "Account_No"),
                    AccountName = Str(item, "Account_Name"),
                    PostingDescription = Str(item, "Posting_Description"),
                    ExternalDocumentNo = Str(item, "External_Document_No"),
                    CreatedBy = Str(item, "Created_By"),
                    CreatedOn = ParseDate(item, "Created_On"),
                    Posted = Bool(item, "Posted")
                });
            }

            url = NextLink(document.RootElement);
        }

        return rows;
    }

    /// <summary>The payment header + lines, or null when the document does not exist.</summary>
    public async Task<EmbakasiPaymentCardViewModel?> GetPaymentAsync(EmbakasiUserSession user, string documentNo, CancellationToken cancellationToken = default)
    {
        using var handler = EmbakasiHttp.CreateHandler(user.UserName, user.Password, user.Domain);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)) };

        var key = ODataText(documentNo);
        var headerUrl = _options.BaseUrl.TrimEnd('/') + "/PortalBankPayments?$filter=" + Uri.EscapeDataString($"Document_No eq '{key}'") + "&$top=1";

        EmbakasiPaymentCardViewModel? card = null;
        using (var document = await GetJsonAsync(client, headerUrl, cancellationToken))
        {
            if (document.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    card = new EmbakasiPaymentCardViewModel
                    {
                        DocumentNo = Str(item, "Document_No"),
                        PostingType = Str(item, "Posting_Type"),
                        PostingTo = Str(item, "Posting_To").Trim(),
                        AccountType = Str(item, "Account_Type"),
                        MemberNo = Str(item, "Member_No"),
                        MemberName = Str(item, "Member_Name"),
                        AccountNo = Str(item, "Account_No"),
                        AccountName = Str(item, "Account_Name"),
                        Amount = Dec(item, "Amount"),
                        PostingDate = ParseDate(item, "Posting_Date"),
                        PostingDescription = Str(item, "Posting_Description"),
                        ExternalDocumentNo = Str(item, "External_Document_No"),
                        PaymentMethod = Str(item, "Payment_Method"),
                        GlobalDimension1 = Str(item, "Global_Dimension_1_Code"),
                        GlobalDimension2 = Str(item, "Global_Dimension_2_Code"),
                        VehicleCode = Str(item, "Motorvehicle_Code"),
                        CreatedBy = Str(item, "Created_By"),
                        CreatedOn = ParseDate(item, "Created_On"),
                        Posted = Bool(item, "Posted"),
                        PostedOn = ParseDate(item, "Posted_On"),
                        TotalPayments = Dec(item, "Total_Payments"),
                        UserName = user.DisplayName
                    };
                    break;
                }
            }
        }

        if (card is null)
        {
            return null;
        }

        var linesUrl = _options.BaseUrl.TrimEnd('/') + "/PortalBankPaymentLines?$filter=" +
                       Uri.EscapeDataString($"Document_No eq '{key}'") + "&$orderby=" + Uri.EscapeDataString("Line_No asc") + "&$top=500";

        using (var document = await GetJsonAsync(client, linesUrl, cancellationToken))
        {
            if (document.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    card.Lines.Add(new EmbakasiPaymentLineViewModel
                    {
                        LineNo = (int)Dec(item, "Line_No"),
                        DocumentType = Str(item, "Document_Type"),
                        AccountType = Str(item, "Account_Type"),
                        MemberNo = Str(item, "Member_No"),
                        MemberName = Str(item, "Member_Name"),
                        AccountNo = Str(item, "Account_No"),
                        AccountName = Str(item, "Account_Name"),
                        Amount = Dec(item, "Amount"),
                        PostingDescription = Str(item, "Posting_Description"),
                        ChequeNo = Str(item, "Cheque_No"),
                        VehicleCode = Str(item, "Motorvehicle_Code"),
                        TransactionType = Str(item, "Transaction_type"),
                        LoanNo = Str(item, "Loan_No")
                    });
                }
            }
        }

        return card;
    }

    // ------------------------------------------------------------ lookups (autocomplete lists)

    /// <summary>
    /// Master-data lists for the autocomplete inputs on the payments pages. Every list is a BC lookup page
    /// (PortalGLAccounts, PortalVendors, ...) plus the existing member / loan / vehicle entities.
    /// Cached briefly per user so opening the list and the card does not re-read the master data every time.
    /// </summary>
    public async Task<EmbakasiLookups> GetLookupsAsync(EmbakasiUserSession user, CancellationToken cancellationToken = default)
    {
        var cacheKey = (user.Domain ?? string.Empty).ToUpperInvariant() + "\\" + (user.UserName ?? string.Empty).ToUpperInvariant();
        if (LookupCache.TryGetValue(cacheKey, out var cached) && cached.At > DateTime.UtcNow)
        {
            return cached.Lookups;
        }

        using var handler = EmbakasiHttp.CreateHandler(user.UserName, user.Password, user.Domain);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)) };
        var baseUrl = _options.BaseUrl.TrimEnd('/');

        async Task<List<EmbakasiLookupItem>> ReadAsync(string query, Func<JsonElement, (string Value, string Label, string Extra)> project)
        {
            var items = new List<EmbakasiLookupItem>();
            try
            {
                string? url = baseUrl + "/" + query;
                var guard = 0;
                while (!string.IsNullOrWhiteSpace(url) && guard++ < 10)
                {
                    using var document = await GetJsonAsync(client, url, cancellationToken);
                    if (document.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in value.EnumerateArray())
                        {
                            var (v, l, x) = project(item);
                            v = (v ?? string.Empty).Trim();
                            if (v.Length == 0)
                            {
                                continue;
                            }

                            items.Add(new EmbakasiLookupItem { Value = v, Label = (l ?? string.Empty).Trim(), Extra = (x ?? string.Empty).Trim() });
                        }
                    }

                    url = NextLink(document.RootElement);
                }
            }
            catch (Exception ex)
            {
                _logger.LogInformation("Lookup {Query} failed: {Message}", query, ex.Message);
            }

            return items;
        }

        var glTask = ReadAsync("PortalGLAccounts?$select=No,Name&$orderby=No&$top=1000", e => (Str(e, "No"), Str(e, "Name"), string.Empty));
        var customerTask = ReadAsync("PortalCustomers?$select=No,Name&$orderby=No&$top=1000", e => (Str(e, "No"), Str(e, "Name"), string.Empty));
        var vendorTask = ReadAsync("PortalVendors?$select=No,Name,Member_No&$orderby=No&$top=1000", e =>
        {
            var name = Str(e, "Name");
            var member = Str(e, "Member_No");
            return (Str(e, "No"), string.IsNullOrWhiteSpace(member) ? name : name + " · " + member, member);
        });
        var bankTask = ReadAsync("PortalBankAccounts?$select=No,Name&$orderby=No&$top=1000", e => (Str(e, "No"), Str(e, "Name"), string.Empty));
        var methodTask = ReadAsync("PortalPaymentMethods?$select=Code,Description&$orderby=Code&$top=1000", e => (Str(e, "Code"), Str(e, "Description"), string.Empty));
        var memberTask = ReadAsync("Members?$select=No,Name&$orderby=No&$top=1000", e => (Str(e, "No"), Str(e, "Name"), string.Empty));
        var loanTask = ReadAsync("Loans?$select=Loan_No,Member_No,Member_Name&$top=1000", e => (Str(e, "Loan_No"), Str(e, "Member_Name"), Str(e, "Member_No")));
        var vehicleTask = ReadAsync("VehiclesBasics?$select=Vehicle_Number,Vehicle_Type&$orderby=Vehicle_Number&$top=1000", e => (Str(e, "Vehicle_Number"), Str(e, "Vehicle_Type"), string.Empty));
        var transtypeTask = ReadAsync("Transtypes?$select=Code,Name&$orderby=Code&$top=1000", e => (Str(e, "Code"), Str(e, "Name"), string.Empty));

        var lookups = new EmbakasiLookups
        {
            GlAccounts = await glTask,
            Customers = await customerTask,
            Vendors = await vendorTask,
            BankAccounts = await bankTask,
            PaymentMethods = await methodTask,
            Members = await memberTask,
            Loans = await loanTask,
            Vehicles = await vehicleTask,
            Transtypes = await transtypeTask
        };

        LookupCache[cacheKey] = (DateTime.UtcNow.Add(LookupCacheLife), lookups);
        return lookups;
    }

    // ------------------------------------------------------------ writes (SOAP codeunit)

    public async Task<string> CreatePaymentAsync(EmbakasiUserSession user, EmbakasiPaymentForm form, CancellationToken cancellationToken = default)
    {
        var parameters = HeaderParameters(form);
        var xml = await CallAsync(user, "CreateBankPayment", parameters, cancellationToken);
        return ReturnValue(xml);
    }

    public async Task UpdatePaymentAsync(EmbakasiUserSession user, EmbakasiPaymentForm form, CancellationToken cancellationToken = default)
    {
        var parameters = HeaderParameters(form);
        parameters.Insert(0, ("documentNo", Normalize(form.DocumentNo)));
        await CallAsync(user, "UpdateBankPayment", parameters, cancellationToken);
    }

    public async Task DeletePaymentAsync(EmbakasiUserSession user, string documentNo, CancellationToken cancellationToken = default)
    {
        await CallAsync(user, "DeleteBankPayment", new() { ("documentNo", Normalize(documentNo)) }, cancellationToken);
    }

    public async Task<string> AddLineAsync(EmbakasiUserSession user, EmbakasiPaymentLineForm form, CancellationToken cancellationToken = default)
    {
        var parameters = new List<(string, string)>
        {
            ("documentNo", Normalize(form.DocumentNo)),
            ("documentType", DocumentTypeOrdinal(form.DocumentType).ToString(CultureInfo.InvariantCulture)),
            ("accountType", AccountTypeOrdinal(form.AccountType).ToString(CultureInfo.InvariantCulture)),
            ("memberNo", Normalize(form.MemberNo)),
            ("accountNo", Normalize(form.AccountNo)),
            ("amount", Amount(form.Amount)),
            ("postingDescription", Normalize(form.PostingDescription)),
            ("chequeNo", Normalize(form.ChequeNo)),
            ("vehicleCode", Normalize(form.VehicleCode)),
            ("transactionType", Normalize(form.TransactionType)),
            ("dim1", Normalize(form.Dim1)),
            ("loanNo", Normalize(form.LoanNo))
        };

        var xml = await CallAsync(user, "AddBankLine", parameters, cancellationToken);
        return ReturnValue(xml);
    }

    public async Task DeleteLineAsync(EmbakasiUserSession user, string documentNo, string documentType, int lineNo, CancellationToken cancellationToken = default)
    {
        await CallAsync(user, "DeleteBankLine", new()
        {
            ("documentNo", Normalize(documentNo)),
            ("documentType", DocumentTypeOrdinal(documentType).ToString(CultureInfo.InvariantCulture)),
            ("lineNo", lineNo.ToString(CultureInfo.InvariantCulture))
        }, cancellationToken);
    }

    public async Task PostPaymentAsync(EmbakasiUserSession user, string documentNo, CancellationToken cancellationToken = default)
    {
        await CallAsync(user, "PostBankPayment", new() { ("documentNo", Normalize(documentNo)) }, cancellationToken);
    }

    // ------------------------------------------------------------ helpers

    private static List<(string, string)> HeaderParameters(EmbakasiPaymentForm form)
    {
        return new List<(string, string)>
        {
            ("postingType", PostingTypeOrdinal(form.PostingType).ToString(CultureInfo.InvariantCulture)),
            ("accountType", AccountTypeOrdinal(form.AccountType).ToString(CultureInfo.InvariantCulture)),
            ("memberNo", Normalize(form.MemberNo)),
            ("accountNo", Normalize(form.AccountNo)),
            ("amount", Amount(form.Amount)),
            ("postingDate", form.PostingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("postingDescription", Normalize(form.PostingDescription)),
            ("externalDocNo", Normalize(form.ExternalDocumentNo)),
            ("paymentMethod", Normalize(form.PaymentMethod)),
            ("dim1", Normalize(form.GlobalDimension1)),
            ("dim2", Normalize(form.GlobalDimension2)),
            ("vehicleCode", Normalize(form.VehicleCode)),
            ("postingTo", form.PostingTo == "Issue Tyres" ? "1" : "0")
        };
    }

    private static string Normalize(string? value) => (value ?? string.Empty).Trim();

    private static string Amount(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static int PostingTypeOrdinal(string? value) => (value ?? string.Empty).Trim() switch
    {
        "Payments" => 1,
        "Receipts" => 2,
        _ => 0
    };

    public static int PostingToOrdinal(string? value) => (value ?? string.Empty).Trim() == "Issue Tyres" ? 1 : 0;

    public static int DocumentTypeOrdinal(string? value) => (value ?? string.Empty).Trim() == "Receipt" ? 1 : 0;

    public static int AccountTypeOrdinal(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        var index = Array.FindIndex(AccountTypeOptions, option => string.Equals(option, trimmed, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? 0 : index;
    }

    private async Task<string> CallAsync(EmbakasiUserSession user, string operation, List<(string Name, string Value)> parameters, CancellationToken cancellationToken)
    {
        var envelope = new StringBuilder();
        envelope.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        envelope.Append("<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body>");
        envelope.Append("<").Append(operation).Append(" xmlns=\"urn:microsoft-dynamics-schemas/codeunit/").Append(CodeunitService).Append("\">");
        foreach (var (name, value) in parameters)
        {
            envelope.Append('<').Append(name).Append('>').Append(XmlEscape(value)).Append("</").Append(name).Append('>');
        }
        envelope.Append("</").Append(operation).Append("></soap:Body></soap:Envelope>");

        using var handler = EmbakasiHttp.CreateHandler(user.UserName, user.Password, user.Domain);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)) };
        using var request = new HttpRequestMessage(HttpMethod.Post, SoapUrl());
        request.Content = new StringContent(envelope.ToString(), Encoding.UTF8, "text/xml");
        request.Headers.TryAddWithoutValidation("SOAPAction", $"urn:microsoft-dynamics-schemas/codeunit/{CodeunitService}:{operation}");

        using var response = await client.SendAsync(request, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var fault = Regex.Match(payload, "<faultstring[^>]*>(.*?)</faultstring>", RegexOptions.Singleline);
            var message = fault.Success ? WebUtility.HtmlDecode(fault.Groups[1].Value).Trim() : $"BC returned {(int)response.StatusCode}.";
            _logger.LogInformation("BC codeunit {Operation} failed: {Message}", operation, message);
            throw new EmbakasiBcException(message);
        }

        return payload;
    }

    private string SoapUrl()
    {
        if (!string.IsNullOrWhiteSpace(_options.SoapCodeunitUrl))
        {
            return _options.SoapCodeunitUrl;
        }

        var baseUri = new Uri(_options.BaseUrl, UriKind.Absolute);
        var segments = baseUri.AbsolutePath.Trim('/').Split('/');
        var instance = segments.Length > 0 ? segments[0] : "EmbaShuttle";

        var company = "Embakasi Shuttle";
        if (segments.Length > 2)
        {
            var segment = Uri.UnescapeDataString(segments[2]);
            var start = segment.IndexOf('(');
            if (start >= 0)
            {
                company = segment[(start + 1)..].TrimEnd(')').Trim('\'');
            }
        }

        // SOAP sits one port below OData (1158 -> 1157, 1168 -> 1167). EmbaShuttleService serves
        // OData over HTTPS (ODataServicesSSLEnabled=true) but its SOAP endpoint is plain HTTP
        // (SOAPServicesSSLEnabled=false), so the derived SOAP URL always uses http.
        var soapPort = baseUri.Port > 0 ? baseUri.Port - 1 : 1157;
        return $"http://{baseUri.Host}:{soapPort}/{instance}/WS/{Uri.EscapeDataString(company)}/Codeunit/{CodeunitService}";
    }

    private static string ReturnValue(string xml)
    {
        var match = Regex.Match(xml, "<return_value>(.*?)</return_value>", RegexOptions.Singleline);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value).Trim() : string.Empty;
    }

    private static string XmlEscape(string value)
    {
        return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
    }

    private async Task<JsonDocument> GetJsonAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await client.SendAsync(request, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new EmbakasiBcException($"EmbaShuttleService returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        return JsonDocument.Parse(payload);
    }

    private static string? NextLink(JsonElement root)
    {
        if (root.TryGetProperty("@odata.nextLink", out var v4) && v4.ValueKind == JsonValueKind.String)
        {
            return v4.GetString();
        }

        return null;
    }

    private static string ODataText(string value) => (value ?? string.Empty).Replace("'", "''");

    private static string Str(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static decimal Dec(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value))
        {
            return 0m;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out var number) ? number : 0m,
            JsonValueKind.String => decimal.TryParse(value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m,
            _ => 0m
        };
    }

    private static bool Bool(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static DateTime ParseDate(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return default;
        }

        var raw = value.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return default;
        }

        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : default;
    }
}
