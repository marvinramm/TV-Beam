using System.Runtime.InteropServices;
using TvBeam.Core;

namespace TvBeam.Desktop;

/// <summary>
/// The sound of all apps except TV Beam, taken directly from the apps (WASAPI process loopback,
/// Windows 10 2004+) instead of from the speakers. Unlike speaker loopback this is not affected
/// by muting the speakers, which is what "Sound plays on: TV" does while casting.
/// Delivered as 48 kHz 16-bit stereo, converted by Windows.
/// </summary>
public sealed class ProcessLoopbackAudioSource : IAudioSource
{
    private const int SampleRateHz = 48_000, ChannelCount = 2;
    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly AutoResetEvent _ready = new(false);
    private readonly PcmChunker _chunker = new(SampleRateHz, ChannelCount, isFloat: false, bitsPerSample: 16);
    private readonly Thread _thread;
    private volatile bool _running;

    private ProcessLoopbackAudioSource(IAudioClient client)
    {
        _client = client;
        var format = new WaveFormatEx
        {
            FormatTag = 1, // PCM
            Channels = ChannelCount,
            SamplesPerSec = SampleRateHz,
            BitsPerSample = 16,
            BlockAlign = ChannelCount * 2,
            AvgBytesPerSec = SampleRateHz * ChannelCount * 2,
        };
        Check(_client.Initialize(0 /* shared */,
            StreamFlagLoopback | StreamFlagEventCallback | StreamFlagAutoConvertPcm | StreamFlagSrcDefaultQuality,
            200 * 10_000 /* 200 ms buffer */, 0, ref format, IntPtr.Zero));
        Check(_client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle()));
        var iid = typeof(IAudioCaptureClient).GUID;
        Check(_client.GetService(ref iid, out var service));
        _capture = (IAudioCaptureClient)service;
        _thread = new Thread(CaptureLoop) { IsBackground = true, Name = "TV Beam audio", Priority = ThreadPriority.AboveNormal };
    }

    /// <summary>Null if this Windows version or audio setup can't capture per app.</summary>
    public static ProcessLoopbackAudioSource? TryCreate()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return null;
        try
        {
            var client = ActivateAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return new ProcessLoopbackAudioSource(client);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public int SampleRate => _chunker.SampleRate;
    public int Channels => _chunker.Channels;
    public event Action<byte[], int>? DataAvailable;

    public void Start()
    {
        Check(_client.Start());
        _running = true;
        _thread.Start();
    }

    private void CaptureLoop()
    {
        var silence = Array.Empty<byte>();
        while (_running)
        {
            _ready.WaitOne(100);
            while (_running && _capture.GetNextPacketSize(out var frames) == 0 && frames > 0)
            {
                if (_capture.GetBuffer(out var data, out var count, out var flags, out _, out _) != 0) break;
                var bytes = (int)count * ChannelCount * 2;
                try
                {
                    if ((flags & BufferFlagSilent) != 0)
                    {
                        if (silence.Length < bytes) silence = new byte[bytes];
                        Emit(silence.AsSpan(0, bytes));
                    }
                    else
                    {
                        unsafe { Emit(new ReadOnlySpan<byte>((void*)data, bytes)); }
                    }
                }
                finally
                {
                    _capture.ReleaseBuffer(count);
                }
            }
        }
    }

    private void Emit(ReadOnlySpan<byte> pcm) =>
        _chunker.Write(pcm, (chunk, length) =>
        {
            if (DataAvailable is { } handler) handler(chunk, length);
            else BufferPool.Shared.Return(chunk);
        });

    public void Dispose()
    {
        _running = false;
        try { _client.Stop(); } catch { /* gone */ }
        if (_thread.IsAlive) _thread.Join(500);
        Marshal.ReleaseComObject(_capture);
        Marshal.ReleaseComObject(_client);
        _ready.Dispose();
    }

    private static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    // ---- Activation of the process loopback "device" ----

    private static Task<IAudioClient> ActivateAsync()
    {
        var parameters = new ActivationParams
        {
            ActivationType = 1, // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            TargetProcessId = (uint)Environment.ProcessId,
            ProcessLoopbackMode = 1, // EXCLUDE_TARGET_PROCESS_TREE: everything but TV Beam
        };
        var size = Marshal.SizeOf<ActivationParams>();
        var blob = Marshal.AllocHGlobal(size);
        Marshal.StructureToPtr(parameters, blob, false);
        var variant = new PropVariantBlob { Type = 65 /* VT_BLOB */, Size = (uint)size, Data = blob };
        var handler = new CompletionHandler(blob);
        var iid = typeof(IAudioClient).GUID;
        var hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, ref variant, handler, out _);
        if (hr < 0)
        {
            Marshal.FreeHGlobal(blob);
            Marshal.ThrowExceptionForHR(hr);
        }
        return handler.Result;
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath, ref Guid riid, ref PropVariantBlob activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation operation);

    private sealed class CompletionHandler(IntPtr blob) : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly TaskCompletionSource<IAudioClient> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IAudioClient> Result => _result.Task;

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            Marshal.FreeHGlobal(blob);
            try
            {
                var hr = operation.GetActivateResult(out var activateHr, out var activated);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                if (activateHr < 0) Marshal.ThrowExceptionForHR(activateHr);
                _result.TrySetResult((IAudioClient)activated);
            }
            catch (Exception e)
            {
                _result.TrySetException(e);
            }
            return 0;
        }
    }

    private const uint StreamFlagLoopback = 0x00020000, StreamFlagEventCallback = 0x00040000,
        StreamFlagSrcDefaultQuality = 0x08000000, StreamFlagAutoConvertPcm = 0x80000000;
    private const uint BufferFlagSilent = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariantBlob
    {
        public ushort Type;
        public ushort Reserved1, Reserved2, Reserved3;
        public uint Size;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public int SamplesPerSec;
        public int AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    /// <summary>Marks the completion handler as callable from any thread (required by the API).</summary>
    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject;

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, ref WaveFormatEx format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
