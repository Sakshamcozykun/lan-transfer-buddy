using System.Text.Json;
using System.Text.Json.Serialization;

namespace LanTransfer.Protocol
{
    /// <summary>Shared JSON settings so every service reads/writes the wire format the same way.</summary>
    public static class ProtocolJson
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };
    }

    /// <summary>Hard limits used to sanity-check untrusted input from the network.</summary>
    public static class ProtocolLimits
    {
        /// <summary>Largest file the UI will offer to send or accept (100 GB).</summary>
        public const long MaxFileSizeBytes = 100L * 1024 * 1024 * 1024;

        /// <summary>Upper bound for a single control-channel message.</summary>
        public const int MaxControlMessageBytes = 1024 * 1024;
    }

    // =========================================================================
    // Heartbeat (UDP broadcast)
    // =========================================================================

    /// <summary>Broadcast every couple of seconds so peers can discover each other.</summary>
    public class HeartbeatMessage
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>Advisory local IP; receivers use the packet's actual source address.</summary>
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

        /// <summary>Lower-case SHA-256 hex digest of the file.</summary>
        [JsonPropertyName("checksum")]
        public string Checksum { get; set; } = string.Empty;

        /// <summary>TCP port the sender is already listening on for the data streams.</summary>
        [JsonPropertyName("transferPort")]
        public int TransferPort { get; set; }

        /// <summary>Display name of the sender, shown in the accept dialog.</summary>
        [JsonPropertyName("senderName")]
        public string SenderName { get; set; } = string.Empty;

        /// <summary>Control port of the sender, used to send back the verification result.</summary>
        [JsonPropertyName("senderPort")]
        public int SenderPort { get; set; }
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

    /// <summary>Sent by the receiver after verifying (or failing to verify) the file.</summary>
    public class TransferCompletePayload
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("checksum")]
        public string Checksum { get; set; } = string.Empty;

        [JsonPropertyName("filename")]
        public string Filename { get; set; } = string.Empty;

        [JsonPropertyName("reason")]
        public string Reason { get; set; } = string.Empty;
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
        public const string FileAccept       = "file_accept";
        public const string FileReject       = "file_reject";
        public const string TransferComplete = "transfer_complete";
        public const string Error            = "error";
    }
}
