using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TvBeam.Core;

namespace TvBeam.Desktop;

/// <summary>"TV Beam.exe --screenshot &lt;dir&gt;": renders the window in every language for the README.</summary>
public static class Screenshots
{
    private static readonly CastTarget[] Tvs =
    [
        new("Living room TV", "192.168.1.42", 47800),
        new("Bedroom", "192.168.1.57", 47800),
    ];

    public static void Render(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var language in Strings.Languages)
        {
            Strings.SetLanguage(new CultureInfo(language));
            Shoot(Path.Combine(directory, $"windows-idle-{language}.png"), ThemeMode.Light, w => w.ShowDevices(Tvs));
            Shoot(Path.Combine(directory, $"windows-live-{language}.png"), ThemeMode.Light, w =>
            {
                w.ShowDevices(Tvs);
                w.SetStatus(new CastStatus.Live(Tvs[0].Name, 1920, 1072, "NVIDIA NVENC", "Desktop Duplication"));
            });
        }
        Strings.SetLanguage(new CultureInfo("en"));
        Shoot(Path.Combine(directory, "windows-live-dark.png"), ThemeMode.Dark, w =>
        {
            w.ShowDevices(Tvs);
            w.SetStatus(new CastStatus.Live(Tvs[0].Name, 1920, 1072, "NVIDIA NVENC", "Desktop Duplication"));
        });
    }

    private static void Shoot(string file, ThemeMode theme, Action<MainWindow> setup)
    {
        Application.Current.ThemeMode = theme;
        var window = new MainWindow(new AppSettings(), demo: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 40, Top = 40, ShowActivated = false,
            SizeToContent = SizeToContent.Height, // whole page, no scroll bar
        };
        setup(window);
        window.Show();
        window.UpdateLayout();
        DoEvents();

        var root = (FrameworkElement)window.Content;
        var scale = 2.0;
        var width = (int)Math.Ceiling(root.ActualWidth * scale);
        var height = (int)Math.Ceiling(root.ActualHeight * scale);
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bounds = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            // Fluent windows are transparent (Mica), so paint the Mica fallback colour.
            var background = theme == ThemeMode.Dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
            dc.DrawRectangle(new SolidColorBrush(background), null, bounds);
            // Absolute viewbox: keep the margins (a plain VisualBrush crops to the drawn content).
            dc.DrawRectangle(new VisualBrush(root)
            {
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
            }, null, bounds);
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(file)) encoder.Save(stream);
        window.Close();
    }

    private static void DoEvents()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
}
