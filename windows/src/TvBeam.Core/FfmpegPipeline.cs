using System.Diagnostics;
using System.Globalization;

namespace TvBeam.Core;

/// <summary>Where FFmpeg grabs the picture from.</summary>
public abstract record CaptureSource(int Width, int Height)
{
    public abstract string Label { get; }
    public abstract IEnumerable<string> InputArgs(int fps);

    /// <summary>Filters needed before scaling (e.g. download GPU frames).</summary>
    public virtual string PreFilter => "";
}

/// <summary>Windows 8+: DXGI Desktop Duplication on the GPU (FFmpeg's ddagrab). Fastest option.</summary>
public sealed record DesktopDuplicationCapture(int OutputIndex, int Width, int Height) : CaptureSource(Width, Height)
{
    public override string Label => "Desktop Duplication";

    public override IEnumerable<string> InputArgs(int fps) =>
        ["-f", "lavfi", "-i", $"ddagrab=output_idx={OutputIndex}:framerate={fps}:draw_mouse=1:dup_frames=1"];

    public override string PreFilter => "hwdownload,format=bgra,";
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

/// <summary>An H.264 encoder FFmpeg can use, with low-latency settings.</summary>
public sealed record EncoderProfile(string Name, string Label, IReadOnlyList<string> Options)
{
    /// <summary>Preferred order: GPU encoders first, then Windows' own encoder, then software.</summary>
    public static readonly IReadOnlyList<EncoderProfile> All =
    [
        new("h264_nvenc", "NVIDIA NVENC", ["-preset", "p1", "-tune", "ull", "-zerolatency", "1", "-delay", "0", "-rc", "cbr", "-forced-idr", "1"]),
        new("h264_qsv", "Intel Quick Sync", ["-preset", "veryfast", "-async_depth", "1", "-look_ahead", "0"]),
        new("h264_amf", "AMD AMF", ["-usage", "ultralowlatency", "-quality", "speed", "-rc", "cbr"]),
        new("h264_mf", "Media Foundation (GPU)", ["-hw_encoding", "1", "-scenario", "display_remoting", "-rate_control", "cbr"]),
        new("h264_mf", "Media Foundation", ["-scenario", "display_remoting", "-rate_control", "cbr"]),
        new("libx264", "x264", ["-preset", "ultrafast", "-tune", "zerolatency"]),
    ];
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

    public static List<string> BuildArguments(CaptureSource capture, EncoderProfile encoder, VideoSettings video)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        args.AddRange(capture.InputArgs(video.Fps));
        args.AddRange(["-vf", $"{capture.PreFilter}scale={video.Width}:{video.Height}:flags=bicubic,format=nv12"]);
        args.AddRange(["-c:v", encoder.Name]);
        args.AddRange(encoder.Options);
        var bitrate = video.Bitrate.ToString(CultureInfo.InvariantCulture);
        args.AddRange([
            "-g", video.Fps.ToString(CultureInfo.InvariantCulture), // key frame every second: quick recovery
            "-bf", "0",
            "-b:v", bitrate, "-maxrate", bitrate,
            "-bufsize", (video.Bitrate / 2).ToString(CultureInfo.InvariantCulture),
            // SPS/PPS before every key frame + an AUD at the start of every frame (frame boundaries).
            "-bsf:v", "dump_extra=freq=keyframe,h264_metadata=aud=insert",
            "-flush_packets", "1", "-f", "h264", "pipe:1",
        ]);
        return args;
    }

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
