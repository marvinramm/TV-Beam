using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using TvBeam.Core;
using Xunit;
using Xunit.Abstractions;

namespace TvBeam.Core.Tests;

/// <summary>
/// Runs the real pipeline: FFmpeg → Annex-B parsing → TCP → a fake TV that speaks the protocol.
/// The received stream is then decoded with ffprobe. Needs ffmpeg/ffprobe on the PATH or FFMPEG_PATH.
/// </summary>
public class EndToEndTests(ITestOutputHelper log)
{
    [Fact]
    public async Task StreamsDecodableVideoToTheTv()
    {
        var ffmpeg = FfmpegPipeline.Locate();
        if (ffmpeg == null) { log.WriteLine("ffmpeg not found, skipped"); return; }
        var encoder = await FfmpegPipeline.ProbeEncoderAsync(ffmpeg);
        Assert.NotNull(encoder);
        log.WriteLine($"Encoder: {encoder!.Label}");

        var result = await RunSessionAsync(ffmpeg, encoder, [(_, _) => new TestPatternCapture(1280, 720)], TimeSpan.FromSeconds(3));

        Assert.IsType<CastStatus.Live>(result.LiveStatus);
        // A 720p picture for a 1080p TV is scaled up on the PC to exactly 1920x1080 (not 1072).
        Assert.Equal((1920, 1080), (result.ConfigWidth, result.ConfigHeight));
        Assert.True(result.Frames.Count >= 60, $"only {result.Frames.Count} frames in 3 s");
        Assert.True(result.Frames[0].IsKeyFrame, "first frame must be a key frame");
        Assert.True(result.Frames.Count(f => f.IsKeyFrame) >= 2, "expected a key frame every second");
        Assert.True(result.Disconnected, "TV should see the connection close after Stop()");
        AssertDecodable(ffmpeg, result, 1920, 1080);
    }

    /// <summary>Real screen capture. Runs on Windows (GitHub Actions) and is skipped elsewhere.</summary>
    [Fact]
    public async Task CapturesTheWindowsDesktop()
    {
        if (!OperatingSystem.IsWindows()) { log.WriteLine("not Windows, skipped"); return; }
        var ffmpeg = FfmpegPipeline.Locate();
        if (ffmpeg == null) { log.WriteLine("ffmpeg not found, skipped"); return; }
        var encoder = await FfmpegPipeline.ProbeEncoderAsync(ffmpeg);
        Assert.NotNull(encoder);
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        log.WriteLine($"Screen {w}x{h}, encoder {encoder!.Label}");

        var result = await RunSessionAsync(ffmpeg, encoder,
        [
            (_, _) => new DesktopDuplicationCapture(0, w, h, GpuPath.ZeroCopy),
            (_, _) => new DesktopDuplicationCapture(0, w, h, GpuPath.GpuScale),
            (_, _) => new DesktopDuplicationCapture(0, w, h, GpuPath.CpuScale),
            (_, _) => new GdiCapture(0, 0, w, h),
        ], TimeSpan.FromSeconds(4));

        var live = Assert.IsType<CastStatus.Live>(result.LiveStatus);
        log.WriteLine($"Captured with {live.Capture}: {result.Frames.Count} frames at {live.Width}x{live.Height}");
        Assert.True(result.Frames.Count >= 30, $"only {result.Frames.Count} frames");
        AssertDecodable(ffmpeg, result, live.Width, live.Height);
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private sealed record SessionResult(
        CastStatus? LiveStatus, int ConfigWidth, int ConfigHeight, byte[] Csd, List<Packet> Frames, bool Disconnected);

    private static async Task<SessionResult> RunSessionAsync(
        string ffmpeg, EncoderProfile encoder, IReadOnlyList<Func<ReceiverHello, Quality, CaptureSource>> captures, TimeSpan duration)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var frames = new List<Packet>();
        int cw = 0, ch = 0;
        byte[] csd = [];
        var disconnected = false;
        var tv = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            Assert.Equal("Test PC", Wire.ReadSenderHello(stream));
            Wire.WriteReceiverHello(stream, new ReceiverHello("Fake TV", 1920, 1080, 4096, 2304));
            try
            {
                while (true)
                {
                    var p = Wire.ReadPacket(stream);
                    if (p.Type == Proto.VideoConfig) (cw, ch, csd) = Wire.DecodeVideoConfig(p.Data);
                    else if (p.Type == Proto.VideoFrame) lock (frames) frames.Add(p);
                }
            }
            catch (Exception e) when (e is IOException or EndOfStreamException)
            {
                disconnected = true;
            }
        });

        CastStatus? live = null;
        using var session = new CastSession(
            new CastTarget("Fake TV", "127.0.0.1", port), Quality.Balanced, ffmpeg, encoder, captures, null, "Test PC");
        session.StatusChanged += s => { if (s is CastStatus.Live) live = s; };
        var run = session.StartAsync();
        var deadline = Stopwatch.StartNew();
        while (live == null && deadline.Elapsed < TimeSpan.FromSeconds(30) && !run.IsCompleted) await Task.Delay(50);
        await Task.Delay(duration);
        session.Stop();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        await tv.WaitAsync(TimeSpan.FromSeconds(10));
        listener.Stop();
        if (live == null && session.Status is CastStatus.Failed failed)
            throw new Xunit.Sdk.XunitException($"Session failed: {failed.Error} {failed.Detail}");
        lock (frames) return new SessionResult(live, cw, ch, csd, [.. frames], disconnected);
    }

    private void AssertDecodable(string ffmpeg, SessionResult result, int width, int height)
    {
        var file = Path.Combine(Path.GetTempPath(), $"tvbeam-{Guid.NewGuid():N}.h264");
        using (var output = File.Create(file))
        {
            output.Write(result.Csd);
            foreach (var f in result.Frames) output.Write(f.Data, 0, f.Length);
        }
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
        var info = new ProcessStartInfo(File.Exists(ffprobe) ? ffprobe : "ffprobe")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var a in new[] { "-v", "error", "-count_frames", "-select_streams", "v:0",
                     "-show_entries", "stream=width,height,nb_read_frames,color_range,color_space,color_primaries,color_transfer", "-of", "csv=p=0", file })
            info.ArgumentList.Add(a);
        using var probe = Process.Start(info)!;
        var stdout = probe.StandardOutput.ReadToEnd().Trim();
        var stderr = probe.StandardError.ReadToEnd().Trim();
        probe.WaitForExit();
        File.Delete(file);
        log.WriteLine($"ffprobe: {stdout} {stderr}");
        Assert.Equal(0, probe.ExitCode);
        Assert.True(string.IsNullOrEmpty(stderr), $"decoder errors: {stderr}");
        var parts = stdout.Split(',');
        Assert.Equal(width, int.Parse(parts[0]));
        Assert.Equal(height, int.Parse(parts[1]));
        Assert.Equal(result.Frames.Count, int.Parse(parts[^1]));
        // The colour space is tagged, so the TV does not have to guess it from the resolution.
        Assert.Equal(["tv", "smpte170m", "bt709", "bt709"], parts[2..^1]);
    }
}
