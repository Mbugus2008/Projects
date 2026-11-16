using System.Globalization;
using System.Xml.Linq;
using KanisaApi.Contracts;
using KanisaApi.Infrastructure;

namespace KanisaApi.Services;

/// <summary>
/// Business Central implementation against the published page web services of the
/// "Kirigiti PCEA" company (<c>http://main.trimline.co.ke:20248/kanisaService/WS/Kirigiti PCEA</c>).
/// <para>
/// Pages and fields verified against the live WSDL (2026-11-07):
/// Customers (incl. <c>Relationship</c>, <c>Household_Primary_No</c>), Member_Groups,
/// Payments, Payment_Details, Vote_Heads, Dimensions, Events, Sermons.
/// </para>
/// </summary>
public sealed class SoapBusinessCentralGateway : IBusinessCentralGateway
{
    private const string CustomersPage = "Customers";
    private const string MemberGroupsPage = "Member_Groups";
    private const string PaymentsPage = "Payments";
    private const string PaymentDetailsPage = "Payment_Details";
    private const string VoteHeadsPage = "Vote_Heads";
    private const string DimensionsPage = "Dimensions";
    private const string EventsPage = "Events";
    private const string SermonsPage = "Sermons";

    /// <summary>Vote-head split costs one round-trip per payment, so cap it.</summary>
    private const int MaxDetailLookups = 20;

    private readonly NavSoapClient _soap;
    private readonly ILogger<SoapBusinessCentralGateway> _logger;

    public SoapBusinessCentralGateway(NavSoapClient soap, ILogger<SoapBusinessCentralGateway> logger)
    {
        _soap = soap;
        _logger = logger;
    }

    // ---------------------------------------------------------------- members

    public async Task<CustomerDto?> FindMemberByPhoneAsync(string lastNineDigits, CancellationToken ct)
    {
        var payload = await _soap.ReadMultipleAsync(CustomersPage, [("Phone_No", $"*{lastNineDigits}*")], 1, ct);
        var entity = NavSoapClient.Entities(payload, "Customers").FirstOrDefault();
        return entity is null ? null : await WithGroupsAsync(MapCustomer(entity), ct);
    }

    public async Task<CustomerDto?> GetMemberAsync(string memberNo, CancellationToken ct)
    {
        var entity = await ReadCustomerAsync(memberNo, ct);
        return entity is null ? null : await WithGroupsAsync(MapCustomer(entity), ct);
    }

    public async Task<CustomerDto> UpsertMemberAsync(CustomerDto member, CancellationToken ct)
    {
        var entity = BuildCustomer(member);

        if (!string.IsNullOrWhiteSpace(member.Key))
        {
            await _soap.UpdateAsync(CustomersPage, entity, ct);

            var refreshed = string.IsNullOrWhiteSpace(member.No) ? null : await GetMemberAsync(member.No!, ct);
            if (refreshed is not null)
            {
                return refreshed;
            }

            _logger.LogInformation("Updated member {Member} but could not re-read it", member.No);
            return member;
        }

        var payload = await _soap.CreateAsync(CustomersPage, entity, ct);
        var created = payload.Descendants().FirstOrDefault(e => e.Name.LocalName == "Customers");
        return created is null ? member : await WithGroupsAsync(MapCustomer(created), ct);
    }

    public async Task<IReadOnlyList<CustomerDto>> GetHouseholdMembersAsync(string primaryNo, CancellationToken ct)
    {
        var headEntity = await ReadCustomerAsync(primaryNo, ct);
        if (headEntity is null)
        {
            return Array.Empty<CustomerDto>();
        }

        var head = MapCustomer(headEntity);
        var anchor = head.Relationship == CustomerRole.Child && !string.IsNullOrWhiteSpace(head.HouseholdPrimaryNo)
            ? head.HouseholdPrimaryNo!
            : head.No ?? primaryNo;

        var payload = await _soap.ReadMultipleAsync(CustomersPage, [("Household_Primary_No", anchor)], 0, ct);
        var members = NavSoapClient.Entities(payload, "Customers")
            .Select(MapCustomer)
            .Where(m => !string.Equals(m.No, anchor, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Relationship)
            .ThenBy(m => m.Name)
            .ToList();

        foreach (var member in members)
        {
            await WithGroupsAsync(member, ct);
        }

        return members;
    }

    public async Task<IReadOnlyList<CustomerDto>> GetMembersAsync(string? districtCode, CancellationToken ct)
    {
        IEnumerable<(string Field, string Criteria)> filters = string.IsNullOrWhiteSpace(districtCode)
            ? []
            : [("Global_Dimension_1_Code", districtCode.Trim())];

        var payload = await _soap.ReadMultipleAsync(CustomersPage, filters, 0, ct);
        return NavSoapClient.Entities(payload, "Customers")
            .Select(MapCustomer)
            .Where(m => !string.IsNullOrWhiteSpace(m.No))
            .ToList();
    }

    public async Task<MemberStatsDto> GetMemberStatsAsync(CancellationToken ct)
    {
        var members = await GetMembersAsync(null, ct);
        return MemberStatsCalculator.Build(members);
    }

    // -------------------------------------------------------------- catalogue

    public async Task<IReadOnlyList<DimensionDto>> GetDimensionsAsync(CancellationToken ct)
    {
        var payload = await _soap.ReadMultipleAsync(DimensionsPage, [], 0, ct);

        return NavSoapClient.Entities(payload, "Dimensions")
            .Select(e => new DimensionDto
            {
                Key = Value(e, "Key") ?? string.Empty,
                Code = Value(e, "Code") ?? string.Empty,
                Name = Value(e, "Name") ?? string.Empty,
                DimensionCode = Value(e, "Dimension_Code") ?? string.Empty
            })
            .Where(d => d.Code.Length > 0 && d.DimensionCode.Length > 0)
            .ToList();
    }

    public async Task<IReadOnlyList<VoteHeadDto>> GetVoteHeadsAsync(CancellationToken ct)
    {
        var payload = await _soap.ReadMultipleAsync(VoteHeadsPage, [], 0, ct);

        return NavSoapClient.Entities(payload, "Vote_Heads")
            .Select(e => new VoteHeadDto
            {
                Key = Value(e, "Key"),
                Code = Value(e, "Code"),
                Name = Value(e, "Name"),
                Description = Value(e, "Description"),
                IsActive = bool.TryParse(Value(e, "isActive"), out var active) && active,
                DefaultAmount = ParseDecimal(Value(e, "defaultAmount")) ?? 0m
            })
            .ToList();
    }

    public async Task<IReadOnlyList<ChurchEventDto>> GetEventsAsync(CancellationToken ct)
    {
        var payload = await _soap.ReadMultipleAsync(EventsPage, [], 0, ct);

        return NavSoapClient.Entities(payload, "Events")
            .Select(e => new ChurchEventDto
            {
                Key = Value(e, "Key"),
                Title = Value(e, "Title"),
                Date = ParseNavDate(Value(e, "Date")),
                Location = NullIfEmpty(Value(e, "Location")),
                Category = "Church"
            })
            .OrderBy(e => e.Date)
            .ToList();
    }

    public async Task<IReadOnlyList<SermonDto>> GetSermonsAsync(CancellationToken ct)
    {
        var payload = await _soap.ReadMultipleAsync(SermonsPage, [], 0, ct);

        return NavSoapClient.Entities(payload, "Sermons")
            .Select(e => new SermonDto
            {
                Key = Value(e, "Key"),
                Title = Value(e, "Title"),
                Preacher = Value(e, "Preacher"),
                Date = ParseNavDate(Value(e, "Date")),
                Duration = Value(e, "Duration"),
                ThumbnailUrl = NullIfEmpty(Value(e, "ThumbNailurl"))
            })
            .OrderByDescending(s => s.Date)
            .ToList();
    }

    // --------------------------------------------------------------- payments

    public async Task<IReadOnlyList<PaymentDto>> GetPaymentHistoryAsync(
        string customerNo,
        int limit,
        int offset,
        CancellationToken ct)
    {
        var memberNo = await ResolveMemberNoAsync(customerNo, ct);

        var payload = await _soap.ReadMultipleAsync(PaymentsPage, [("Member_No", memberNo)], 0, ct);
        var payments = NavSoapClient.Entities(payload, "Payments")
            .Select(MapPayment)
            .OrderByDescending(p => p.PaymentDate)
            .Skip(offset)
            .Take(limit)
            .ToList();

        await Task.WhenAll(payments.Take(MaxDetailLookups).Select(p => LoadDetailsAsync(p, ct)));
        return payments;
    }

    public async Task<PaymentDto> SubmitPaymentAsync(PaymentDto submission, CancellationToken ct)
    {
        var documentNo = string.IsNullOrWhiteSpace(submission.Reference)
            ? $"KNS{DateTime.UtcNow:yyyyMMddHHmmss}"
            : submission.Reference!;

        var paidAt = submission.PaymentDate ?? DateTime.UtcNow;
        var amount = submission.Amount ?? 0m;

        await _soap.CreateAsync(
            PaymentsPage,
            BuildPayment(documentNo, submission.CustomerNo ?? string.Empty, paidAt, amount),
            ct);

        if (!string.IsNullOrWhiteSpace(submission.VoteHeadCode) && amount > 0)
        {
            await _soap.CreateAsync(
                PaymentDetailsPage,
                BuildPaymentDetail(documentNo, submission.VoteHeadCode!, amount),
                ct);
        }

        submission.Id = documentNo;
        submission.Reference ??= documentNo;
        submission.Status = string.IsNullOrWhiteSpace(submission.Status) ? "completed" : submission.Status;
        submission.PaymentDate = paidAt;
        submission.CreatedAt = DateTime.UtcNow;

        return submission;
    }

    public async Task<PaymentDocumentDto> AddPaymentDocumentAsync(PaymentDocumentDto document, CancellationToken ct)
    {
        var documentNo = document.DocumentNo!;
        var paidAt = document.Date ?? DateTime.UtcNow;

        // BC rejects duplicate keys, so only create the header when it is missing.
        if (await TryReadPaymentAsync(documentNo, ct) is null)
        {
            await _soap.CreateAsync(
                PaymentsPage,
                BuildPayment(documentNo, document.MemberNo!, paidAt, document.Amount),
                ct);
        }
        else
        {
            _logger.LogInformation("Payment {DocumentNo} already exists in BC; adding detail rows only", documentNo);
        }

        foreach (var detail in document.PaymentDetailsList ?? [])
        {
            await _soap.CreateAsync(
                PaymentDetailsPage,
                BuildPaymentDetail(documentNo, detail.VoteHead ?? string.Empty, detail.Amount),
                ct);
        }

        return document;
    }

    // ---------------------------------------------------------------- helpers

    private async Task<XElement?> ReadCustomerAsync(string memberNo, CancellationToken ct)
    {
        try
        {
            var payload = await _soap.ReadAsync(CustomersPage, "No", memberNo, ct);
            return payload?.Elements().FirstOrDefault(e => e.Name.LocalName == "Customers");
        }
        catch (NavSoapException ex) when (IsNotFound(ex))
        {
            return null;
        }
    }

    private async Task<XElement?> TryReadPaymentAsync(string documentNo, CancellationToken ct)
    {
        try
        {
            var payload = await _soap.ReadAsync(PaymentsPage, "Document_No", documentNo, ct);
            return payload?.Elements().FirstOrDefault(e => e.Name.LocalName == "Payments");
        }
        catch (NavSoapException ex) when (IsNotFound(ex))
        {
            return null;
        }
    }

    private static bool IsNotFound(NavSoapException ex) =>
        ex.Message.Contains("fault", StringComparison.OrdinalIgnoreCase);

    /// <summary>Accepts either a member number or a phone number.</summary>
    private async Task<string> ResolveMemberNoAsync(string customerNo, CancellationToken ct)
    {
        var digits = new string(customerNo.Where(char.IsDigit).ToArray());
        if (digits.Length < 9)
        {
            return customerNo;
        }

        var byPhone = await FindMemberByPhoneAsync(digits[^9..], ct);
        return byPhone?.No ?? customerNo;
    }

    private async Task<CustomerDto> WithGroupsAsync(CustomerDto member, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(member.No))
        {
            return member;
        }

        try
        {
            var payload = await _soap.ReadMultipleAsync(MemberGroupsPage, [("Customer", member.No!)], 0, ct);
            member.MembersGroups = NavSoapClient.Entities(payload, "Member_Groups")
                .Select(g => new MemberGroupDto
                {
                    Customer = Value(g, "Customer"),
                    GroupCode = Value(g, "Global_Dimension_2_Code")
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load groups for member {Member}", member.No);
        }

        return member;
    }

    private async Task LoadDetailsAsync(PaymentDto payment, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payment.Id))
        {
            return;
        }

        try
        {
            var payload = await _soap.ReadMultipleAsync(PaymentDetailsPage, [("Document_No", payment.Id!)], 0, ct);
            var voteHeads = NavSoapClient.Entities(payload, "Payment_Details")
                .Select(r => Value(r, "Vote_Head"))
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();

            if (voteHeads.Count == 0)
            {
                return;
            }

            payment.VoteHeadCode = voteHeads[0];
            payment.VoteHeadName = voteHeads[0];
            payment.Description ??= string.Join(", ", voteHeads);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load payment details for {DocumentNo}", payment.Id);
        }
    }

    private static CustomerDto MapCustomer(XElement entity) => new()
    {
        Key = Value(entity, "Key"),
        No = Value(entity, "No"),
        Name = Trimmed(Value(entity, "Name")),
        PhoneNo = NullIfEmpty(Value(entity, "Phone_No")),
        DistrictCode = NullIfEmpty(Value(entity, "Global_Dimension_1_Code")),
        GroupCode = NullIfEmpty(Value(entity, "Global_Dimension_2_Code")),
        Email = NullIfEmpty(Value(entity, "E_Mail")),
        BalanceLcy = ParseDecimal(Value(entity, "Balance_LCY")),
        Occupation = NullIfEmpty(Value(entity, "Occupation")),
        DateOfBirth = ParseNavDate(Value(entity, "Date_of_Birth")),
        BaptismDate = ParseNavDate(Value(entity, "Baptism_Date")),
        BaptisedBy = NullIfEmpty(Value(entity, "Baptised_by")),
        Confirmed = bool.TryParse(Value(entity, "Confirmed"), out var confirmed) ? confirmed : null,
        OtherInformation = NullIfEmpty(Value(entity, "Other_Information")),
        Gender = MapGender(Value(entity, "Gender")),
        ConfirmationDate = ParseNavDate(Value(entity, "Confirmation_Date")),
        Relationship = MapRelationship(Value(entity, "Relationship")),
        HouseholdPrimaryNo = NullIfEmpty(Value(entity, "Household_Primary_No"))
    };

    private static PaymentDto MapPayment(XElement entity)
    {
        var paidAt = Combine(ParseNavDate(Value(entity, "Date")), ParseNavTime(Value(entity, "Time")));
        var documentNo = Value(entity, "Document_No");

        return new PaymentDto
        {
            Id = documentNo,
            CustomerNo = Value(entity, "Member_No"),
            Amount = ParseDecimal(Value(entity, "Amount")),
            Status = "completed",
            Reference = documentNo,
            PaymentDate = paidAt,
            CreatedAt = paidAt,
            Description = NullIfEmpty(Value(entity, "Details"))
        };
    }

    private static XElement BuildCustomer(CustomerDto customer)
    {
        XNamespace ns = NavSoapClient.NamespaceFor(CustomersPage);
        var element = new XElement(ns + "Customers");

        AddIfPresent(element, ns, "Key", customer.Key);
        AddIfPresent(element, ns, "No", customer.No);
        AddIfPresent(element, ns, "Name", customer.Name);
        AddIfPresent(element, ns, "Phone_No", customer.PhoneNo);
        AddIfPresent(element, ns, "Global_Dimension_1_Code", customer.DistrictCode);
        AddIfPresent(element, ns, "Global_Dimension_2_Code", customer.GroupCode);
        AddIfPresent(element, ns, "E_Mail", customer.Email);
        AddIfPresent(element, ns, "Occupation", customer.Occupation);
        AddIfPresent(element, ns, "Baptised_by", customer.BaptisedBy);
        AddIfPresent(element, ns, "Other_Information", customer.OtherInformation);
        AddIfPresent(element, ns, "Household_Primary_No", customer.HouseholdPrimaryNo);

        if (customer.Confirmed is { } confirmed)
        {
            element.Add(new XElement(ns + "Confirmed", confirmed ? "true" : "false"));
        }

        if (customer.DateOfBirth is { } dob)
        {
            element.Add(new XElement(ns + "Date_of_Birth", dob.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        if (customer.BaptismDate is { } baptism)
        {
            element.Add(new XElement(ns + "Baptism_Date", baptism.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        if (customer.ConfirmationDate is { } confirmation)
        {
            element.Add(new XElement(ns + "Confirmation_Date", confirmation.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        if (customer.Gender is { } gender)
        {
            element.Add(new XElement(ns + "Gender", GenderToNav(gender)));
        }

        if (customer.Relationship is { } relationship)
        {
            element.Add(new XElement(ns + "Relationship", RelationshipToNav(relationship)));
        }

        return element;
    }

    private static XElement BuildPayment(string documentNo, string memberNo, DateTime date, decimal amount)
    {
        XNamespace ns = NavSoapClient.NamespaceFor(PaymentsPage);
        return new XElement(ns + "Payments",
            new XElement(ns + "Document_No", documentNo),
            new XElement(ns + "Member_No", memberNo),
            new XElement(ns + "Date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(ns + "Time", date.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            new XElement(ns + "Amount", amount.ToString(CultureInfo.InvariantCulture)));
    }

    private static XElement BuildPaymentDetail(string documentNo, string voteHead, decimal amount)
    {
        XNamespace ns = NavSoapClient.NamespaceFor(PaymentDetailsPage);
        return new XElement(ns + "Payment_Details",
            new XElement(ns + "Document_No", documentNo),
            new XElement(ns + "Vote_Head", voteHead),
            new XElement(ns + "Amount", amount.ToString(CultureInfo.InvariantCulture)));
    }

    private static void AddIfPresent(XElement parent, XNamespace ns, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parent.Add(new XElement(ns + name, value));
        }
    }

    private static string? Value(XElement element, string name) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Trimmed(string? value) => NullIfEmpty(value);

    private static decimal? ParseDecimal(string? value) =>
        decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    /// <summary>NAV returns <c>0001-01-01</c> for empty dates — treat those as null.</summary>
    private static DateTime? ParseNavDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ||
            parsed.Year < 1900)
        {
            return null;
        }

        return DateTime.SpecifyKind(parsed.Date, DateTimeKind.Utc);
    }

    private static TimeSpan? ParseNavTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var parsed) ||
            parsed == TimeSpan.Zero)
        {
            return null;
        }

        return parsed;
    }

    private static DateTime? Combine(DateTime? date, TimeSpan? time)
    {
        if (date is null)
        {
            return null;
        }

        return DateTime.SpecifyKind(date.Value.Date + (time ?? TimeSpan.Zero), DateTimeKind.Utc);
    }

    private static Gender? MapGender(string? value) => value switch
    {
        "Male" => Gender.Male,
        "Female" => Gender.Female,
        _ => null
    };

    private static string GenderToNav(Gender gender) => gender switch
    {
        Gender.Male => "Male",
        Gender.Female => "Female",
        _ => "_blank_"
    };

    private static CustomerRole? MapRelationship(string? value) => value switch
    {
        "primary" => CustomerRole.Primary,
        "spouse" => CustomerRole.Spouse,
        "child" => CustomerRole.Child,
        _ => null
    };

    private static string RelationshipToNav(CustomerRole role) => role switch
    {
        CustomerRole.Spouse => "spouse",
        CustomerRole.Child => "child",
        _ => "primary"
    };
}
