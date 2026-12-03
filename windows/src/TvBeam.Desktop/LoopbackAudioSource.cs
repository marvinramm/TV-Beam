using NAudio.CoreAudioApi;
using NAudio.Wave;
using TvBeam.Core;

namespace TvBeam.Desktop;

/// <summary>Everything the PC plays (WASAPI loopback of the default output), as 10 ms PCM chunks.</summary>
public sealed class LoopbackAudioSource : IAudioSource
{
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");
    private readonly WasapiLoopbackCapture _capture = new();
    private readonly PcmChunker _chunker;

    public LoopbackAudioSource()
    {
        var f = _capture.WaveFormat;
        var isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat
                      || (f is WaveFormatExtensible ext && ext.SubFormat == FloatSubFormat);
        _chunker = new PcmChunker(f.SampleRate, f.Channels, isFloat, f.BitsPerSample);
        _capture.DataAvailable += (_, e) =>
            _chunker.Write(e.Buffer.AsSpan(0, e.BytesRecorded), (chunk, length) =>
            {
                if (DataAvailable is { } handler) handler(chunk, length);
                else BufferPool.Shared.Return(chunk);
            });
    }

    public int SampleRate => _chunker.SampleRate;
    public int Channels => _chunker.Channels;
    public event Action<byte[], int>? DataAvailable;

    public void Start() => _capture.StartRecording();

    public void Dispose()
    {
        try { _capture.StopRecording(); } catch { /* device gone */ }
        _capture.Dispose();
    }
}
