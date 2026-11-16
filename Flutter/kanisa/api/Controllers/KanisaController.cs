using KanisaApi.Contracts;
using KanisaApi.Infrastructure;
using KanisaApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace KanisaApi.Controllers;

/// <summary>
/// Port of S_Mobile's <c>KanisaController</c> (the controller the Flutter app talks to),
/// plus the three endpoints the app already calls but that never existed on the legacy API:
/// <c>/household-members</c>, <c>/payments/history</c> and <c>/payments/submit</c>.
/// <para>
/// Not ported on purpose: <c>/api/facebookphotos</c> (hard-coded page token) and the legacy
/// bulk import routes <c>/api/payments</c> / <c>/api/paymentsall</c> (never called by the app).
/// </para>
/// </summary>
[ApiController]
[Route("api")]
public sealed class KanisaController : ControllerBase
{
    private const int DefaultHistoryLimit = 50;
    private const int MaxHistoryLimit = 500;
    /// <summary>Daraja rejects AccountReference values longer than this.</summary>
    private const int AccountReferenceMaxLength = 12;

    private readonly IBusinessCentralGateway _bc;
    private readonly IMpesaGateway _mpesa;
    private readonly IStkTransactionStore _stk;
    private readonly ILogger<KanisaController> _logger;

    public KanisaController(
        IBusinessCentralGateway bc,
        IMpesaGateway mpesa,
        IStkTransactionStore stk,
        ILogger<KanisaController> logger)
    {
        _bc = bc;
        _mpesa = mpesa;
        _stk = stk;
        _logger = logger;
    }

    // ---------------------------------------------------------------- members

    /// <summary>Look up a member by phone. Legacy route: POST /api/customer?phoneNo=...</summary>
    [HttpPost("customer")]
    public async Task<ApiResult<CustomerDto>> Member([FromQuery] string? phoneNo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(phoneNo))
        {
            return ApiResult<CustomerDto>.Fail("phoneNo is required");
        }

        var lastNine = LastNine(phoneNo);
        if (lastNine.Length < 9)
        {
            return ApiResult<CustomerDto>.Fail("phoneNo must contain at least 9 digits");
        }

        var member = await _bc.FindMemberByPhoneAsync(lastNine, ct);
        if (member is null)
        {
            _logger.LogInformation("No member registered for phone ending {Suffix}", lastNine[^4..]);

            // Null Contents makes the app open the registration screen instead of erroring.
            return ApiResult<CustomerDto>.Ok(null);
        }

        return ApiResult<CustomerDto>.Ok(member);
    }

    /// <summary>Create or update a member. Legacy route: POST /api/register-customer</summary>
    [HttpPost("register-customer")]
    public async Task<ApiResult<CustomerDto>> RegisterCustomer([FromBody] CustomerDto? customer, CancellationToken ct)
    {
        if (customer is null)
        {
            return ApiResult<CustomerDto>.Fail("A customer payload is required");
        }

        if (string.IsNullOrWhiteSpace(customer.Name))
        {
            return ApiResult<CustomerDto>.Fail("Name is required");
        }

        if (string.IsNullOrWhiteSpace(customer.PhoneNo))
        {
            return ApiResult<CustomerDto>.Fail("Phone_No is required");
        }

        customer.Name = customer.Name.Trim();
        customer.PhoneNo = ToMpesaFormat(customer.PhoneNo);

        var saved = await _bc.UpsertMemberAsync(customer, ct);
        _logger.LogInformation("Member {No} saved with relationship {Relationship}", saved.No, saved.Relationship);

        return ApiResult<CustomerDto>.Ok(saved);
    }

    // -------------------------------------------------------------- household

    /// <summary>
    /// NEW. Spouse and children of a household head. Returns an empty list (not an error)
    /// when the member has no household so the app can render "no members" cleanly.
    /// </summary>
    [HttpGet("household-members")]
    public async Task<ApiResult<List<CustomerDto>>> HouseholdMembers([FromQuery] string? primaryNo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(primaryNo))
        {
            return ApiResult<List<CustomerDto>>.Fail("primaryNo is required");
        }

        var members = await _bc.GetHouseholdMembersAsync(primaryNo.Trim(), ct);
        return ApiResult<List<CustomerDto>>.Ok(members.ToList());
    }

    /// <summary>All members, optionally filtered by district.</summary>
    [HttpGet("members")]
    public async Task<ApiResult<List<CustomerDto>>> Members([FromQuery] string? district, CancellationToken ct)
    {
        var members = await _bc.GetMembersAsync(district, ct);
        return ApiResult<List<CustomerDto>>.Ok(members.ToList());
    }

    /// <summary>
    /// Member totals per district — the same figures as the BC role centre's
    /// "Member Statistics" and "District Membership" tiles.
    /// </summary>
    [HttpGet("dashboard/member-stats")]
    public async Task<ApiResult<MemberStatsDto>> MemberStats(CancellationToken ct)
    {
        var stats = await _bc.GetMemberStatsAsync(ct);
        return ApiResult<MemberStatsDto>.Ok(stats);
    }

    // -------------------------------------------------------------- catalogue

    /// <summary>Legacy route: POST /api/events</summary>
    [HttpPost("events")]
    public async Task<ApiResult<List<ChurchEventDto>>> Events(CancellationToken ct)
    {
        var events = await _bc.GetEventsAsync(ct);
        return ApiResult<List<ChurchEventDto>>.Ok(events.ToList());
    }

    /// <summary>Legacy route: GET /api/voteheads</summary>
    [HttpGet("voteheads")]
    public async Task<ApiResult<List<VoteHeadDto>>> VoteHeads(CancellationToken ct)
    {
        var voteHeads = await _bc.GetVoteHeadsAsync(ct);
        return ApiResult<List<VoteHeadDto>>.Ok(voteHeads.ToList());
    }

    /// <summary>Legacy route: POST /api/sermons</summary>
    [HttpPost("sermons")]
    public async Task<ApiResult<List<SermonDto>>> Sermons(CancellationToken ct)
    {
        var sermons = await _bc.GetSermonsAsync(ct);
        return ApiResult<List<SermonDto>>.Ok(sermons.ToList());
    }

    /// <summary>Legacy route: POST /api/dimensions</summary>
    [HttpPost("dimensions")]
    public async Task<ApiResult<List<DimensionDto>>> Dimensions(CancellationToken ct)
    {
        var dimensions = await _bc.GetDimensionsAsync(ct);
        return ApiResult<List<DimensionDto>>.Ok(dimensions.ToList());
    }

    // --------------------------------------------------------------- payments

    /// <summary>
    /// NEW. Backs the app's Payment History screen, which currently gets a 404 from the
    /// legacy API. Newest first; <paramref name="customerNo"/> also accepts a phone number.
    /// </summary>
    [HttpGet("payments/history")]
    public async Task<ApiResult<List<PaymentDto>>> PaymentHistory(
        [FromQuery] string? customerNo,
        [FromQuery] int? limit,
        [FromQuery] int? offset,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(customerNo))
        {
            return ApiResult<List<PaymentDto>>.Fail("customerNo is required");
        }

        var take = Math.Clamp(limit ?? DefaultHistoryLimit, 1, MaxHistoryLimit);
        var skip = Math.Max(offset ?? 0, 0);

        var payments = await _bc.GetPaymentHistoryAsync(customerNo.Trim(), take, skip, ct);
        return ApiResult<List<PaymentDto>>.Ok(payments.ToList());
    }

    /// <summary>NEW. Records a payment submitted from the app (cash, bank or manual M-Pesa).</summary>
    [HttpPost("payments/submit")]
    public async Task<ApiResult<PaymentDto>> SubmitPayment([FromBody] PaymentDto? submission, CancellationToken ct)
    {
        if (submission is null)
        {
            return ApiResult<PaymentDto>.Fail("A payment payload is required");
        }

        if (submission.Amount is null or <= 0)
        {
            return ApiResult<PaymentDto>.Fail("amount must be greater than zero");
        }

        if (string.IsNullOrWhiteSpace(submission.CustomerNo))
        {
            return ApiResult<PaymentDto>.Fail("customerNo is required");
        }

        submission.Status ??= "pending";
        submission.PaymentMethod ??= "cash";

        var saved = await _bc.SubmitPaymentAsync(submission, ct);
        _logger.LogInformation(
            "Payment {PaymentId} submitted for member {Member} ({Method}, KES {Amount})",
            saved.Id, saved.CustomerNo, saved.PaymentMethod, saved.Amount);

        return ApiResult<PaymentDto>.Ok(saved);
    }

    /// <summary>
    /// Legacy route: POST /api/addpayment. Called by the app after a successful STK push to
    /// record the document plus the per-vote-head split.
    /// </summary>
    [HttpPost("addpayment")]
    public async Task<ApiResult<PaymentDocumentDto>> AddPayment([FromBody] PaymentDocumentDto? document, CancellationToken ct)
    {
        if (document is null)
        {
            return ApiResult<PaymentDocumentDto>.Fail("A payment document is required");
        }

        if (string.IsNullOrWhiteSpace(document.DocumentNo))
        {
            return ApiResult<PaymentDocumentDto>.Fail("Document_No is required");
        }

        if (string.IsNullOrWhiteSpace(document.MemberNo))
        {
            return ApiResult<PaymentDocumentDto>.Fail("Member_No is required");
        }

        var saved = await _bc.AddPaymentDocumentAsync(document, ct);
        _logger.LogInformation(
            "Payment document {DocumentNo} stored for member {Member} with {Rows} row(s)",
            saved.DocumentNo, saved.MemberNo, saved.PaymentDetailsList?.Count ?? 0);

        return ApiResult<PaymentDocumentDto>.Ok(saved);
    }

    /// <summary>
    /// Legacy route: POST /api/pushstk. Note the legacy BC <c>stk</c> class only accepted
    /// Mobile/Document_No/Amount/Description, so the split is applied later by /addpayment.
    /// </summary>
    [HttpPost("pushstk")]
    public async Task<ApiResult<StkPushResponseDto>> PushStk([FromBody] StkPushRequestDto? request, CancellationToken ct)
    {
        if (request is null)
        {
            return ApiResult<StkPushResponseDto>.Fail("A payment request is required");
        }

        if (string.IsNullOrWhiteSpace(request.Mobile))
        {
            return ApiResult<StkPushResponseDto>.Fail("Mobile is required");
        }

        if (request.Amount is null or <= 0)
        {
            return ApiResult<StkPushResponseDto>.Fail("Amount must be greater than zero");
        }

        var mobile = ToMpesaFormat(request.Mobile);
        var documentNo = NormalizeReference(request.DocumentNo);

        if (request.PaymentItems is { Count: > 1 })
        {
            _logger.LogInformation(
                "pushstk received {Rows} vote-head rows for {DocumentNo}; the split is recorded by /api/addpayment",
                request.PaymentItems.Count, documentNo);
        }

        var result = await _mpesa.PushStkAsync(
            new StkPushRequest(mobile, documentNo, request.Amount.Value, request.Description ?? string.Empty), ct);

        if (result.CheckoutRequestId is not null)
        {
            _stk.Add(new StkTransaction
            {
                CheckoutRequestId = result.CheckoutRequestId,
                MerchantRequestId = result.MerchantRequestId,
                Amount = request.Amount.Value,
                PhoneNumber = mobile,
                Reference = documentNo,
                Description = request.Description,
                CreatedAt = DateTime.UtcNow
            });
        }

        return ApiResult<StkPushResponseDto>.Ok(new StkPushResponseDto
        {
            Success = result.Success,
            MerchantRequestID = result.MerchantRequestId,
            CheckoutRequestID = result.CheckoutRequestId,
            ResponseCode = result.ResponseCode,
            ResponseDescription = result.ResponseDescription,
            CustomerMessage = result.CustomerMessage,
            AccountReference = documentNo
        });
    }

    /// <summary>Legacy route: GET /api/stkstatus?checkoutRequestID=...</summary>
    [HttpGet("stkstatus")]
    public ApiResult<StkStatusDto> StkStatus([FromQuery] string? checkoutRequestID)
    {
        if (string.IsNullOrWhiteSpace(checkoutRequestID))
        {
            return ApiResult<StkStatusDto>.Fail("checkoutRequestID is required");
        }

        var transaction = _stk.Get(checkoutRequestID.Trim());
        return transaction is null
            ? ApiResult<StkStatusDto>.Ok(new StkStatusDto { Status = "Pending", CreatedAt = DateTime.UtcNow })
            : ApiResult<StkStatusDto>.Ok(StkStatusDto.FromTransaction(transaction));
    }

    // ---------------------------------------------------------------- helpers

    private static string DigitsOf(string value) => new(value.Where(char.IsDigit).ToArray());

    /// <summary>
    /// Daraja caps AccountReference at 12 characters. A reference that is too long is clipped here
    /// (not silently in the gateway) so the value Safaricom stores is exactly the one this API keeps
    /// on the STK transaction and returns from /api/stkstatus — which is what /addpayment then posts
    /// to BC. Otherwise receipts cannot be reconciled back to a payment document.
    /// </summary>
    private static string NormalizeReference(string? reference)
    {
        var value = (reference ?? string.Empty).Trim();

        if (value.Length == 0)
        {
            // Fallback for clients that do not send a reference: KNS + 9 digits = 12 chars.
            value = "KNS" + (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 1_000_000_000).ToString("D9");
        }

        return value.Length <= AccountReferenceMaxLength ? value : value[..AccountReferenceMaxLength];
    }

    private static string LastNine(string value)
    {
        var digits = DigitsOf(value);
        return digits.Length <= 9 ? digits : digits[^9..];
    }

    /// <summary>Same normalisation the legacy API applied when storing a member's phone.</summary>
    private static string ToMpesaFormat(string value) => $"254{LastNine(value)}";
}
