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
    private readonly byte[] _chunk;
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
        _chunk = new byte[sampleRate / 100 * Channels * 2];
    }

    public int SampleRate { get; }
    public int Channels { get; }
    public int ChunkBytes => _chunk.Length;

    /// <summary>Converts <paramref name="count"/> input bytes and calls <paramref name="emit"/> for every full chunk.</summary>
    public void Write(ReadOnlySpan<byte> input, Action<byte[]> emit)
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
            if (_filled == _chunk.Length)
            {
                emit(_chunk.ToArray());
                _filled = 0;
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
