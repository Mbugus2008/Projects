using System.Collections.Concurrent;
using KanisaApi.Contracts;
using KanisaApi.Infrastructure;

namespace KanisaApi.Services;

/// <summary>
/// In-memory stand-in for Business Central. One dataset per tenant so different
/// X-Client-Identifier values stay isolated, exactly like the real multi-company setup.
/// </summary>
public sealed class StubBusinessCentralGateway : IBusinessCentralGateway
{
    private static readonly ConcurrentDictionary<string, TenantStore> Stores = new(StringComparer.OrdinalIgnoreCase);

    private readonly TenantStore _store;

    public StubBusinessCentralGateway(TenantContext tenant)
    {
        var key = tenant.Name ?? "default";
        _store = Stores.GetOrAdd(key, _ => TenantStore.Seed(tenant.Tenant?.CompanyName ?? "Sample Church"));
    }

    public Task<CustomerDto?> FindMemberByPhoneAsync(string lastNineDigits, CancellationToken ct) =>
        Task.FromResult(_store.FindMemberByPhone(lastNineDigits));

    public Task<CustomerDto?> GetMemberAsync(string memberNo, CancellationToken ct) =>
        Task.FromResult(_store.FindMember(memberNo));

    public Task<CustomerDto> UpsertMemberAsync(CustomerDto member, CancellationToken ct) =>
        Task.FromResult(_store.UpsertMember(member));

    public Task<IReadOnlyList<CustomerDto>> GetHouseholdMembersAsync(string primaryNo, CancellationToken ct) =>
        Task.FromResult(_store.GetHouseholdMembers(primaryNo));

    public Task<IReadOnlyList<CustomerDto>> GetMembersAsync(string? districtCode, CancellationToken ct) =>
        Task.FromResult(_store.AllMembers(districtCode));

    public Task<MemberStatsDto> GetMemberStatsAsync(CancellationToken ct) =>
        Task.FromResult(MemberStatsCalculator.Build(_store.AllMembers(null)));

    public Task<IReadOnlyList<DimensionDto>> GetDimensionsAsync(CancellationToken ct) =>
        Task.FromResult(TenantStore.Dimensions());

    public Task<IReadOnlyList<VoteHeadDto>> GetVoteHeadsAsync(CancellationToken ct) =>
        Task.FromResult(TenantStore.VoteHeads());

    public Task<IReadOnlyList<PaymentDto>> GetPaymentHistoryAsync(string customerNo, int limit, int offset, CancellationToken ct) =>
        Task.FromResult(_store.GetPaymentHistory(customerNo, limit, offset));

    public Task<PaymentDto> SubmitPaymentAsync(PaymentDto submission, CancellationToken ct) =>
        Task.FromResult(_store.SubmitPayment(submission));

    public Task<PaymentDocumentDto> AddPaymentDocumentAsync(PaymentDocumentDto document, CancellationToken ct) =>
        Task.FromResult(_store.AddPaymentDocument(document));

    public Task<IReadOnlyList<ChurchEventDto>> GetEventsAsync(CancellationToken ct) =>
        Task.FromResult(TenantStore.Events());

    public Task<IReadOnlyList<SermonDto>> GetSermonsAsync(CancellationToken ct) =>
        Task.FromResult(TenantStore.Sermons());

    // ---------------------------------------------------------------------

    private sealed class TenantStore
    {
        private readonly object _gate = new();
        private readonly List<CustomerDto> _members = new();
        private readonly List<PaymentDto> _payments = new();
        private readonly List<PaymentDocumentDto> _documents = new();
        private int _memberSequence;
        private int _paymentSequence;

        public static TenantStore Seed(string companyName)
        {
            var store = new TenantStore();

            store.AddMember("MB0001", "John Mwangi", "254710563359", CustomerRole.Primary, "MB0001", Gender.Male,
                "KIRIGITI", ["Adults"], confirm: true);
            store.AddMember("MB0002", "Mary Mwangi", "254710563359", CustomerRole.Spouse, "MB0001", Gender.Female,
                "KIRIGITI", ["Adults"], confirm: true);
            store.AddMember("MB0003", "Peter Mwangi", "254710563359", CustomerRole.Child, "MB0001", Gender.Male,
                "KIRIGITI", [], confirm: false);
            store.AddMember("MB0004", "Grace Wanjiru", "254720111222", CustomerRole.Primary, "MB0004", Gender.Female,
                "KARURA", ["Choir", "Youth"], confirm: true);

            store._payments.Add(new PaymentDto
            {
                Id = "PAY00001",
                CustomerNo = "MB0001",
                CustomerName = "John Mwangi",
                VoteHeadCode = "TITHE",
                VoteHeadName = "Tithe",
                Amount = 2500m,
                Status = "completed",
                PaymentMethod = "mpesa",
                MpesaReceiptNumber = "QGH7X8Y9Z0",
                PhoneNumber = "254710563359",
                PaymentDate = DateTime.UtcNow.AddDays(-28),
                CreatedAt = DateTime.UtcNow.AddDays(-28),
                Description = "Tithe - January",
                Reference = "KNS1698765432100"
            });

            store._payments.Add(new PaymentDto
            {
                Id = "PAY00002",
                CustomerNo = "MB0001",
                CustomerName = "John Mwangi",
                VoteHeadCode = "OFFERING",
                VoteHeadName = "Offering",
                Amount = 500m,
                Status = "completed",
                PaymentMethod = "cash",
                PhoneNumber = "254710563359",
                PaymentDate = DateTime.UtcNow.AddDays(-7),
                CreatedAt = DateTime.UtcNow.AddDays(-7),
                Description = "Sunday offering",
                Reference = "KNS1698765432200"
            });

            store._paymentSequence = store._payments.Count;
            _ = companyName; // the stub does not vary content per company
            return store;
        }

        private void AddMember(
            string no, string name, string phone, CustomerRole role, string household,
            Gender gender, string district, string[] groups, bool confirm)
        {
            _members.Add(new CustomerDto
            {
                Key = $"{no}-KEY",
                No = no,
                Name = name,
                PhoneNo = phone,
                Gender = gender,
                Relationship = role,
                HouseholdPrimaryNo = household,
                DistrictCode = district,
                Confirmed = confirm,
                Email = $"{name.Replace(" ", ".").ToLowerInvariant()}@example.com",
                Occupation = "Member",
                BalanceLcy = 0m,
                DateOfBirth = new DateTime(1985, 5, 12, 0, 0, 0, DateTimeKind.Utc).AddYears(_members.Count),
                MembersGroups = groups.Select(g => new MemberGroupDto { Customer = no, GroupCode = g }).ToList()
            });

            _memberSequence++;
        }

        public CustomerDto? FindMemberByPhone(string lastNineDigits)
        {
            lock (_gate)
            {
                return _members.FirstOrDefault(m =>
                    Digits(m.PhoneNo).EndsWith(lastNineDigits, StringComparison.Ordinal));
            }
        }

        public CustomerDto? FindMember(string memberNo)
        {
            lock (_gate)
            {
                return _members.FirstOrDefault(m =>
                    string.Equals(m.No, memberNo, StringComparison.OrdinalIgnoreCase));
            }
        }

        public CustomerDto UpsertMember(CustomerDto member)
        {
            lock (_gate)
            {
                var existing = member.No is null ? null : FindMember(member.No);

                if (existing is null)
                {
                    member.No = $"MB{++_memberSequence:D4}";
                    member.Key ??= Guid.NewGuid().ToString("N");
                    member.HouseholdPrimaryNo ??= member.No;
                    _members.Add(member);
                    return member;
                }

                member.No = existing.No;
                member.Key = existing.Key;
                member.HouseholdPrimaryNo ??= existing.HouseholdPrimaryNo ?? existing.No;
                _members[_members.IndexOf(existing)] = member;
                return member;
            }
        }

        public IReadOnlyList<CustomerDto> GetHouseholdMembers(string primaryNo)
        {
            lock (_gate)
            {
                var member = FindMember(primaryNo) ?? FindMemberByPhone(Digits(primaryNo)[Math.Max(0, Digits(primaryNo).Length - 9)..]);
                if (member is null)
                {
                    return Array.Empty<CustomerDto>();
                }

                var anchor = member.Relationship == CustomerRole.Child && member.HouseholdPrimaryNo is not null
                    ? member.HouseholdPrimaryNo
                    : member.No;

                return _members
                    .Where(m => string.Equals(m.HouseholdPrimaryNo, anchor, StringComparison.OrdinalIgnoreCase))
                    .Where(m => !string.Equals(m.No, anchor, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(m => m.Relationship)
                    .ThenBy(m => m.Name)
                    .ToList();
            }
        }

        public IReadOnlyList<CustomerDto> AllMembers(string? districtCode)
        {
            lock (_gate)
            {
                return _members
                    .Where(m => string.IsNullOrWhiteSpace(districtCode) ||
                                string.Equals(m.DistrictCode, districtCode, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        public IReadOnlyList<PaymentDto> GetPaymentHistory(string customerNo, int limit, int offset)
        {
            lock (_gate)
            {
                var owner = string.Equals(customerNo, Digits(customerNo), StringComparison.Ordinal) && Digits(customerNo).Length >= 9
                    ? FindMemberByPhone(Digits(customerNo)[^9..])?.No ?? customerNo
                    : customerNo;

                return _payments
                    .Where(p => string.Equals(p.CustomerNo, owner, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => p.PaymentDate ?? p.CreatedAt)
                    .Skip(offset)
                    .Take(limit)
                    .ToList();
            }
        }

        public PaymentDto SubmitPayment(PaymentDto submission)
        {
            lock (_gate)
            {
                submission.Id ??= $"PAY{++_paymentSequence:D5}";
                submission.Status = string.IsNullOrWhiteSpace(submission.Status)
                    ? "pending"
                    : submission.Status.ToLowerInvariant();
                submission.PaymentMethod = string.IsNullOrWhiteSpace(submission.PaymentMethod)
                    ? "cash"
                    : submission.PaymentMethod.ToLowerInvariant();
                submission.CreatedAt = submission.CreatedAt ?? DateTime.UtcNow;
                submission.PaymentDate = submission.PaymentDate ?? DateTime.UtcNow;

                if (submission.CustomerName is null && submission.CustomerNo is not null)
                {
                    submission.CustomerName = FindMember(submission.CustomerNo)?.Name;
                }

                _payments.Add(submission);
                return submission;
            }
        }

        public PaymentDocumentDto AddPaymentDocument(PaymentDocumentDto document)
        {
            lock (_gate)
            {
                document.Key = string.IsNullOrWhiteSpace(document.Key) ? Guid.NewGuid().ToString("N") : document.Key;
                _documents.Add(document);

                // Mirror the split rows into history so /payments/history reflects real payments.
                foreach (var detail in document.PaymentDetailsList ?? [])
                {
                    _payments.Add(new PaymentDto
                    {
                        Id = $"PAY{++_paymentSequence:D5}",
                        CustomerNo = document.MemberNo,
                        VoteHeadCode = detail.VoteHead,
                        Amount = detail.Amount,
                        Status = "completed",
                        PaymentMethod = "mpesa",
                        MpesaReceiptNumber = document.DocumentNo,
                        MpesaTransactionId = document.DocumentNo,
                        PaymentDate = document.Date ?? DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow,
                        Description = $"Payment document {document.DocumentNo}",
                        Reference = document.DocumentNo
                    });
                }

                return document;
            }
        }

        public static IReadOnlyList<DimensionDto> Dimensions() =>
        [
            new() { Key = "DIM-DISTRICT-KIRIGITI", Code = "KIRIGITI", Name = "Kirigiti", DimensionCode = "DISTRICT" },
            new() { Key = "DIM-DISTRICT-KARURA", Code = "KARURA", Name = "Karura", DimensionCode = "DISTRICT" },
            new() { Key = "DIM-DISTRICT-BRIGADE", Code = "BRIGADE", Name = "Brigade", DimensionCode = "DISTRICT" },
            new() { Key = "DIM-DISTRICT-LCC", Code = "LCC", Name = "LCC", DimensionCode = "DISTRICT" },
            new() { Key = "DIM-GROUP-ADULTS", Code = "ADULTS", Name = "Adults", DimensionCode = "GROUPS" },
            new() { Key = "DIM-GROUP-YOUTH", Code = "YOUTH", Name = "Youth", DimensionCode = "GROUPS" },
            new() { Key = "DIM-GROUP-SUNDAYSCHOOL", Code = "SUNDAY SCHOOL", Name = "Sunday School", DimensionCode = "GROUPS" },
            new() { Key = "DIM-GROUP-CHOIR", Code = "CHOIR", Name = "Choir", DimensionCode = "GROUPS" }
        ];

        public static IReadOnlyList<VoteHeadDto> VoteHeads() =>
        [
            new() { Key = "VH-DISTRICT-REG", Code = "DIST REG", Name = "District Registration", Description = "District Registration" },
            new() { Key = "VH-LCC-REG", Code = "LCC REG", Name = "Church Registration", Description = "Church Registration" },
            new() { Key = "VH-OFFERING", Code = "OFFERING", Name = "Offering", Description = "Offering" },
            new() { Key = "VH-TITHE", Code = "TITHE", Name = "Tithe", Description = "Tithe" },
            new() { Key = "VH-FELLOWSHIP", Code = "FELLOWSHIP", Name = "Fellowship", Description = "Fellowship" },
            new() { Key = "VH-BUILDING", Code = "BUILDING FUND", Name = "Building Fund", Description = "Building Fund" }
        ];

        public static IReadOnlyList<ChurchEventDto> Events()
        {
            var today = DateTime.UtcNow.Date;
            return
            [
                new()
                {
                    Key = "EV-1", Title = "Sunday Service", Date = today.AddDays(2), Time = "09:00",
                    Location = "Main Sanctuary", Category = "Church",
                    Description = "Worship, word and communion."
                },
                new()
                {
                    Key = "EV-2", Title = "Youth Fellowship", Date = today.AddDays(4), Time = "16:00",
                    Location = "Church Hall", Category = "MyGroups",
                    Description = "Bible study and games for the youth."
                },
                new()
                {
                    Key = "EV-3", Title = "District Prayer Meeting", Date = today.AddDays(6), Time = "18:00",
                    Location = "Kirigiti", Category = "MyDistricts",
                    Description = "Monthly district prayer."
                }
            ];
        }

        public static IReadOnlyList<SermonDto> Sermons()
        {
            var today = DateTime.UtcNow.Date;
            return
            [
                new() { Key = "SR-1", Title = "Walking in Faith", Preacher = "Rev. Peter Kimani", Date = today.AddDays(-7), Duration = "42 min" },
                new() { Key = "SR-2", Title = "The Grace of Giving", Preacher = "Rev. Peter Kimani", Date = today.AddDays(-14), Duration = "38 min" }
            ];
        }

        private static string Digits(string? value) =>
            string.IsNullOrEmpty(value) ? string.Empty : new string(value.Where(char.IsDigit).ToArray());
    }
}
