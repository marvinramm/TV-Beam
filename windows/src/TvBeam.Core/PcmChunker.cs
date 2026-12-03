namespace TvBeam.Core;

/// <summary>
/// Turns system audio (usually 32-bit float, any channel count) into 16-bit stereo/mono PCM in
/// 10 ms chunks, which is what the TV's jitter buffer is tuned for.
/// </summary>
public sealed class PcmChunker
{
    private readonly int _inChannels;
    private readonly bool _float;
    private readonly int _bytesPerSample;
    private byte[] _chunk;
    private int _filled;

    public PcmChunker(int sampleRate, int inChannels, bool isFloat, int bitsPerSample)
    {
        if (bitsPerSample is not (16 or 24 or 32)) throw new NotSupportedException($"{bitsPerSample}-bit audio");
        if (isFloat && bitsPerSample != 32) throw new NotSupportedException($"{bitsPerSample}-bit float audio");
        SampleRate = sampleRate;
        _inChannels = inChannels;
        _float = isFloat;
        _bytesPerSample = bitsPerSample / 8;
        Channels = Math.Min(inChannels, 2);
        ChunkBytes = sampleRate / 100 * Channels * 2;
        _chunk = BufferPool.Shared.Rent(ChunkBytes);
    }

    public int SampleRate { get; }
    public int Channels { get; }
    public int ChunkBytes { get; }

    /// <summary>
    /// Converts the input and calls <paramref name="emit"/> with every full chunk. The chunk buffer
    /// comes from <see cref="BufferPool"/> and belongs to the receiver (length = <see cref="ChunkBytes"/>).
    /// </summary>
    public void Write(ReadOnlySpan<byte> input, Action<byte[], int> emit)
    {
        var frameBytes = _inChannels * _bytesPerSample;
        for (var frame = 0; frame + frameBytes <= input.Length; frame += frameBytes)
        {
            for (var c = 0; c < Channels; c++)
            {
                var sample = ReadSample(input.Slice(frame + c * _bytesPerSample, _bytesPerSample));
                _chunk[_filled++] = (byte)sample;
                _chunk[_filled++] = (byte)(sample >> 8);
            }
            if (_filled == ChunkBytes)
            {
                var full = _chunk;
                _chunk = BufferPool.Shared.Rent(ChunkBytes);
                _filled = 0;
                emit(full, ChunkBytes);
            }
        }
    }

    private short ReadSample(ReadOnlySpan<byte> s)
    {
        if (_float)
        {
            var f = BitConverter.ToSingle(s);
            if (float.IsNaN(f)) return 0;
            return (short)Math.Round(Math.Clamp(f, -1f, 1f) * 32767f);
        }
        return _bytesPerSample switch
        {
            2 => (short)(s[0] | s[1] << 8),
            3 => (short)(s[1] | s[2] << 8),
            _ => (short)(s[2] | s[3] << 8),
        };
    }
}
