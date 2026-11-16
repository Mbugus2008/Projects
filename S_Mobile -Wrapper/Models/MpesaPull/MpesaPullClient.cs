using Newtonsoft.Json;
using RestSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;

namespace S_Mobile.Models.MpesaPull
{
    /// <summary>
    /// Safaricom Daraja Pull Transactions API client.
    /// "Register" is a one-time call per shortcode; "Query" retrieves C2B transactions
    /// for a period (last 48 hours) so missed transactions can be recovered/reconciled.
    /// </summary>
    public class MpesaPullClient
    {
        private const string ProductionUrl = "https://api.safaricom.co.ke";
        private const string SandboxUrl = "https://sandbox.safaricom.co.ke";

        /// <summary>Safety cap on QueryAll pagination.</summary>
        private const int MaxPages = 50;

        private readonly string baseUrl;
        private string accessToken;

        public MpesaPullClient(string consumerKey, string consumerSecret, bool sandbox = false)
        {
            ConsumerKey = consumerKey;
            ConsumerSecret = consumerSecret;
            Sandbox = sandbox;
            baseUrl = sandbox ? SandboxUrl : ProductionUrl;
        }

        /// <summary>Consumer key from the Daraja app that owns the shortcode.</summary>
        public string ConsumerKey { get; private set; }

        /// <summary>Consumer secret from the Daraja app that owns the shortcode.</summary>
        public string ConsumerSecret { get; private set; }

        /// <summary>True when the client talks to sandbox.safaricom.co.ke.</summary>
        public bool Sandbox { get; private set; }

        /// <summary>Gets an OAuth access token (valid ~1 hour).</summary>
        public Logging.Results<string> Auth()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var results = new Logging.Results<string>();
            try
            {
                var client = new RestClient(new RestClientOptions(baseUrl) { MaxTimeout = 60000 });
                var request = new RestRequest("/oauth/v1/generate", Method.Get);
                request.AddQueryParameter("grant_type", "client_credentials");
                request.AddHeader("Authorization", "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(ConsumerKey + ":" + ConsumerSecret)));

                var response = client.Execute(request);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    var auth = JsonConvert.DeserializeObject<OAuthResponse>(response.Content);
                    if (auth != null && !string.IsNullOrEmpty(auth.access_token))
                    {
                        accessToken = auth.access_token;
                        results.Contents = accessToken;
                    }
                    else
                    {
                        results.Code = -1;
                        results.Desc = "OAuth response did not contain an access token.";
                    }
                }
                else
                {
                    results.Code = -1;
                    results.Desc = string.Format("OAuth failed (HTTP {0}). Check the consumer key/secret - they are case sensitive.", (int)response.StatusCode);
                    Logging.Logging.LogEntryOnFile("MpesaPull Auth failed: " + response.Content);
                }
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }

        /// <summary>One-time registration of a shortcode for pulling transactions.</summary>
        public Logging.Results<PullRegisterResponse> Register(string shortCode, string nominatedNumber, string callbackUrl)
        {
            var results = new Logging.Results<PullRegisterResponse>();
            try
            {
                if (string.IsNullOrEmpty(accessToken))
                {
                    var auth = Auth();
                    if (auth.Code != 0)
                    {
                        results.Code = -1;
                        results.Desc = auth.Desc;
                        return results;
                    }
                }

                var client = new RestClient(new RestClientOptions(baseUrl) { MaxTimeout = 60000 });
                var request = new RestRequest("/pulltransactions/v1/register", Method.Post);
                request.AddHeader("Authorization", "Bearer " + accessToken);
                request.AddHeader("Content-Type", "application/json");
                request.AddJsonBody(new
                {
                    ShortCode = shortCode,
                    RequestType = "Pull",
                    NominatedNumber = nominatedNumber,
                    CallBackURL = callbackUrl
                });

                var response = client.Execute(request);
                var body = string.IsNullOrEmpty(response.Content)
                    ? null
                    : JsonConvert.DeserializeObject<PullRegisterResponse>(response.Content);

                if (response.StatusCode != HttpStatusCode.OK || body == null)
                {
                    results.Code = -1;
                    results.Desc = string.Format("Register failed (HTTP {0}): {1}", (int)response.StatusCode, response.Content);
                    return results;
                }

                results.Contents = body;
                if (body.ResponseStatus == "1000")
                {
                    results.Desc = "Shortcode registered successfully.";
                }
                else if (body.ResponseStatus == "1001")
                {
                    results.Desc = "Shortcode was already registered.";
                }
                else
                {
                    results.Code = -1;
                    results.Desc = string.Format("Register returned {0}: {1}", body.ResponseStatus, body.ResponseDescription);
                }
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }

        /// <summary>Queries C2B transactions for a shortcode between two timestamps (window: last 48 hours).</summary>
        public Logging.Results<PullQueryResponse> Query(string shortCode, DateTime startDate, DateTime endDate, string offset = "0")
        {
            var results = new Logging.Results<PullQueryResponse>();
            try
            {
                if (string.IsNullOrEmpty(accessToken))
                {
                    var auth = Auth();
                    if (auth.Code != 0)
                    {
                        results.Code = -1;
                        results.Desc = auth.Desc;
                        return results;
                    }
                }

                var client = new RestClient(new RestClientOptions(baseUrl) { MaxTimeout = 60000 });
                var request = new RestRequest("/pulltransactions/v1/query", Method.Post);
                request.AddHeader("Authorization", "Bearer " + accessToken);
                request.AddHeader("Content-Type", "application/json");
                request.AddJsonBody(new
                {
                    ShortCode = shortCode,
                    StartDate = startDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    EndDate = endDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    OffSetValue = offset
                });

                var response = client.Execute(request);
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    accessToken = null; // token expired - next call re-authenticates
                }

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    results.Code = -1;
                    results.Desc = string.Format("Query failed (HTTP {0}): {1}", (int)response.StatusCode, response.Content);
                    return results;
                }

                var parsed = string.IsNullOrEmpty(response.Content)
                    ? null
                    : JsonConvert.DeserializeObject<PullQueryResponse>(response.Content);

                if (parsed == null)
                {
                    results.Code = -1;
                    results.Desc = "Empty query response.";
                    return results;
                }

                results.Contents = parsed;
                if (parsed.ResponseCode == "1000")
                {
                    results.Desc = string.Format("{0} transaction(s) pulled.", parsed.Transactions.Count);
                }
                else if (parsed.ResponseCode == "1001")
                {
                    // 1001 = no transactions for the selected period.
                    if (parsed.Response == null)
                    {
                        parsed.Response = new List<List<PullTransaction>>();
                    }
                    results.Desc = "No transactions available for the selected period (1001).";
                }
                else
                {
                    results.Code = -1;
                    results.Desc = string.Format("Pull query returned {0}: {1}", parsed.ResponseCode, parsed.ResponseMessage);
                    Logging.Logging.LogEntryOnFile(string.Format("MpesaPull query error {0} for {1}: {2}",
                        parsed.ResponseCode, shortCode, parsed.ResponseMessage));
                }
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
        /// Queries every page of a window (the API pages with OffSetValue = row offset)
        /// and returns the flattened list of transactions.
        /// </summary>
        public Logging.Results<List<PullTransaction>> QueryAll(string shortCode, DateTime startDate, DateTime endDate)
        {
            var results = new Logging.Results<List<PullTransaction>>();
            var all = new List<PullTransaction>();
            var pages = 0;
            var offset = 0;
            var lastFirstId = (string)null;

            try
            {
                for (var page = 0; page < MaxPages; page++)
                {
                    var query = Query(shortCode, startDate, endDate, offset.ToString(CultureInfo.InvariantCulture));
                    if (query.Code != 0)
                    {
                        results.Code = query.Code;
                        results.Desc = query.Desc;
                        return results;
                    }

                    var rows = query.Contents.Transactions;
                    if (rows.Count == 0)
                    {
                        break;
                    }

                    // Guard against a server that ignores OffSetValue and repeats page 0.
                    var firstId = rows[0].transactionId ?? string.Empty;
                    if (lastFirstId != null && string.Equals(lastFirstId, firstId, StringComparison.OrdinalIgnoreCase))
                    {
                        Logging.Logging.LogEntryOnFile(string.Format(
                            "MpesaPull: offset {0} for {1} returned the same first transaction ({2}); stopping pagination.",
                            offset, shortCode, firstId));
                        break;
                    }

                    lastFirstId = firstId;
                    all.AddRange(rows);
                    pages++;
                    offset += rows.Count;
                }

                results.Contents = all;
                results.Desc = string.Format("{0} transaction(s) pulled in {1} page(s).", all.Count, pages);
            }
            catch (Exception ex)
            {
                results.Code = -1;
                results.Desc = ex.Message;
                Logging.Logging.ReportError(ex);
            }
            return results;
        }
    }

    public class OAuthResponse
    {
        public string access_token { get; set; }
        public string expires_in { get; set; }
    }

    public class PullRegisterResponse
    {
        [JsonProperty("ResponseRefID")]
        public string ResponseRefId { get; set; }

        [JsonProperty("ResponseStatus")]
        public string ResponseStatus { get; set; }

        [JsonProperty("ShortCode")]
        public string ShortCode { get; set; }

        [JsonProperty("ResponseDescription")]
        public string ResponseDescription { get; set; }
    }

    public class PullQueryResponse
    {
        [JsonProperty("ResponseRefID")]
        public string ResponseRefId { get; set; }

        [JsonProperty("ResponseCode")]
        public string ResponseCode { get; set; }

        [JsonProperty("ResponseMessage")]
        public string ResponseMessage { get; set; }

        [JsonProperty("Response")]
        public List<List<PullTransaction>> Response { get; set; }

        /// <summary>Flattened list of transactions (the API returns an array of arrays).</summary>
        [JsonIgnore]
        public List<PullTransaction> Transactions
        {
            get
            {
                if (Response == null)
                {
                    return new List<PullTransaction>();
                }
                return Response.Where(r => r != null).SelectMany(r => r).ToList();
            }
        }
    }

    public class PullTransaction
    {
        public string transactionId { get; set; }
        public string trxDate { get; set; }
        public string msisdn { get; set; }
        public string sender { get; set; }
        public string transactiontype { get; set; }
        public string billreference { get; set; }
        public string amount { get; set; }
        public string organizationname { get; set; }
    }
}
