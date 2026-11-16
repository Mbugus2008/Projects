using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using KanisaApi.Configuration;
using Microsoft.Extensions.Options;

namespace KanisaApi.Services;

/// <summary>
/// Real Safaricom Daraja STK push (Lipa na M-Pesa online). Credentials come from the
/// <c>Mpesa</c> configuration section — in the legacy API these lived in the
/// Customer_Mobile_Setup table in BC.
/// </summary>
public sealed class DarajaMpesaGateway : IMpesaGateway
{
    /// <summary>Daraja rejects AccountReference longer than 12 and TransactionDesc longer than 13.</summary>
    private const int AccountReferenceMaxLength = 12;
    private const int TransactionDescriptionMaxLength = 13;

    private readonly HttpClient _http;
    private readonly MpesaOptions _options;
    private readonly ILogger<DarajaMpesaGateway> _logger;

    public DarajaMpesaGateway(HttpClient http, IOptions<MpesaOptions> options, ILogger<DarajaMpesaGateway> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    private string BaseUrl => _options.BaseUrl.TrimEnd('/');

    public async Task<StkPushResult> PushStkAsync(StkPushRequest request, CancellationToken ct)
    {
        try
        {
            var token = await GetAccessTokenAsync(ct);

            // Daraja expects EAT timestamps and a password derived from shortcode+passkey+timestamp.
            var timestamp = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3)).ToString("yyyyMMddHHmmss");
            var password = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{_options.ShortCode}{_options.Passkey}{timestamp}"));

            var payload = new Dictionary<string, object?>
            {
                ["BusinessShortCode"] = _options.ShortCode,
                ["Password"] = password,
                ["Timestamp"] = timestamp,
                ["TransactionType"] = _options.TransactionType,
                ["Amount"] = (int)Math.Round(request.Amount, MidpointRounding.AwayFromZero),
                ["PartyA"] = request.Mobile,
                ["PartyB"] = _options.ShortCode,
                ["PhoneNumber"] = request.Mobile,
                ["CallBackURL"] = _options.CallbackUrl,
                ["AccountReference"] = Truncate(request.DocumentNo, AccountReferenceMaxLength),
                ["TransactionDesc"] = Truncate(request.Description, TransactionDescriptionMaxLength)
            };

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/mpesa/stkpush/v1/processrequest")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await _http.SendAsync(httpRequest, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("STK push failed ({Status}): {Body}", (int)response.StatusCode, body);
                return new StkPushResult(false, null, null, null,
                    $"Safaricom returned {(int)response.StatusCode}", body);
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var responseCode = GetString(root, "ResponseCode");
            var checkoutRequestId = GetString(root, "CheckoutRequestID");

            return new StkPushResult(
                Success: responseCode == "0" && checkoutRequestId is not null,
                MerchantRequestId: GetString(root, "MerchantRequestID"),
                CheckoutRequestId: checkoutRequestId,
                ResponseCode: responseCode,
                ResponseDescription: GetString(root, "ResponseDescription"),
                CustomerMessage: GetString(root, "CustomerMessage"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "STK push threw for {Reference}", request.DocumentNo);
            return new StkPushResult(false, null, null, null, ex.Message, "Payment could not be initiated");
        }
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        var credentials = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"{_options.ConsumerKey}:{_options.ConsumerSecret}"));

        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"{BaseUrl}/oauth/v1/generate?grant_type=client_credentials");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        using var response = await _http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException("Daraja token response did not contain an access_token");
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) ? value.ToString() : null;

    private static string Truncate(string value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
