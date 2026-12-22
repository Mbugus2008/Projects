using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Matatu_Dashboard.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Matatu_Dashboard.Services;

/// <summary>
/// Reads the Embakasi Shuttle NAV instance (EmbaShuttleService on main.trimline.co.ke, ODataV4
/// over HTTPS on 1168) for the Embakasi dashboard.
///
/// Separate options section ("Embakasi"), cache keys and HTTP client from the CityServices and
/// KMOS services. Everything is computed in memory: the NAV OData endpoint supports $filter,
/// $orderby and $count but not aggregation, so the period window is pushed into $filter and the
/// grouping happens here.
/// </summary>
public sealed class EmbakasiDashboardService
{
    /// <summary>Series colours, shared by the donut and the pulse chart (sampled from the logo).</summary>
    private static readonly string[] Palette =
    {
        "#1070F0", "#E11D2C", "#0B4E86", "#22B8D9", "#F0A020", "#7A5AF8", "#0F8B8D", "#909090"
    };

    private static readonly Dictionary<string, string> KnownTypeLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SERVICE"] = "Service Fee",
        ["SHARES"] = "Savings",
        ["BONUS"] = "Bonus",
        ["PARKING"] = "Parking",
        ["CREWSAVING"] = "Crew Savings"
    };

    private readonly EmbakasiOptions _options;
    private readonly BusinessCentralDashboardOptions _credentials;
    private readonly IMemoryCache _cache;
    private readonly ILogger<EmbakasiDashboardService> _logger;

    public EmbakasiDashboardService(
        IOptions<EmbakasiOptions> options,
        IOptions<BusinessCentralDashboardOptions> credentials,
        IMemoryCache cache,
        ILogger<EmbakasiDashboardService> logger)
    {
        _options = options.Value;
        _credentials = credentials.Value;
        _cache = cache;
        _logger = logger;
    }

    public async Task<EmbakasiDashboardViewModel> GetDashboardAsync(string? range, DateTime? from, DateTime? to, string? vehicles, CancellationToken cancellationToken = default)
    {
        var plates = ParseVehicles(vehicles);
        var selectedRange = from.HasValue
            ? $"custom:{from.Value:yyyyMMdd}-{(to ?? from).Value:yyyyMMdd}"
            : NormalizeRange(range);
        var cacheKey = $"embakasi:{selectedRange}:{string.Join(",", plates)}";

        if (_options.CacheSeconds > 0 && _cache.TryGetValue<EmbakasiDashboardViewModel>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var model = await BuildAsync(selectedRange, from, to, plates, cancellationToken);

        if (_options.CacheSeconds > 0 && string.IsNullOrWhiteSpace(model.ErrorMessage))
        {
            _cache.Set(cacheKey, model, TimeSpan.FromSeconds(_options.CacheSeconds));
        }

        return model;
    }

    /// <summary>
    /// Read-only mirror of the NAV Role Center: the cue table behind page 50050 (Services),
    /// 50051 (Sacco) and 50076 (Parcel Activities) plus the latest SMS balance row.
    /// </summary>
    public async Task<EmbakasiRoleCenterViewModel> GetRoleCenterAsync(CancellationToken cancellationToken = default)
    {
        const string cacheKey = "embakasi:rolecenter";

        if (_options.CacheSeconds > 0 && _cache.TryGetValue<EmbakasiRoleCenterViewModel>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var model = await BuildRoleCenterAsync(cancellationToken);

        if (_options.CacheSeconds > 0 && string.IsNullOrWhiteSpace(model.ErrorMessage))
        {
            _cache.Set(cacheKey, model, TimeSpan.FromSeconds(_options.CacheSeconds));
        }

        return model;
    }

    private async Task<EmbakasiRoleCenterViewModel> BuildRoleCenterAsync(CancellationToken cancellationToken)
    {
        var model = new EmbakasiRoleCenterViewModel
        {
            RetrievedAt = DateTime.Now,
            ServiceUrl = _options.BaseUrl,
            WebClientUrl = _options.WebClientUrl
        };

        try
        {
            using var handler = CreateHandler();
            using var httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)) };

            var truncation = new TruncationFlag();

            var cuesTask = LoadAsync(
                httpClient,
                "RoleCenterCues",
                null,
                "Members,Member_Deposits,Share_Capital,Loan_Portfolio,Total_Loans,Vehicles,Investor,Crew,Staff," +
                "Unallocated_Crew_Bonus,Cash_at_hand,PayBill_Sacco,PayBill_Services,PayBill_Services_Unposted," +
                "Pending_Payments,Posted_Payments,Posted_Receipts",
                10,
                truncation,
                cancellationToken);

            var parcelTask = LoadSafeAsync(
                httpClient,
                "ParcelCues",
                null,
                "Pending,InTransit,Waiting_Collection,Collected,Upaid_Parcels,Uncollected_paid_Parcels",
                10,
                cancellationToken);

            // same rule as the SmsBalance() function on table 50050: newest entry with Sent To Server = Yes
            var smsTask = LoadSafeAsync(
                httpClient,
                "Sms",
                "Sent_To_Server eq 'Yes'",
                "Entry_No,Bulk_SMS_Balance",
                _options.MaxMasterRows,
                cancellationToken);

            await Task.WhenAll(cuesTask, parcelTask, smsTask);

            var cues = await cuesTask;
            if (cues.Count > 0)
            {
                var cue = cues[0];
                model.Members = Int(cue, "Members");
                model.MemberDeposits = Dec(cue, "Member_Deposits");
                model.ShareCapital = Dec(cue, "Share_Capital");
                model.LoanPortfolio = Dec(cue, "Loan_Portfolio");
                model.DisbursedLoans = Int(cue, "Total_Loans");
                model.Vehicles = Int(cue, "Vehicles");
                model.Investors = Int(cue, "Investor");
                model.Crew = Int(cue, "Crew");
                model.Staff = Int(cue, "Staff");
                model.UnallocatedCrewBonus = Dec(cue, "Unallocated_Crew_Bonus");
                model.CashAtHand = Dec(cue, "Cash_at_hand");
                model.PayBillSacco = Dec(cue, "PayBill_Sacco");
                model.PayBillServices = Dec(cue, "PayBill_Services");
                model.PayBillServicesUnposted = Dec(cue, "PayBill_Services_Unposted");
                model.PendingPayments = Dec(cue, "Pending_Payments");
                model.PostedPayments = Dec(cue, "Posted_Payments");
                model.PostedReceipts = Dec(cue, "Posted_Receipts");
            }

            var parcels = await parcelTask;
            if (parcels.Count > 0)
            {
                var parcel = parcels[0];
                model.ParcelPending = Int(parcel, "Pending");
                model.ParcelInTransit = Int(parcel, "InTransit");
                model.ParcelWaitingCollection = Int(parcel, "Waiting_Collection");
                model.ParcelCollected = Int(parcel, "Collected");
                model.ParcelUnpaid = Int(parcel, "Upaid_Parcels");
                model.ParcelUncollectedPaid = Int(parcel, "Uncollected_paid_Parcels");
            }

            var smsRows = await smsTask;
            var latestSms = smsRows
                .OrderByDescending(row => Dec(row, "Entry_No"))
                .FirstOrDefault();
            if (latestSms.ValueKind == JsonValueKind.Object)
            {
                model.SmsBalance = Int(latestSms, "Bulk_SMS_Balance");
            }
        }
        catch (Exception ex)
        {
            model.ErrorMessage = ex.Message;
            _logger.LogError(ex, "Failed to load the Embakasi role center");
        }

        return model;
    }

    /// <summary>Accepts "KBS193T, KBU724S" / "KBS193T KBU724S" / repeated values; empty = no filter.</summary>
    private static List<string> ParseVehicles(string? vehicles)
    {
        if (string.IsNullOrWhiteSpace(vehicles))
        {
            return new List<string>();
        }

        return vehicles
            .Split(new[] { ',', ';', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim().ToUpperInvariant())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<EmbakasiDashboardViewModel> BuildAsync(string selectedRange, DateTime? from, DateTime? to, List<string> plates, CancellationToken cancellationToken)
    {
        var (start, end, label) = from.HasValue
            ? (from.Value.Date, (to ?? from).Value.Date.AddDays(1), LabelForRange(from.Value.Date, (to ?? from).Value.Date))
            : ResolveRange(selectedRange);
        var model = new EmbakasiDashboardViewModel
        {
            Range = selectedRange,
            RangeLabel = label,
            IsCustomRange = from.HasValue,
            VehicleFilter = string.Join(", ", plates),
            VehiclePlates = plates,
            RangeStart = start,
            RangeEnd = end,
            RetrievedAt = DateTime.Now,
            ServiceUrl = _options.BaseUrl
        };

        try
        {
            using var handler = CreateHandler();
            using var httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)) };

            var truncation = new TruncationFlag();
            var pulseStart = DateTime.Today.AddDays(-6);

            var transtypesTask = LoadAsync(httpClient, "Transtypes", null, null, _options.MaxMasterRows, truncation, cancellationToken);
            var vehiclesTask = LoadAsync(httpClient, "VehiclesBasics", null, null, _options.MaxMasterRows, truncation, cancellationToken);
            var dailyTask = LoadAsync(httpClient, "Vehicle_Daily_Collection", null, null, _options.MaxMasterRows, truncation, cancellationToken);
            var membersTask = LoadCountAsync(httpClient, "Members", null, cancellationToken);

            var transactionsTask = LoadAsync(
                httpClient,
                "Transactions",
                BuildDateFilter("Transaction_Date", start, end),
                "Transaction_Date,Amount,Type,Loan_No,Account_No,Agent_Code,Description",
                _options.MaxTransactionRows,
                truncation,
                cancellationToken);

            var pulseTask = LoadAsync(
                httpClient,
                "Transactions",
                BuildDateFilter("Transaction_Date", pulseStart, DateTime.Today.AddDays(1)),
                "Transaction_Date,Amount,Type,Loan_No",
                _options.MaxTransactionRows,
                new TruncationFlag(),
                cancellationToken);

            var headersTask = LoadAsync(
                httpClient,
                "Mbranch_Header",
                BuildDateFilter("Date", start, end),
                "Date,Vehicle,Total_Amount,Posted,Crew,Crew2",
                _options.MaxTransactionRows,
                truncation,
                cancellationToken);

            var expensesTask = LoadSafeAsync(
                httpClient,
                "Vehicle_Expenses",
                BuildDateFilter("Date", start, end),
                "Date,Vehicle_No,Expense,Amount",
                _options.MaxTransactionRows,
                cancellationToken);

            // G/L 4020 balance, exposed through the BonusDashboard page (cue table flowfield)
            var bonusTask = LoadSafeAsync(
                httpClient,
                "BonusDashboard",
                null,
                "Unallocated_Crew_Bonus",
                10,
                cancellationToken);

            // Bonus share percentages (Bonus Share Setup, single BONUS row)
            var setupTask = LoadSafeAsync(
                httpClient,
                "BonusSetup",
                null,
                "Owner_Percent,Driver_Percent,Conductor_Percent,Sacco_Percent",
                10,
                cancellationToken);

            await Task.WhenAll(transtypesTask, vehiclesTask, dailyTask, membersTask,
                               transactionsTask, pulseTask, headersTask, expensesTask, bonusTask, setupTask);

            var transtypes = await transtypesTask;
            var vehicles = await vehiclesTask;
            var daily = await dailyTask;
            var transactions = await transactionsTask;
            var headers = await headersTask;
            var pulseTransactions = await pulseTask;

            if (plates.Count > 0)
            {
                var wanted = new HashSet<string>(plates, StringComparer.OrdinalIgnoreCase);
                transactions = transactions.Where(t => wanted.Contains(Plate(Str(t, "Loan_No")))).ToList();
                headers = headers.Where(h => wanted.Contains(Plate(Str(h, "Vehicle")))).ToList();
                pulseTransactions = pulseTransactions.Where(t => wanted.Contains(Plate(Str(t, "Loan_No")))).ToList();
            }

            model.MembersOnBoard = await membersTask;
            model.KnownVehicles = vehicles
                .Select(v => Plate(Str(v, "Vehicle_Number")))
                .Where(plate => plate.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(plate => plate, StringComparer.OrdinalIgnoreCase)
                .ToList();

            BuildTypeMix(model, transactions, transtypes);
            BuildDaily(model, transactions);
            BuildVehicles(model, transactions, headers, daily, vehicles);
            model.ActiveVehicles = plates.Count > 0
                ? model.Vehicles.Count(row => row.OperatingDays > 0)
                : vehicles.Count(v => string.Equals(Str(v, "Status"), "Active", StringComparison.OrdinalIgnoreCase));
            BuildPulse(model, pulseTransactions);
            BuildOperations(model, headers, await expensesTask);

            var bonusRows = await bonusTask;
            if (bonusRows.Count > 0)
            {
                model.UnallocatedCrewBonus = Dec(bonusRows[0], "Unallocated_Crew_Bonus");
            }

            BuildBonusSplit(model, transactions, await setupTask);

            model.Truncated = truncation.Value;
        }
        catch (Exception ex)
        {
            model.ErrorMessage = ex.Message;
            _logger.LogError(ex, "Failed to load the Embakasi dashboard for range {Range}", selectedRange);
        }

        return model;
    }

    // ---------------------------------------------------------------- sections

    private static void BuildTypeMix(EmbakasiDashboardViewModel model, List<JsonElement> transactions, List<JsonElement> transtypes)
    {
        var labels = transtypes
            .GroupBy(type => Str(type, "Code"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => Str(group.First(), "Name"), StringComparer.OrdinalIgnoreCase);

        model.LineItems = transactions.Count;
        model.CollectedTotal = transactions.Sum(t => Dec(t, "Amount"));
        model.ServiceSavingsTotal = transactions
            .Where(t => IsServiceOrSavings(Code(t)))
            .Sum(t => Dec(t, "Amount"));
        model.DistinctVehicles = transactions
            .Select(t => Plate(Str(t, "Loan_No")))
            .Where(plate => plate.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        var groups = transactions
            .GroupBy(t => Code(t), StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Code = group.Key,
                Amount = group.Sum(t => Dec(t, "Amount")),
                Count = group.Count()
            })
            .Where(entry => entry.Amount != 0 || entry.Count > 0)
            .OrderByDescending(entry => entry.Amount)
            .ToList();

        var list = new List<EmbakasiSliceViewModel>();
        for (var index = 0; index < groups.Count; index++)
        {
            var entry = groups[index];
            var label = labels.TryGetValue(entry.Code, out var name) && name.Length > 0
                ? name
                : KnownTypeLabels.TryGetValue(entry.Code, out var known) ? known : TitleCase(entry.Code);

            var color = ColorFor(entry.Code, index);
            list.Add(new EmbakasiSliceViewModel(entry.Code, label, entry.Amount, entry.Count, color));
        }

        model.TypeMix = list;
    }

    /// <summary>
    /// Date x vehicle pivot of the period's transactions - the layout of the BC collection sheet:
    /// Savings = SHARES, Service = SERVICE, Bonus = BONUS, Legal = LEGAL, Maintenance = MAINTENANCE.
    /// Other types (Parking, Crew savings) still count towards Total and are reported separately.
    /// </summary>
    private static void BuildDaily(EmbakasiDashboardViewModel model, List<JsonElement> transactions)
    {
        const int maxRows = 3000;
        var buckets = new Dictionary<string, DailyBucket>(StringComparer.OrdinalIgnoreCase);

        foreach (var transaction in transactions)
        {
            var plate = Plate(Str(transaction, "Loan_No"));
            var date = ParseDate(Str(transaction, "Transaction_Date"));
            if (plate.Length == 0 || !date.HasValue)
            {
                continue;
            }

            var key = date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + plate;
            if (!buckets.TryGetValue(key, out var bucket))
            {
                bucket = new DailyBucket(date.Value.Date, plate);
                buckets[key] = bucket;
            }

            bucket.Add(Code(transaction), Dec(transaction, "Amount"));
        }

        var rows = buckets.Values
            .OrderByDescending(bucket => bucket.Date)
            .ThenBy(bucket => bucket.Vehicle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        model.DailyRowCount = rows.Count;
        model.DailyTruncated = rows.Count > maxRows;
        model.Daily = rows
            .Take(maxRows)
            .Select(bucket => new EmbakasiDailyRowViewModel
            {
                Date = bucket.Date,
                DayLabel = bucket.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Vehicle = bucket.Vehicle,
                Savings = bucket.Savings,
                Service = bucket.Service,
                Bonus = bucket.Bonus,
                Legal = bucket.Legal,
                Maintenance = bucket.Maintenance,
                Other = bucket.Other,
                Total = bucket.Total,
                Lines = bucket.Lines
            })
            .ToList();
    }

    private sealed class DailyBucket
    {
        public DailyBucket(DateTime date, string vehicle)
        {
            Date = date;
            Vehicle = vehicle;
        }

        public DateTime Date { get; }
        public string Vehicle { get; }
        public decimal Savings { get; private set; }
        public decimal Service { get; private set; }
        public decimal Bonus { get; private set; }
        public decimal Legal { get; private set; }
        public decimal Maintenance { get; private set; }
        public decimal Other { get; private set; }
        public decimal Total { get; private set; }
        public int Lines { get; private set; }

        public void Add(string code, decimal amount)
        {
            switch (code)
            {
                case "SHARES": Savings += amount; break;
                case "SERVICE": Service += amount; break;
                case "BONUS": Bonus += amount; break;
                case "LEGAL": Legal += amount; break;
                case "MAINTENANCE": Maintenance += amount; break;
                default: Other += amount; break;
            }

            Total += amount;
            Lines++;
        }
    }

    private static void BuildVehicles(
        EmbakasiDashboardViewModel model,
        List<JsonElement> transactions,
        List<JsonElement> headers,
        List<JsonElement> daily,
        List<JsonElement> vehicles)
    {
        var typeByPlate = vehicles
            .GroupBy(v => Plate(Str(v, "Vehicle_Number")), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => Str(group.First(), "Vehicle_Type"), StringComparer.OrdinalIgnoreCase);

        var contribution = daily
            .GroupBy(d => Plate(Str(d, "Vehicle_Number")), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => Dec(group.First(), "Daily_Contribution"), StringComparer.OrdinalIgnoreCase);

        var operatingDates = new Dictionary<string, HashSet<DateTime>>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers)
        {
            var plate = Plate(Str(header, "Vehicle"));
            if (plate.Length == 0)
            {
                continue;
            }

            if (!operatingDates.TryGetValue(plate, out var set))
            {
                set = new HashSet<DateTime>();
                operatingDates[plate] = set;
            }

            var date = ParseDate(Str(header, "Date"));
            if (date.HasValue)
            {
                set.Add(date.Value.Date);
            }
        }

        var collected = transactions
            .Where(t => IsServiceOrSavings(Code(t)) && Plate(Str(t, "Loan_No")).Length > 0)
            .GroupBy(t => Plate(Str(t, "Loan_No")), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Sum(t => Dec(t, "Amount")), StringComparer.OrdinalIgnoreCase);

        var plates = new HashSet<string>(operatingDates.Keys, StringComparer.OrdinalIgnoreCase);
        plates.UnionWith(collected.Keys);

        var rows = new List<EmbakasiVehicleRowViewModel>();
        foreach (var plate in plates)
        {
            var days = operatingDates.TryGetValue(plate, out var dates) ? dates.Count : 0;
            var perDay = contribution.TryGetValue(plate, out var value) ? value : 0m;
            var expected = perDay * days;
            var taken = collected.TryGetValue(plate, out var amount) ? amount : 0m;

            if (expected == 0 && taken == 0)
            {
                continue;
            }

            rows.Add(new EmbakasiVehicleRowViewModel
            {
                Vehicle = plate,
                VehicleType = typeByPlate.TryGetValue(plate, out var type) ? type : string.Empty,
                OperatingDays = days,
                Expected = expected,
                Collected = taken
            });
        }

        model.Vehicles = rows
            .OrderByDescending(row => row.Expected)
            .ThenByDescending(row => row.Collected)
            .ThenBy(row => row.Vehicle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        model.ExpectedTotal = model.Vehicles.Sum(row => row.Expected);
        model.OperatingDays = operatingDates.Values.SelectMany(set => set).Distinct().Count();
    }

    private static void BuildPulse(EmbakasiDashboardViewModel model, List<JsonElement> pulseTransactions)
    {
        var start = DateTime.Today.AddDays(-6);
        var buckets = new Dictionary<DateTime, Dictionary<string, decimal>>();

        for (var day = 0; day < 7; day++)
        {
            buckets[start.AddDays(day)] = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var transaction in pulseTransactions)
        {
            var date = ParseDate(Str(transaction, "Transaction_Date"));
            if (!date.HasValue || !buckets.TryGetValue(date.Value.Date, out var bucket))
            {
                continue;
            }

            var code = Code(transaction);
            bucket[code] = bucket.TryGetValue(code, out var running) ? running + Dec(transaction, "Amount") : Dec(transaction, "Amount");
        }

        var totalsByType = buckets
            .SelectMany(pair => pair.Value)
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new { Code = group.Key, Total = group.Sum(pair => pair.Value) })
            .OrderByDescending(entry => entry.Total)
            .ToList();

        model.PulseSeries = totalsByType
            .Select((entry, index) => new EmbakasiSeriesViewModel(entry.Code, LabelFor(entry.Code), ColorFor(entry.Code, index), entry.Total))
            .ToList();

        model.Pulse = buckets
            .OrderBy(pair => pair.Key)
            .Select(pair => new EmbakasiPulseDayViewModel
            {
                Date = pair.Key,
                Label = pair.Key.ToString("ddd", CultureInfo.InvariantCulture),
                FullLabel = pair.Key.ToString("ddd dd MMM", CultureInfo.InvariantCulture),
                Total = pair.Value.Values.Sum(),
                ByType = pair.Value
            })
            .ToList();
    }

    /// <summary>Splits the period's BONUS collections using the percentages from Bonus Share Setup.</summary>
    private static void BuildBonusSplit(EmbakasiDashboardViewModel model, List<JsonElement> transactions, List<JsonElement> setup)
    {
        if (setup.Count > 0)
        {
            var owner = Dec(setup[0], "Owner_Percent");
            var driver = Dec(setup[0], "Driver_Percent");
            var conductor = Dec(setup[0], "Conductor_Percent");
            var sacco = Dec(setup[0], "Sacco_Percent");

            if (owner + driver + conductor + sacco > 0)
            {
                model.BonusOwnerPercent = owner;
                model.BonusDriverPercent = driver;
                model.BonusConductorPercent = conductor;
                model.BonusSaccoPercent = sacco;
            }
        }

        var bonusLines = transactions.Where(t => Code(t) == "BONUS").ToList();
        model.BonusLines = bonusLines.Count;
        model.BonusTotal = bonusLines.Sum(t => Dec(t, "Amount"));
    }

    private void BuildOperations(
        EmbakasiDashboardViewModel model,
        List<JsonElement> headers,
        List<JsonElement> expenses)
    {
        model.TripHeaders = headers.Count;
        model.CrewFilledHeaders = headers.Count(h => Str(h, "Crew").Trim().Length > 0);
        model.Crew2FilledHeaders = headers.Count(h => Str(h, "Crew2").Trim().Length > 0);
        model.ExpensesTotal = expenses.Sum(e => Dec(e, "Amount"));
    }

    // ---------------------------------------------------------------- helpers

    private static string LabelFor(string code)
    {
        if (KnownTypeLabels.TryGetValue(code, out var known))
        {
            return known;
        }

        return TitleCase(code);
    }

    /// <summary>
    /// The daily contribution target covers the service fee and the savings it creates.
    /// BONUS is a separate 200-per-trip collection and must not count towards it.
    /// </summary>
    private static bool IsServiceOrSavings(string code) =>
        string.Equals(code, "SERVICE", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(code, "SHARES", StringComparison.OrdinalIgnoreCase);

    private static string ColorFor(string code, int index)
    {
        return code.ToUpperInvariant() switch
        {
            "SERVICE" => "#1070F0",
            "SHARES" => "#0F8B8D",
            "BONUS" => "#E11D2C",
            "PARKING" => "#F0A020",
            "CREWSAVING" => "#7A5AF8",
            _ => Palette[Math.Abs(index) % Palette.Length]
        };
    }

    /// <summary>Transactions carry the vehicle plate in Loan_No; member accounts look like ES-xxx.</summary>
    private static string Plate(string value)
    {
        var plate = value.Trim().ToUpperInvariant();
        return plate.StartsWith("ES-", StringComparison.Ordinal) ? string.Empty : plate;
    }

    private static string Code(JsonElement transaction)
    {
        var type = Str(transaction, "Type").Trim();
        return type.Length > 0 ? type.ToUpperInvariant() : "UNSPECIFIED";
    }

    private async Task<int> LoadCountAsync(HttpClient httpClient, string entity, string? filter, CancellationToken cancellationToken)
    {
        var url = BuildUrl(entity, filter, "No", count: true);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await httpClient.SendAsync(request, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Embakasi count request failed for {Url}: {StatusCode}", url, response.StatusCode);
            return 0;
        }

        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("@odata.count", out var count) && count.ValueKind == JsonValueKind.Number
            ? count.GetInt32()
            : 0;
    }

    /// <summary>
    /// Optional feeds (expenses, fuel). A broken web service page must not blank the dashboard,
    /// so a failure here is logged and the section simply reads zero.
    /// </summary>
    private async Task<List<JsonElement>> LoadSafeAsync(
        HttpClient httpClient,
        string entity,
        string? filter,
        string? select,
        int maxRows,
        CancellationToken cancellationToken)
    {
        try
        {
            return await LoadAsync(httpClient, entity, filter, select, maxRows, new TruncationFlag(), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Embakasi optional feed {Entity} could not be read; continuing without it.", entity);
            return new List<JsonElement>();
        }
    }

    private async Task<List<JsonElement>> LoadAsync(
        HttpClient httpClient,
        string entity,
        string? filter,
        string? select,
        int maxRows,
        TruncationFlag truncation,
        CancellationToken cancellationToken)
    {
        var items = new List<JsonElement>();
        var url = BuildUrl(entity, filter, select);
        var pages = 0;

        while (!string.IsNullOrWhiteSpace(url) && pages++ < Math.Max(1, _options.MaxPages))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/json");

            using var response = await httpClient.SendAsync(request, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Embakasi request failed for {Url}: {StatusCode} {Payload}", url, response.StatusCode, payload);
                throw new InvalidOperationException($"EmbaShuttleService returned {(int)response.StatusCode} {response.ReasonPhrase} for {entity}: {Shorten(payload)}");
            }

            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException($"EmbaShuttleService response for {entity} did not contain an OData value array.");
            }

            foreach (var item in valueElement.EnumerateArray())
            {
                items.Add(item.Clone());
                if (items.Count >= maxRows)
                {
                    truncation.Value = true;
                    return items;
                }
            }

            url = NextLink(document.RootElement);
        }

        if (!string.IsNullOrWhiteSpace(url))
        {
            truncation.Value = true;
        }

        return items;
    }

    private static string? NextLink(JsonElement root)
    {
        if (root.TryGetProperty("@odata.nextLink", out var v4) && v4.ValueKind == JsonValueKind.String)
        {
            return v4.GetString();
        }

        if (root.TryGetProperty("odata.nextLink", out var v3) && v3.ValueKind == JsonValueKind.String)
        {
            return v3.GetString();
        }

        return null;
    }

    private string BuildUrl(string entity, string? filter, string? select, bool count = false)
    {
        var builder = new StringBuilder(_options.BaseUrl.TrimEnd('/')).Append('/').Append(entity).Append('?');
        var hasParameter = false;

        if (!string.IsNullOrWhiteSpace(filter))
        {
            builder.Append("$filter=").Append(Uri.EscapeDataString(filter));
            hasParameter = true;
        }

        if (!string.IsNullOrWhiteSpace(select))
        {
            if (hasParameter) { builder.Append('&'); }
            builder.Append("$select=").Append(Uri.EscapeDataString(select));
            hasParameter = true;
        }

        if (count)
        {
            if (hasParameter) { builder.Append('&'); }
            builder.Append("$top=1&$count=true");
        }

        return builder.ToString();
    }

    private static string Shorten(string payload) => payload.Length <= 200 ? payload : payload[..200];

    /// <summary>
    /// NAV ODataV4 accepts plain dates (yyyy-MM-dd) for Edm.Date/Edm.DateTime fields and evaluates
    /// them invariantly; the "and"/"lt" keywords are required in upper- and lower-case respectively.
    /// </summary>
    private static string BuildDateFilter(string field, DateTime start, DateTime end)
    {
        return $"{field} ge {start:yyyy-MM-dd} and {field} lt {end:yyyy-MM-dd}";
    }

    private SocketsHttpHandler CreateHandler()
    {
        return new SocketsHttpHandler
        {
            PreAuthenticate = true,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            Credentials = _options.UseDefaultCredentials
                ? CredentialCache.DefaultNetworkCredentials
                : CreateCredentialCache(),
            ConnectCallback = async (context, cancellationToken) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
                var ordered = addresses
                    .OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                    .ToList();

                Exception? lastError = null;
                foreach (var address in ordered)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        socket.Dispose();
                        if (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                    }
                }

                throw lastError ?? new IOException($"Could not connect to {context.DnsEndPoint}.");
            }
        };
    }

    private CredentialCache CreateCredentialCache()
    {
        var username = string.IsNullOrWhiteSpace(_options.Username) ? _credentials.Username : _options.Username;
        var password = string.IsNullOrWhiteSpace(_options.Password) ? _credentials.Password : _options.Password;
        var domain = string.IsNullOrWhiteSpace(_options.Domain) ? _credentials.Domain : _options.Domain;

        var credential = string.IsNullOrWhiteSpace(domain)
            ? new NetworkCredential(username, password)
            : new NetworkCredential(username, password, domain);

        var cache = new CredentialCache();
        if (Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var uri))
        {
            // EmbaShuttleService runs with ClientServicesCredentialType=Windows, so the services
            // challenge with NTLM/Negotiate (a Windows/AD account such as MBRANCH). Basic stays in
            // the cache so the dashboard also works if the instance is switched to NavUserPassword.
            cache.Add(uri, "Basic", credential);
            cache.Add(uri, "Negotiate", credential);
            cache.Add(uri, "NTLM", credential);
        }

        return cache;
    }

    private static string LabelForRange(DateTime from, DateTime to)
    {
        return from.Date == to.Date
            ? from.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
            : $"{from.ToString("dd MMM", CultureInfo.InvariantCulture)} – {to.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";
    }

    private static string NormalizeRange(string? range) => range?.Trim().ToLowerInvariant() switch
    {
        "yesterday" or "yday" => "yesterday",
        "7" or "week" => "7",
        "30" or "month" => "30",
        "90" or "quarter" => "90",
        _ => "today"
    };

    private static (DateTime Start, DateTime End, string Label) ResolveRange(string range)
    {
        var today = DateTime.Today;
        return range switch
        {
            "yesterday" => (today.AddDays(-1), today, "Yesterday"),
            "7" => (today.AddDays(-6), today.AddDays(1), "Last 7 days"),
            "30" => (today.AddDays(-29), today.AddDays(1), "Last 30 days"),
            "90" => (today.AddDays(-89), today.AddDays(1), "Last 90 days"),
            _ => (today, today.AddDays(1), "Today")
        };
    }

    // -------------------------------------------------------------- json access

    private static string Str(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static decimal Dec(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value))
        {
            return 0m;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out var number) ? number : 0m,
            JsonValueKind.String => decimal.TryParse(value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m,
            _ => 0m
        };
    }

    private static int Int(JsonElement item, string property) => (int)Dec(item, property);

    private static DateTime? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            return null;
        }

        return value.Year <= 1900 ? null : value;
    }

    private static string TitleCase(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return "Unspecified";
        }

        var words = code.ToLowerInvariant().Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    }

    private sealed class TruncationFlag
    {
        public bool Value { get; set; }
    }
}

public sealed class EmbakasiOptions
{
    /// <summary>ODataV4 base of the EmbaShuttleService instance, up to and including the company segment.</summary>
    public string BaseUrl { get; set; } = "https://main.trimline.co.ke:1168/EmbaShuttleService/ODataV4/Company('Embakasi Shuttle')";

    /// <summary>Falls back to the BusinessCentral credentials when left empty.</summary>
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? Domain { get; set; }
    public bool UseDefaultCredentials { get; set; }

    /// <summary>BC web client root (instance URL) - kept for reference/deep links.</summary>
    public string WebClientUrl { get; set; } = string.Empty;

    /// <summary>Optional override for the PortalBankPost SOAP codeunit endpoint; derived from BaseUrl (port - 1) when empty.</summary>
    public string SoapCodeunitUrl { get; set; } = string.Empty;

    public int CacheSeconds { get; set; } = 60;
    public int TimeoutSeconds { get; set; } = 120;
    public int MaxMasterRows { get; set; } = 20000;
    public int MaxTransactionRows { get; set; } = 60000;
    public int MaxPages { get; set; } = 60;
}
