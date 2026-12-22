namespace Matatu_Dashboard.Models;

/// <summary>
/// Read-only mirror of the embakasi NAV Role Center ("Tr RC" / Embakasi Shuttle): the cue values
/// of page 50050 (Services Activities), 50051 (Sacco Activities) and 50076 (Parcel Activities).
/// Read from the RoleCenterCues / ParcelCues page web services plus the latest SMS balance.
/// </summary>
public sealed class EmbakasiRoleCenterViewModel
{
    public DateTime RetrievedAt { get; set; } = DateTime.Now;
    public string? ErrorMessage { get; set; }
    public string ServiceUrl { get; set; } = string.Empty;
    /// <summary>BC web client root for deep links, e.g. ?page=50109 (New Payment/Receipt). Empty hides the buttons.</summary>
    public string WebClientUrl { get; set; } = string.Empty;

    // ---- Sacco ---------------------------------------------------------
    public int Members { get; set; }
    public decimal MemberDeposits { get; set; }
    public decimal ShareCapital { get; set; }
    public decimal LoanPortfolio { get; set; }
    public int DisbursedLoans { get; set; }

    // ---- Services / vehicles -------------------------------------------
    public int Vehicles { get; set; }
    public int Investors { get; set; }
    public int Crew { get; set; }
    public int Staff { get; set; }
    public decimal UnallocatedCrewBonus { get; set; }

    // ---- Balances ------------------------------------------------------
    public int SmsBalance { get; set; }
    public decimal CashAtHand { get; set; }
    public decimal PayBillSacco { get; set; }
    public decimal PayBillServices { get; set; }
    public decimal PayBillServicesUnposted { get; set; }

    // ---- Payments ------------------------------------------------------
    public decimal PendingPayments { get; set; }
    public decimal PostedPayments { get; set; }
    public decimal PostedReceipts { get; set; }

    // ---- Parcel (today only - same Date filter as the role center part) -
    public int ParcelPending { get; set; }
    public int ParcelInTransit { get; set; }
    public int ParcelWaitingCollection { get; set; }
    public int ParcelCollected { get; set; }
    public int ParcelUnpaid { get; set; }
    public int ParcelUncollectedPaid { get; set; }
}
