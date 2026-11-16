namespace KanisaApi.Services;

/// <summary>STK push request. Only the fields the legacy <c>stk</c> class accepted.</summary>
public sealed record StkPushRequest(string Mobile, string DocumentNo, decimal Amount, string Description);

public sealed record StkPushResult(
    bool Success,
    string? MerchantRequestId,
    string? CheckoutRequestId,
    string? ResponseCode,
    string? ResponseDescription,
    string? CustomerMessage);

public interface IMpesaGateway
{
    Task<StkPushResult> PushStkAsync(StkPushRequest request, CancellationToken ct);
}
