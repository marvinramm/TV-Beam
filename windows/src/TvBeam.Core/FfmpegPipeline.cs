using System.Diagnostics;
using System.Globalization;

namespace TvBeam.Core;

/// <summary>Where FFmpeg grabs the picture from, and how it gets to the encoder.</summary>
public abstract record CaptureSource(int Width, int Height)
{
    public abstract string Label { get; }
    public abstract IEnumerable<string> InputArgs(int fps);

    /// <summary>Filter chain from the captured picture to an encoder input of the given size.</summary>
    public virtual string Filter(int width, int height, EncoderProfile encoder) =>
        FfmpegPipeline.CpuScale(width, height);

    /// <summary>False if this source cannot feed the encoder (e.g. GPU frames into a CPU encoder).</summary>
    public virtual bool Supports(EncoderProfile encoder) => true;
}

/// <summary>How a Desktop Duplication picture travels to the encoder.</summary>
public enum GpuPath
{
    /// <summary>Scale + convert on the GPU and hand the GPU frame to the encoder: no copies through RAM.</summary>
    ZeroCopy,
    /// <summary>Scale + convert on the GPU, then download the small NV12 frame for the encoder.</summary>
    GpuScale,
    /// <summary>Download the full BGRA frame and scale on the CPU (works with every driver).</summary>
    CpuScale,
}

/// <summary>
/// Windows 8+: DXGI Desktop Duplication (FFmpeg's ddagrab). The captured image stays in video
/// memory; on the zero-copy path it is scaled by the GPU and handed straight to the hardware encoder.
/// Unchanged frames are still sent at the frame rate (like the Android app's repeat-previous-frame),
/// because some TV decoders hold the newest picture back until the next one arrives; for the
/// hardware encoders such a frame is a few hundred bytes and almost no work.
/// </summary>
public sealed record DesktopDuplicationCapture(int OutputIndex, int Width, int Height, GpuPath Path = GpuPath.ZeroCopy)
    : CaptureSource(Width, Height)
{
    public override string Label => Path switch
    {
        GpuPath.ZeroCopy => "Desktop Duplication (GPU)",
        GpuPath.GpuScale => "Desktop Duplication (GPU scaling)",
        _ => "Desktop Duplication",
    };

    public override IEnumerable<string> InputArgs(int fps) =>
        ["-f", "lavfi", "-i", $"ddagrab=output_idx={OutputIndex}:framerate={fps}:draw_mouse=1"];

    public override bool Supports(EncoderProfile encoder) => Path != GpuPath.ZeroCopy || encoder.GpuInput != GpuInput.None;

    public override string Filter(int width, int height, EncoderProfile encoder) => Path switch
    {
        GpuPath.ZeroCopy when encoder.GpuInput == GpuInput.QsvMap =>
            $"scale_d3d11=width={width}:height={height}:format=nv12,hwmap=derive_device=qsv,format=qsv",
        GpuPath.ZeroCopy => $"scale_d3d11=width={width}:height={height}:format=nv12",
        GpuPath.GpuScale => $"scale_d3d11=width={width}:height={height}:format=nv12,hwdownload,format=nv12",
        _ => "hwdownload,format=bgra," + FfmpegPipeline.CpuScale(width, height),
    };
}

/// <summary>Placeholder for a capture method that can't be used for this screen; it is skipped.</summary>
public sealed record UnavailableCapture() : CaptureSource(16, 16)
{
    public override string Label => "-";
    public override IEnumerable<string> InputArgs(int fps) => [];
    public override bool Supports(EncoderProfile encoder) => false;
}

/// <summary>Windows GDI screen grab. Slower, but works everywhere (remote desktop, old drivers).</summary>
public sealed record GdiCapture(int X, int Y, int Width, int Height) : CaptureSource(Width, Height)
{
    public override string Label => "GDI";

    public override IEnumerable<string> InputArgs(int fps) =>
    [
        "-f", "gdigrab", "-framerate", fps.ToString(CultureInfo.InvariantCulture), "-draw_mouse", "1",
        "-offset_x", X.ToString(CultureInfo.InvariantCulture), "-offset_y", Y.ToString(CultureInfo.InvariantCulture),
        "-video_size", $"{Width}x{Height}", "-i", "desktop",
    ];
}

/// <summary>Synthetic moving test picture, used by tests and on machines without a desktop.</summary>
public sealed record TestPatternCapture(int Width, int Height) : CaptureSource(Width, Height)
{
    public override string Label => "Test pattern";

    public override IEnumerable<string> InputArgs(int fps) =>
        ["-re", "-f", "lavfi", "-i", $"testsrc2=size={Width}x{Height}:rate={fps}"];
}

/// <summary>Whether an encoder can take Direct3D 11 frames straight from the GPU.</summary>
public enum GpuInput { None, Native, QsvMap }

/// <summary>An H.264 encoder FFmpeg can use, with low-latency settings.</summary>
public sealed record EncoderProfile(string Name, string Label, IReadOnlyList<string> Options, GpuInput GpuInput = GpuInput.None)
{
    /// <summary>Preferred order: GPU encoders first, then Windows' own encoder, then software.</summary>
    public static readonly IReadOnlyList<EncoderProfile> All =
    [
        new("h264_nvenc", "NVIDIA NVENC", ["-preset", "p1", "-tune", "ull", "-zerolatency", "1", "-delay", "0", "-rc", "cbr", "-forced-idr", "1"], GpuInput.Native),
        new("h264_qsv", "Intel Quick Sync", ["-preset", "veryfast", "-async_depth", "1", "-look_ahead", "0", "-forced_idr", "1"], GpuInput.QsvMap),
        new("h264_amf", "AMD AMF", ["-usage", "ultralowlatency", "-quality", "speed", "-rc", "cbr", "-forced_idr", "1"], GpuInput.Native),
        new("h264_mf", "Media Foundation (GPU)", ["-hw_encoding", "1", "-scenario", "display_remoting", "-rate_control", "cbr"]),
        new("h264_mf", "Media Foundation", ["-scenario", "display_remoting", "-rate_control", "cbr"]),
        new("libx264", "x264", ["-preset", "ultrafast", "-tune", "zerolatency"]),
    ];

    public static EncoderProfile? ByLabel(string? label) => All.FirstOrDefault(e => e.Label == label);
}

public sealed record VideoSettings(int Width, int Height, int Fps, int Bitrate);

/// <summary>Builds and runs the FFmpeg process: capture → scale → H.264 → Annex-B on stdout.</summary>
public static class FfmpegPipeline
{
    /// <summary>ffmpeg.exe next to the app, the FFMPEG_PATH variable, or ffmpeg on the PATH.</summary>
    public static string? Locate()
    {
        var env = Environment.GetEnvironmentVariable("FFMPEG_PATH");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        var exe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var local = Path.Combine(AppContext.BaseDirectory, exe);
        if (File.Exists(local)) return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var candidate = Path.Combine(dir.Trim(), exe);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// CPU scaling: Lanczos (sharpest for text, up and down), chroma computed from the full-resolution
    /// picture, BT.601 limited range - the same conversion the GPU's video processor does by default,
    /// and what the stream is tagged with (see <see cref="ColorTags"/>).
    /// </summary>
    internal static string CpuScale(int width, int height) =>
        $"scale={width}:{height}:flags=lanczos+accurate_rnd+full_chroma_int:out_color_matrix=bt601:out_range=tv,format=nv12";

    /// <summary>
    /// Written into the SPS by FFmpeg itself, so it works the same with every encoder: BT.709 (sRGB)
    /// primaries and gamma, BT.601 matrix, limited range. Untagged streams are decoded with a matrix
    /// the TV guesses from the resolution (BT.709 for HD), which shifts colours.
    /// </summary>
    private const string ColorTags =
        "video_format=5:video_full_range_flag=0:colour_primaries=1:transfer_characteristics=1:matrix_coefficients=6";

    public static List<string> BuildArguments(CaptureSource capture, EncoderProfile encoder, VideoSettings video)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        args.AddRange(capture.InputArgs(video.Fps));
        args.AddRange(["-vf", capture.Filter(video.Width, video.Height, encoder)]);
        args.AddRange(["-c:v", encoder.Name]);
        args.AddRange(encoder.Options);
        var bitrate = video.Bitrate.ToString(CultureInfo.InvariantCulture);
        var keyInterval = (video.Fps * KeyFrameSeconds).ToString(CultureInfo.InvariantCulture);
        args.AddRange([
            // Frames arrive only when the screen changes, so key frames are timed, not counted:
            // one every 2 s keeps recovery after Wi-Fi hiccups quick.
            "-fps_mode", "passthrough",
            "-g", keyInterval, "-force_key_frames", $"expr:gte(t,n_forced*{KeyFrameSeconds})",
            "-bf", "0",
            "-b:v", bitrate, "-maxrate", bitrate,
            "-bufsize", (video.Bitrate / 2).ToString(CultureInfo.InvariantCulture),
            // SPS/PPS before every key frame + an AUD at the start of every frame (frame boundaries).
            "-bsf:v", $"dump_extra=freq=keyframe,h264_metadata=aud=insert:{ColorTags}",
            "-flush_packets", "1", "-f", "h264", "pipe:1",
        ]);
        return args;
    }

    private const int KeyFrameSeconds = 2;

    public static Process Start(string ffmpeg, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(ffmpeg)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        return Process.Start(info) ?? throw new InvalidOperationException("FFmpeg could not be started");
    }

    /// <summary>Returns the first encoder from <see cref="EncoderProfile.All"/> that works on this machine.</summary>
    public static async Task<EncoderProfile?> ProbeEncoderAsync(string ffmpeg, CancellationToken ct = default)
    {
        foreach (var profile in EncoderProfile.All)
        {
            if (await TryEncoderAsync(ffmpeg, profile, ct)) return profile;
        }
        return null;
    }

    public static async Task<bool> TryEncoderAsync(string ffmpeg, EncoderProfile profile, CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "lavfi", "-i", "color=black:s=640x360:r=30", "-frames:v", "5", "-vf", "format=nv12",
            "-c:v", profile.Name,
        };
        args.AddRange(profile.Options);
        args.AddRange(["-f", "null", "-"]);
        try
        {
            using var process = Start(ffmpeg, args);
            _ = process.StandardOutput.ReadToEndAsync(ct);
            _ = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { /* gone */ }
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
