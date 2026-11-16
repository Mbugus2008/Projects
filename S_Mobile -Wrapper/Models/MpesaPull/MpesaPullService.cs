using S_Mobile.Models.Paybill;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace S_Mobile.Models.MpesaPull
{
    /// <summary>
    /// Detects missed M-Pesa C2B transactions from the running-balance chain in
    /// [MPESA Transactions] and recovers them via the Safaricom Pull Transactions API.
    ///
    /// Detection rule (per paybill): Balance - PaidIn must equal the previous
    /// transaction's Balance. A positive residual means one or more credits are missing.
    ///
    /// Notes:
    ///  - Balances are swept overnight, so the chain restarts every day; misses late in
    ///    the day can only be seen via the Pull API (48 hour retrieval window).
    ///  - Transactions sharing the same second can create cancelling artifacts
    ///    (+x / -2x / +x). Those simply produce no recoverable transactions when pulled.
    /// </summary>
    public class MpesaPullService
    {
        /// <summary>
        /// Finds positive running-balance residuals (= C2B transactions M-PESA credited but whose
        /// callback never produced a row). Same-second rows are collapsed first so that tie
        /// artifacts (+x / -2x / +x) cancel out, and only residuals above MinGap are returned.
        /// @p0 paybill (null = all), @p1 range start, @p2 range end (exclusive), @p3 min gap.
        /// </summary>
        private const string GapsSql = @"
;WITH grouped AS (
    SELECT [Paybil Number] AS Paybill,
           CAST([Completion Time] AS date) AS Day,
           [Completion Time] AS [Time],
           COUNT(*) AS Records,
           SUM(CAST([Paid In] AS decimal(18,2))) AS PaidIn,
           MAX(CAST([Balance] AS decimal(18,2))) AS Balance
    FROM [MPESA Transactions]
    WHERE [Completion Time] >= @p1 AND [Completion Time] < @p2
      AND [Completion Time] IS NOT NULL
      AND (@p0 IS NULL OR [Paybil Number] = @p0)
    GROUP BY [Paybil Number], CAST([Completion Time] AS date), [Completion Time]
), chained AS (
    SELECT Paybill, Day, [Time], Records, PaidIn, Balance,
           LAG([Time]) OVER (PARTITION BY Paybill, Day ORDER BY [Time]) AS PrevTime,
           LAG(Balance) OVER (PARTITION BY Paybill, Day ORDER BY [Time]) AS PrevBalance
    FROM grouped
)
SELECT Paybill, Day, [Time] AS Completed, PrevTime, Records, PaidIn, Balance, PrevBalance,
       CAST(Balance - PaidIn - PrevBalance AS decimal(18,2)) AS Missing
FROM chained
WHERE PrevBalance IS NOT NULL
  AND Balance - PaidIn - PrevBalance > @p3
ORDER BY Paybill, [Time]";

        private readonly MobileEntities context;

        public MpesaPullService(MobileEntities context)
        {
            this.context = context;
        }

        /// <summary>Lists missed C2B transactions (positive running-balance residuals) for one day.</summary>
        public Logging.Results<List<MpesaGap>> CheckGaps(string paybill = null, DateTime? date = null)
        {
            var day = (date ?? DateTime.Today).Date;
            return CheckGapsRange(paybill, day, day.AddDays(1));
        }

        /// <summary>Lists missed C2B transactions over a half-open range [from, toExclusive).</summary>
        public Logging.Results<List<MpesaGap>> CheckGapsRange(string paybill = null, DateTime? from = null, DateTime? toExclusive = null)
        {
            var results = new Logging.Results<List<MpesaGap>>();
            try
            {
                object paybillParam = (object)paybill ?? DBNull.Value;
                var start = (from ?? DateTime.Today).Date;
                var end = (toExclusive ?? start.AddDays(1)).Date;
                object minGap = MpesaPullSettings.MinGap;

                var gaps = context.Database.SqlQuery<MpesaGap>(GapsSql, paybillParam, start, end, minGap).ToList();

                var excluded = MpesaPullSettings.ExcludedShortCodes;
                var oldestRecoverable = DateTime.Now.AddHours(-MpesaPullSettings.MaxAgeHours);

                results.Contents = gaps
                    .Where(g => !excluded.Contains(g.Paybill ?? string.Empty))
                    .Select(g =>
                    {
                        g.Recoverable = g.Completed.HasValue && g.Completed.Value >= oldestRecoverable;
                        g.PullStatus = g.Recoverable
                            ? "recoverable"
                            : string.Format("outside the {0}h Pull window - reconcile from the M-PESA statement", MpesaPullSettings.MaxAgeHours);
                        return g;
                    })
                    .ToList();

                results.Desc = string.Format("{0} missed transaction group(s) between {1:yyyy-MM-dd HH:mm} and {2:yyyy-MM-dd HH:mm}.",
                    results.Contents.Count, start, end);
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }

        /// <summary>Pulls every transaction Safaricom holds for one gap window (all pages).</summary>
        public Logging.Results<List<PullTransaction>> PullGap(MpesaGap gap)
        {
            var results = new Logging.Results<List<PullTransaction>>();
            try
            {
                if (gap == null || string.IsNullOrEmpty(gap.Paybill) || !gap.PrevTime.HasValue || !gap.Completed.HasValue)
                {
                    results.Code = -1;
                    results.Desc = "Gap is missing the paybill/timestamps needed to build the pull window.";
                    return results;
                }

                var config = GetConfig(gap.Paybill);
                if (config == null || string.IsNullOrEmpty(config.Consumer_Key) || string.IsNullOrEmpty(config.Consumer_Secret))
                {
                    results.Code = -1;
                    results.Desc = string.Format("No Daraja credentials in [Subscription Mpesa Config] for shortcode {0}.", gap.Paybill);
                    return results;
                }

                var client = new MpesaPullClient(config.Consumer_Key, config.Consumer_Secret, IsSandbox(config.Environment));
                var query = client.QueryAll(gap.Paybill, gap.PrevTime.Value.AddSeconds(-1), gap.Completed.Value.AddSeconds(1));
                if (query.Code != 0)
                {
                    results.Code = query.Code;
                    results.Desc = query.Desc;
                    return results;
                }

                results.Contents = query.Contents
                    .Where(t => !string.IsNullOrEmpty(t.transactionId))
                    .OrderBy(t => ParseTrxDate(t.trxDate))
                    .ToList();

                results.Desc = string.Format("Pull {0}: {1} transaction(s) held by Safaricom between {2:HH:mm:ss} and {3:HH:mm:ss}.",
                    gap.Paybill, results.Contents.Count, gap.PrevTime.Value, gap.Completed.Value);
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }

        /// <summary>
        /// Full flow: find missed transactions, pull each window from Safaricom, insert what is
        /// missing, verify the balance chain closes and hand the recovered rows to the same
        /// paybill processing used by /api/confirm.
        /// </summary>
        public Logging.Results<MpesaPullRunResult> Recover(string paybill = null, DateTime? date = null)
        {
            var results = new Logging.Results<MpesaPullRunResult>();
            var run = new MpesaPullRunResult();
            results.Contents = run;
            try
            {
                var gaps = CheckGaps(paybill, date);
                if (gaps.Code != 0)
                {
                    results.Code = gaps.Code;
                    results.Desc = gaps.Desc;
                    return results;
                }

                run.Misses = gaps.Contents;
                foreach (var gap in gaps.Contents)
                {
                    if (!gap.Recoverable)
                    {
                        gap.PullStatus = string.Format("skipped: outside the {0}h Pull window", MpesaPullSettings.MaxAgeHours);
                        run.TooOld.Add(gap);
                        continue;
                    }

                    var pulled = PullGap(gap);
                    if (pulled.Code != 0)
                    {
                        gap.PullStatus = "pull failed: " + pulled.Desc;
                        run.Errors.Add(string.Format("{0} {1:HH:mm:ss}-{2:HH:mm:ss}: {3}", gap.Paybill, gap.PrevTime, gap.Completed, pulled.Desc));
                        continue;
                    }

                    run.Pulled += pulled.Contents.Count;
                    if (pulled.Contents.Count == 0)
                    {
                        gap.PullStatus = "Safaricom has no transactions in this window";
                        run.Unresolved.Add(gap);
                        continue;
                    }

                    Reinsert(gap, pulled.Contents, run);

                    if (GapStillOpen(gap))
                    {
                        gap.PullStatus = "still open after recovery";
                        run.Unresolved.Add(gap);
                    }
                    else
                    {
                        gap.PullStatus = "recovered";
                        run.Resolved.Add(gap);
                    }
                }

                results.Desc = string.Format("{0} miss(es): {1} pulled, {2} recovered, {3} unresolved, {4} too old, {5} error(s).",
                    run.Misses.Count, run.Pulled, run.Resolved.Count, run.Unresolved.Count, run.TooOld.Count, run.Errors.Count);
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }

        /// <summary>Re-checks one miss after insertion; returns true when the residual is still there.</summary>
        public bool GapStillOpen(MpesaGap gap)
        {
            if (gap == null || !gap.Completed.HasValue)
            {
                return true;
            }

            var day = gap.Completed.Value.Date;
            var check = CheckGapsRange(gap.Paybill, day, day.AddDays(1));
            if (check.Code != 0)
            {
                return true;
            }

            return check.Contents.Any(g =>
                string.Equals(g.Paybill, gap.Paybill, StringComparison.OrdinalIgnoreCase) &&
                g.Completed == gap.Completed);
        }

        /// <summary>
        /// Inserts the transactions Safaricom returned that are missing locally. The running
        /// balance is walked over every transaction in the window (known and unknown) so each
        /// recovered row carries the balance it should have had.
        /// </summary>
        private void Reinsert(MpesaGap gap, List<PullTransaction> pulled, MpesaPullRunResult run)
        {
            var repo = new Localdb(context);
            var known = new HashSet<string>(
                context.MPESA_Transactions.Where(t => t.Paybil_Number == gap.Paybill).Select(t => t.Receipt_No_),
                StringComparer.OrdinalIgnoreCase);

            var runningBalance = gap.PrevBalance;
            var inserted = new List<MPESA_Transaction>();

            foreach (var t in pulled.OrderBy(t => ParseTrxDate(t.trxDate)))
            {
                decimal amount;
                if (!decimal.TryParse(t.amount, NumberStyles.Any, CultureInfo.InvariantCulture, out amount))
                {
                    run.Errors.Add(string.Format("Could not parse amount '{0}' for {1}.", t.amount, t.transactionId));
                    continue;
                }

                if (runningBalance.HasValue)
                {
                    runningBalance += amount;
                }

                if (known.Contains(t.transactionId))
                {
                    continue;
                }

                var when = ParseTrxDate(t.trxDate);
                var txn = new MPESA_Transaction()
                {
                    Receipt_No_ = t.transactionId,
                    Transaction_Type = t.transactiontype,
                    Completion_Time = when,
                    Paid_In = amount,
                    Paybil_Number = gap.Paybill,
                    A_C_No_ = t.billreference,
                    Balance = runningBalance,
                    Phone = HashPhone(t.msisdn),
                    Name = t.sender,
                    Transaction_Date = when,
                    Sent = false,
                    Comments = "Recovered via Pull Transactions API"
                };

                repo.Add(txn);
                inserted.Add(txn);
                known.Add(t.transactionId);
                run.Recovered.Add(txn.Receipt_No_);
            }

            if (inserted.Count == 0)
            {
                Logging.Logging.LogEntryOnFile(string.Format(
                    "MpesaPull: shortcode {0} window {1:HH:mm:ss}-{2:HH:mm:ss} - Safaricom returned only transactions that are already stored.",
                    gap.Paybill, gap.PrevTime, gap.Completed));
                return;
            }

            repo.SaveChanges();
            Logging.Logging.LogEntryOnFile(string.Format("MpesaPull recovered {0} transaction(s) for paybill {1} ({2}).",
                inserted.Count, gap.Paybill, string.Join(",", inserted.Select(i => i.Receipt_No_))));

            // Hand recovered transactions to the paybill processing, same as /api/confirm does.
            foreach (var txn in inserted)
            {
                var clientPaybill = repo.where<Client_Paybill>(c => c.PayBill == txn.Paybil_Number).FirstOrDefault();
                if (clientPaybill == null)
                {
                    Logging.Logging.LogEntryOnFile(string.Format("MpesaPull: no Client_Paybill mapping for {0}; recovered {1} stored but not processed.",
                        txn.Paybil_Number, txn.Receipt_No_));
                    continue;
                }

                Ipaybill processor = new paybill().GetClientInstance(clientPaybill);
                if (processor == null)
                {
                    Logging.Logging.LogEntryOnFile(string.Format("MpesaPull: no processor for client {0}; recovered {1} stored but not processed.",
                        clientPaybill.Client, txn.Receipt_No_));
                    continue;
                }

                var toProcess = txn;
                Task.Run(() => processor.ConfirmC2BPayment(toProcess));
            }
        }

        /// <summary>One-time Pull registration for a shortcode.</summary>
        public Logging.Results<PullRegisterResponse> RegisterShortcode(string shortCode, string nominatedNumber, string callbackUrl)
        {
            var results = new Logging.Results<PullRegisterResponse>();
            try
            {
                var config = GetConfig(shortCode);
                if (config == null || string.IsNullOrEmpty(config.Consumer_Key) || string.IsNullOrEmpty(config.Consumer_Secret))
                {
                    results.Code = -1;
                    results.Desc = string.Format("No Daraja credentials in [Subscription Mpesa Config] for shortcode {0}.", shortCode);
                    return results;
                }

                var client = new MpesaPullClient(config.Consumer_Key, config.Consumer_Secret, IsSandbox(config.Environment));
                return client.Register(shortCode, nominatedNumber, callbackUrl);
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }

        private static bool IsSandbox(string environment)
        {
            return string.Equals(environment, "sandbox", StringComparison.OrdinalIgnoreCase);
        }

        private MpesaConfigRow GetConfig(string shortCode)
        {
            return context.Database.SqlQuery<MpesaConfigRow>(
                "SELECT [Consumer Key] AS Consumer_Key, [Consumer Secret] AS Consumer_Secret, [Short Code] AS Short_Code, [Environment] AS Environment FROM [Subscription Mpesa Config] WHERE [Short Code] = @p0",
                shortCode).FirstOrDefault();
        }

        private static DateTime ParseTrxDate(string value)
        {
            try
            {
                return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime();
            }
            catch
            {
                return DateTime.Now;
            }
        }

        /// <summary>
        /// Hashes MSISDN the same way Safaricom's confirmation callbacks deliver it:
        /// lowercase SHA-256 hex of the number in 2547XXXXXXXX format.
        /// </summary>
        private static string HashPhone(string msisdn)
        {
            if (string.IsNullOrEmpty(msisdn))
            {
                return null;
            }

            var digits = new string(msisdn.Where(char.IsDigit).ToArray());
            if (digits.StartsWith("0"))
            {
                digits = "254" + digits.Substring(1);
            }
            else if (!digits.StartsWith("254"))
            {
                digits = "254" + digits;
            }

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.ASCII.GetBytes(digits));
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }

    /// <summary>Request body for the api/mpesapull endpoints.</summary>
    public class MpesaPullRequest
    {
        public string Paybill { get; set; }
        public DateTime? Date { get; set; }
        /// <summary>Used by api/mpesapull/misses - how many days back to report (default 7).</summary>
        public int? Days { get; set; }
    }

    /// <summary>Request body for api/mpesapull/register.</summary>
    public class MpesaPullRegisterRequest
    {
        public string ShortCode { get; set; }
        /// <summary>MSISDN from the M-PESA org portal KYC details, e.g. 254710563359.</summary>
        public string NominatedNumber { get; set; }
        public string CallBackUrl { get; set; }
    }

    /// <summary>One missed C2B transaction group between two recorded transaction groups.</summary>
    public class MpesaGap
    {
        public string Paybill { get; set; }
        public DateTime? Day { get; set; }
        public DateTime? Completed { get; set; }
        public DateTime? PrevTime { get; set; }
        public int Records { get; set; }
        public decimal? PaidIn { get; set; }
        public decimal? Balance { get; set; }
        public decimal? PrevBalance { get; set; }
        /// <summary>Balance residual = amount M-PESA credited without a callback row.</summary>
        public decimal? Missing { get; set; }
        /// <summary>True when the miss is still inside the Pull API 48h retrieval window.</summary>
        public bool Recoverable { get; set; }
        /// <summary>Outcome of the recovery attempt.</summary>
        public string PullStatus { get; set; }
    }

    /// <summary>Result of a recovery run.</summary>
    public class MpesaPullRunResult
    {
        public List<MpesaGap> Misses { get; set; } = new List<MpesaGap>();
        public List<MpesaGap> Resolved { get; set; } = new List<MpesaGap>();
        public List<MpesaGap> Unresolved { get; set; } = new List<MpesaGap>();
        public List<MpesaGap> TooOld { get; set; } = new List<MpesaGap>();
        public int Pulled { get; set; }
        public List<string> Recovered { get; set; } = new List<string>();
        public List<string> Errors { get; set; } = new List<string>();
    }

    /// <summary>Row of [Subscription Mpesa Config].</summary>
    public class MpesaConfigRow
    {
        public string Consumer_Key { get; set; }
        public string Consumer_Secret { get; set; }
        public string Short_Code { get; set; }
        public string Environment { get; set; }
    }

    /// <summary>App-settings knobs for the Pull reconciliation.</summary>
    internal static class MpesaPullSettings
    {
        private static string Setting(string key, string fallback)
        {
            return ConfigurationManager.AppSettings[key] ?? fallback;
        }

        /// <summary>Smallest positive residual treated as a missed transaction.</summary>
        public static decimal MinGap
        {
            get
            {
                decimal value;
                return decimal.TryParse(Setting("MpesaPull:MinGap", "1.00"), NumberStyles.Any, CultureInfo.InvariantCulture, out value)
                    ? value
                    : 1.00m;
            }
        }

        /// <summary>Batch/settlement shortcodes whose balance chain cannot be trusted.</summary>
        public static HashSet<string> ExcludedShortCodes
        {
            get
            {
                var raw = Setting("MpesaPull:ExcludedShortCodes", string.Empty);
                return new HashSet<string>(
                    raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()),
                    StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>How old a miss may be and still be recoverable via the Pull API.</summary>
        public static double MaxAgeHours
        {
            get
            {
                double value;
                return double.TryParse(Setting("MpesaPull:MaxAgeHours", "47"), NumberStyles.Any, CultureInfo.InvariantCulture, out value)
                    ? value
                    : 47d;
            }
        }
    }
}
