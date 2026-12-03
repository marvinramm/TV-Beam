using TvBeam.Core;
using Xunit;

namespace TvBeam.Core.Tests;

public class AnnexBTests
{
    private static byte[] Stream(params byte[][] nals) => AccessUnit.Join(nals);

    private static readonly byte[] Aud = [0x09, 0xF0];
    private static readonly byte[] Sps = [0x67, 0x64, 0x00, 0x1F];
    private static readonly byte[] Pps = [0x68, 0xEE, 0x3C, 0x80];
    private static readonly byte[] Idr = [0x65, 0x88, 0x84, 0x00, 0x01, 0x02];
    private static readonly byte[] PSlice = [0x41, 0x9A, 0x02, 0x03];

    [Fact]
    public void SplitsAccessUnitsAtDelimiters()
    {
        var data = Stream(Aud, Sps, Pps, Idr, Aud, PSlice, Aud, PSlice);
        var units = AnnexBReader.ReadAccessUnits(new MemoryStream(data)).ToList();
        Assert.Equal(3, units.Count);
        Assert.True(units[0].IsKeyFrame);
        Assert.Equal(Sps, units[0].Sps);
        Assert.Equal(Pps, units[0].Pps);
        Assert.False(units[1].IsKeyFrame);
        Assert.Equal(Stream(PSlice), units[2].ToAnnexB()); // AUD removed
    }

    [Fact]
    public void IgnoresDuplicateDelimitersFromMediaFoundation()
    {
        // Media Foundation writes its own AUD, and FFmpeg's h264_metadata adds another one; the
        // encoder may also send SPS/PPS in a packet of their own.
        var data = Stream(Aud, Aud, Sps, Pps, Aud, Aud, Idr, Aud, Aud, PSlice, Aud, Aud, PSlice);
        var units = AnnexBReader.ReadAccessUnits(new MemoryStream(data)).ToList();
        Assert.Equal(3, units.Count);
        Assert.True(units[0].IsKeyFrame);
        Assert.Equal(Sps, units[0].Sps);
        Assert.Equal(Stream(Sps, Pps, Idr), units[0].ToAnnexB());
        Assert.All(units, u => Assert.True(u.HasPicture));
    }

    [Fact]
    public void HandlesThreeByteStartCodesAndTinyReads()
    {
        // 3-byte start codes, delivered one byte at a time.
        byte[] data = [0, 0, 1, .. Aud, 0, 0, 1, .. Idr, 0, 0, 1, .. Aud, 0, 0, 1, .. PSlice];
        var units = AnnexBReader.ReadAccessUnits(new OneByteStream(data)).ToList();
        Assert.Equal(2, units.Count);
        Assert.Equal(Idr, units[0].Nals[1]);
        Assert.Equal(PSlice, units[1].Nals[1]);
    }

    [Fact]
    public void HandlesNalsLargerThanTheBuffer()
    {
        var big = new byte[3_000_000];
        new Random(1).NextBytes(big);
        for (var i = 0; i < big.Length; i++) if (big[i] < 2) big[i] = 2; // no accidental start codes
        big[0] = 0x65;
        var units = AnnexBReader.ReadAccessUnits(new MemoryStream(Stream(Aud, big, Aud, PSlice))).ToList();
        Assert.Equal(2, units.Count);
        Assert.Equal(big, units[0].Nals[1]);
    }

    private sealed class OneByteStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count));
    }
}
