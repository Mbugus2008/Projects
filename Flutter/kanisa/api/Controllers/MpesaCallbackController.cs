using System.Globalization;
using System.Text.Json;
using KanisaApi.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KanisaApi.Controllers;

/// <summary>
/// Receives the Safaricom STK callback. The legacy API exposed this at
/// <c>/api/stkpush</c> (MpesaController) and the app polls <c>/api/stkstatus</c> afterwards;
/// this endpoint is exempt from the tenant header, because Safaricom cannot send it.
/// </summary>
[ApiController]
[Route("api")]
public sealed class MpesaCallbackController : ControllerBase
{
    private readonly IStkTransactionStore _stk;
    private readonly ILogger<MpesaCallbackController> _logger;

    public MpesaCallbackController(IStkTransactionStore stk, ILogger<MpesaCallbackController> logger)
    {
        _stk = stk;
        _logger = logger;
    }

    [HttpPost("stkpush")]
    public IActionResult Receive([FromBody] JsonElement payload)
    {
        if (!payload.TryGetProperty("Body", out var body) ||
            !body.TryGetProperty("stkCallback", out var callback))
        {
            _logger.LogWarning("STK callback without Body/stkCallback: {Payload}", payload.ToString());
            return Ok(new { ResultCode = 0, ResultDesc = "Ignored" });
        }

        var checkoutRequestId = callback.TryGetProperty("CheckoutRequestID", out var id) ? id.GetString() : null;
        if (string.IsNullOrEmpty(checkoutRequestId))
        {
            _logger.LogWarning("STK callback missing CheckoutRequestID");
            return Ok(new { ResultCode = 0, ResultDesc = "Ignored" });
        }

        var resultCode = callback.TryGetProperty("ResultCode", out var code) && code.TryGetInt32(out var parsedCode)
            ? parsedCode.ToString(CultureInfo.InvariantCulture)
            : "-1";
        var resultDescription = callback.TryGetProperty("ResultDesc", out var description) ? description.GetString() : null;

        var (receipt, amount, paidAt, phoneNumber) = ReadMetadata(callback);

        var known = _stk.Complete(checkoutRequestId, resultCode, resultDescription ?? string.Empty, receipt, amount, paidAt, phoneNumber);

        _logger.LogInformation(
            "STK callback {CheckoutRequestId}: code {ResultCode} ({Description}), receipt {Receipt}, known={Known}",
            checkoutRequestId, resultCode, resultDescription, receipt, known);

        // Safaricom retries unless it gets a 200 with ResultCode 0.
        return Ok(new { ResultCode = 0, ResultDesc = "Accepted" });
    }

    private static (string? Receipt, decimal? Amount, DateTime? PaidAt, string? Phone) ReadMetadata(JsonElement callback)
    {
        if (!callback.TryGetProperty("CallbackMetadata", out var metadata) ||
            !metadata.TryGetProperty("Item", out var items) ||
            items.ValueKind != JsonValueKind.Array)
        {
            return (null, null, null, null);
        }

        string? receipt = null;
        decimal? amount = null;
        DateTime? paidAt = null;
        string? phone = null;

        foreach (var item in items.EnumerateArray())
        {
            var name = item.TryGetProperty("Name", out var nameElement) ? nameElement.GetString() : null;
            if (!item.TryGetProperty("Value", out var value))
            {
                continue;
            }

            switch (name)
            {
                case "MpesaReceiptNumber":
                    receipt = value.ToString();
                    break;
                case "Amount":
                    amount = value.TryGetDecimal(out var parsed) ? parsed : null;
                    break;
                case "TransactionDate":
                    paidAt = ParseDarajaTimestamp(value);
                    break;
                case "PhoneNumber":
                    phone = value.ToString();
                    break;
            }
        }

        return (receipt, amount, paidAt, phone);
    }

    private static DateTime? ParseDarajaTimestamp(JsonElement value)
    {
        var raw = (value.ValueKind == JsonValueKind.Number ? value.GetRawText() : value.ToString()).Trim('"');
        return DateTime.TryParseExact(
            raw,
            "yyyyMMddHHmmss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }
}
