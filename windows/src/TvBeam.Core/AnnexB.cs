namespace TvBeam.Core;

/// <summary>One H.264 access unit (= one video frame) as a list of NAL units without start codes.</summary>
public sealed class AccessUnit(List<byte[]> nals)
{
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    public IReadOnlyList<byte[]> Nals { get; } = nals;
    public bool IsKeyFrame => Nals.Any(n => NalType(n) == 5);

    /// <summary>Contains at least one slice (NAL types 1-5), i.e. an actual picture.</summary>
    public bool HasPicture => Nals.Any(IsSlice);

    public static bool IsSlice(byte[] nal) => NalType(nal) is >= 1 and <= 5;
    public byte[]? Sps => Nals.FirstOrDefault(n => NalType(n) == 7);
    public byte[]? Pps => Nals.FirstOrDefault(n => NalType(n) == 8);

    public static int NalType(byte[] nal) => nal.Length == 0 ? -1 : nal[0] & 0x1F;

    /// <summary>All NAL units except access unit delimiters, each prefixed with a 4-byte start code.</summary>
    public byte[] ToAnnexB() => Join(Nals.Where(n => NalType(n) != 9));

    public static byte[] Join(IEnumerable<byte[]> nals)
    {
        var output = new MemoryStream();
        foreach (var nal in nals)
        {
            output.Write(StartCode);
            output.Write(nal);
        }
        return output.ToArray();
    }
}

/// <summary>
/// Splits an Annex-B H.264 byte stream into access units. The stream must start every access unit
/// with an access unit delimiter (FFmpeg: -bsf:v h264_metadata=aud=insert), which is how frame
/// boundaries are found without parsing slice headers. Some encoders (Media Foundation) write their
/// own delimiters as well; a delimiter only starts a new access unit once the current one has a slice.
/// </summary>
public static class AnnexBReader
{
    public static IEnumerable<AccessUnit> ReadAccessUnits(Stream input)
    {
        var current = new List<byte[]>();
        foreach (var nal in ReadNals(input))
        {
            if (AccessUnit.NalType(nal) == 9)
            {
                if (current.Any(AccessUnit.IsSlice))
                {
                    yield return new AccessUnit(current);
                    current = [nal];
                }
                else if (!current.Any(n => AccessUnit.NalType(n) == 9))
                {
                    current.Insert(0, nal);
                }
                // else: duplicate delimiter (or only SPS/PPS so far): keep collecting
            }
            else
            {
                current.Add(nal);
            }
        }
        if (current.Any(AccessUnit.IsSlice)) yield return new AccessUnit(current);
    }

    public static IEnumerable<byte[]> ReadNals(Stream input)
    {
        var buffer = new byte[1 << 20];
        var length = 0;   // valid bytes in buffer
        var nalStart = -1; // first byte after the start code of the NAL being collected
        var scan = 0;     // where to continue looking for the next start code

        while (true)
        {
            var found = FindStartCode(buffer, scan, length);
            if (found >= 0)
            {
                if (nalStart >= 0) yield return Slice(buffer, nalStart, found);
                nalStart = found + 3;
                scan = nalStart;
                continue;
            }

            // Need more data: drop consumed bytes, keep the open NAL (and a possible partial start code).
            var keepFrom = nalStart >= 0 ? nalStart : Math.Max(0, length - 3);
            if (keepFrom > 0)
            {
                Buffer.BlockCopy(buffer, keepFrom, buffer, 0, length - keepFrom);
                length -= keepFrom;
                scan = Math.Max(0, scan - keepFrom);
                if (nalStart >= 0) nalStart = 0;
            }
            scan = Math.Max(nalStart >= 0 ? nalStart : 0, length - 3);
            if (length == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);

            var read = input.Read(buffer, length, buffer.Length - length);
            if (read <= 0)
            {
                if (nalStart >= 0 && nalStart < length) yield return Slice(buffer, nalStart, length);
                yield break;
            }
            length += read;
        }
    }

    private static int FindStartCode(byte[] b, int from, int to)
    {
        for (var i = Math.Max(from, 0); i + 2 < to; i++)
        {
            if (b[i + 2] > 1) { i += 2; continue; } // fast skip
            if (b[i] == 0 && b[i + 1] == 0 && b[i + 2] == 1) return i;
        }
        return -1;
    }

    /// <summary>Copies a NAL, dropping trailing zero bytes (the extra 0 of a 4-byte start code).</summary>
    private static byte[] Slice(byte[] b, int start, int end)
    {
        while (end > start && b[end - 1] == 0) end--;
        return b[start..end];
    }
}
