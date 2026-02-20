using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LanTransfer.Models;
using LanTransfer.Protocol;

namespace LanTransfer.Networking
{
    /// <summary>
    /// Handles UDP heartbeat broadcast and peer discovery.
    /// Thread-safe: the user list is a ConcurrentDictionary keyed by session GUID.
    /// </summary>
    public class DiscoveryService : IDisposable
    {
        // === Configuration ====================================================
        private const int BroadcastPort         = 45678;
        private const int HeartbeatIntervalMs   = 5_000;   // 5 s
        private const int ExpiryMs              = 15_000;  // 15 s

        // === State ============================================================
        private readonly ConcurrentDictionary<Guid, User> _peers = new();
        private UdpClient? _udpSender;
        private UdpClient? _udpReceiver;
        private CancellationTokenSource? _cts;

        private string _localName    = string.Empty;
        private int    _listeningPort;
        private Guid   _sessionId;
        private string _localIp      = string.Empty;

        /// <summary>Raised on the UI thread when the peer list changes.</summary>
        public event Action? PeersChanged;

        // === Public API =======================================================

        /// <summary>
        /// Starts broadcasting and listening for heartbeats.
        /// </summary>
        public void Start(string displayName, int controlPort)
        {
            _localName     = displayName;
            _listeningPort = controlPort;
            _sessionId     = Guid.NewGuid();
            _localIp       = GetLocalIpAddress();

            _cts = new CancellationTokenSource();

            // Sender: broadcast heartbeat
            _udpSender = new UdpClient { EnableBroadcast = true };
            _ = BroadcastLoopAsync(_cts.Token);

            // Receiver: listen for heartbeats
            _udpReceiver = new UdpClient(BroadcastPort);
            _udpReceiver.EnableBroadcast = true;
            _ = ReceiveLoopAsync(_cts.Token);

            // Expiry sweep
            _ = ExpiryLoopAsync(_cts.Token);
        }

        /// <summary>Returns a snapshot of the current peer list.</summary>
        public List<User> GetPeers() =>
            _peers.Values
                  .Where(u => u.UniqueSessionId != _sessionId)
                  .OrderBy(u => u.Name)
                  .ToList();

        public void Dispose()
        {
            _cts?.Cancel();
            _udpSender?.Dispose();
            _udpReceiver?.Dispose();
        }

        // === Internal =========================================================

        private async Task BroadcastLoopAsync(CancellationToken ct)
        {
            var endpoint = new IPEndPoint(IPAddress.Broadcast, BroadcastPort);
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var msg = new HeartbeatMessage
                    {
                        Name           = _localName,
                        Ip             = _localIp,
                        ListeningPort  = _listeningPort,
                        UniqueSessionId = _sessionId.ToString()
                    };
                    byte[] data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
                    await _udpSender!.SendAsync(data, data.Length, endpoint);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Discovery] Broadcast error: {ex.Message}");
                }
                await Task.Delay(HeartbeatIntervalMs, ct).ConfigureAwait(false);
            }
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var result = await _udpReceiver!.ReceiveAsync(ct);
                    string json = Encoding.UTF8.GetString(result.Buffer);
                    var hb = JsonSerializer.Deserialize<HeartbeatMessage>(json);
                    if (hb == null) continue;

                    if (!Guid.TryParse(hb.UniqueSessionId, out Guid sid)) continue;
                    if (sid == _sessionId) continue; // ignore self

                    _peers.AddOrUpdate(sid,
                        _ => new User
                        {
                            Name            = hb.Name,
                            IpAddress       = hb.Ip,
                            ListeningPort   = hb.ListeningPort,
                            UniqueSessionId = sid,
                            LastSeen        = DateTime.UtcNow
                        },
                        (_, existing) =>
                        {
                            existing.Name          = hb.Name;
                            existing.IpAddress     = hb.Ip;
                            existing.ListeningPort = hb.ListeningPort;
                            existing.LastSeen      = DateTime.UtcNow;
                            return existing;
                        });

                    PeersChanged?.Invoke();
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Discovery] Receive error: {ex.Message}");
                }
            }
        }

        private async Task ExpiryLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(5_000, ct).ConfigureAwait(false);
                var cutoff = DateTime.UtcNow.AddMilliseconds(-ExpiryMs);
                bool removed = false;
                foreach (var kvp in _peers)
                {
                    if (kvp.Value.LastSeen < cutoff)
                    {
                        _peers.TryRemove(kvp.Key, out _);
                        removed = true;
                    }
                }
                if (removed) PeersChanged?.Invoke();
            }
        }

        /// <summary>
        /// Gets the first non-loopback IPv4 address on an active network interface.
        /// </summary>
        private static string GetLocalIpAddress()
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                        return addr.Address.ToString();
                }
            }
            return "127.0.0.1";
        }
    }
}
