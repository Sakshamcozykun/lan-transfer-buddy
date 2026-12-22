using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;

namespace LanTransfer.Utils
{
    /// <summary>
    /// Post-transfer speed diagnostics: compares the measured average throughput with the
    /// speed reported by active network adapters and points at the likely ceiling.
    /// </summary>
    public static class SpeedDiagnostics
    {
        public static string Analyze(long bytes, TimeSpan elapsed, bool isReceive)
        {
            if (bytes <= 0 || elapsed.TotalSeconds <= 0) return "Diagnostics: nothing transferred.";

            double bytesPerSecond = bytes / elapsed.TotalSeconds;
            double mibPerSecond = bytesPerSecond / (1024.0 * 1024.0);
            string direction = isReceive ? "receive" : "send";
            var notes = new List<string> { $"avg {mibPerSecond:0.0} MiB/s ({direction})" };

            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();

                bool vpn = all.Any(n => n.OperationalStatus == OperationalStatus.Up &&
                    (((n.Description ?? string.Empty).IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0) ||
                     ((n.Name ?? string.Empty).IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0)));
                if (vpn) notes.Add("a VPN adapter is up — encrypted tunnels outside this app often cap LAN speed");

                var links = all.Where(n => n.OperationalStatus == OperationalStatus.Up &&
                                           n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                           n.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                                           n.Speed > 0)
                               .OrderByDescending(n => n.Speed)
                               .ToList();
                if (links.Count == 0) return "Diagnostics: " + string.Join("; ", notes) + ".";

                NetworkInterface best = links[0];
                bool wireless = best.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                double linkBits = best.Speed;
                double linkMib = linkBits / 8.0 / (1024.0 * 1024.0);
                double utilisation = linkMib > 0 ? mibPerSecond / linkMib : 0;

                notes.Add($"{(wireless ? "Wi-Fi" : "wired")} link {linkBits / 1_000_000.0:0} Mbps (~{linkMib:0} MiB/s), {utilisation * 100:0}% of link rate");
                if (links.Count > 1) notes.Add($"{links.Count} active adapters");

                if (wireless)
                {
                    if (linkBits <= 200_000_000)
                        notes.Add("link looks like 2.4 GHz or legacy Wi-Fi (<=200 Mbps) — 5/6 GHz is much faster");
                    else if (utilisation < 0.45)
                        notes.Add("airtime/signal is the likely ceiling: the AP serves both devices, and a half-duplex radio pays twice");
                }
                else if (utilisation < 0.45 && linkBits >= 1_000_000_000)
                {
                    notes.Add("well below link rate — check disk speed, CPU, or whether traffic leaves through a slower route");
                }
                else if (utilisation >= 0.7)
                {
                    notes.Add("close to link rate — the network is the limit");
                }
            }
            catch
            {
                /* adapter info is best-effort */
            }

            return "Diagnostics: " + string.Join("; ", notes) + ".";
        }
    }
}
