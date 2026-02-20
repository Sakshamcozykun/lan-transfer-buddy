using System;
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
    /// <summary>
    /// Manages the TCP control channel: listens for incoming requests
    /// and sends outbound requests to peers.
    /// </summary>
    public class ControlService : IDisposable
    {
        private TcpListener? _listener;
        private CancellationTokenSource? _cts;

        /// <summary>The port this service is listening on.</summary>
        public int ListeningPort { get; private set; }

        // === Events (raised for the ViewModel) ================================

        /// <summary>
        /// Fired when a remote peer sends a file_request.
        /// The handler must return true (accept) or false (reject).
        /// </summary>
        public Func<string senderName, FileRequestPayload request, Task<bool>>? OnFileRequestReceived;

        /// <summary>Raised when a control-level error occurs.</summary>
        public event Action<string>? OnError;

        // === Public API =======================================================

        /// <summary>
        /// Starts listening on a random port in the range 40000-49999.
        /// </summary>
        public void Start()
        {
            _cts = new CancellationTokenSource();
            ListeningPort = GetRandomPort(40000, 49999);
            _listener = new TcpListener(IPAddress.Any, ListeningPort);
            _listener.Start();
            _ = AcceptLoopAsync(_cts.Token);
        }

        /// <summary>
        /// Sends a file request to a remote peer and waits for accept/reject.
        /// Returns the accepted transfer port, or -1 if rejected.
        /// </summary>
        public async Task<int> SendFileRequestAsync(
            string peerIp, int peerPort, FileRequestPayload request, CancellationToken ct)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(peerIp, peerPort, ct);
            await using var stream = client.GetStream();

            // Send request
            var envelope = new ControlMessage
            {
                Type    = MessageTypes.FileRequest,
                Payload = JsonSerializer.Serialize(request)
            };
            await SendMessageAsync(stream, envelope, ct);

            // Wait for response
            var response = await ReadMessageAsync(stream, ct);
            if (response == null) return -1;

            switch (response.Type)
            {
                case MessageTypes.FileAccept:
                    var accept = JsonSerializer.Deserialize<FileAcceptPayload>(response.Payload);
                    return accept?.TransferPort ?? -1;

                case MessageTypes.FileReject:
                    var reject = JsonSerializer.Deserialize<FileRejectPayload>(response.Payload);
                    OnError?.Invoke($"Transfer rejected: {reject?.Reason}");
                    return -1;

                default:
                    OnError?.Invoke($"Unexpected response type: {response.Type}");
                    return -1;
            }
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _listener?.Stop();
        }

        // === Internal =========================================================

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener!.AcceptTcpClientAsync(ct);
                    _ = HandleClientAsync(client, ct);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Control] Accept error: {ex.Message}");
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            try
            {
                await using var stream = client.GetStream();
                var msg = await ReadMessageAsync(stream, ct);
                if (msg == null) return;

                if (msg.Type == MessageTypes.FileRequest)
                {
                    var payload = JsonSerializer.Deserialize<FileRequestPayload>(msg.Payload);
                    if (payload == null) return;

                    // Resolve sender name from the remote endpoint
                    string senderName = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "Unknown";

                    bool accepted = false;
                    if (OnFileRequestReceived != null)
                        accepted = await OnFileRequestReceived(senderName, payload);

                    if (accepted)
                    {
                        int transferPort = GetRandomPort(50000, 60000);
                        var response = new ControlMessage
                        {
                            Type    = MessageTypes.FileAccept,
                            Payload = JsonSerializer.Serialize(new FileAcceptPayload { TransferPort = transferPort })
                        };
                        await SendMessageAsync(stream, response, ct);

                        // Notify ViewModel to start receiving on transferPort
                        // (handled externally via event wiring)
                    }
                    else
                    {
                        var response = new ControlMessage
                        {
                            Type    = MessageTypes.FileReject,
                            Payload = JsonSerializer.Serialize(new FileRejectPayload { Reason = "User declined" })
                        };
                        await SendMessageAsync(stream, response, ct);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Control] Client handler error: {ex.Message}");
            }
            finally
            {
                client.Dispose();
            }
        }

        // === Framed TCP messaging =============================================
        // Each message is prefixed with a 4-byte little-endian length header.

        private static async Task SendMessageAsync(
            NetworkStream stream, ControlMessage msg, CancellationToken ct)
        {
            byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
            byte[] length = BitConverter.GetBytes(json.Length);
            await stream.WriteAsync(length, ct);
            await stream.WriteAsync(json, ct);
            await stream.FlushAsync(ct);
        }

        private static async Task<ControlMessage?> ReadMessageAsync(
            NetworkStream stream, CancellationToken ct)
        {
            byte[] lengthBuf = new byte[4];
            int read = await ReadExactAsync(stream, lengthBuf, 4, ct);
            if (read < 4) return null;

            int length = BitConverter.ToInt32(lengthBuf, 0);
            if (length <= 0 || length > 10 * 1024 * 1024) return null; // max 10 MB control msg

            byte[] jsonBuf = new byte[length];
            read = await ReadExactAsync(stream, jsonBuf, length, ct);
            if (read < length) return null;

            return JsonSerializer.Deserialize<ControlMessage>(
                Encoding.UTF8.GetString(jsonBuf));
        }

        private static async Task<int> ReadExactAsync(
            NetworkStream stream, byte[] buffer, int count, CancellationToken ct)
        {
            int offset = 0;
            while (offset < count)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct);
                if (n == 0) return offset;
                offset += n;
            }
            return offset;
        }

        private static int GetRandomPort(int min, int max) =>
            Random.Shared.Next(min, max + 1);
    }
}
