using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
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
    /// Thread-safe: peers live in a ConcurrentDictionary keyed by session GUID.
    /// Multiple instances on the same machine can bind the discovery port at once
    /// (SO_REUSEADDR), which makes local two-instance testing possible.
    /// </summary>
    public sealed class DiscoveryService : IDisposable
    {
        // === Configuration ====================================================
        public const int DiscoveryPort     = 45678;
        private const int HeartbeatIntervalMs = 2_000;
        private const int ExpiryMs            = 15_000;  // tolerate a long Wi-Fi hiccup before dropping a peer
        private const int SweepIntervalMs     = 2_000;

        private sealed class PeerEntry
        {
            public string Name = string.Empty;
            public string Ip = string.Empty;
            public int Port;
            public long LastSeenTicks;
        }

        // === State ============================================================
        private readonly ConcurrentDictionary<Guid, PeerEntry> _peers = new();
        private UdpClient? _receiver;
        private UdpClient? _sender;
        private CancellationTokenSource? _cts;
        private volatile bool _started;

        private volatile string _localName = string.Empty;
        private int _listeningPort;
        private Guid _sessionId;
        private string _localIp = "127.0.0.1";
        private int _announceRequested;

        /// <summary>Raised from a background thread whenever the peer list changes.</summary>
        public event Action? PeersChanged;

        /// <summary>Local IPv4 address advertised in heartbeats (for display).</summary>
        public string LocalIpAddress => _localIp;

        /// <summary>Session id of this instance; peers with the same id are ignored.</summary>
        public Guid SessionId => _sessionId;

        // === Public API =======================================================

        /// <summary>
        /// Starts broadcasting and listening for heartbeats.
        /// Throws <see cref="InvalidOperationException"/> when the discovery port cannot be opened.
        /// </summary>
        public void Start(string displayName, int controlPort)
        {
            if (_started) throw new InvalidOperationException("Discovery is already running.");

            _localName = displayName;
            _listeningPort = controlPort;
            _sessionId = Guid.NewGuid();
            _localIp = NetworkHelper.GetLocalIpAddress();

            // Receiver socket. ReuseAddress lets several instances share UDP port 45678.
            var receiver = new UdpClient();
            try
            {
                receiver.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                receiver.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                receiver.EnableBroadcast = true;
            }
            catch (Exception ex)
            {
                receiver.Dispose();
                throw new InvalidOperationException(
                    $"Could not listen for peers on UDP port {DiscoveryPort}. " +
                    "Another program may be using it.", ex);
            }

            // Sender socket on an ephemeral port.
            UdpClient sender;
            try
            {
                sender = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
                sender.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            }
            catch (Exception ex)
            {
                receiver.Dispose();
                throw new InvalidOperationException("Could not open the discovery broadcast socket.", ex);
            }

            var cts = new CancellationTokenSource();
            _receiver = receiver;
            _sender = sender;
            _cts = cts;
            _started = true;

            _ = Task.Run(() => BroadcastLoopAsync(cts.Token));
            _ = Task.Run(() => ReceiveLoopAsync(receiver, cts.Token));
            _ = Task.Run(() => ExpiryLoopAsync(cts.Token));
        }

        /// <summary>Changes the advertised name and announces it immediately.</summary>
        public void UpdateDisplayName(string newName)
        {
            _localName = newName;
            Interlocked.Exchange(ref _announceRequested, 1);
        }

        /// <summary>Returns a snapshot of the peers seen within the expiry window.</summary>
        public List<User> GetPeers()
        {
            var list = new List<User>();
            long cutoff = DateTime.UtcNow.Ticks - TimeSpan.FromMilliseconds(ExpiryMs).Ticks;

            foreach (var kvp in _peers)
            {
                if (kvp.Key == _sessionId) continue;
                var e = kvp.Value;
                lock (e)
                {
                    if (e.LastSeenTicks < cutoff) continue;
                    list.Add(new User
                    {
                        Name = e.Name,
                        IpAddress = e.Ip,
                        ListeningPort = e.Port,
                        UniqueSessionId = kvp.Key,
                        LastSeen = new DateTime(e.LastSeenTicks, DateTimeKind.Utc)
                    });
                }
            }

            return list
                .OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(u => u.IpAddress, StringComparer.Ordinal)
                .ToList();
        }

        public void Dispose()
        {
            if (!_started) return;
            _started = false;

            var cts = _cts;
            _cts = null;
            try { cts?.Cancel(); } catch { /* ignore */ }
            try { _receiver?.Dispose(); } catch { /* ignore */ }
            try { _sender?.Dispose(); } catch { /* ignore */ }
            _receiver = null;
            _sender = null;
        }

        // === Internal =========================================================

        private async Task BroadcastLoopAsync(CancellationToken ct)
        {
            var endpoints = NetworkHelper.GetBroadcastAddresses()
                .Select(ip => new IPEndPoint(ip, DiscoveryPort))
                .ToArray();

            while (!ct.IsCancellationRequested)
            {
                await SendHeartbeatAsync(endpoints, ct).ConfigureAwait(false);

                // Sleep for the heartbeat interval, but wake up early when an
                // immediate announcement was requested (rename / new peer seen).
                for (int waited = 0; waited < HeartbeatIntervalMs; waited += 150)
                {
                    if (Interlocked.Exchange(ref _announceRequested, 0) == 1) break;
                    try { await Task.Delay(150, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }

        private async Task SendHeartbeatAsync(IPEndPoint[] endpoints, CancellationToken ct)
        {
            var sender = _sender;
            if (sender == null) return;

            var msg = new HeartbeatMessage
            {
                Name = _localName,
                Ip = _localIp,
                ListeningPort = _listeningPort,
                UniqueSessionId = _sessionId.ToString()
            };
            byte[] data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg, ProtocolJson.Options));

            foreach (var endpoint in endpoints)
            {
                if (ct.IsCancellationRequested) return;
                try
                {
                    await sender.SendAsync(data, data.Length, endpoint).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    Debug.WriteLine($"[Discovery] Broadcast to {endpoint} failed: {ex.Message}");
                }
            }
        }

        private async Task ReceiveLoopAsync(UdpClient receiver, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var result = await receiver.ReceiveAsync(ct).ConfigureAwait(false);
                    string json = Encoding.UTF8.GetString(result.Buffer);
                    var hb = JsonSerializer.Deserialize<HeartbeatMessage>(json, ProtocolJson.Options);
                    if (hb == null) continue;

                    if (!Guid.TryParse(hb.UniqueSessionId, out Guid sid)) continue;
                    if (sid == _sessionId) continue; // ignore our own broadcast

                    string name = (hb.Name ?? string.Empty).Trim();
                    if (name.Length == 0 || name.Length > 64) continue;
                    if (hb.ListeningPort <= 0 || hb.ListeningPort > 65535) continue;

                    // Trust the packet's source address, except when Windows delivers a local
                    // broadcast copy over loopback: then prefer the self-reported LAN address.
                    string sourceIp = result.RemoteEndPoint.Address.ToString();
                    if (sourceIp.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase))
                        sourceIp = sourceIp.Substring(7);

                    string ip = sourceIp;
                    if (IPAddress.IsLoopback(result.RemoteEndPoint.Address) &&
                        IPAddress.TryParse((hb.Ip ?? string.Empty).Trim(), out var advertised) &&
                        advertised.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(advertised) &&
                        !advertised.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        ip = advertised.ToString();
                    }

                    bool isNew = !_peers.ContainsKey(sid);
                    var entry = _peers.GetOrAdd(sid, _ => new PeerEntry());
                    lock (entry)
                    {
                        entry.Name = name;
                        entry.Ip = ip;
                        entry.Port = hb.ListeningPort;
                        entry.LastSeenTicks = DateTime.UtcNow.Ticks;
                    }

                    // Reply quickly so a newly started peer discovers us within a fraction of a second.
                    if (isNew) Interlocked.Exchange(ref _announceRequested, 1);

                    RaisePeersChanged();
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    // A single malformed datagram must never stop discovery.
                    Debug.WriteLine($"[Discovery] Receive error: {ex.Message}");
                }
            }
        }

        private async Task ExpiryLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(SweepIntervalMs, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }

                long cutoff = DateTime.UtcNow.Ticks - TimeSpan.FromMilliseconds(ExpiryMs).Ticks;
                bool removed = false;

                foreach (var kvp in _peers)
                {
                    bool expired;
                    lock (kvp.Value) expired = kvp.Value.LastSeenTicks < cutoff;
                    if (expired && _peers.TryRemove(kvp.Key, out _)) removed = true;
                }

                if (removed) RaisePeersChanged();
            }
        }

        private void RaisePeersChanged()
        {
            try { PeersChanged?.Invoke(); }
            catch (Exception ex) { Debug.WriteLine($"[Discovery] PeersChanged handler failed: {ex.Message}"); }
        }
    }
}
