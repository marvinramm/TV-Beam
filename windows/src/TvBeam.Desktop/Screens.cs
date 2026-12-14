using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace TvBeam.Desktop;

/// <summary>A monitor in physical pixels. <see cref="DdaOutputIndex"/> is set when FFmpeg's ddagrab can capture it.</summary>
public sealed record ScreenInfo(int Number, string DeviceName, int X, int Y, int Width, int Height, bool Primary, int? DdaOutputIndex);

/// <summary>
/// Lists monitors through DXGI. ddagrab captures outputs of the default (first) adapter by index,
/// so only those get an output index; screens on other GPUs fall back to GDI capture.
/// </summary>
public static partial class Screens
{
    public static IReadOnlyList<ScreenInfo> All()
    {
        try
        {
            var list = EnumerateDxgi();
            if (list.Count > 0) return list;
        }
        catch (Exception)
        {
            // No DXGI (very old or remote sessions): fall through to the primary screen.
        }
        return [new ScreenInfo(1, "", 0, 0, GetSystemMetrics(0), GetSystemMetrics(1), true, null)];
    }

    /// <summary>LUID of the first graphics adapter (the one FFmpeg's ddagrab captures from).</summary>
    public static long? FirstAdapterLuid()
    {
        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref iid, out var factoryObject) != 0) return null;
            var factory = (IDXGIFactory1)factoryObject;
            try
            {
                if (factory.EnumAdapters1(0, out var adapter) != 0) return null;
                try
                {
                    if (adapter.GetDesc1(out var desc) != 0) return null;
                    return (long)desc.LuidHigh << 32 | desc.LuidLow;
                }
                finally { Marshal.ReleaseComObject(adapter); }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static List<ScreenInfo> EnumerateDxgi()
    {
        var iid = typeof(IDXGIFactory1).GUID;
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(ref iid, out var factoryObject));
        var factory = (IDXGIFactory1)factoryObject;
        var screens = new List<ScreenInfo>();
        try
        {
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter) == 0; a++)
            {
                try
                {
                    for (uint o = 0; adapter.EnumOutputs(o, out var output) == 0; o++)
                    {
                        try
                        {
                            if (output.GetDesc(out var d) != 0 || d.AttachedToDesktop == 0) continue;
                            if (screens.Any(s => s.DeviceName == d.DeviceName)) continue;
                            var number = Regex.Match(d.DeviceName, @"\d+$") is { Success: true } m ? int.Parse(m.Value) : screens.Count + 1;
                            screens.Add(new ScreenInfo(number, d.DeviceName, d.Left, d.Top, d.Right - d.Left, d.Bottom - d.Top,
                                d.Left == 0 && d.Top == 0, a == 0 ? (int)o : null));
                        }
                        finally { Marshal.ReleaseComObject(output); }
                    }
                }
                finally { Marshal.ReleaseComObject(adapter); }
            }
        }
        finally { Marshal.ReleaseComObject(factory); }
        return [.. screens.OrderBy(s => s.Number)];
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OutputDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public int Left, Top, Right, Bottom;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    // Only the vtable slots up to the methods used are declared; the others are placeholders.
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1 adapter);
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumOutputs(uint index, out IDXGIOutput output);
        void GetDesc(); void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out AdapterDesc1 desc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [ComImport, Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIOutput
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int GetDesc(out OutputDesc desc);
    }
}
