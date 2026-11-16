using System.Text.Json.Serialization;

namespace KanisaApi.Contracts;

/// <summary>
/// Mirrors <c>lib/models/account_model.dart</c>. Property names are the exact JSON keys the
/// app reads, so the casing must not change.
/// </summary>
public sealed class CustomerDto
{
    [JsonPropertyName("Key")]
    public string? Key { get; set; }

    [JsonPropertyName("No")]
    public string? No { get; set; }

    [JsonPropertyName("Name")]
    public string? Name { get; set; }

    [JsonPropertyName("Phone_No")]
    public string? PhoneNo { get; set; }

    [JsonPropertyName("Global_Dimension_1_Code")]
    public string? DistrictCode { get; set; }

    [JsonPropertyName("Global_Dimension_2_Code")]
    public string? GroupCode { get; set; }

    [JsonPropertyName("E_Mail")]
    public string? Email { get; set; }

    [JsonPropertyName("Balance_LCY")]
    public decimal? BalanceLcy { get; set; }

    [JsonPropertyName("Occupation")]
    public string? Occupation { get; set; }

    [JsonPropertyName("Date_of_Birth")]
    public DateTime? DateOfBirth { get; set; }

    [JsonPropertyName("Baptism_Date")]
    public DateTime? BaptismDate { get; set; }

    [JsonPropertyName("Baptised_by")]
    public string? BaptisedBy { get; set; }

    [JsonPropertyName("Confirmed")]
    public bool? Confirmed { get; set; }

    [JsonPropertyName("Other_Information")]
    public string? OtherInformation { get; set; }

    /// <summary>Serialised as an integer: the app indexes its <c>gender</c> enum by number.</summary>
    [JsonPropertyName("Gender")]
    public Gender? Gender { get; set; }

    [JsonPropertyName("MembersGroups")]
    public List<MemberGroupDto>? MembersGroups { get; set; }

    [JsonPropertyName("Confirmation_Date")]
    public DateTime? ConfirmationDate { get; set; }

    /// <summary>Serialised as an integer: the app indexes <c>customerRole</c> by number.</summary>
    [JsonPropertyName("Relationship")]
    public CustomerRole? Relationship { get; set; }

    /// <summary>Member number of the household head. New field the app already sends/expects.</summary>
    [JsonPropertyName("Household_Primary_No")]
    public string? HouseholdPrimaryNo { get; set; }
}

/// <summary>Mirrors the app's <c>MemberGroups</c> model.</summary>
public sealed class MemberGroupDto
{
    [JsonPropertyName("Customer")]
    public string? Customer { get; set; }

    [JsonPropertyName("Global_Dimension_2_Code")]
    public string? GroupCode { get; set; }

    [JsonPropertyName("Group_Codes")]
    public List<string>? GroupCodes { get; set; }
}

/// <summary>Order must match the app's <c>gender</c> enum: _blank_, Male, Female.</summary>
public enum Gender
{
    Blank = 0,
    Male = 1,
    Female = 2
}

/// <summary>Order must match the app's <c>customerRole</c> enum: primary, spouse, child.</summary>
public enum CustomerRole
{
    Primary = 0,
    Spouse = 1,
    Child = 2
}
