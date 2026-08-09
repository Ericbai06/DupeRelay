using System;
using System.Net;
using System.Net.Sockets;

namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
{
    internal static class LanAddressResolver
    {
        // Riptide's UDP transport only accepts literal IP addresses (see
        // Riptide.Transports.Udp.UdpClient.ParseHostAddress), so a hostname
        // (LAN machine name, Tailscale MagicDNS name, etc.) typed into the
        // host or join address field must be resolved to a literal IP here
        // before it reaches Riptide.
        internal static bool TryResolveLiteralAddress(
            string address, out IPAddress resolved)
        {
            resolved = null;
            if (string.IsNullOrWhiteSpace(address))
                return false;
            address = address.Trim();
            if (IPAddress.TryParse(address, out resolved))
                return true;
            try
            {
                IPAddress[] candidates = Dns.GetHostAddresses(address);
                foreach (IPAddress candidate in candidates)
                {
                    if (candidate.AddressFamily == AddressFamily.InterNetwork)
                    {
                        resolved = candidate;
                        return true;
                    }
                }
                if (candidates.Length > 0)
                {
                    resolved = candidates[0];
                    return true;
                }
            }
            catch (SocketException)
            {
            }
            catch (ArgumentException)
            {
            }
            return false;
        }
    }
}
