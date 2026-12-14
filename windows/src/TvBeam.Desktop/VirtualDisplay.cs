using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;
using TvBeam.Core;

namespace TvBeam.Desktop;

/// <summary>
/// The free, signed Parsec Virtual Display Driver (an Indirect Display Driver by Parsec). It is not
/// part of TV Beam: when the user picks "TV as an extra screen" the first time, TV Beam downloads
/// the official installer from Parsec, checks its checksum and signature and runs it (UAC prompt).
/// Controlling the driver afterwards needs no admin rights.
/// </summary>
public static class VirtualDisplayDriver
{
    public const string Version = "0.45.0.0";
    public const string DownloadUrl = "https://builds.parsec.app/vdd/parsec-vdd-0.45.0.0.exe";

    /// <summary>SHA-256 of the official 0.45.0.0 installer (checked in CI); null = rely on the signature check alone.</summary>
    public static readonly string? InstallerSha256 = "E23332448FDAF5AA017CB308DB5EF6855FAC526A7DED05D80C039404126D5362";

    public static bool IsInstalled => ParsecVdd.DevicePath() != null;

    /// <summary>Downloads, verifies and installs the driver. Throws with a readable message on failure.</summary>
    public static async Task InstallAsync(IProgress<string>? progress, CancellationToken ct = default)
    {
        var dir = Path.Combine(Path.GetTempPath(), "TV Beam");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"parsec-vdd-{Version}.exe");
        progress?.Report(Strings.Get("ExtendDownloading"));
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
        await using (var source = await http.GetStreamAsync(DownloadUrl, ct))
        await using (var target = File.Create(file))
            await source.CopyToAsync(target, ct);

        Verify(file);

        progress?.Report(Strings.Get("ExtendInstalling"));
        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(file, "/S") { UseShellExecute = true, Verb = "runas" })
                ?? throw new InvalidOperationException("Setup did not start");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // ERROR_CANCELLED: UAC declined
        {
            throw new OperationCanceledException(Strings.Get("ExtendCancelled"), e);
        }
        await process.WaitForExitAsync(ct);
        try { File.Delete(file); } catch { /* temp file */ }

        // The device can take a moment to start after setup returns.
        for (var i = 0; i < 20 && !IsInstalled; i++) await Task.Delay(500, ct);
        if (!IsInstalled) throw new InvalidOperationException(Strings.Get("ExtendRestart"));
    }

    /// <summary>Checksum (when pinned) and a valid Authenticode signature by Parsec.</summary>
    public static void Verify(string file)
    {
        if (InstallerSha256 is { } expected)
        {
            using var stream = File.OpenRead(file);
            var actual = Convert.ToHexString(SHA256.HashData(stream));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Checksum mismatch ({actual})");
        }
        if (!Authenticode.IsTrusted(file)) throw new InvalidOperationException("Invalid signature");
        var signer = Authenticode.Signer(file);
        if (signer == null || !signer.Contains("Parsec", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Unexpected signer: {signer}");
    }
}

/// <summary>
/// "TV as an extra screen": plugs in a virtual monitor with the TV's resolution while casting.
/// Windows extends the desktop onto it like onto a real monitor; it is unplugged on
/// <see cref="Dispose"/>. If TV Beam dies, the driver removes it by itself within about a second,
/// because the keep-alive pings stop.
/// </summary>
public sealed class VirtualMonitor : IDisposable
{
    private readonly object _lock = new();
    private ParsecVdd? _vdd;
    private int _index = -1;
    private ScreenInfo? _screen;
    private Exception? _failure;

    /// <summary>The virtual monitor for this TV, plugged in on the first call. Thread-safe, idempotent.</summary>
    public ScreenInfo Ensure(ReceiverHello tv, Quality quality)
    {
        lock (_lock)
        {
            if (_screen != null) return _screen;
            if (_failure != null) throw _failure;
            try
            {
                _screen = Plug(tv, quality);
                return _screen;
            }
            catch (Exception e)
            {
                _failure = e;
                Unplug();
                throw;
            }
        }
    }

    /// <summary>Step-by-step record of the last attempt, for troubleshooting.</summary>
    public static string LogPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TV Beam", "extra-screen.log");

    private readonly StringWriter _log = new();

    private void Log(string line) => _log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");

    private ScreenInfo Plug(ReceiverHello tv, Quality quality)
    {
        try
        {
            return PlugLogged(tv, quality);
        }
        catch (Exception e)
        {
            Log($"Failed: {e.Message}");
            foreach (var s in Screens.All()) Log($"Screen now: {s}");
            throw;
        }
        finally
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.WriteAllText(LogPath, _log.ToString());
            }
            catch (IOException) { /* best effort */ }
            catch (UnauthorizedAccessException) { /* best effort */ }
        }
    }

    private ScreenInfo PlugLogged(ReceiverHello tv, Quality quality)
    {
        Log($"TV Beam {typeof(VirtualMonitor).Assembly.GetName().Version}, Windows {Environment.OSVersion.Version}, TV {tv.DisplayWidth}x{tv.DisplayHeight}, {quality}");
        var vdd = ParsecVdd.Open() ?? throw new InvalidOperationException(Strings.Get("ExtendNoDriver"));
        _vdd = vdd;
        var version = vdd.Version;
        Log($"Driver version: {version}");
        // Render the virtual screen on the GPU that FFmpeg's capture uses (the first adapter), so
        // it can be captured on the GPU.
        if (version >= 45 && Screens.FirstAdapterLuid() is { } luid) Log($"Render adapter {luid:X}: {vdd.SetRenderAdapter(luid)}");

        var before = Screens.All();
        foreach (var s in before) Log($"Screen before: {s}");
        var names = before.Select(s => s.DeviceName).ToHashSet();
        _index = vdd.AddDisplay();
        Log($"Added display: index {_index}");
        if (_index < 0) throw new InvalidOperationException($"{Strings.Get("ExtendFailed")}\n{LogPath}");

        ScreenInfo? Added(bool requireOwnArea)
        {
            var all = Screens.All();
            return all.FirstOrDefault(s => !names.Contains(s.DeviceName) && (!requireOwnArea || !all.Any(o => o != s && Overlaps(o, s))));
        }

        // Windows normally extends the desktop onto a new monitor, but it remembers the layout per
        // set of monitors: after "Duplicate" or "PC screen only" (Win+P) the new screen would mirror
        // the main one or stay dark. Then switch to "Extend", as Win+P would.
        var screen = WaitFor(() => Added(true), TimeSpan.FromSeconds(4));
        if (screen == null)
        {
            Log($"Not extended yet ({Added(false)?.ToString() ?? "not on the desktop"}), switching Windows to Extend");
            Log($"SetDisplayConfig(Extend): {DisplayTopology.Extend()}");
            screen = WaitFor(() => Added(true), TimeSpan.FromSeconds(8));
        }
        if (screen == null) throw new InvalidOperationException($"{Strings.Get("ExtendFailed")}\n{LogPath}");
        Log($"Virtual screen: {screen}");

        var (w, h) = StreamSizing.VirtualScreenMode(tv, quality);
        if (screen.Width != w || screen.Height != h)
        {
            Log($"Set mode {w}x{h}: {DisplayMode.Set(screen.DeviceName, w, h, 60)}");
            var name = screen.DeviceName;
            screen = WaitFor(() => Screens.All().FirstOrDefault(s => s.DeviceName == name && s.Width == w && s.Height == h),
                TimeSpan.FromSeconds(5)) ?? Screens.All().FirstOrDefault(s => s.DeviceName == name) ?? screen;
            Log($"Virtual screen now: {screen}");
        }
        return screen;
    }

    private static bool Overlaps(ScreenInfo a, ScreenInfo b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static ScreenInfo? WaitFor(Func<ScreenInfo?> find, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            if (find() is { } found) return found;
            Thread.Sleep(200);
        }
        return null;
    }

    private void Unplug()
    {
        if (_vdd == null) return;
        if (_index >= 0) _vdd.RemoveDisplay(_index);
        _index = -1;
        _vdd.Dispose();
        _vdd = null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            Unplug();
            _screen = null;
        }
    }
}

/// <summary>Sets a monitor's resolution (no admin rights needed).</summary>
internal static class DisplayMode
{
    /// <summary>Returns the DISP_CHANGE result (0 = done).</summary>
    public static int Set(string deviceName, int width, int height, int hz)
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>(), DeviceName = "", FormName = "" };
        mode.PelsWidth = width;
        mode.PelsHeight = height;
        mode.DisplayFrequency = hz;
        mode.Fields = 0x80000 | 0x100000 | 0x400000; // DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY
        return ChangeDisplaySettingsExW(deviceName, ref mode, IntPtr.Zero, 0x1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero);
    }

    /// <summary>Takes a monitor off the desktop and saves that (like "Disconnect this display").</summary>
    public static int Detach(string deviceName)
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>(), DeviceName = "", FormName = "" };
        mode.Fields = 0x20 | 0x80000 | 0x100000; // DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT, all 0
        var result = ChangeDisplaySettingsExW(deviceName, ref mode, IntPtr.Zero, 0x1 | 0x10000000 /* UPDATEREGISTRY | NORESET */, IntPtr.Zero);
        return result != 0 ? result : ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string deviceName, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string? deviceName, IntPtr mode, IntPtr hwnd, uint flags, IntPtr param);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
}

/// <summary>Switches the monitor layout like Win+P does (no admin rights needed).</summary>
internal static class DisplayTopology
{
    private const uint Clone_ = 0x2, Extend_ = 0x4, Apply = 0x80;

    /// <summary>Returns the Win32 result (0 = done).</summary>
    public static int Extend() => SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, Apply | Extend_);

    public static int Clone() => SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, Apply | Clone_);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint pathCount, IntPtr paths, uint modeCount, IntPtr modes, uint flags);
}

/// <summary>
/// Minimal client for the Parsec VDD control interface (IOCTLs as documented by
/// github.com/nomi-san/parsec-vdd). The driver drops all displays about a second after the last
/// ping, so a background thread pings every 50 ms while the handle is open.
/// </summary>
internal sealed class ParsecVdd : IDisposable
{
    private static readonly Guid AdapterInterface = new("00b41627-04c4-429e-a26e-0265cf50c8fa");
    private const uint IoctlAdd = 0x0022e004, IoctlRemove = 0x0022a008, IoctlUpdate = 0x0022a00c,
        IoctlVersion = 0x0022e010, IoctlSetRenderAdapter = 0x0022a014;

    private readonly SafeFileHandle _handle;
    private readonly object _io = new();
    private readonly Thread _pinger;
    private volatile bool _open = true;

    private ParsecVdd(SafeFileHandle handle)
    {
        _handle = handle;
        _pinger = new Thread(() =>
        {
            while (_open)
            {
                Control(IoctlUpdate, []);
                Thread.Sleep(50);
            }
        }) { IsBackground = true, Name = "TV Beam virtual display" };
        _pinger.Start();
    }

    public static ParsecVdd? Open()
    {
        if (DevicePath() is not { } path) return null;
        var handle = CreateFileW(path, 0xC0000000 /* GENERIC_READ | GENERIC_WRITE */, 3 /* share read/write */,
            IntPtr.Zero, 3 /* OPEN_EXISTING */, 0x40000000 /* FILE_FLAG_OVERLAPPED */, IntPtr.Zero);
        return handle.IsInvalid ? null : new ParsecVdd(handle);
    }

    public int Version => Control(IoctlVersion, []);

    public int AddDisplay()
    {
        var index = Control(IoctlAdd, []);
        Control(IoctlUpdate, []);
        return index;
    }

    public void RemoveDisplay(int index)
    {
        Control(IoctlRemove, [(byte)(index >> 8), (byte)index]); // 16-bit big endian
        Control(IoctlUpdate, []);
    }

    /// <summary>Driver 0.45+: render the virtual displays on this GPU (LUID at bytes 1-8).</summary>
    public int SetRenderAdapter(long luid)
    {
        var data = new byte[9];
        BitConverter.TryWriteBytes(data.AsSpan(1), luid);
        return Control(IoctlSetRenderAdapter, data);
    }

    private int Control(uint code, byte[] input)
    {
        lock (_io)
        {
            if (_handle.IsInvalid || _handle.IsClosed) return -1;
            var inBuffer = new byte[32];
            input.CopyTo(inBuffer, 0);
            var outBuffer = new byte[4];
            using var done = new ManualResetEvent(false);
            var overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            var inPtr = GCHandle.Alloc(inBuffer, GCHandleType.Pinned);
            var outPtr = GCHandle.Alloc(outBuffer, GCHandleType.Pinned);
            try
            {
                Marshal.StructureToPtr(new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);
                if (!DeviceIoControl(_handle, code, inPtr.AddrOfPinnedObject(), 32, outPtr.AddrOfPinnedObject(), 4, IntPtr.Zero, overlapped)
                    && Marshal.GetLastWin32Error() != 997 /* ERROR_IO_PENDING */)
                    return -1;
                if (!GetOverlappedResultEx(_handle, overlapped, out _, 5000, false))
                {
                    CancelIoEx(_handle, overlapped);
                    GetOverlappedResult(_handle, overlapped, out _, true); // wait for the cancellation before freeing
                    return -1;
                }
                return BitConverter.ToInt32(outBuffer);
            }
            finally
            {
                inPtr.Free();
                outPtr.Free();
                Marshal.FreeHGlobal(overlapped);
            }
        }
    }

    public void Dispose()
    {
        _open = false;
        if (_pinger.IsAlive && _pinger != Thread.CurrentThread) _pinger.Join(500);
        lock (_io) _handle.Dispose();
    }

    /// <summary>Device path of the driver's control interface, or null if the driver isn't installed/running.</summary>
    public static string? DevicePath()
    {
        var guid = AdapterInterface;
        var set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x2 | 0x10 /* PRESENT | DEVICEINTERFACE */);
        if (set == new IntPtr(-1)) return null;
        try
        {
            var data = new DeviceInterfaceData { Size = Marshal.SizeOf<DeviceInterfaceData>() };
            if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, 0, ref data)) return null;
            SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var size, IntPtr.Zero);
            if (size <= 0) return null;
            var detail = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6); // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W
                if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out _, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(detail + 4);
            }
            finally { Marshal.FreeHGlobal(detail); }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid guid, int index, ref DeviceInterfaceData data);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref DeviceInterfaceData data, IntPtr detail, int detailSize, out int requiredSize, IntPtr devInfo);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, int inSize, IntPtr outBuffer, int outSize, IntPtr returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResultEx(SafeFileHandle file, IntPtr overlapped, out int transferred, uint milliseconds, bool alertable);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle file, IntPtr overlapped, out int transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
}

/// <summary>Authenticode check of a downloaded file (WinVerifyTrust) and its signer's name.</summary>
internal static class Authenticode
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static bool IsTrusted(string file)
    {
        var fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        var path = Marshal.StringToHGlobalUni(file);
        try
        {
            Marshal.StructureToPtr(new FileInfo { Size = Marshal.SizeOf<FileInfo>(), FilePath = path }, fileInfo, false);
            var data = new TrustData
            {
                Size = Marshal.SizeOf<TrustData>(),
                UiChoice = 2,          // WTD_UI_NONE
                RevocationChecks = 0,  // WTD_REVOKE_NONE (offline-safe)
                UnionChoice = 1,       // WTD_CHOICE_FILE
                File = fileInfo,
                StateAction = 0,
            };
            var action = GenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(path);
            Marshal.FreeHGlobal(fileInfo);
        }
    }

    public static string? Signer(string file)
    {
        try
        {
#pragma warning disable SYSLIB0057 // reading the signer of a signed file has no replacement API
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return cert.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public int Size;
        public IntPtr FilePath;
        public IntPtr File;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public IntPtr PolicyCallbackData, SipClientData;
        public int UiChoice, RevocationChecks, UnionChoice;
        public IntPtr File;
        public int StateAction;
        public IntPtr StateData, UrlReference;
        public int ProvFlags, UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);
}
