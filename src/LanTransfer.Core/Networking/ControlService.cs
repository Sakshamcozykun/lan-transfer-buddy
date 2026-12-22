using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LanTransfer.Protocol;

namespace LanTransfer.Networking
{
    /// <summary>Reply the view model gives to an incoming file request.</summary>
    public readonly record struct FileRequestDecision(bool Accepted, string RejectReason = "")
    {
        public static FileRequestDecision Accept() => new(true);
        public static FileRequestDecision Reject(string reason) => new(false, reason);
    }

    /// <summary>Result of asking a peer to accept a file.</summary>
    public sealed record FileRequestOutcome(
        bool Accepted, int TransferPort, string RejectReason = "", int ProtocolVersion = 0);

    /// <summary>
    /// Manages the TCP control channel: listens for incoming requests and sends
    /// outbound requests / verification acknowledgements to peers.
    /// Every message is a 4-byte little-endian length prefix followed by UTF-8 JSON.
    /// </summary>
    public sealed class ControlService : IDisposable
    {
        private const int ConnectTimeoutMs = 10_000;
        private const int InitialReadTimeoutMs = 15_000;
        private const int MinPort = 40000;
        private const int MaxPort = 49999;

        private TcpListener? _listener;
        private CancellationTokenSource? _cts;

        /// <summary>The TCP port this service is listening on.</summary>
        public int ListeningPort { get; private set; }

        // === Events (invoked on thread-pool threads) ==========================

        /// <summary>
        /// Fired when a remote peer sends a file_request. The handler returns
        /// whether to accept or a rejection reason.
        /// </summary>
        public Func<string, FileRequestPayload, Task<FileRequestDecision>>? OnFileRequestReceived;

        /// <summary>Raised when a peer reports the verification result of a transfer it received.</summary>
        public event Action<string, TransferCompletePayload>? OnTransferCompleteReceived;

        // === Public API =======================================================

        /// <summary>
        /// Starts listening on a free port in the range 40000-49999 (or an ephemeral port as
        /// fallback). Pass <paramref name="preferredPort"/> (1-65535) to bind an exact port,
        /// which the CLI uses for scripted/direct connections; throws when it is taken.
        /// </summary>
        public void Start(int preferredPort = 0)
        {
            if (_cts != null) throw new InvalidOperationException("Control service is already running.");
            if (preferredPort < 0 || preferredPort > 65535)
                throw new ArgumentOutOfRangeException(nameof(preferredPort));

            TcpListener? listener = null;
            if (preferredPort > 0)
            {
                var exact = new TcpListener(IPAddress.Any, preferredPort);
                try
                {
                    exact.Start(32);
                    listener = exact;
                }
                catch (SocketException ex)
                {
                    exact.Stop();
                    throw new InvalidOperationException($"Could not listen on control port {preferredPort}: {ex.Message}", ex);
                }
            }

            for (int attempt = 0; attempt < 60 && listener == null; attempt++)
            {
                int port = Random.Shared.Next(MinPort, MaxPort + 1);
                var candidate = new TcpListener(IPAddress.Any, port);
                try
                {
                    candidate.Start(32);
                    listener = candidate;
                }
                catch (SocketException)
                {
                    candidate.Stop();
                }
            }

            if (listener == null)
            {
                // Extremely unlikely: fall back to whatever ephemeral port the OS hands out.
                listener = new TcpListener(IPAddress.Any, 0);
                listener.Start(32);
            }

            ListeningPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            _listener = listener;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => AcceptLoopAsync(listener, ct));
        }

        /// <summary>
        /// Sends a file request to a remote peer and waits for accept/reject.
        /// Throws <see cref="TimeoutException"/> when the peer is unreachable and
        /// <see cref="IOException"/> when the peer closes the connection early.
        /// </summary>
        public async Task<FileRequestOutcome> SendFileRequestAsync(
            string peerIp, int peerPort, FileRequestPayload request, CancellationToken ct)
        {
            using var client = new TcpClient();
            await ConnectWithTimeoutAsync(client, peerIp, peerPort, ct).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var envelope = new ControlMessage
            {
                Type = MessageTypes.FileRequest,
                Payload = JsonSerializer.Serialize(request, ProtocolJson.Options)
            };
            await SendMessageAsync(stream, envelope, ct).ConfigureAwait(false);

            var response = await ReadMessageAsync(stream, ct).ConfigureAwait(false);
            if (response == null)
                throw new IOException("The peer closed the connection without answering.");

            switch (response.Type)
            {
                case MessageTypes.FileAccept:
                    var accept = JsonSerializer.Deserialize<FileAcceptPayload>(response.Payload, ProtocolJson.Options);
                    return new FileRequestOutcome(true, accept?.TransferPort ?? request.TransferPort, string.Empty, accept?.ProtocolVersion ?? 0);

                case MessageTypes.FileReject:
                    var reject = JsonSerializer.Deserialize<FileRejectPayload>(response.Payload, ProtocolJson.Options);
                    return new FileRequestOutcome(false, 0, reject?.Reason ?? string.Empty);

                default:
                    throw new IOException($"Unexpected response from peer: {response.Type}");
            }
        }

        /// <summary>Sends the receiver's verification result back to the sender's control port.</summary>
        public async Task SendTransferCompleteAsync(
            string peerIp, int peerPort, TransferCompletePayload payload, CancellationToken ct)
        {
            using var client = new TcpClient();
            await ConnectWithTimeoutAsync(client, peerIp, peerPort, ct).ConfigureAwait(false);
            await using var stream = client.GetStream();

            var envelope = new ControlMessage
            {
                Type = MessageTypes.TransferComplete,
                Payload = JsonSerializer.Serialize(payload, ProtocolJson.Options)
            };
            await SendMessageAsync(stream, envelope, ct).ConfigureAwait(false);
        }

        public void Dispose()
        {
            var cts = _cts;
            _cts = null;
            try { cts?.Cancel(); } catch { /* ignore */ }
            try { _listener?.Stop(); } catch { /* ignore */ }
            _listener = null;
        }

        // === Internal =========================================================

        private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                    _ = Task.Run(() => HandleClientAsync(client, ct));
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Control] Accept error: {ex.Message}");
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    var stream = client.GetStream();

                    ControlMessage? msg;
                    using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        readCts.CancelAfter(InitialReadTimeoutMs);
                        msg = await ReadMessageAsync(stream, readCts.Token).ConfigureAwait(false);
                    }
                    if (msg == null) return;

                    switch (msg.Type)
                    {
                        case MessageTypes.FileRequest:
                            await HandleFileRequestAsync(client, stream, msg, ct).ConfigureAwait(false);
                            break;

                        case MessageTypes.TransferComplete:
                            var done = DeserializePayload<TransferCompletePayload>(msg.Payload);
                            if (done != null)
                            {
                                string ip = GetRemoteIp(client);
                                OnTransferCompleteReceived?.Invoke(ip, done);
                            }
                            break;

                        default:
                            Debug.WriteLine($"[Control] Ignoring unknown message type: {msg.Type}");
                            break;
                    }
                }
                catch (OperationCanceledException) { /* service stopped */ }
                catch (IOException ex) { Debug.WriteLine($"[Control] Connection closed: {ex.Message}"); }
                catch (SocketException ex) { Debug.WriteLine($"[Control] Socket error: {ex.Message}"); }
                catch (Exception ex) { Debug.WriteLine($"[Control] Client handler error: {ex.Message}"); }
            }
        }

        private async Task HandleFileRequestAsync(
            TcpClient client, NetworkStream stream, ControlMessage msg, CancellationToken ct)
        {
            var payload = DeserializePayload<FileRequestPayload>(msg.Payload);
            string remoteIp = GetRemoteIp(client);

            FileRequestDecision decision = FileRequestDecision.Reject("Invalid request.");
            if (payload != null)
            {
                if (OnFileRequestReceived == null)
                {
                    decision = FileRequestDecision.Reject("This device is not accepting files right now.");
                }
                else
                {
                    try
                    {
                        decision = await OnFileRequestReceived(remoteIp, payload).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[Control] Request handler failed: {ex.Message}");
                        decision = FileRequestDecision.Reject("The receiver hit an internal error.");
                    }
                }
            }

            ControlMessage response;
            if (decision.Accepted)
            {
                response = new ControlMessage
                {
                    Type = MessageTypes.FileAccept,
                    Payload = JsonSerializer.Serialize(
                        new FileAcceptPayload
                        {
                            TransferPort = payload!.TransferPort,
                            ProtocolVersion = TransferProtocol.Version
                        }, ProtocolJson.Options)
                };
            }
            else
            {
                response = new ControlMessage
                {
                    Type = MessageTypes.FileReject,
                    Payload = JsonSerializer.Serialize(
                        new FileRejectPayload { Reason = decision.RejectReason }, ProtocolJson.Options)
                };
            }

            await SendMessageAsync(stream, response, ct).ConfigureAwait(false);
        }

        private static T? DeserializePayload<T>(string payload) where T : class
        {
            try
            {
                return JsonSerializer.Deserialize<T>(payload, ProtocolJson.Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string GetRemoteIp(TcpClient client)
        {
            string ip = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "Unknown";
            if (ip.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase)) ip = ip.Substring(7);
            return ip;
        }

        private static async Task ConnectWithTimeoutAsync(
            TcpClient client, string peerIp, int peerPort, CancellationToken ct)
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(ConnectTimeoutMs);
            try
            {
                await client.ConnectAsync(peerIp, peerPort, connectCts.Token).ConfigureAwait(false);
                client.NoDelay = true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Could not reach {peerIp}:{peerPort} (the device may have gone offline).");
            }
            catch (SocketException ex)
            {
                throw new IOException($"Could not connect to {peerIp}:{peerPort} ({ex.SocketErrorCode}).", ex);
            }
        }

        // === Framed TCP messaging =============================================

        private static async Task SendMessageAsync(NetworkStream stream, ControlMessage msg, CancellationToken ct)
        {
            byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg, ProtocolJson.Options));
            if (json.Length > ProtocolLimits.MaxControlMessageBytes)
                throw new InvalidOperationException("Control message is too large.");

            byte[] length = BitConverter.GetBytes(json.Length); // little-endian on all supported platforms
            await stream.WriteAsync(length, ct).ConfigureAwait(false);
            await stream.WriteAsync(json, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        private static async Task<ControlMessage?> ReadMessageAsync(NetworkStream stream, CancellationToken ct)
        {
            byte[] lengthBuf = new byte[4];
            int read = await ReadExactAsync(stream, lengthBuf, 4, ct).ConfigureAwait(false);
            if (read < 4) return null;

            int length = BitConverter.ToInt32(lengthBuf, 0);
            if (length <= 0 || length > ProtocolLimits.MaxControlMessageBytes) return null;

            byte[] jsonBuf = new byte[length];
            read = await ReadExactAsync(stream, jsonBuf, length, ct).ConfigureAwait(false);
            if (read < length) return null;

            try
            {
                return JsonSerializer.Deserialize<ControlMessage>(Encoding.UTF8.GetString(jsonBuf), ProtocolJson.Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static async Task<int> ReadExactAsync(
            NetworkStream stream, byte[] buffer, int count, CancellationToken ct)
        {
            int offset = 0;
            while (offset < count)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct).ConfigureAwait(false);
                if (n == 0) return offset;
                offset += n;
            }
            return offset;
        }
    }
}
