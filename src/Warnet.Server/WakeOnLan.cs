using System.Net;
using System.Net.Sockets;
using Warnet.Core;

namespace Warnet.Server;

// Sends the Wake-on-LAN magic packet as a UDP broadcast on the warnet LAN (port 9).
// The PC wakes only if its BIOS has Wake-on-LAN on, it is on a LAN cable and has power. Tests replace SendAsync.
public class WakeOnLan
{
    public virtual async Task SendAsync(string mac)
    {
        var packet = WakeOnLanPacket.Build(mac);
        using var udp = new UdpClient { EnableBroadcast = true };
        await udp.SendAsync(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
    }
}
