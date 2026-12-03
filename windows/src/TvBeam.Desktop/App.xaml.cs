using System.Windows;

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
        new MainWindow().Show();
    }
}
