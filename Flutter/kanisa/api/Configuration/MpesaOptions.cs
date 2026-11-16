namespace KanisaApi.Configuration;

/// <summary>M-Pesa (Safaricom Daraja) settings used by the STK push endpoints.</summary>
public sealed class MpesaOptions
{
    public const string SectionName = "Mpesa";

    /// <summary>"Stub" (simulated settlement) or "Daraja" (real Safaricom calls).</summary>
    public string Mode { get; set; } = "Stub";

    public string BaseUrl { get; set; } = "https://sandbox.safaricom.co.ke";
    public string ShortCode { get; set; } = string.Empty;
    public string Passkey { get; set; } = string.Empty;
    public string ConsumerKey { get; set; } = string.Empty;
    public string ConsumerSecret { get; set; } = string.Empty;
    public string CallbackUrl { get; set; } = string.Empty;
    public string TransactionType { get; set; } = "CustomerPayBillOnline";

    /// <summary>How long the stub waits before reporting a pushed transaction as paid.</summary>
    public int StubSettlementSeconds { get; set; } = 5;
}
