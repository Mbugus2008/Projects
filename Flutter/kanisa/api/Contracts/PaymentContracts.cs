using System.Text.Json.Serialization;
using KanisaApi.Infrastructure;

namespace KanisaApi.Contracts;

/// <summary>
/// Mirrors <c>lib/models/payment.dart</c>. <c>Payment.fromJson</c> accepts camelCase or
/// PascalCase; camelCase is used here because it is what <c>Payment.toJson</c> sends back
/// to <c>POST /api/payments/submit</c>.
/// </summary>
public sealed class PaymentDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("customerNo")]
    public string? CustomerNo { get; set; }

    [JsonPropertyName("customerName")]
    public string? CustomerName { get; set; }

    [JsonPropertyName("voteHeadCode")]
    public string? VoteHeadCode { get; set; }

    [JsonPropertyName("voteHeadName")]
    public string? VoteHeadName { get; set; }

    [JsonPropertyName("amount")]
    public decimal? Amount { get; set; }

    /// <summary>pending | processing | completed | failed | cancelled (app lower-cases it).</summary>
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    /// <summary>mpesa | cash | bank.</summary>
    [JsonPropertyName("paymentMethod")]
    public string? PaymentMethod { get; set; }

    [JsonPropertyName("mpesaReceiptNumber")]
    public string? MpesaReceiptNumber { get; set; }

    [JsonPropertyName("mpesaTransactionId")]
    public string? MpesaTransactionId { get; set; }

    [JsonPropertyName("phoneNumber")]
    public string? PhoneNumber { get; set; }

    [JsonPropertyName("paymentDate")]
    public DateTime? PaymentDate { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime? CreatedAt { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("reference")]
    public string? Reference { get; set; }
}

/// <summary>
/// Body of <c>POST /api/pushstk</c>. Matches the legacy <c>stk</c> class: only Mobile,
/// Document_No, Amount and Description are honoured; the per-vote-head split is recorded
/// later via <c>/api/addpayment</c>.
/// </summary>
public sealed class StkPushRequestDto
{
    [JsonPropertyName("Mobile")]
    public string? Mobile { get; set; }

    [JsonPropertyName("Member_No")]
    public string? MemberNo { get; set; }

    [JsonPropertyName("Document_No")]
    public string? DocumentNo { get; set; }

    [JsonPropertyName("Amount")]
    public decimal? Amount { get; set; }

    [JsonPropertyName("Description")]
    public string? Description { get; set; }

    [JsonPropertyName("PaymentItems")]
    public List<PaymentItemDto>? PaymentItems { get; set; }
}

public sealed class PaymentItemDto
{
    [JsonPropertyName("VoteHeadCode")]
    public string? VoteHeadCode { get; set; }

    [JsonPropertyName("VoteHeadName")]
    public string? VoteHeadName { get; set; }

    [JsonPropertyName("Amount")]
    public decimal Amount { get; set; }
}

/// <summary>Response body of <c>/api/pushstk</c> — casing matches <c>MpesaStkResponse.fromJson</c>.</summary>
public sealed class StkPushResponseDto
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("MerchantRequestID")]
    public string? MerchantRequestID { get; set; }

    [JsonPropertyName("CheckoutRequestID")]
    public string? CheckoutRequestID { get; set; }

    [JsonPropertyName("ResponseCode")]
    public string? ResponseCode { get; set; }

    [JsonPropertyName("ResponseDescription")]
    public string? ResponseDescription { get; set; }

    [JsonPropertyName("CustomerMessage")]
    public string? CustomerMessage { get; set; }

    /// <summary>The reference actually sent to Safaricom (Daraja caps AccountReference at 12 chars).</summary>
    [JsonPropertyName("AccountReference")]
    public string? AccountReference { get; set; }
}

/// <summary>
/// Response body of <c>/api/stkstatus</c>. Keeps the legacy status vocabulary because
/// <c>Payment._parsePaymentStatus</c> maps "Success"/"Failed" onto its own enum.
/// </summary>
public sealed class StkStatusDto
{
    [JsonPropertyName("Id")]
    public string? Id { get; set; }

    [JsonPropertyName("CustomerNo")]
    public string? CustomerNo { get; set; }

    [JsonPropertyName("CustomerName")]
    public string? CustomerName { get; set; }

    [JsonPropertyName("VoteHeadCode")]
    public string? VoteHeadCode { get; set; }

    [JsonPropertyName("VoteHeadName")]
    public string? VoteHeadName { get; set; }

    [JsonPropertyName("Amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("Status")]
    public string Status { get; set; } = "Pending";

    [JsonPropertyName("PaymentMethod")]
    public string PaymentMethod { get; set; } = "mpesa";

    [JsonPropertyName("MpesaReceiptNumber")]
    public string? MpesaReceiptNumber { get; set; }

    [JsonPropertyName("MpesaTransactionId")]
    public string? MpesaTransactionId { get; set; }

    [JsonPropertyName("PhoneNumber")]
    public string? PhoneNumber { get; set; }

    [JsonPropertyName("PaymentDate")]
    public DateTime? PaymentDate { get; set; }

    [JsonPropertyName("CreatedAt")]
    public DateTime CreatedAt { get; set; }

    [JsonPropertyName("Description")]
    public string? Description { get; set; }

    [JsonPropertyName("Reference")]
    public string? Reference { get; set; }

    public static StkStatusDto FromTransaction(StkTransaction transaction) => new()
    {
        Id = transaction.CheckoutRequestId,
        Amount = transaction.ConfirmedAmount ?? transaction.Amount,
        Status = transaction.Status,
        MpesaReceiptNumber = transaction.MpesaReceiptNumber,
        MpesaTransactionId = transaction.CheckoutRequestId,
        PhoneNumber = transaction.PhoneNumber,
        PaymentDate = transaction.PaidAt,
        CreatedAt = transaction.CreatedAt,
        Description = transaction.Description,
        Reference = transaction.Reference
    };
}

/// <summary>Body of <c>POST /api/addpayment</c> — casing matches <c>PaymentDocument.toJson</c>.</summary>
public sealed class PaymentDocumentDto
{
    [JsonPropertyName("Payment_Details_List")]
    public List<PaymentDetailDto>? PaymentDetailsList { get; set; }

    [JsonPropertyName("Key")]
    public string? Key { get; set; }

    [JsonPropertyName("Document_No")]
    public string? DocumentNo { get; set; }

    [JsonPropertyName("Member_No")]
    public string? MemberNo { get; set; }

    [JsonPropertyName("Date")]
    public DateTime? Date { get; set; }

    [JsonPropertyName("DateSpecified")]
    public bool DateSpecified { get; set; } = true;

    [JsonPropertyName("Time")]
    public DateTime? Time { get; set; }

    [JsonPropertyName("TimeSpecified")]
    public bool TimeSpecified { get; set; } = true;

    [JsonPropertyName("Amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("AmountSpecified")]
    public bool AmountSpecified { get; set; } = true;
}

public sealed class PaymentDetailDto
{
    [JsonPropertyName("Key")]
    public string? Key { get; set; }

    [JsonPropertyName("Document_No")]
    public string? DocumentNo { get; set; }

    [JsonPropertyName("Vote_Head")]
    public string? VoteHead { get; set; }

    [JsonPropertyName("Amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("AmountSpecified")]
    public bool AmountSpecified { get; set; } = true;
}
