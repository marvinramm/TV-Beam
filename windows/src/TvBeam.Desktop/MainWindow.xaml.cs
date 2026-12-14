using System.ComponentModel;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TvBeam.Core;

namespace TvBeam.Desktop;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly AppSettings _settings;
    private readonly bool _demo;
    private readonly TvDiscovery? _discovery;
    private readonly string? _ffmpeg;
    private Task<EncoderProfile?> _encoder;
    private bool _encoderFromCache;
    private IReadOnlyList<ScreenInfo> _screens = [];
    private CastSession? _session;
    private CastStatus _status = new CastStatus.Idle();
    private string? _connectingName;
    private VirtualMonitor? _virtualMonitor;
    private const string ExtendScreen = "extend";

    public MainWindow() : this(AppSettings.Load(), demo: false) { }

    /// <param name="demo">No network, no FFmpeg: used to render README screenshots.</param>
    public MainWindow(AppSettings settings, bool demo)
    {
        _settings = settings;
        _demo = demo;
        InitializeComponent();
        DataContext = this;

        if (demo)
        {
            _encoder = Task.FromResult<EncoderProfile?>(null);
        }
        else
        {
            SpeakerMute.Restore(settings); // after a crash while casting to "TV only"
            _ffmpeg = FfmpegPipeline.Locate();
            _encoder = _ffmpeg == null ? Task.FromResult<EncoderProfile?>(null) : CachedOrProbe(_ffmpeg);
            _discovery = new TvDiscovery();
            _discovery.DevicesChanged += list => Dispatcher.BeginInvoke(() => ShowDevices(list));
            _discovery.Start();
        }

        ApplyTexts();
        LoadScreens(demo ? [new ScreenInfo(1, "", 0, 0, 2560, 1440, true, 0), new ScreenInfo(2, "", 2560, 0, 1920, 1080, false, 1)] : Screens.All());
        ManualHostBox.Text = settings.ManualHost ?? "";
        (settings.Output switch { AudioOutput.Both => AudioBoth, AudioOutput.Pc => AudioPc, _ => AudioTv }).IsChecked = true;
        (settings.Quality switch { Quality.Smooth => QualitySmooth, Quality.Sharp => QualitySharp, _ => QualityBalanced }).IsChecked = true;
        ShowDevices([]);
        Render();
    }

    /// <summary>
    /// Probing runs FFmpeg once per candidate encoder, so the result is remembered until FFmpeg changes
    /// (or casting fails with it).
    /// </summary>
    private Task<EncoderProfile?> CachedOrProbe(string ffmpeg)
    {
        var stamp = FfmpegStamp(ffmpeg);
        if (stamp != null && stamp == _settings.EncoderStamp && EncoderProfile.ByLabel(_settings.Encoder) is { } cached)
        {
            _encoderFromCache = true;
            return Task.FromResult<EncoderProfile?>(cached);
        }
        _encoderFromCache = false;
        return Task.Run(async () =>
        {
            var found = await FfmpegPipeline.ProbeEncoderAsync(ffmpeg);
            if (found != null)
                await Dispatcher.InvokeAsync(() =>
                {
                    _settings.Encoder = found.Label;
                    _settings.EncoderStamp = stamp;
                    _settings.Save();
                });
            return found;
        });
    }

    private static string? FfmpegStamp(string ffmpeg)
    {
        try
        {
            var info = new System.IO.FileInfo(ffmpeg);
            return $"{info.Length}-{info.LastWriteTimeUtc.Ticks}";
        }
        catch (Exception) { return null; }
    }

    // ---- Bindings for the TV list ----

    public event PropertyChangedEventHandler? PropertyChanged;
    public string CastLabel => Strings.Get("Cast");
    public bool CanCast => _status is CastStatus.Idle or CastStatus.Failed;

    // ---- Texts ----

    private void ApplyTexts()
    {
        TaglineText.Text = Strings.Get("Tagline");
        TvsHeader.Text = Strings.Get("SectionTvs");
        SearchingText.Text = Strings.Get("Searching");
        SearchingHintText.Text = Strings.Get("SearchingHint");
        ManualTitleText.Text = Strings.Get("ManualTitle");
        ManualHintText.Text = Strings.Get("ManualHint");
        ManualGoButton.Content = Strings.Get("ManualGo");
        SettingsHeader.Text = Strings.Get("SectionSettings");
        ScreenLabel.Text = Strings.Get("Screen");
        ExtendHintText.Text = Strings.Get("ExtendHint");
        ExtendDriverText.Text = Strings.Get("ExtendDriverNeeded");
        ExtendInstallButton.Content = Strings.Get("ExtendInstall");
        QualityLabel.Text = Strings.Get("Quality");
        QualitySmoothText.Text = Strings.Get("QualitySmooth");
        QualityBalancedText.Text = Strings.Get("QualityBalanced");
        QualitySharpText.Text = Strings.Get("QualitySharp");
        AudioTitleText.Text = Strings.Get("AudioTitle");
        AudioTvText.Text = Strings.Get("AudioTv");
        AudioBothText.Text = Strings.Get("AudioBoth");
        AudioPcText.Text = Strings.Get("AudioPc");
        DrmHintText.Text = Strings.Get("DrmHint");
        StopButton.Content = Strings.Get("Stop");
        DismissButton.Content = Strings.Get("Dismiss");
        VersionRun.Text = Strings.Format("Version", AppVersion);
        LicensesRun.Text = Strings.Get("Licenses");
    }

    private void LoadScreens(IReadOnlyList<ScreenInfo> screens)
    {
        _screens = screens;
        ScreenBox.Items.Clear();
        foreach (var s in screens)
        {
            var label = Strings.Format("ScreenItem", s.Number, s.Width, s.Height);
            if (s.Primary) label += $" ({Strings.Get("ScreenPrimary")})";
            ScreenBox.Items.Add(label);
        }
        ScreenBox.Items.Add(Strings.Get("ScreenExtend"));
        var index = _settings.Screen == ExtendScreen ? screens.Count : screens.ToList().FindIndex(s => s.DeviceName == _settings.Screen);
        if (index < 0) index = Math.Max(0, screens.ToList().FindIndex(s => s.Primary));
        ScreenBox.SelectedIndex = index;
    }

    // ---- State ----

    public void ShowDevices(IReadOnlyList<CastTarget> devices)
    {
        TvList.ItemsSource = devices;
        SearchingPanel.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetStatus(CastStatus status)
    {
        _status = status;
        // No discovery traffic while connecting or streaming: the network and CPU belong to the stream.
        if (_discovery != null) _discovery.Paused = status is CastStatus.Connecting or CastStatus.Live;
        Render();
    }

    private void Render()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanCast)));
        var busy = !CanCast;
        ManualHostBox.IsEnabled = !busy;
        ManualGoButton.IsEnabled = !busy;
        ScreenBox.IsEnabled = !busy;
        QualitySmooth.IsEnabled = QualityBalanced.IsEnabled = QualitySharp.IsEnabled = !busy;
        AudioTv.IsEnabled = AudioBoth.IsEnabled = AudioPc.IsEnabled = !busy;

        ErrorBanner.Visibility = Visibility.Collapsed;
        StatusCard.Visibility = Visibility.Collapsed;
        switch (_status)
        {
            case CastStatus.Connecting c:
                StatusCard.Visibility = Visibility.Visible;
                StatusTitle.Text = Strings.Format("ConnectingTo", c.Target);
                StatusDetails.Text = "";
                SetLive(false);
                break;
            case CastStatus.Live l:
                StatusCard.Visibility = Visibility.Visible;
                StatusTitle.Text = Strings.Format("Live", l.Target);
                StatusDetails.Text = $"{l.Width} × {l.Height} · {l.Encoder}";
                SetLive(true);
                break;
            case CastStatus.Failed f:
                ErrorBanner.Visibility = Visibility.Visible;
                ErrorText.Text = ErrorMessage(f);
                break;
        }
    }

    private void SetLive(bool live)
    {
        ConnectingBar.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
        // Deliberately static: an endless animation would redraw the window 60 times a second, and
        // every redraw is a changed desktop that the capture has to encode and send.
        LiveDot.Visibility = LiveHalo.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
    }

    private string ErrorMessage(CastStatus.Failed f) => f.Error switch
    {
        CastError.Unreachable => Strings.Format("ErrorUnreachable", f.Detail),
        CastError.Incompatible => Strings.Get("ErrorIncompatible"),
        CastError.Disconnected => Strings.Format("ErrorDisconnected", f.Detail),
        CastError.FfmpegMissing => Strings.Get("ErrorFfmpegMissing"),
        CastError.NoEncoder => Strings.Get("ErrorNoEncoder"),
        CastError.CaptureFailed => Strings.Get("ErrorCapture") + (string.IsNullOrWhiteSpace(f.Detail) ? "" : "\n" + f.Detail),
        CastError.Other when f.Detail == "address" => Strings.Get("ErrorBadAddress"),
        _ => Strings.Get("ErrorGeneric") + (string.IsNullOrWhiteSpace(f.Detail) ? "" : "\n" + f.Detail),
    };

    // ---- Casting ----

    private async void StartCast(CastTarget target)
    {
        if (_demo || !CanCast) return;
        _connectingName = target.Name;
        SetStatus(new CastStatus.Connecting(target.Name));
        if (_ffmpeg == null) { SetStatus(new CastStatus.Failed(CastError.FfmpegMissing, "")); return; }
        if (!_encoder.IsCompleted) StatusDetails.Text = Strings.Get("Preparing");
        var encoder = await _encoder;
        if (encoder == null) { SetStatus(new CastStatus.Failed(CastError.NoEncoder, "")); return; }
        if (_status is not CastStatus.Connecting || _connectingName != target.Name) return; // stopped meanwhile

        var captures = new List<(string Label, Func<ReceiverHello, Quality, CaptureSource> Make)>();
        if (IsExtendSelected)
        {
            if (!VirtualDisplayDriver.IsInstalled)
            {
                SetStatus(new CastStatus.Failed(CastError.CaptureFailed, Strings.Get("ExtendNoDriver")));
                return;
            }
            // The virtual screen is plugged in once the TV has told its resolution (first capture
            // attempt) and unplugged when the session ends.
            var monitor = new VirtualMonitor();
            _virtualMonitor = monitor;
            foreach (var path in Enum.GetValues<GpuPath>())
                captures.Add((new DesktopDuplicationCapture(0, 0, 0, path).Label, (hello, quality) =>
                    monitor.Ensure(hello, quality) is { DdaOutputIndex: int o } s
                        ? new DesktopDuplicationCapture(o, s.Width, s.Height, path)
                        : new UnavailableCapture()));
            captures.Add(("GDI", (hello, quality) =>
            {
                var s = monitor.Ensure(hello, quality);
                return new GdiCapture(s.X, s.Y, s.Width, s.Height);
            }));
        }
        else
        {
            AddScreenCaptures(captures, _screens.ElementAtOrDefault(ScreenBox.SelectedIndex) ?? Screens.All()[0]);
        }
        var preferred = captures.FindIndex(c => c.Label == _settings.Capture);
        if (preferred > 0) captures.Insert(0, captures[preferred]);
        if (preferred > 0) captures.RemoveAt(preferred + 1);

        var session = new CastSession(target, _settings.Quality, _ffmpeg, encoder, captures.Select(c => c.Make).ToList(),
            AudioFactory(_settings), Environment.MachineName);
        _session = session;
        session.StatusChanged += s => Dispatcher.BeginInvoke(() =>
        {
            if (_session != session) return;
            if (s is CastStatus.Idle or CastStatus.Failed)
            {
                _session = null;
                ReleaseVirtualMonitor();
            }
            if (s is CastStatus.Live live && live.Capture != _settings.Capture)
            {
                _settings.Capture = live.Capture;
                _settings.Save();
            }
            if (s is CastStatus.Failed { Error: CastError.CaptureFailed } && _encoderFromCache)
            {
                // The remembered encoder may be gone (new graphics card, driver): probe again next time.
                _settings.Encoder = null;
                _settings.Capture = null;
                _settings.Save();
                _encoder = CachedOrProbe(_ffmpeg);
            }
            SetStatus(s);
        });
        await session.StartAsync();
    }

    private bool IsExtendSelected => ScreenBox.SelectedIndex == _screens.Count;

    private void ReleaseVirtualMonitor()
    {
        var monitor = _virtualMonitor;
        _virtualMonitor = null;
        if (monitor != null) Task.Run(monitor.Dispose);
    }

    private static void AddScreenCaptures(List<(string Label, Func<ReceiverHello, Quality, CaptureSource> Make)> captures, ScreenInfo screen)
    {
        // Fastest first: scaled on the GPU and handed to the encoder without leaving video memory,
        // then GPU scaling with a copy, then CPU scaling, then GDI. Unsupported ones are skipped, and
        // the method that worked last time goes first.
        if (screen.DdaOutputIndex is int output)
            foreach (var path in Enum.GetValues<GpuPath>())
                captures.Add((new DesktopDuplicationCapture(output, 0, 0, path).Label,
                    (_, _) => new DesktopDuplicationCapture(output, screen.Width, screen.Height, path)));
        captures.Add(("GDI", (_, _) => new GdiCapture(screen.X, screen.Y, screen.Width, screen.Height)));
    }

    private void OnCastClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CastTarget target) StartCast(target);
    }

    private void OnManualGo(object sender, RoutedEventArgs e)
    {
        var input = ManualHostBox.Text.Trim();
        if (input.Length == 0) return;
        var host = input;
        var port = Proto.DefaultPort;
        var colon = input.LastIndexOf(':');
        if (colon > 0 && int.TryParse(input[(colon + 1)..], out var p) && p is > 0 and <= 65535)
        {
            host = input[..colon];
            port = p;
        }
        if (!IPAddress.TryParse(host, out _) && Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            SetStatus(new CastStatus.Failed(CastError.Other, "address"));
            return;
        }
        _settings.ManualHost = input;
        _settings.Save();
        StartCast(new CastTarget(host, host, port));
    }

    private void OnManualHostKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnManualGo(sender, e);
    }

    private void OnManualHostChanged(object sender, TextChangedEventArgs e) =>
        ManualHintText.Visibility = string.IsNullOrEmpty(ManualHostBox.Text) ? Visibility.Visible : Visibility.Collapsed;

    private void OnStop(object sender, RoutedEventArgs e)
    {
        var session = _session;
        _session = null;
        _connectingName = null;
        SetStatus(new CastStatus.Idle());
        session?.Stop();
        ReleaseVirtualMonitor();
    }

    private void OnDismissError(object sender, RoutedEventArgs e) => SetStatus(new CastStatus.Idle());

    private static string AppVersion =>
        typeof(MainWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";

    /// <summary>Opens the folder with the licenses of TV Beam and the included FFmpeg.</summary>
    private void OnLicenses(object sender, RoutedEventArgs e)
    {
        var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "licenses");
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
            {
                ArgumentList = { System.IO.Directory.Exists(dir) ? dir : AppContext.BaseDirectory },
                UseShellExecute = false,
            });
        }
        catch (Exception)
        {
            // No Explorer (e.g. Server Core): nothing to show.
        }
    }

    // ---- Settings ----

    private void OnQualityChecked(object sender, RoutedEventArgs e)
    {
        var quality = sender == QualitySmooth ? Quality.Smooth : sender == QualitySharp ? Quality.Sharp : Quality.Balanced;
        QualityDescText.Text = Strings.Get(quality switch
        {
            Quality.Smooth => "QualitySmoothDesc",
            Quality.Sharp => "QualitySharpDesc",
            _ => "QualityBalancedDesc",
        });
        if (_settings.Quality == quality) return;
        _settings.Quality = quality;
        if (!_demo) _settings.Save();
    }

    private void OnAudioChecked(object sender, RoutedEventArgs e)
    {
        var output = sender == AudioBoth ? AudioOutput.Both : sender == AudioPc ? AudioOutput.Pc : AudioOutput.Tv;
        AudioDescText.Text = Strings.Get(output switch
        {
            AudioOutput.Both => "AudioBothDesc",
            AudioOutput.Pc => "AudioPcDesc",
            _ => "AudioTvDesc",
        });
        if (_settings.Output == output) return;
        _settings.Output = output;
        if (!_demo) _settings.Save();
    }

    private static Func<IAudioSource?>? AudioFactory(AppSettings settings) => settings.Output switch
    {
        AudioOutput.Pc => null,
        AudioOutput.Both => () => new LoopbackAudioSource(),
        _ => () => SpeakerMute.CreateTvOnlySource(settings),
    };

    private void OnScreenChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateExtendPanel();
        var key = IsExtendSelected ? ExtendScreen : _screens.ElementAtOrDefault(ScreenBox.SelectedIndex)?.DeviceName;
        if (key == null || key == _settings.Screen) return;
        _settings.Screen = key;
        if (!_demo) _settings.Save();
    }

    private void UpdateExtendPanel()
    {
        var extend = ScreenBox.SelectedIndex >= 0 && IsExtendSelected;
        ExtendPanel.Visibility = extend ? Visibility.Visible : Visibility.Collapsed;
        DriverPanel.Visibility = extend && !_demo && !VirtualDisplayDriver.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnInstallDriver(object sender, RoutedEventArgs e)
    {
        ExtendInstallButton.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(text => ExtendStatusText.Text = text); // created on the UI thread
            await Task.Run(() => VirtualDisplayDriver.InstallAsync(progress));
            ExtendStatusText.Text = Strings.Get("ExtendInstalled");
        }
        catch (OperationCanceledException)
        {
            ExtendStatusText.Text = Strings.Get("ExtendCancelled");
        }
        catch (Exception ex)
        {
            ExtendStatusText.Text = Strings.Format("ExtendInstallFailed", ex.Message);
        }
        finally
        {
            ExtendInstallButton.IsEnabled = true;
            if (VirtualDisplayDriver.IsInstalled) DriverPanel.Visibility = Visibility.Collapsed;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _session?.Stop();
        _virtualMonitor?.Dispose();
        _discovery?.Dispose();
        base.OnClosed(e);
    }
}
