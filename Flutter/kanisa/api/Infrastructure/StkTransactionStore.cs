using System.Text.Json;
using KanisaApi.Configuration;
using Microsoft.Extensions.Options;

namespace KanisaApi.Infrastructure;

/// <summary>State the app polls in /api/stkstatus after an STK push.</summary>
public sealed class StkTransaction
{
    public required string CheckoutRequestId { get; init; }
    public string? MerchantRequestId { get; init; }
    public decimal Amount { get; init; }
    public string PhoneNumber { get; init; } = string.Empty;
    public string? Reference { get; init; }
    public string? Description { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    public string Status { get; set; } = "Pending";
    public string? MpesaReceiptNumber { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>Amount Safaricom reported in the callback (may differ from the request).</summary>
    public decimal? ConfirmedAmount { get; set; }

    public string? ResultDescription { get; set; }
}

public interface IStkTransactionStore
{
    void Add(StkTransaction transaction);

    /// <summary>Returns the transaction (in Stub mode it self-settles after the configured delay).</summary>
    StkTransaction? Get(string checkoutRequestId);

    /// <summary>Applies an M-Pesa callback result. Returns false when the id is unknown.</summary>
    bool Complete(
        string checkoutRequestId,
        string resultCode,
        string resultDescription,
        string? receipt,
        decimal? amount,
        DateTime? paidAt,
        string? phoneNumber);
}

/// <summary>
/// JSON-file backed store. The transaction has to survive the gap between the push, the
/// Safaricom callback and the app's polling — with the previous in-memory store an IIS
/// app-pool recycle lost paid transactions and /api/stkstatus answered "Pending" forever.
/// <para>
/// File: <c>&lt;contentroot&gt;/App_Data/stk-transactions.json</c>. The app pool identity needs
/// write access to that folder (the deploy script grants it with icacls).
/// </para>
/// </summary>
public sealed class FileStkTransactionStore : IStkTransactionStore
{
    private const int RetentionDays = 7;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private readonly Dictionary<string, StkTransaction> _transactions = new(StringComparer.Ordinal);
    private readonly string _filePath;
    private readonly TimeSpan _stubSettlement;
    private readonly bool _isStub;
    private readonly ILogger<FileStkTransactionStore> _logger;

    public FileStkTransactionStore(
        IWebHostEnvironment environment,
        IOptions<MpesaOptions> options,
        ILogger<FileStkTransactionStore> logger)
    {
        _logger = logger;

        var settings = options.Value;
        _isStub = !string.Equals(settings.Mode, "Daraja", StringComparison.OrdinalIgnoreCase);
        var seconds = settings.StubSettlementSeconds;
        _stubSettlement = TimeSpan.FromSeconds(seconds <= 0 ? 5 : seconds);

        var folder = Path.Combine(environment.ContentRootPath, "App_Data");
        _filePath = Path.Combine(folder, "stk-transactions.json");

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not create {Folder}; STK transactions will not survive a recycle", folder);
        }

        Load();
    }

    public void Add(StkTransaction transaction)
    {
        lock (_gate)
        {
            _transactions[transaction.CheckoutRequestId] = transaction;
            Save();
        }
    }

    public StkTransaction? Get(string checkoutRequestId)
    {
        lock (_gate)
        {
            if (!_transactions.TryGetValue(checkoutRequestId, out var transaction))
            {
                return null;
            }

            // Stub mode has no Safaricom callback, so settle locally after a short delay.
            // In Daraja mode only the real callback may complete a transaction — settling here
            // would mark unpaid transactions as successful.
            if (_isStub &&
                transaction.Status == "Pending" &&
                DateTime.UtcNow - transaction.CreatedAt >= _stubSettlement)
            {
                transaction.Status = "Success";
                transaction.MpesaReceiptNumber ??= $"STUB{transaction.CreatedAt:MMddHHmmss}";
                transaction.PaidAt ??= transaction.CreatedAt.Add(_stubSettlement);
                Save();
            }

            return transaction;
        }
    }

    public bool Complete(
        string checkoutRequestId,
        string resultCode,
        string resultDescription,
        string? receipt,
        decimal? amount,
        DateTime? paidAt,
        string? phoneNumber)
    {
        lock (_gate)
        {
            if (!_transactions.TryGetValue(checkoutRequestId, out var transaction))
            {
                return false;
            }

            // Daraja: 0 = success, 1032/1037 = cancelled by the user, anything else = failure.
            transaction.Status = resultCode switch
            {
                "0" => "Success",
                "1032" or "1037" => "Cancelled",
                _ => "Failed"
            };

            transaction.MpesaReceiptNumber = receipt ?? transaction.MpesaReceiptNumber;
            transaction.PaidAt = paidAt ?? transaction.PaidAt;
            transaction.ConfirmedAmount = amount is > 0 ? amount : transaction.ConfirmedAmount;
            transaction.ResultDescription = resultDescription;

            _ = phoneNumber; // already on the transaction from the push
            Save();
            return true;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var items = JsonSerializer.Deserialize<List<StkTransaction>>(File.ReadAllText(_filePath), JsonOptions);
            if (items is null)
            {
                return;
            }

            var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
            foreach (var item in items.Where(i => i.CreatedAt >= cutoff && !string.IsNullOrWhiteSpace(i.CheckoutRequestId)))
            {
                _transactions[item.CheckoutRequestId] = item;
            }

            _logger.LogInformation("Loaded {Count} STK transaction(s) from {Path} (stub={IsStub})",
                _transactions.Count, _filePath, _isStub);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read {Path}; starting with an empty STK store", _filePath);
        }
    }

    private void Save()
    {
        try
        {
            var snapshot = _transactions.Values.OrderByDescending(t => t.CreatedAt).ToList();
            File.WriteAllText(_filePath, JsonSerializer.Serialize(snapshot, JsonOptions));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not persist STK transactions to {Path}", _filePath);
        }
    }
}
