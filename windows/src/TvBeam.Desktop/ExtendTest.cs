using System.Diagnostics;
using System.IO;
using TvBeam.Core;

namespace TvBeam.Desktop;

/// <summary>
/// End-to-end check of "TV as an extra screen" for CI (needs the Parsec VDD installed):
/// plug in a virtual 1080p screen, capture it with the real FFmpeg pipeline, unplug it.
/// Exit codes: 0 ok, 7 driver missing, 8 screen not added, 9 capture failed, 10 not removed, 11 installer rejected,
/// 12 not extended after Windows remembered "Duplicate" or "PC screen only" for the TV screen.
/// </summary>
internal static class ExtendTest
{
    public static async Task<int> RunAsync()
    {
        var log = new StringWriter();
        try
        {
            return await RunAsync(log);
        }
        catch (Exception e)
        {
            log.WriteLine($"Exception: {e}");
            return 9;
        }
        finally
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "tvbeam-extend-test.log"), log.ToString());
        }
    }

    private static async Task<int> RunAsync(TextWriter log)
    {
        if (Environment.GetEnvironmentVariable("TVBEAM_VDD_SETUP") is { Length: > 0 } setup)
        {
            try { VirtualDisplayDriver.Verify(setup); log.WriteLine("Installer verified: checksum and Parsec signature"); }
            catch (Exception e) { log.WriteLine($"Installer rejected: {e.Message}"); return 11; }
        }
        log.WriteLine($"Driver installed: {VirtualDisplayDriver.IsInstalled}");
        if (!VirtualDisplayDriver.IsInstalled) return 7;
        var before = Screens.All();
        foreach (var s in before) log.WriteLine($"Screen before: {s}");

        var tv = new ReceiverHello("CI TV", 1920, 1080, 4096, 2304);
        ScreenInfo screen;
        using (var monitor = new VirtualMonitor())
        {
            try
            {
                screen = monitor.Ensure(tv, Quality.Balanced);
            }
            catch (Exception e)
            {
                log.WriteLine($"Ensure failed: {e.Message}");
                foreach (var s in Screens.All()) log.WriteLine($"Screen now: {s}");
                return 8;
            }
            log.WriteLine($"Virtual screen: {screen}");

            var ffmpeg = FfmpegPipeline.Locate();
            var encoder = ffmpeg == null ? null : await FfmpegPipeline.ProbeEncoderAsync(ffmpeg);
            if (ffmpeg == null || encoder == null) { log.WriteLine("No FFmpeg/encoder"); return 9; }
            log.WriteLine($"Encoder: {encoder.Label}");

            var captures = new List<CaptureSource>();
            if (screen.DdaOutputIndex is int o)
                foreach (var path in Enum.GetValues<GpuPath>()) captures.Add(new DesktopDuplicationCapture(o, screen.Width, screen.Height, path));
            captures.Add(new GdiCapture(screen.X, screen.Y, screen.Width, screen.Height));

            var captured = false;
            foreach (var capture in captures.Where(c => c.Supports(encoder)))
            {
                var frames = Capture(ffmpeg, encoder, capture, log);
                log.WriteLine($"{capture.Label}: {frames} frames");
                if (frames >= 10) { captured = true; break; }
            }
            if (!captured) return 9;
        }

        // The driver removes the screen once it is unplugged and the pings stop.
        for (var i = 0; i < 25 && Screens.All().Any(s => s.DeviceName == screen.DeviceName); i++) await Task.Delay(200);
        var gone = !Screens.All().Any(s => s.DeviceName == screen.DeviceName);
        log.WriteLine($"Removed afterwards: {gone}");
        if (!gone) return 10;
        return await RemembersDuplicateAsync(tv, log);
    }

    /// <summary>
    /// Windows remembers the layout per set of monitors. Switch to "Duplicate" (or take the TV screen
    /// off the desktop) while it is plugged in, unplug it, and check that the next cast still extends.
    /// </summary>
    private static async Task<int> RemembersDuplicateAsync(ReceiverHello tv, TextWriter log)
    {
        using (var monitor = new VirtualMonitor())
        {
            var screen = monitor.Ensure(tv, Quality.Balanced);
            // Not every GPU can duplicate onto the virtual screen; "PC screen only" works everywhere.
            var duplicate = DisplayTopology.Clone();
            log.WriteLine($"Duplicate: {duplicate}");
            if (duplicate != 0) log.WriteLine($"Disconnect the TV screen instead: {DisplayMode.Detach(screen.DeviceName)}");
            await Task.Delay(2000);
            foreach (var s in Screens.All()) log.WriteLine($"Screen meanwhile: {s}");
            if (duplicate != 0 && Screens.All().Any(s => s.DeviceName == screen.DeviceName))
            {
                log.WriteLine("Could not take the TV screen off the desktop here");
                return 12;
            }
        }
        await Task.Delay(2000);
        using (var monitor = new VirtualMonitor())
        {
            try
            {
                log.WriteLine($"Extended again: {monitor.Ensure(tv, Quality.Balanced)}");
            }
            catch (Exception e)
            {
                log.WriteLine($"Not extended again: {e.Message}");
                return 12;
            }
            finally
            {
                log.WriteLine(File.ReadAllText(VirtualMonitor.LogPath));
            }
        }
        return 0;
    }

    private static int Capture(string ffmpeg, EncoderProfile encoder, CaptureSource capture, TextWriter log)
    {
        var args = FfmpegPipeline.BuildArguments(capture, encoder, new VideoSettings(1920, 1080, 30, 8_000_000));
        using var process = FfmpegPipeline.Start(ffmpeg, args);
        var stderr = process.StandardError.ReadToEndAsync();
        var frames = 0;
        var clock = Stopwatch.StartNew();
        var reader = Task.Run(() =>
        {
            foreach (var frame in AnnexBReader.ReadFrames(process.StandardOutput.BaseStream))
            {
                BufferPool.Shared.Return(frame.Buffer);
                if (++frames >= 30 || clock.Elapsed > TimeSpan.FromSeconds(8)) break;
            }
        });
        reader.Wait(TimeSpan.FromSeconds(10));
        try { process.Kill(true); } catch { /* ended */ }
        if (stderr.Wait(2000) && stderr.Result.Trim() is { Length: > 0 } err) log.WriteLine($"  ffmpeg: {err[..Math.Min(err.Length, 600)]}");
        return frames;
    }
}
