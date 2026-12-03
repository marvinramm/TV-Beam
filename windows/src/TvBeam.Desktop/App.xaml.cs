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
        new MainWindow().Show();
    }

    private static async Task<int> SelfTestAsync()
    {
        var ffmpeg = FfmpegPipeline.Locate();
        if (ffmpeg == null) return 3;
        if (!Path.GetFullPath(ffmpeg).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) return 4;
        return await FfmpegPipeline.ProbeEncoderAsync(ffmpeg) == null ? 2 : 0;
    }
}
