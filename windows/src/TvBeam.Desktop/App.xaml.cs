using System.IO;
using System.Windows;
using TvBeam.Core;

namespace TvBeam.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        var shot = Array.IndexOf(args, "--screenshot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Screenshots.Render(args[shot + 1]);
            Shutdown();
            return;
        }
        if (args.Contains("--self-test"))
        {
            // Used by CI on the published exe: exit code 0 = bundled FFmpeg found and an encoder works.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Task.Run(SelfTestAsync).GetAwaiter().GetResult());
            return;
        }
        if (args.Contains("--extend-test"))
        {
            // CI with the driver installed: plug in a virtual screen, capture it, unplug it.
            // Exit code 0 = ok; details go to tvbeam-extend-test.log in %TEMP%.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Task.Run(ExtendTest.RunAsync).GetAwaiter().GetResult());
            return;
        }
        if (args.Contains("--audio-test"))
        {
            // Diagnostics for CI: 0 = per-app audio capture works, 5 = unavailable, 6 = failed to start.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Task.Run(AudioTest).GetAwaiter().GetResult());
            return;
        }
        new MainWindow().Show();
    }

    private static int AudioTest()
    {
        using var source = ProcessLoopbackAudioSource.TryCreate();
        if (source == null) return 5;
        try
        {
            source.Start();
            Thread.Sleep(500);
            return 0;
        }
        catch (Exception)
        {
            return 6;
        }
    }

    private static async Task<int> SelfTestAsync()
    {
        var ffmpeg = FfmpegPipeline.Locate();
        if (ffmpeg == null) return 3;
        if (!Path.GetFullPath(ffmpeg).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) return 4;
        return await FfmpegPipeline.ProbeEncoderAsync(ffmpeg) == null ? 2 : 0;
    }
}
