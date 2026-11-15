using System.Text.Json.Serialization;

namespace LanTransfer.Protocol
{
    // =========================================================================
    // Heartbeat (UDP broadcast)
    // =========================================================================

    /// <summary>
    /// Broadcast every 5 seconds so peers can discover each other.
    /// </summary>
    public class HeartbeatMessage
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("ip")]
        public string Ip { get; set; } = string.Empty;

        [JsonPropertyName("listeningPort")]
        public int ListeningPort { get; set; }

        [JsonPropertyName("uniqueSessionId")]
        public string UniqueSessionId { get; set; } = string.Empty;
    }

    // =========================================================================
    // Control-channel envelope (TCP)
    // =========================================================================

    /// <summary>
    /// Every TCP control message is wrapped in this envelope so the receiver
    /// can switch on <see cref="Type"/>.
    /// </summary>
    public class ControlMessage
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("payload")]
        public string Payload { get; set; } = string.Empty;   // inner JSON
    }

    // =========================================================================
    // Payload types
    // =========================================================================

    public class FileRequestPayload
    {
        [JsonPropertyName("filename")]
        public string Filename { get; set; } = string.Empty;

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("checksum")]
        public string Checksum { get; set; } = string.Empty;   // SHA-256 hex

        [JsonPropertyName("transferPort")]
        public int TransferPort { get; set; }
    }

    public class FileAcceptPayload
    {
        [JsonPropertyName("transferPort")]
        public int TransferPort { get; set; }
    }

    public class FileRejectPayload
    {
        [JsonPropertyName("reason")]
        public string Reason { get; set; } = string.Empty;
    }

    public class TransferCompletePayload
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("checksum")]
        public string Checksum { get; set; } = string.Empty;
    }

    public class ErrorPayload
    {
        [JsonPropertyName("code")]
        public int Code { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;
    }

    // =========================================================================
    // Constants
    // =========================================================================

    public static class MessageTypes
    {
        public const string FileRequest      = "file_request";
        public const string FileAccept        = "file_accept";
        public const string FileReject        = "file_reject";
        public const string TransferComplete  = "transfer_complete";
        public const string Error             = "error";
    }
}
