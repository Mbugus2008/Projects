namespace KanisaApi.Services;

/// <summary>
/// Simulated Safaricom STK push. Returns the same shape as Daraja so the app's polling
/// flow (<c>/api/stkstatus</c>) can be exercised end to end; the in-memory store settles
/// the transaction after <c>Mpesa:StubSettlementSeconds</c>.
/// </summary>
public sealed class StubMpesaGateway : IMpesaGateway
{
    private readonly ILogger<StubMpesaGateway> _logger;
    private long _sequence;

    public StubMpesaGateway(ILogger<StubMpesaGateway> logger) => _logger = logger;

    public Task<StkPushResult> PushStkAsync(StkPushRequest request, CancellationToken ct)
    {
        var sequence = Interlocked.Increment(ref _sequence);
        var checkoutRequestId = $"ws_CO_{DateTime.UtcNow:yyyyMMddHHmmss}{sequence:D3}";

        _logger.LogInformation(
            "Stub STK push accepted: {Phone} KES {Amount} ref {Reference}",
            Mask(request.Mobile), request.Amount, request.DocumentNo);

        return Task.FromResult(new StkPushResult(
            Success: true,
            MerchantRequestId: $"STUB-MERCHANT-{sequence:D6}",
            CheckoutRequestId: checkoutRequestId,
            ResponseCode: "0",
            ResponseDescription: "Success. Request accepted for processing",
            CustomerMessage: "Success. Request accepted for processing"));
    }

    private static string Mask(string phone) =>
        phone.Length <= 4 ? phone : new string('*', phone.Length - 4) + phone[^4..];
}
