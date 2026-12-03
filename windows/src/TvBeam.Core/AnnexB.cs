namespace TvBeam.Core;

/// <summary>
/// One encoded video frame in Annex-B format (4-byte start codes, no access unit delimiters).
/// <see cref="Buffer"/> comes from <see cref="BufferPool"/>; whoever sends it returns it.
/// </summary>
public readonly record struct EncodedFrame(byte[] Buffer, int Length, bool IsKeyFrame, byte[]? Sps, byte[]? Pps);

/// <summary>
/// Splits an Annex-B H.264 byte stream into frames. Every frame must start with an access unit
/// delimiter (FFmpeg: -bsf:v h264_metadata=aud=insert), which is how frame boundaries are found
/// without parsing slice headers. Some encoders (Media Foundation) write their own delimiters as
/// well; a delimiter only ends a frame once that frame has a slice.
///
/// The NAL units of a frame are only located inside the read buffer and copied once, directly into
/// a pooled output buffer, so reading costs no allocations per frame.
/// </summary>
public static class AnnexBReader
{
    private const int NalAud = 9, NalSps = 7, NalPps = 8, NalIdr = 5;
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    private readonly record struct Nal(int Start, int End, int Type); // payload range in the buffer

    public static IEnumerable<EncodedFrame> ReadFrames(Stream input)
    {
        var buffer = new byte[1 << 20];
        var length = 0;        // valid bytes in buffer
        var open = -1;         // payload start of the NAL being collected
        var scan = 0;          // where to look for the next start code
        var nals = new List<Nal>(16); // complete NAL units of the current frame

        while (true)
        {
            var found = FindStartCode(buffer, scan, length);
            if (found >= 0 && found + 3 < length)
            {
                if (open >= 0) nals.Add(MakeNal(buffer, open, found));
                var type = buffer[found + 3] & 0x1F;
                if (type == NalAud && HasSlice(nals))
                {
                    yield return Build(buffer, nals);
                    nals.Clear();
                }
                open = found + 3;
                scan = open;
                continue;
            }

            // Need more data. Keep the current frame's NAL units and the open one; drop the rest.
            var keepFrom = nals.Count > 0 ? nals[0].Start : open >= 0 ? open : Math.Max(0, length - 3);
            keepFrom = Math.Min(keepFrom, Math.Max(0, length - 3)); // a start code may be split
            if (open >= 0) keepFrom = Math.Min(keepFrom, open);
            if (keepFrom > 0)
            {
                System.Buffer.BlockCopy(buffer, keepFrom, buffer, 0, length - keepFrom);
                length -= keepFrom;
                for (var i = 0; i < nals.Count; i++)
                    nals[i] = nals[i] with { Start = nals[i].Start - keepFrom, End = nals[i].End - keepFrom };
                if (open >= 0) open -= keepFrom;
            }
            scan = Math.Max(open >= 0 ? open : 0, length - 3);
            if (length == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);

            var read = input.Read(buffer, length, buffer.Length - length);
            if (read <= 0)
            {
                if (open >= 0 && open < length) nals.Add(MakeNal(buffer, open, length));
                if (HasSlice(nals)) yield return Build(buffer, nals);
                yield break;
            }
            length += read;
        }
    }

    private static Nal MakeNal(byte[] b, int start, int end)
    {
        while (end > start && b[end - 1] == 0) end--; // trailing zeros = first byte of a 4-byte start code
        return new Nal(start, end, end > start ? b[start] & 0x1F : -1);
    }

    private static bool HasSlice(List<Nal> nals)
    {
        foreach (var n in nals) if (n.Type is >= 1 and <= 5) return true;
        return false;
    }

    private static EncodedFrame Build(byte[] b, List<Nal> nals)
    {
        var size = 0;
        foreach (var n in nals) if (n.Type != NalAud && n.End > n.Start) size += 4 + n.End - n.Start;
        var output = BufferPool.Shared.Rent(size);
        var pos = 0;
        bool key = false;
        byte[]? sps = null, pps = null;
        foreach (var n in nals)
        {
            if (n.Type == NalAud || n.End <= n.Start) continue;
            StartCode.CopyTo(output, pos);
            System.Buffer.BlockCopy(b, n.Start, output, pos + 4, n.End - n.Start);
            pos += 4 + n.End - n.Start;
            if (n.Type == NalIdr) key = true;
            else if (n.Type == NalSps) sps ??= b[n.Start..n.End];
            else if (n.Type == NalPps) pps ??= b[n.Start..n.End];
        }
        return new EncodedFrame(output, pos, key, sps, pps);
    }

    private static int FindStartCode(byte[] b, int from, int to)
    {
        // Span.IndexOf is vectorised: jump from one 0x01 byte to the next instead of checking every byte.
        var span = b.AsSpan(0, to);
        for (var i = Math.Max(from + 2, 2); i < to;)
        {
            var next = span[i..].IndexOf((byte)1);
            if (next < 0) return -1;
            i += next;
            if (b[i - 1] == 0 && b[i - 2] == 0) return i - 2;
            i++;
        }
        return -1;
    }

    /// <summary>SPS and PPS with 4-byte start codes: the codec configuration sent to the TV.</summary>
    public static byte[] JoinConfig(byte[] sps, byte[] pps)
    {
        var output = new byte[8 + sps.Length + pps.Length];
        StartCode.CopyTo(output, 0);
        sps.CopyTo(output, 4);
        StartCode.CopyTo(output, 4 + sps.Length);
        pps.CopyTo(output, 8 + sps.Length);
        return output;
    }
}
