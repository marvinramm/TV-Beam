using System.Buffers.Binary;
using System.Text;

namespace TvBeam.Core;

/// <summary>
/// Wire protocol shared with the Android apps (see protocol/ in the repository root).
/// Big-endian, strings in Java's "modified UTF-8" (DataOutputStream.writeUTF).
/// </summary>
public static class Proto
{
    public const int Magic = 0x54564231; // "TVB1"
    public const int Version = 1;
    public const int DefaultPort = 47800;
    public const string ServiceType = "_tvbeam._tcp.local.";

    public const byte VideoConfig = 1;
    public const byte VideoFrame = 2;
    public const byte AudioConfig = 3;
    public const byte AudioData = 4;
    public const byte Ping = 5;

    public const byte FlagKeyFrame = 1;
    public const int MaxPayload = 8 * 1024 * 1024;
    public const int KeepaliveMs = 1000;
}

public sealed class ProtocolException(string message) : IOException(message);

/// <summary>
/// Reused buffers for video frames and audio chunks, so streaming doesn't allocate new memory
/// (and keeps key frames off the large object heap).
/// </summary>
public static class BufferPool
{
    public static readonly System.Buffers.ArrayPool<byte> Shared =
        System.Buffers.ArrayPool<byte>.Create(maxArrayLength: Proto.MaxPayload, maxArraysPerBucket: 32);
}

public sealed class Packet(byte type, byte flags, long ptsUs, byte[] data, int length, bool pooled = false)
{
    private int _released;

    public Packet(byte type, byte flags, long ptsUs, byte[] data) : this(type, flags, ptsUs, data, data.Length) { }

    public byte Type { get; } = type;
    public byte Flags { get; } = flags;
    public long PtsUs { get; } = ptsUs;
    public byte[] Data { get; } = data;
    public int Length { get; } = length;
    public bool IsKeyFrame => (Flags & Proto.FlagKeyFrame) != 0;

    /// <summary>Gives a pooled buffer back once the packet was sent or dropped. Safe to call twice.</summary>
    public void Release()
    {
        if (pooled && Interlocked.Exchange(ref _released, 1) == 0) BufferPool.Shared.Return(Data);
    }
}

public sealed record ReceiverHello(
    string DeviceName, int DisplayWidth, int DisplayHeight, int MaxDecodeWidth, int MaxDecodeHeight);

public static class Wire
{
    public static void WriteSenderHello(Stream output, string deviceName)
    {
        var buffer = new MemoryStream();
        WriteInt(buffer, Proto.Magic);
        WriteInt(buffer, Proto.Version);
        WriteUtf(buffer, deviceName.Length > 100 ? deviceName[..100] : deviceName);
        buffer.WriteTo(output);
        output.Flush();
    }

    public static string ReadSenderHello(Stream input)
    {
        ReadMagicAndVersion(input);
        return ReadUtf(input);
    }

    public static void WriteReceiverHello(Stream output, ReceiverHello hello)
    {
        var buffer = new MemoryStream();
        WriteInt(buffer, Proto.Magic);
        WriteInt(buffer, Proto.Version);
        WriteUtf(buffer, hello.DeviceName);
        WriteInt(buffer, hello.DisplayWidth);
        WriteInt(buffer, hello.DisplayHeight);
        WriteInt(buffer, hello.MaxDecodeWidth);
        WriteInt(buffer, hello.MaxDecodeHeight);
        buffer.WriteTo(output);
        output.Flush();
    }

    public static ReceiverHello ReadReceiverHello(Stream input)
    {
        ReadMagicAndVersion(input);
        return new ReceiverHello(ReadUtf(input), ReadInt(input), ReadInt(input), ReadInt(input), ReadInt(input));
    }

    public static void WritePacket(Stream output, Packet packet)
    {
        Span<byte> header = stackalloc byte[14];
        header[0] = packet.Type;
        header[1] = packet.Flags;
        BinaryPrimitives.WriteInt64BigEndian(header[2..], packet.PtsUs);
        BinaryPrimitives.WriteInt32BigEndian(header[10..], packet.Length);
        output.Write(header);
        output.Write(packet.Data, 0, packet.Length);
    }

    public static Packet ReadPacket(Stream input)
    {
        Span<byte> header = stackalloc byte[14];
        input.ReadExactly(header);
        var length = BinaryPrimitives.ReadInt32BigEndian(header[10..]);
        if (length is < 0 or > Proto.MaxPayload) throw new ProtocolException($"invalid packet length {length}");
        var data = new byte[length];
        input.ReadExactly(data);
        return new Packet(header[0], header[1], BinaryPrimitives.ReadInt64BigEndian(header[2..]), data);
    }

    public static byte[] EncodeVideoConfig(int width, int height, byte[] csd)
    {
        var data = new byte[8 + csd.Length];
        BinaryPrimitives.WriteInt32BigEndian(data, width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), height);
        csd.CopyTo(data, 8);
        return data;
    }

    public static (int Width, int Height, byte[] Csd) DecodeVideoConfig(byte[] data)
    {
        if (data.Length < 8) throw new ProtocolException("video config too short");
        return (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4)), data[8..]);
    }

    public static byte[] EncodeAudioConfig(int sampleRate, int channels)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(data, sampleRate);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), channels);
        return data;
    }

    private static void ReadMagicAndVersion(Stream input)
    {
        if (ReadInt(input) != Proto.Magic) throw new ProtocolException("not a TV Beam peer");
        var version = ReadInt(input);
        if (version != Proto.Version)
            throw new ProtocolException($"incompatible TV Beam version {version} (expected {Proto.Version})");
    }

    private static void WriteInt(Stream s, int value)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, value);
        s.Write(b);
    }

    private static int ReadInt(Stream s)
    {
        Span<byte> b = stackalloc byte[4];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadInt32BigEndian(b);
    }

    /// <summary>Java modified UTF-8: U+0000 as C0 80, supplementary chars as two 3-byte surrogates.</summary>
    internal static void WriteUtf(Stream s, string value)
    {
        var bytes = new List<byte>(value.Length + 8);
        foreach (var c in value)
        {
            if (c is >= '\u0001' and <= '\u007F') bytes.Add((byte)c);
            else if (c <= '߿')
            {
                bytes.Add((byte)(0xC0 | (c >> 6)));
                bytes.Add((byte)(0x80 | (c & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xE0 | (c >> 12)));
                bytes.Add((byte)(0x80 | ((c >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (c & 0x3F)));
            }
        }
        if (bytes.Count > 65535) throw new ProtocolException("string too long");
        s.WriteByte((byte)(bytes.Count >> 8));
        s.WriteByte((byte)bytes.Count);
        s.Write(bytes.ToArray());
    }

    internal static string ReadUtf(Stream s)
    {
        Span<byte> len = stackalloc byte[2];
        s.ReadExactly(len);
        var bytes = new byte[(len[0] << 8) | len[1]];
        s.ReadExactly(bytes);
        var sb = new StringBuilder(bytes.Length);
        for (var i = 0; i < bytes.Length;)
        {
            int b = bytes[i];
            if (b < 0x80) { sb.Append((char)b); i += 1; }
            else if ((b & 0xE0) == 0xC0 && i + 1 < bytes.Length)
            {
                sb.Append((char)(((b & 0x1F) << 6) | (bytes[i + 1] & 0x3F))); i += 2;
            }
            else if ((b & 0xF0) == 0xE0 && i + 2 < bytes.Length)
            {
                sb.Append((char)(((b & 0x0F) << 12) | ((bytes[i + 1] & 0x3F) << 6) | (bytes[i + 2] & 0x3F))); i += 3;
            }
            else throw new ProtocolException("malformed modified UTF-8");
        }
        return sb.ToString();
    }
}
