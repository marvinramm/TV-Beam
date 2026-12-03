using TvBeam.Core;
using Xunit;

namespace TvBeam.Core.Tests;

public class AnnexBTests
{
    private static byte[] Stream(params byte[][] nals) => [.. nals.SelectMany(n => (byte[])[0, 0, 0, 1, .. n])];

    private static readonly byte[] Aud = [0x09, 0xF0];
    private static readonly byte[] Sps = [0x67, 0x64, 0x00, 0x1F];
    private static readonly byte[] Pps = [0x68, 0xEE, 0x3C, 0x80];
    private static readonly byte[] Idr = [0x65, 0x88, 0x84, 0x00, 0x01, 0x02];
    private static readonly byte[] PSlice = [0x41, 0x9A, 0x02, 0x03];

    private static List<(byte[] Data, EncodedFrame Frame)> Read(Stream input) =>
        [.. AnnexBReader.ReadFrames(input).Select(f =>
        {
            var copy = f.Buffer.AsSpan(0, f.Length).ToArray();
            BufferPool.Shared.Return(f.Buffer);
            return (copy, f);
        })];

    [Fact]
    public void SplitsFramesAtDelimiters()
    {
        var frames = Read(new MemoryStream(Stream(Aud, Sps, Pps, Idr, Aud, PSlice, Aud, PSlice)));
        Assert.Equal(3, frames.Count);
        Assert.True(frames[0].Frame.IsKeyFrame);
        Assert.Equal(Sps, frames[0].Frame.Sps);
        Assert.Equal(Pps, frames[0].Frame.Pps);
        Assert.Equal(Stream(Sps, Pps, Idr), frames[0].Data); // delimiter removed
        Assert.False(frames[1].Frame.IsKeyFrame);
        Assert.Null(frames[1].Frame.Sps);
        Assert.Equal(Stream(PSlice), frames[2].Data);
    }

    [Fact]
    public void IgnoresDuplicateDelimitersFromMediaFoundation()
    {
        // Media Foundation writes its own AUD, and FFmpeg's h264_metadata adds another one; the
        // encoder may also send SPS/PPS in a packet of their own.
        var data = Stream(Aud, Aud, Sps, Pps, Aud, Aud, Idr, Aud, Aud, PSlice, Aud, Aud, PSlice);
        var frames = Read(new MemoryStream(data));
        Assert.Equal(3, frames.Count);
        Assert.True(frames[0].Frame.IsKeyFrame);
        Assert.Equal(Stream(Sps, Pps, Idr), frames[0].Data);
        Assert.Equal(Stream(PSlice), frames[1].Data);
        Assert.Equal(Stream(PSlice), frames[2].Data);
    }

    [Fact]
    public void HandlesThreeByteStartCodesAndTinyReads()
    {
        // 3-byte start codes, delivered one byte at a time.
        byte[] data = [0, 0, 1, .. Aud, 0, 0, 1, .. Idr, 0, 0, 1, .. Aud, 0, 0, 1, .. PSlice];
        var frames = Read(new OneByteStream(data));
        Assert.Equal(2, frames.Count);
        Assert.Equal(Stream(Idr), frames[0].Data);
        Assert.Equal(Stream(PSlice), frames[1].Data);
    }

    [Fact]
    public void HandlesFramesLargerThanTheBuffer()
    {
        var big = new byte[3_000_000];
        new Random(1).NextBytes(big);
        for (var i = 0; i < big.Length; i++) if (big[i] < 2) big[i] = 2; // no accidental start codes
        big[0] = 0x65;
        var frames = Read(new ChunkedStream(Stream(Aud, Sps, Pps, big, Aud, PSlice, Aud, PSlice), 65_536));
        Assert.Equal(3, frames.Count);
        Assert.Equal(Stream(Sps, Pps, big), frames[0].Data);
        Assert.Equal(Stream(PSlice), frames[2].Data);
    }

    [Fact]
    public void ReusesPooledBuffers()
    {
        var data = Stream([.. Enumerable.Range(0, 200).SelectMany(_ => new[] { Aud, PSlice })]);
        var buffers = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        foreach (var frame in AnnexBReader.ReadFrames(new MemoryStream(data)))
        {
            buffers.Add(frame.Buffer);
            BufferPool.Shared.Return(frame.Buffer);
        }
        Assert.True(buffers.Count <= 2, $"{buffers.Count} buffers for 200 frames");
    }

    [Fact]
    public void JoinsConfigWithStartCodes() =>
        Assert.Equal(Stream(Sps, Pps), AnnexBReader.JoinConfig(Sps, Pps));

    private sealed class OneByteStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count));
    }

    private sealed class ChunkedStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(chunk, count));
    }
}
