using Newtonsoft.Json;
using S_Mobile.Models.sms;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;

namespace S_Mobile.Models
{
    /// <summary>
    /// Mobile Sasa SMS gateway. Supports two API flavors, chosen by the
    /// MobilesasaApiBase setting:
    ///  - legacy:  POST https://api.mobilesasa.com/v1/send/message (default)
    ///  - platform (salamu.co.ke teams): POST {base}/api/v1/messages, status via
    ///    GET {base}/api/v1/messages/{uuid} (no DLR webhooks on that platform)
    /// The token comes from the MobilesasaToken environment variable (recommended)
    /// or Web.config &lt;appSettings&gt;; it is never hardcoded in source.
    /// </summary>
    public class Mobilesasa : Ismsrepository
    {
        private const string LegacyBaseUrl = "https://api.mobilesasa.com";
        private const string LegacySendPath = "/v1/send/message";
        private const string PlatformSendPath = "/messages";

        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        private sealed class HttpResult
        {
            public int StatusCode { get; set; }
            public string Content { get; set; }
            public Exception Error { get; set; }
        }

        /// <summary>
        /// Plain HttpClient call (no RestSharp / System.Text.Json involvement, whose
        /// assembly versions are ambiguous in this project because MpesaApi.dll ships
        /// its own copies).
        /// </summary>
        private static HttpResult SendJson(HttpMethod method, string url, string token, string body)
        {
            HttpResult result = new HttpResult();
            try
            {
                using (var request = new HttpRequestMessage(method, url))
                {
                    request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                    if (body != null)
                    {
                        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    }

                    using (var response = Http.SendAsync(request).GetAwaiter().GetResult())
                    {
                        result.StatusCode = (int)response.StatusCode;
                        result.Content = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    }
                }
            }
            catch (Exception ex)
            {
                result.Error = ex;
            }

            return result;
        }

        public Logging.Results sendsms(ref BulkSm s)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            Logging.Results results = new Logging.Results();
            try
            {
                string token = Setting("MobilesasaToken");
                string senderId = OptionalSetting("MobilesasaSenderId");
                if (string.IsNullOrWhiteSpace(senderId))
                {
                    // Fall back to the client code, like the Zettatel provider does.
                    senderId = s.Client;
                }

                if (IsPlatformApi)
                {
                    return SendPlatform(ref s, token, senderId);
                }

                return SendLegacy(ref s, token, senderId);
            }
            catch (Exception ex)
            {
                Logging.Logging.ReportError(ex);
                s.Comments = ex.Message;
                results.Code = -1;
                results.Desc = ex.Message;
            }

            return results;
        }

        private static Logging.Results SendLegacy(ref BulkSm s, string token, string senderId)
        {
            Logging.Results results = new Logging.Results();

            var payload = new MobilesasaSendRequest
            {
                senderID = senderId,
                phone = s.Phone,
                message = s.Message_to_send
            };

            string callbackUrl = OptionalSetting("MobilesasaCallbackUrl");
            if (!string.IsNullOrWhiteSpace(callbackUrl))
            {
                payload.callbackUrl = callbackUrl;
            }

            // Serialize with Newtonsoft explicitly; HttpClient carries the body as-is.
            string body = JsonConvert.SerializeObject(
                payload,
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

            var response = SendJson(HttpMethod.Post, ApiBase + LegacySendPath, token, body);
            Logging.Logging.LogEntryOnFile(response.Content ?? string.Empty);

            // v1 envelope: {"status":true,"responseCode":"0200","message":"Accepted","messageId":"..."}
            Mobilesasaresponse res = null;
            if (!string.IsNullOrWhiteSpace(response.Content) && response.Content.TrimStart().StartsWith("{"))
            {
                res = JsonConvert.DeserializeObject<Mobilesasaresponse>(response.Content);
            }

            if (res != null && res.status && res.responseCode == "0200")
            {
                s.Status = 1;
                s.Trace = res.responseCode;
                s.Destination_Id = res.messageId;
                s.Datetime_Sent = DateTime.Now;
                results.Code = 0;
                results.Desc = res.message;
            }
            else if (res != null && res.responseCode == "0409")
            {
                // Duplicate protection: the identical sender + message + phone was
                // already accepted today, so treat it as sent rather than retrying.
                s.Status = 1;
                s.Trace = res.responseCode;
                s.Comments = res.message;
                results.Code = 0;
                results.Desc = res.message;
            }
            else if (res != null)
            {
                // 0401 auth, 0402 insufficient balance, 0403 scope,
                // 0404 unknown sender, 0422 validation.
                s.Trace = res.responseCode;
                s.Comments = res.message;
                results.Code = -1;
                results.Desc = res.message;
            }
            else
            {
                string error = response.Error != null
                    ? response.Error.Message
                    : string.Format("Mobilesasa HTTP {0}: {1}", response.StatusCode, response.Content ?? string.Empty);

                Logging.Logging.ReportError(new Exception(error));
                s.Comments = error;
                results.Code = -1;
                results.Desc = error;
            }

            return results;
        }

        private static Logging.Results SendPlatform(ref BulkSm s, string token, string senderId)
        {
            Logging.Results results = new Logging.Results();

            string body = JsonConvert.SerializeObject(
                new MobilesasaPlatformSendRequest
                {
                    sender_id = senderId,
                    phone = s.Phone,
                    message = s.Message_to_send
                },
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

            var response = SendJson(HttpMethod.Post, ApiBase + PlatformSendPath, token, body);
            Logging.Logging.LogEntryOnFile(response.Content ?? string.Empty);

            // Platform envelope: {"success":true,"data":{"uuid":"...","status":"queued",...}}
            MobilesasaPlatformResponse res = null;
            if (!string.IsNullOrWhiteSpace(response.Content) && response.Content.TrimStart().StartsWith("{"))
            {
                res = JsonConvert.DeserializeObject<MobilesasaPlatformResponse>(response.Content);
            }

            if (res != null && res.success && res.data != null &&
                (!string.IsNullOrEmpty(res.data.uuid) || res.data.queued > 0))
            {
                s.Status = 1;
                s.Trace = string.IsNullOrEmpty(res.data.uuid) ? "queued" : res.data.status;
                // Single sends return the message object with its uuid; the platform also
                // answers with a queue summary {queued, rejected} and no uuid, so look the
                // message up in history to keep a handle for status polling.
                s.Destination_Id = string.IsNullOrEmpty(res.data.uuid)
                    ? FindLatestMessageUuid(s.Phone, s.Message_to_send)
                    : res.data.uuid;
                s.Datetime_Sent = DateTime.Now;
                results.Code = 0;
                results.Desc = s.Trace;
            }
            else
            {
                string error = res != null && res.data != null && res.data.rejected > 0
                    ? string.Format("rejected: {0}, queued: {1}", res.data.rejected, res.data.queued)
                    : res != null && !string.IsNullOrWhiteSpace(res.error)
                        ? res.error
                        : response.Error != null
                            ? response.Error.Message
                            : string.Format("Mobilesasa HTTP {0}: {1}", response.StatusCode, response.Content ?? string.Empty);

                if (response.StatusCode != 200)
                {
                    Logging.Logging.ReportError(new Exception(error));
                }
                s.Comments = error;
                results.Code = -1;
                results.Desc = error;
            }

            return results;
        }

        /// <summary>
        /// Newest history entry for a phone whose body matches, used to recover the
        /// message uuid after a queue-style send acknowledgement.
        /// </summary>
        private static string FindLatestMessageUuid(string phone, string message)
        {
            try
            {
                string digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());

                string url = ApiBase + PlatformSendPath + "?page_size=5";
                if (!string.IsNullOrEmpty(digits))
                {
                    url += "&phone=" + Uri.EscapeDataString(digits);
                }

                var response = SendJson(HttpMethod.Get, url, Setting("MobilesasaToken"), null);
                if (string.IsNullOrWhiteSpace(response.Content) || !response.Content.TrimStart().StartsWith("{"))
                {
                    return null;
                }

                var res = JsonConvert.DeserializeObject<MobilesasaPlatformListResponse>(response.Content);
                if (res != null && res.success && res.data != null && res.data.data != null)
                {
                    foreach (var item in res.data.data)
                    {
                        if (string.IsNullOrEmpty(message) || item.message == message)
                        {
                            return item.uuid;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logging.Logging.ReportError(ex);
            }

            return null;
        }

        /// <summary>
        /// Reads the current delivery status (queued/sent/delivered/failed/expired)
        /// of a platform send: GET {base}/messages/{uuid}. Returns null when the
        /// legacy API is in use or the lookup fails.
        /// </summary>
        public static string GetDeliveryStatus(string uuid)
        {
            if (!IsPlatformApi || string.IsNullOrWhiteSpace(uuid))
            {
                return null;
            }

            var response = SendJson(HttpMethod.Get, ApiBase + PlatformSendPath + "/" + Uri.EscapeDataString(uuid), Setting("MobilesasaToken"), null);
            if (string.IsNullOrWhiteSpace(response.Content) || !response.Content.TrimStart().StartsWith("{"))
            {
                return null;
            }

            var res = JsonConvert.DeserializeObject<MobilesasaPlatformResponse>(response.Content);
            return res != null && res.success && res.data != null ? res.data.status : null;
        }

        /// <summary>
        /// API base URL. MobilesasaApiBase may point at the legacy API
        /// (https://api.mobilesasa.com) or a salamu platform team API
        /// (https://&lt;team&gt;-api.salamu.co.ke/api/v1).
        /// </summary>
        private static string ApiBase
        {
            get
            {
                string value = OptionalSetting("MobilesasaApiBase");
                return string.IsNullOrWhiteSpace(value) ? LegacyBaseUrl : value.TrimEnd('/');
            }
        }

        private static bool IsPlatformApi
        {
            get { return ApiBase.IndexOf("/api/v1", StringComparison.OrdinalIgnoreCase) >= 0; }
        }

        /// <summary>
        /// Reads a Mobile Sasa setting from the environment first, falling back to
        /// Web.config &lt;appSettings&gt;. Throws when the value is missing.
        /// </summary>
        public static string Setting(string key)
        {
            string value = OptionalSetting(key);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new System.Configuration.ConfigurationErrorsException(
                    "Missing configuration value '" + key + "'. Set the '" + key +
                    "' environment variable (recommended) or add it to Web.config <appSettings>.");
            }
            return value;
        }

        public static string OptionalSetting(string key)
        {
            string value = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(value))
            {
                value = System.Configuration.ConfigurationManager.AppSettings[key];
            }
            return value;
        }
    }
}
