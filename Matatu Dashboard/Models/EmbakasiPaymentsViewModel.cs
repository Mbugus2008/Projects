namespace Matatu_Dashboard.Models;

/// <summary>One row of the unposted payments / receipts list (BC page 50109 "New Bank PaymentsN").</summary>
public sealed class EmbakasiPaymentRowViewModel
{
    public string DocumentNo { get; set; } = string.Empty;
    public string PostingType { get; set; } = string.Empty;
    public DateTime PostingDate { get; set; }
    public decimal Amount { get; set; }
    public string AccountType { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string PostingDescription { get; set; } = string.Empty;
    public string ExternalDocumentNo { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedOn { get; set; }
    public bool Posted { get; set; }
}

public sealed class EmbakasiPaymentsListViewModel
{
    public string UserName { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public List<EmbakasiPaymentRowViewModel> Rows { get; set; } = new();
    public EmbakasiLookups Lookups { get; set; } = new();
    public decimal TotalAmount => Rows.Sum(row => row.Amount);
}

public sealed class EmbakasiPaymentLineViewModel
{
    public int LineNo { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public string AccountType { get; set; } = string.Empty;
    public string MemberNo { get; set; } = string.Empty;
    public string MemberName { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string PostingDescription { get; set; } = string.Empty;
    public string ChequeNo { get; set; } = string.Empty;
    public string VehicleCode { get; set; } = string.Empty;
    public string TransactionType { get; set; } = string.Empty;
    public string LoanNo { get; set; } = string.Empty;
}

/// <summary>The Bank Transactions card (BC page 50111) - header fields plus the payment/receipt lines.</summary>
public sealed class EmbakasiPaymentCardViewModel
{
    public bool IsNew { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }

    public string DocumentNo { get; set; } = string.Empty;
    public string PostingType { get; set; } = "Payments";
    public string PostingTo { get; set; } = string.Empty;
    public string AccountType { get; set; } = "G/L Account";
    public string MemberNo { get; set; } = string.Empty;
    public string MemberName { get; set; } = string.Empty;
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime PostingDate { get; set; } = DateTime.Today;
    public string PostingDescription { get; set; } = string.Empty;
    public string ExternalDocumentNo { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public string GlobalDimension1 { get; set; } = string.Empty;
    public string GlobalDimension2 { get; set; } = string.Empty;
    public string VehicleCode { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime? CreatedOn { get; set; }
    public DateTime? PostedOn { get; set; }
    public bool Posted { get; set; }
    public decimal TotalPayments { get; set; }
    public List<EmbakasiPaymentLineViewModel> Lines { get; set; } = new();
    public EmbakasiLookups Lookups { get; set; } = new();

    /// <summary>The line Document Type that belongs to this header: Payment or Receipt.</summary>
    public string LineDocumentType => string.Equals(PostingType, "Receipts", StringComparison.OrdinalIgnoreCase) ? "Receipt" : "Payment";

    public IReadOnlyList<EmbakasiPaymentLineViewModel> MatchingLines =>
        Lines.Where(line => string.Equals(line.DocumentType, LineDocumentType, StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <summary>Posted-in form of the payment card (header).</summary>
public sealed class EmbakasiPaymentForm
{
    public string? DocumentNo { get; set; }
    public string? PostingType { get; set; }
    public string? PostingTo { get; set; }
    public string? AccountType { get; set; }
    public string? MemberNo { get; set; }
    public string? AccountNo { get; set; }
    public decimal Amount { get; set; }
    public DateTime PostingDate { get; set; }
    public string? PostingDescription { get; set; }
    public string? ExternalDocumentNo { get; set; }
    public string? PaymentMethod { get; set; }
    public string? GlobalDimension1 { get; set; }
    public string? GlobalDimension2 { get; set; }
    public string? VehicleCode { get; set; }
    /// <summary>Detail lines entered in the New Payment/Receipt popup - created right after the header.</summary>
    public List<EmbakasiPaymentLineForm> Details { get; set; } = new();
}

/// <summary>Posted-in form for adding a payment/receipt line.</summary>
public sealed class EmbakasiPaymentLineForm
{
    public string? DocumentNo { get; set; }
    public string? DocumentType { get; set; }
    public string? AccountType { get; set; }
    public string? MemberNo { get; set; }
    public string? AccountNo { get; set; }
    public decimal Amount { get; set; }
    public string? PostingDescription { get; set; }
    public string? ChequeNo { get; set; }
    public string? VehicleCode { get; set; }
    public string? TransactionType { get; set; }
    public string? Dim1 { get; set; }
    public string? LoanNo { get; set; }
}

public sealed class EmbakasiLoginViewModel
{
    public string? ReturnUrl { get; set; }
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? ErrorMessage { get; set; }
}

/// <summary>One entry in an autocomplete lookup list (the code that gets typed + the descriptive label).</summary>
public sealed class EmbakasiLookupItem
{
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Extra { get; set; } = string.Empty;
}

/// <summary>Master-data lists for the payment/receipt autocomplete inputs (loaded from the BC lookup pages).</summary>
public sealed class EmbakasiLookups
{
    public List<EmbakasiLookupItem> GlAccounts { get; set; } = new();
    public List<EmbakasiLookupItem> Customers { get; set; } = new();
    public List<EmbakasiLookupItem> Vendors { get; set; } = new();
    public List<EmbakasiLookupItem> BankAccounts { get; set; } = new();
    public List<EmbakasiLookupItem> PaymentMethods { get; set; } = new();
    public List<EmbakasiLookupItem> Members { get; set; } = new();
    public List<EmbakasiLookupItem> Loans { get; set; } = new();
    public List<EmbakasiLookupItem> Vehicles { get; set; } = new();
    public List<EmbakasiLookupItem> Transtypes { get; set; } = new();
}
