namespace S_Mobile.Models.sms
{
    using System.Collections.Generic;
    /// <summary>
    /// Request body for POST https://api.mobilesasa.com/v1/send/message
    /// </summary>
    public class MobilesasaSendRequest
    {
        public string senderID { get; set; }
        public string phone { get; set; }
        public string message { get; set; }
        public string callbackUrl { get; set; }
    }

    /// <summary>
    /// Response envelope shared by every /v1 and /v2 Mobile Sasa endpoint.
    /// </summary>
    public class Mobilesasaresponse
    {
        public bool status { get; set; }
        public string responseCode { get; set; }
        public string message { get; set; }
        public string messageId { get; set; }
    }

    /// <summary>
    /// Delivery report (DLR) webhook payload posted by Mobile Sasa.
    /// </summary>
    public class MobilesasaDlr
    {
        /// <summary>Harmonised outcome: Delivered, Failed, Rejected, Expired, Unreachable or Sent (interim).</summary>
        public string status { get; set; }
        /// <summary>The carrier's own wording, e.g. DeliveredToTerminal.</summary>
        public string deliveryStatus { get; set; }
        public string deliveryTime { get; set; }
        /// <summary>The messageId returned at send time. Key reconciliation on this.</summary>
        public string reference { get; set; }
        public string trackingId { get; set; }
        public string msisdn { get; set; }
        public string cost { get; set; }
        public string sender { get; set; }
        public MobilesasaDlrDetail dlr { get; set; }
        public bool isFromSandBox { get; set; }
    }

    public class MobilesasaDlrDetail
    {
        public string tracking_id { get; set; }
        public string gateway { get; set; }
        public string msisdn { get; set; }
        public string updated_at { get; set; }
        public string created_at { get; set; }
        public string delivery_code { get; set; }
        public string description { get; set; }
        public string delivered_at { get; set; }
    }

    /// <summary>
    /// Request body for POST /api/v1/messages on the salamu platform
    /// (e.g. https://&lt;team&gt;-api.salamu.co.ke/api/v1).
    /// </summary>
    public class MobilesasaPlatformSendRequest
    {
        public string sender_id { get; set; }
        public string phone { get; set; }
        public string message { get; set; }
    }

    /// <summary>
    /// Envelope used by every /api/v1 platform endpoint: {success, data} or {success, error}.
    /// </summary>
    public class MobilesasaPlatformResponse
    {
        public bool success { get; set; }
        public string error { get; set; }
        public MobilesasaPlatformMessage data { get; set; }
    }

    public class MobilesasaPlatformMessage
    {
        public string uuid { get; set; }
        public string to { get; set; }
        public string phone_number { get; set; }
        public string network { get; set; }
        public string message { get; set; }
        public string sender_id { get; set; }
        /// <summary>queued, sent, delivered, failed or expired.</summary>
        public string status { get; set; }
        public string provider_status { get; set; }
        public int parts { get; set; }
        public int message_parts { get; set; }
        public string submitted_at { get; set; }
        public string delivered_at { get; set; }
        public string created_at { get; set; }
        /// <summary>Bulk-style send acknowledgement: messages accepted into the queue.</summary>
        public int queued { get; set; }
        /// <summary>Bulk-style send acknowledgement: messages refused.</summary>
        public int rejected { get; set; }
    }

    /// <summary>
    /// Envelope for the paginated history: {success, data:{data:[...], total, page, ...}}.
    /// </summary>
    public class MobilesasaPlatformListResponse
    {
        public bool success { get; set; }
        public string error { get; set; }
        public MobilesasaPlatformListPage data { get; set; }
    }

    public class MobilesasaPlatformListPage
    {
        public List<MobilesasaPlatformMessage> data { get; set; }
        public int total { get; set; }
        public int page { get; set; }
        public int page_size { get; set; }
        public int total_pages { get; set; }
    }
}
