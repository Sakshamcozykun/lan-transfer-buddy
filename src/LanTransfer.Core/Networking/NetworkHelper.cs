using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LanTransfer.Networking
{
    /// <summary>Helpers for picking sensible local IPv4 addresses and broadcast targets.</summary>
    public static class NetworkHelper
    {
        /// <summary>
        /// Returns the most likely LAN IPv4 address of this machine. Prefers physical
        /// adapters that have a default gateway and avoids common virtual adapters.
        /// Falls back to 127.0.0.1 when nothing better is available.
        /// </summary>
        public static string GetLocalIpAddress()
        {
            try
            {
                string? best = null;
                int bestScore = int.MinValue;

                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    IPInterfaceProperties props;
                    try { props = ni.GetIPProperties(); }
                    catch { continue; }

                    bool hasGateway = false;
                    try
                    {
                        foreach (var gw in props.GatewayAddresses)
                        {
                            if (gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                                !gw.Address.Equals(IPAddress.Any))
                            {
                                hasGateway = true;
                                break;
                            }
                        }
                    }
                    catch { /* ignore adapters that fail to report gateways */ }

                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address)) continue;

                        byte[] b = ua.Address.GetAddressBytes();
                        bool apipa = b[0] == 169 && b[1] == 254;

                        int score = 0;
                        if (hasGateway) score += 100;
                        if (!apipa) score += 20;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                            ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 10;

                        string desc = (ni.Name + " " + ni.Description).ToLowerInvariant();
                        // Phones expose cellular modems as rmnet/ccmni/pdp interfaces. Even when
                        // they have a default gateway they are useless for LAN discovery, so
                        // prefer Wi-Fi there and never let cellular outscore a local network.
                        if (desc.Contains("wlan") || desc.Contains("wifi") || desc.Contains("wi-fi") ||
                            desc.Contains("wireless")) score += 30;
                        if (desc.Contains("rmnet") || desc.Contains("ccmni") || desc.Contains("pdp") ||
                            desc.Contains("radio") || desc.Contains("cell") || desc.Contains("wwan"))
                        {
                            score -= 100;
                        }
                        if (desc.Contains("virtual") || desc.Contains("vethernet") ||
                            desc.Contains("vmware") || desc.Contains("virtualbox") ||
                            desc.Contains("hyper-v") || desc.Contains("wsl") ||
                            desc.Contains("tailscale") || desc.Contains("zerotier") ||
                            desc.Contains("docker") || desc.Contains("veth") ||
                            desc.Contains("virbr") || desc.Contains("podman") ||
                            desc.Contains("bridge") || desc.Contains("wireguard") ||
                            desc.Contains("loopback") || desc.Contains("bluetooth"))
                        {
                            score -= 60;
                        }
                        if (apipa) score -= 40;

                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = ua.Address.ToString();
                        }
                    }
                }

                return best ?? "127.0.0.1";
            }
            catch
            {
                return "127.0.0.1";
            }
        }

        /// <summary>
        /// Returns the limited broadcast address plus every subnet-directed broadcast
        /// address for active IPv4 interfaces. Sending heartbeats to all of them makes
        /// discovery reliable across adapters and on machines with several NICs.
        /// </summary>
        public static IReadOnlyList<IPAddress> GetBroadcastAddresses()
        {
            var results = new List<IPAddress> { IPAddress.Broadcast };

            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    string iface = (ni.Name + " " + ni.Description).ToLowerInvariant();
                    if (iface.Contains("rmnet") || iface.Contains("ccmni") || iface.Contains("pdp") ||
                        (iface.Contains("wwan") && !iface.Contains("wlan"))) continue;

                    IPInterfaceProperties props;
                    try { props = ni.GetIPProperties(); }
                    catch { continue; }

                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (ua.IPv4Mask == null) continue;

                        byte[] ip = ua.Address.GetAddressBytes();
                        byte[] mask = ua.IPv4Mask.GetAddressBytes();
                        if (ip.Length != 4 || mask.Length != 4) continue;

                        byte[] bc = new byte[4];
                        bool allOnes = true, allZeros = true;
                        for (int i = 0; i < 4; i++)
                        {
                            bc[i] = (byte)(ip[i] | ~mask[i]);
                            if (mask[i] != 255) allOnes = false;
                            if (mask[i] != 0) allZeros = false;
                        }

                        if (allOnes || allZeros) continue; // /32 or /0 have no useful broadcast
                        var addr = new IPAddress(bc);
                        if (!results.Contains(addr)) results.Add(addr);
                    }
                }
            }
            catch
            {
                // Keep the limited broadcast address at minimum.
            }

            return results;
        }
    }
}
