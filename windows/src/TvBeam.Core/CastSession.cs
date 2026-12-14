using System.Diagnostics;

namespace TvBeam.Core;

public sealed record CastTarget(string Name, string Host, int Port);

public enum Quality { Smooth, Balanced, Sharp }

/// <summary>Where the sound plays while casting: only on the TV, on both, or only on the PC (not sent).</summary>
public enum AudioOutput { Tv, Both, Pc }

public static class QualityExtensions
{
    public static int MaxLongEdge(this Quality q) => q switch { Quality.Smooth => 1280, Quality.Sharp => 2560, _ => 1920 };
    public static int Bitrate(this Quality q) => q switch { Quality.Smooth => 4_000_000, Quality.Sharp => 16_000_000, _ => 8_000_000 };
}

public abstract record CastStatus
{
    public sealed record Idle : CastStatus;
    public sealed record Connecting(string Target) : CastStatus;
    public sealed record Live(string Target, int Width, int Height, string Encoder, string Capture) : CastStatus;
    public sealed record Failed(CastError Error, string Detail) : CastStatus;
}

public enum CastError { Unreachable, Incompatible, Disconnected, FfmpegMissing, NoEncoder, CaptureFailed, Other }

/// <summary>System audio as 16-bit little-endian PCM (implemented with WASAPI loopback on Windows).</summary>
public interface IAudioSource : IDisposable
{
    int SampleRate { get; }
    int Channels { get; }
    event Action<byte[], int>? DataAvailable;
    void Start();
}

public static class StreamSizing
{
    /// <summary>
    /// Picks the stream resolution. The goal is that the TV shows the picture 1:1, without scaling it
    /// again: a second scaling step on the TV (simple filter, after the colours were already reduced
    /// to 4:2:0) is what makes text look soft. So the screen is fitted exactly to the TV's panel
    /// (keeping the aspect ratio): scaled down, or scaled UP with Lanczos when the screen is smaller
    /// than the panel, as long as the quality preset allows that size. Dimensions are only rounded
    /// to even numbers (H.264 crops the rest), never to multiples of 16, which would turn 1080 into
    /// 1072 and force the TV to stretch the whole picture by a few pixels.
    /// </summary>
    public static (int Width, int Height) Fit(int screenWidth, int screenHeight, Quality quality, ReceiverHello? tv)
    {
        double sw = screenWidth, sh = screenHeight;
        double maxW = double.MaxValue, maxH = double.MaxValue;
        var limit = quality.MaxLongEdge() / Math.Max(sw, sh);
        var scale = Math.Min(1.0, limit);
        if (tv is { DisplayWidth: > 0, DisplayHeight: > 0 })
        {
            var panel = Math.Min(tv.DisplayWidth / sw, tv.DisplayHeight / sh);
            // Exactly the panel size if the preset allows it; otherwise the preset decides.
            scale = panel <= limit ? panel : Math.Min(1.0, limit);
            maxW = tv.DisplayWidth;
            maxH = tv.DisplayHeight;
        }
        if (tv is { MaxDecodeWidth: > 0, MaxDecodeHeight: > 0 })
        {
            scale = Math.Min(scale, Math.Min(tv.MaxDecodeWidth / sw, tv.MaxDecodeHeight / sh));
            maxW = Math.Min(maxW, tv.MaxDecodeWidth);
            maxH = Math.Min(maxH, tv.MaxDecodeHeight);
        }
        return (Even(sw * scale, maxW), Even(sh * scale, maxH));
    }

    // Modes the virtual display driver offers out of the box (16:9), largest first.
    private static readonly (int W, int H)[] VirtualModes = [(3840, 2160), (2560, 1440), (1920, 1080), (1600, 900), (1280, 720)];

    /// <summary>
    /// Resolution of the virtual extra screen: the largest preset that fits both the TV panel and
    /// the quality preset, so the stream needs no scaling at all.
    /// </summary>
    public static (int Width, int Height) VirtualScreenMode(ReceiverHello tv, Quality quality)
    {
        var maxW = Math.Min(quality.MaxLongEdge(), tv.DisplayWidth > 0 ? tv.DisplayWidth : 1920);
        var maxH = tv.DisplayHeight > 0 ? tv.DisplayHeight : 1080;
        foreach (var (w, h) in VirtualModes)
            if (w <= maxW && h <= maxH) return (w, h);
        return VirtualModes[^1];
    }

    /// <summary>Nearest even number (1079.4 → 1080), but never above the limit.</summary>
    private static int Even(double v, double max)
    {
        var even = (int)Math.Round(v / 2, MidpointRounding.AwayFromZero) * 2;
        if (max < double.MaxValue) even = Math.Min(even, (int)max / 2 * 2);
        return Math.Max(16, even);
    }
}

/// <summary>
/// One mirroring session: TCP handshake → FFmpeg (capture + H.264) → packets to the TV, plus audio.
/// Capture sources are tried in order, e.g. GPU duplication first and GDI as fallback.
/// </summary>
public sealed class CastSession : IDisposable
{
    private const int Fps = 60;
    private const int FirstFrameTimeoutMs = 6_000;
    private readonly CastTarget _target;
    private readonly Quality _quality;
    private readonly string _ffmpeg;
    private readonly EncoderProfile _encoder;
    private readonly IReadOnlyList<Func<ReceiverHello, Quality, CaptureSource>> _captures;
    private readonly Func<IAudioSource?>? _audioFactory;
    private readonly string _senderName;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private StreamConnection? _connection;
    private Process? _ffmpegProcess;
    private IAudioSource? _audio;
    private bool _stopped;

    public CastSession(
        CastTarget target, Quality quality, string ffmpeg, EncoderProfile encoder,
        IReadOnlyList<Func<ReceiverHello, Quality, CaptureSource>> captures,
        Func<IAudioSource?>? audioFactory, string senderName)
    {
        _target = target;
        _quality = quality;
        _ffmpeg = ffmpeg;
        _encoder = encoder;
        _captures = captures;
        _audioFactory = audioFactory;
        _senderName = senderName;
    }

    public event Action<CastStatus>? StatusChanged;

    public CastStatus Status { get; private set; } = new CastStatus.Idle();

    public long FramesSent { get; private set; }

    public async Task StartAsync()
    {
        Publish(new CastStatus.Connecting(_target.Name));
        var connection = new StreamConnection(_target.Host, _target.Port);
        ReceiverHello hello;
        try
        {
            hello = await connection.ConnectAsync(_senderName, _cts.Token);
        }
        catch (ProtocolException e)
        {
            connection.Dispose();
            Stop(new CastStatus.Failed(CastError.Incompatible, e.Message));
            return;
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or TimeoutException)
        {
            connection.Dispose();
            Stop(new CastStatus.Failed(CastError.Unreachable, _target.Name));
            return;
        }
        catch (OperationCanceledException)
        {
            connection.Dispose();
            return;
        }
        lock (_lock)
        {
            if (_stopped) { connection.Dispose(); return; }
            _connection = connection;
        }
        connection.Closed += _ => Stop(new CastStatus.Failed(CastError.Disconnected, _target.Name));

        var lastError = "";
        foreach (var makeCapture in _captures)
        {
            if (_cts.IsCancellationRequested) return;
            CaptureSource capture;
            try
            {
                capture = makeCapture(hello, _quality);
            }
            catch (Exception e)
            {
                lastError = e.Message; // e.g. the virtual screen could not be created
                continue;
            }
            if (!capture.Supports(_encoder)) continue;
            var (w, h) = StreamSizing.Fit(capture.Width, capture.Height, _quality, hello);
            var outcome = await RunVideoAsync(capture, new VideoSettings(w, h, Fps, _quality.Bitrate()), hello, connection);
            if (outcome.Started || _cts.IsCancellationRequested) return; // ran (and ended) or stopped by user
            lastError = outcome.Error;
        }
        Stop(new CastStatus.Failed(CastError.CaptureFailed, lastError));
    }

    private async Task<(bool Started, string Error)> RunVideoAsync(
        CaptureSource capture, VideoSettings video, ReceiverHello hello, StreamConnection connection)
    {
        Process process;
        try
        {
            process = FfmpegPipeline.Start(_ffmpeg, FfmpegPipeline.BuildArguments(capture, _encoder, video));
        }
        catch (Exception e)
        {
            return (false, e.Message);
        }
        lock (_lock)
        {
            if (_stopped) { KillQuietly(process); return (true, ""); }
            _ffmpegProcess = process;
        }

        var stderr = new System.Text.StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data); };
        process.BeginErrorReadLine();

        var started = false;
        // A capture method that hangs without delivering a picture is abandoned so the next one is tried.
        using var watchdog = new Timer(_ => { if (!Volatile.Read(ref started)) KillQuietly(process); }, null, FirstFrameTimeoutMs, Timeout.Infinite);
        await Task.Run(() =>
        {
            byte[]? lastCsd = null;
            var clock = Stopwatch.StartNew();
            foreach (var frame in AnnexBReader.ReadFrames(process.StandardOutput.BaseStream))
            {
                if (_cts.IsCancellationRequested) { BufferPool.Shared.Return(frame.Buffer); break; }
                if (frame.Sps is { } sps && frame.Pps is { } pps)
                {
                    var csd = AnnexBReader.JoinConfig(sps, pps);
                    if (lastCsd == null || !csd.AsSpan().SequenceEqual(lastCsd))
                    {
                        lastCsd = csd;
                        connection.SendConfig(new Packet(Proto.VideoConfig, 0, 0, Wire.EncodeVideoConfig(video.Width, video.Height, csd)));
                    }
                }
                if (lastCsd == null) { BufferPool.Shared.Return(frame.Buffer); continue; } // nothing decodable before the first SPS/PPS
                connection.SendVideoFrame(new Packet(
                    Proto.VideoFrame, frame.IsKeyFrame ? Proto.FlagKeyFrame : (byte)0, clock.Elapsed.Ticks / 10,
                    frame.Buffer, frame.Length, pooled: true));
                FramesSent++;
                if (!started)
                {
                    Volatile.Write(ref started, true);
                    StartAudio(connection);
                    Publish(new CastStatus.Live(hello.DeviceName, video.Width, video.Height, _encoder.Label, capture.Label));
                }
            }
        });

        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); } catch { KillQuietly(process); }
        if (started && !_cts.IsCancellationRequested)
        {
            string detail;
            lock (stderr) detail = LastLines(stderr.ToString());
            Stop(new CastStatus.Failed(CastError.CaptureFailed, detail));
        }
        string error;
        lock (stderr) error = LastLines(stderr.ToString());
        return (started, error);
    }

    private void StartAudio(StreamConnection connection)
    {
        if (_audioFactory == null) return;
        try
        {
            var audio = _audioFactory();
            if (audio == null) return;
            lock (_lock)
            {
                if (_stopped) { audio.Dispose(); return; }
                _audio = audio;
            }
            connection.SendAudio(new Packet(Proto.AudioConfig, 0, 0, Wire.EncodeAudioConfig(audio.SampleRate, audio.Channels)));
            audio.DataAvailable += (data, length) => connection.SendAudio(new Packet(Proto.AudioData, 0, 0, data, length, pooled: true));
            audio.Start();
        }
        catch (Exception)
        {
            // Mirroring without sound is still useful.
        }
    }

    public void Stop() => Stop(new CastStatus.Idle());

    private void Stop(CastStatus final)
    {
        lock (_lock)
        {
            if (_stopped) return;
            _stopped = true;
        }
        _cts.Cancel();
        _audio?.Dispose();
        if (_ffmpegProcess is { } p) KillQuietly(p);
        _connection?.Dispose();
        Publish(final);
    }

    private void Publish(CastStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }

    private static void KillQuietly(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); } catch { /* already gone */ }
    }

    private static string LastLines(string text) =>
        string.Join(Environment.NewLine, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(3)).Trim();

    public void Dispose() => Stop();
}
