using System.Diagnostics;

namespace TvBeam.Core;

public sealed record CastTarget(string Name, string Host, int Port);

public enum Quality { Smooth, Balanced, Sharp }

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
    /// Scales the screen down so it fits the quality preset, the TV's panel and the TV's decoder.
    /// Dimensions are multiples of 16, which every hardware encoder accepts.
    /// </summary>
    public static (int Width, int Height) Fit(int screenWidth, int screenHeight, Quality quality, ReceiverHello? tv)
    {
        double sw = screenWidth, sh = screenHeight;
        var scale = Math.Min(1.0, quality.MaxLongEdge() / Math.Max(sw, sh));
        if (tv is { DisplayWidth: > 0, DisplayHeight: > 0 })
            scale = Math.Min(scale, Math.Min(tv.DisplayWidth / sw, tv.DisplayHeight / sh));
        if (tv is { MaxDecodeWidth: > 0, MaxDecodeHeight: > 0 })
            scale = Math.Min(scale, Math.Min(tv.MaxDecodeWidth / sw, tv.MaxDecodeHeight / sh));
        return (Align16(sw * scale), Align16(sh * scale));
    }

    private static int Align16(double v) => Math.Max(16, (int)v / 16 * 16);
}

/// <summary>
/// One mirroring session: TCP handshake → FFmpeg (capture + H.264) → packets to the TV, plus audio.
/// Capture sources are tried in order, e.g. GPU duplication first and GDI as fallback.
/// </summary>
public sealed class CastSession : IDisposable
{
    private const int Fps = 60;
    private const int FirstFrameTimeoutMs = 10_000;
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
            var capture = makeCapture(hello, _quality);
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
            foreach (var au in AnnexBReader.ReadAccessUnits(process.StandardOutput.BaseStream))
            {
                if (_cts.IsCancellationRequested) break;
                if (au.Sps is { } sps && au.Pps is { } pps)
                {
                    var csd = AccessUnit.Join([sps, pps]);
                    if (lastCsd == null || !csd.AsSpan().SequenceEqual(lastCsd))
                    {
                        lastCsd = csd;
                        connection.SendConfig(new Packet(Proto.VideoConfig, 0, 0, Wire.EncodeVideoConfig(video.Width, video.Height, csd)));
                    }
                }
                if (lastCsd == null || !au.HasPicture) continue; // nothing decodable before the first SPS/PPS
                var frame = au.ToAnnexB();
                connection.SendVideoFrame(new Packet(
                    Proto.VideoFrame, au.IsKeyFrame ? Proto.FlagKeyFrame : (byte)0, clock.Elapsed.Ticks / 10, frame));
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
            audio.DataAvailable += (data, length) => connection.SendAudio(new Packet(Proto.AudioData, 0, 0, data, length));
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
