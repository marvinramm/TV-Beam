using TvBeam.Core;
using Xunit;

namespace TvBeam.Core.Tests;

public class PcmChunkerTests
{
    [Fact]
    public void ConvertsFloatSurroundToStereoChunksOf10ms()
    {
        var chunker = new PcmChunker(48000, 6, isFloat: true, bitsPerSample: 32);
        Assert.Equal(2, chunker.Channels);
        Assert.Equal(1920, chunker.ChunkBytes); // 480 frames * 2 ch * 2 bytes

        // 720 frames (15 ms) of 5.1 audio: L = 0.5, R = -1.5 (clipped), others = 0.25
        var input = new List<byte>();
        for (var i = 0; i < 720; i++)
            foreach (var v in new[] { 0.5f, -1.5f, 0.25f, 0.25f, 0.25f, 0.25f })
                input.AddRange(BitConverter.GetBytes(v));

        var chunks = new List<byte[]>();
        void Collect(byte[] buffer, int length) { chunks.Add(buffer[..length]); BufferPool.Shared.Return(buffer); }
        chunker.Write(input.ToArray(), Collect);
        Assert.Single(chunks); // the remaining 5 ms wait for more data
        Assert.Equal(16384, BitConverter.ToInt16(chunks[0], 0));
        Assert.Equal(-32767, BitConverter.ToInt16(chunks[0], 2));

        chunker.Write(input.ToArray(), Collect);
        Assert.Equal(3, chunks.Count); // 30 ms in total
    }

    [Fact]
    public void PassesThrough16BitPcm()
    {
        var chunker = new PcmChunker(44100, 2, isFloat: false, bitsPerSample: 16);
        var input = new byte[441 * 4];
        for (var i = 0; i < input.Length; i += 2) BitConverter.TryWriteBytes(input.AsSpan(i), (short)(i - 900));
        var chunks = new List<byte[]>();
        chunker.Write(input, (buffer, length) => chunks.Add(buffer[..length]));
        Assert.Equal(input, Assert.Single(chunks));
    }
}
