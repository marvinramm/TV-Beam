using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace TvBeam.Core;

/// <summary>
/// UDP discovery (same as the phone app): a query to the broadcast address and to every address of
/// the local /24 subnets; TVs answer with name and TCP port. Works where mDNS multicast is filtered.
/// Query:  magic | version | 1          Answer: magic | version | 2 | port (i32) | name (modified UTF-8)
/// </summary>
public static class UdpDiscovery
{
    public const int Port = 47801;
    private const byte Query = 1, Answer = 2;

    public static byte[] BuildQuery()
    {
        var ms = new MemoryStream();
        WriteInt(ms, Proto.Magic);
        WriteInt(ms, Proto.Version);
        ms.WriteByte(Query);
        return ms.ToArray();
    }

    public static byte[] BuildAnswer(string name, int port)
    {
        var ms = new MemoryStream();
        WriteInt(ms, Proto.Magic);
        WriteInt(ms, Proto.Version);
        ms.WriteByte(Answer);
        WriteInt(ms, port);
        Wire.WriteUtf(ms, name);
        return ms.ToArray();
    }

    public static (string Name, int Port)? ParseAnswer(byte[] data)
    {
        try
        {
            var ms = new MemoryStream(data);
            if (ReadInt(ms) != Proto.Magic) return null;
            ReadInt(ms); // version: listed anyway, a mismatch is reported when connecting
            if (ms.ReadByte() != Answer) return null;
            var port = ReadInt(ms);
            var name = Wire.ReadUtf(ms);
            return port is > 0 and <= 65535 ? (name, port) : null;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or ProtocolException)
        {
            return null;
        }
    }

    /// <summary>Addresses to query: broadcasts plus every neighbour in the local /24 networks.</summary>
    public static IEnumerable<IPAddress> QueryTargets()
    {
        var targets = new HashSet<IPAddress> { IPAddress.Broadcast };
        NetworkInterface[] interfaces;
        try { interfaces = NetworkInterface.GetAllNetworkInterfaces(); } catch (NetworkInformationException) { return targets; }
        foreach (var nif in interfaces)
        {
            if (nif.OperationalStatus != OperationalStatus.Up) continue;
            if (nif.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp) continue;
            foreach (var ua in nif.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(ua.Address)) continue;
                var bytes = ua.Address.GetAddressBytes();
                var prefix = ua.PrefixLength;
                if (prefix is < 16 or > 30) continue;
                var mask = uint.MaxValue << (32 - prefix);
                var ip = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
                targets.Add(ToAddress(ip | ~mask));
                for (var i = 1; i < 255; i++)
                    if (i != bytes[3]) targets.Add(new IPAddress(new[] { bytes[0], bytes[1], bytes[2], (byte)i }));
            }
        }
        return targets;
    }

    private static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static IPAddress ToAddress(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);

    private static void WriteInt(Stream s, int v)
    {
        s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
    }

    private static int ReadInt(Stream s)
    {
        Span<byte> b = stackalloc byte[4];
        s.ReadExactly(b);
        return b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3];
    }
}
