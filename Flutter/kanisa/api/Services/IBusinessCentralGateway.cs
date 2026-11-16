using KanisaApi.Contracts;

namespace KanisaApi.Services;

/// <summary>
/// Everything the mobile app needs from Business Central. One implementation adapts the
/// generated SOAP clients; the other serves deterministic sample data so the API (and the
/// Flutter app) can run before the new BC endpoint is available.
/// </summary>
public interface IBusinessCentralGateway
{
    /// <summary>Matches on the last nine digits, like the legacy <c>api/customer</c>.</summary>
    Task<CustomerDto?> FindMemberByPhoneAsync(string lastNineDigits, CancellationToken ct);

    Task<CustomerDto?> GetMemberAsync(string memberNo, CancellationToken ct);

    Task<CustomerDto> UpsertMemberAsync(CustomerDto member, CancellationToken ct);

    /// <summary>Members of the same household, excluding the head. Backs <c>/api/household-members</c>.</summary>
    Task<IReadOnlyList<CustomerDto>> GetHouseholdMembersAsync(string primaryNo, CancellationToken ct);

    /// <summary>All members, optionally filtered by district code. Backs <c>/api/members</c>.</summary>
    Task<IReadOnlyList<CustomerDto>> GetMembersAsync(string? districtCode, CancellationToken ct);

    /// <summary>Member totals per district. Backs <c>/api/dashboard/member-stats</c>.</summary>
    Task<MemberStatsDto> GetMemberStatsAsync(CancellationToken ct);

    Task<IReadOnlyList<DimensionDto>> GetDimensionsAsync(CancellationToken ct);

    Task<IReadOnlyList<VoteHeadDto>> GetVoteHeadsAsync(CancellationToken ct);

    /// <summary>Backs <c>/api/payments/history</c>. Newest first.</summary>
    Task<IReadOnlyList<PaymentDto>> GetPaymentHistoryAsync(string customerNo, int limit, int offset, CancellationToken ct);

    /// <summary>Backs <c>/api/payments/submit</c> (cash/bank/manual M-Pesa records).</summary>
    Task<PaymentDto> SubmitPaymentAsync(PaymentDto submission, CancellationToken ct);

    /// <summary>Backs <c>/api/addpayment</c>: the document + per-vote-head split after an STK payment.</summary>
    Task<PaymentDocumentDto> AddPaymentDocumentAsync(PaymentDocumentDto document, CancellationToken ct);

    Task<IReadOnlyList<ChurchEventDto>> GetEventsAsync(CancellationToken ct);

    Task<IReadOnlyList<SermonDto>> GetSermonsAsync(CancellationToken ct);
}
