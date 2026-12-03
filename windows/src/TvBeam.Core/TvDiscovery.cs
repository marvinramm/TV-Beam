using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Zeroconf;

namespace TvBeam.Core;

/// <summary>
/// Finds TVs running the TV Beam app via mDNS / DNS-SD and, in parallel, via UDP queries
/// (<see cref="UdpDiscovery"/>) for networks that filter multicast.
/// </summary>
public sealed class TvDiscovery : IDisposable
{
    private static readonly TimeSpan Expiry = TimeSpan.FromSeconds(12);
    // Windows: an ICMP "port unreachable" from a host without TV Beam would otherwise make the
    // next receive fail with WSAECONNRESET.
    private const int SioUdpConnReset = -1744830452;

    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, (CastTarget Target, long Seen)> _udp = new();
    private readonly int _udpPort;
    private readonly Func<IEnumerable<IPAddress>> _targets;
    private readonly bool _useMdns;
    private readonly TimeSpan _fastInterval, _slowInterval;
    private IReadOnlyList<CastTarget> _mdns = [];
    private IReadOnlyList<CastTarget> _devices = [];
    private TaskCompletionSource _resumed = CompletedSource();
    private volatile bool _paused;

    public TvDiscovery() : this(UdpDiscovery.Port, UdpDiscovery.QueryTargets, useMdns: true,
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4)) { }

    internal TvDiscovery(int udpPort, Func<IEnumerable<IPAddress>> targets, bool useMdns, TimeSpan fastInterval, TimeSpan slowInterval)
    {
        _udpPort = udpPort;
        _targets = targets;
        _useMdns = useMdns;
        _fastInterval = fastInterval;
        _slowInterval = slowInterval;
    }

    public event Action<IReadOnlyList<CastTarget>>? DevicesChanged;

    public IReadOnlyList<CastTarget> Devices => _devices;

    /// <summary>
    /// While paused (e.g. during a cast) no queries are sent, so discovery costs nothing; the list
    /// is kept. Resuming starts a fresh, fast round.
    /// </summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            lock (_lock)
            {
                if (_paused == value) return;
                _paused = value;
                if (value) _resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                else _resumed.TrySetResult();
            }
        }
    }

    public void Start()
    {
        if (_useMdns) _ = Task.Run(MdnsLoopAsync);
        _ = Task.Run(UdpLoopAsync);
    }

    private static TaskCompletionSource CompletedSource()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }

    private async Task<bool> WaitWhilePausedAsync()
    {
        Task resumed;
        lock (_lock) resumed = _resumed.Task;
        if (resumed.IsCompleted) return false;
        await resumed.WaitAsync(_cts.Token);
        return true;
    }

    private void Publish()
    {
        List<CastTarget> merged;
        lock (_lock)
        {
            if (!_paused)
            {
                var limit = Stopwatch.GetTimestamp() - (long)(Expiry.TotalSeconds * Stopwatch.Frequency);
                foreach (var (host, entry) in _udp)
                    if (entry.Seen < limit) _udp.TryRemove(host, out _);
            }
            merged = _mdns.Concat(_udp.Values.Select(v => v.Target))
                .DistinctBy(t => t.Host)
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(t => t.Host, StringComparer.Ordinal)
                .ToList();
            if (merged.SequenceEqual(_devices)) return;
            _devices = merged;
        }
        try { DevicesChanged?.Invoke(merged); } catch { /* a faulty listener must not stop discovery */ }
    }

    private async Task MdnsLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await WaitWhilePausedAsync();
                var hosts = await ZeroconfResolver.ResolveAsync(
                    Proto.ServiceType, scanTime: TimeSpan.FromSeconds(2), cancellationToken: _cts.Token);
                var found = new List<CastTarget>();
                foreach (var host in hosts)
                {
                    var address = host.IPAddresses
                        .Select(a => IPAddress.TryParse(a, out var ip) ? ip : null)
                        .OfType<IPAddress>()
                        .OrderBy(ip => ip.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                        .FirstOrDefault();
                    if (address == null) continue;
                    foreach (var service in host.Services.Values)
                    {
                        var name = service.Name.Split("._tvbeam")[0];
                        found.Add(new CastTarget(string.IsNullOrWhiteSpace(name) ? host.DisplayName : name, address.ToString(), service.Port));
                    }
                }
                lock (_lock) _mdns = found;
                Publish();
                await Task.Delay(TimeSpan.FromSeconds(5), _cts.Token);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // Network changes, no interfaces, port 5353 in use etc.: try again a bit later.
                try { await Task.Delay(TimeSpan.FromSeconds(5), _cts.Token); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task UdpLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await RunUdpAsync();
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // Socket could not be created (no network yet, adapter reset …): start over.
                try { await Task.Delay(TimeSpan.FromSeconds(3), _cts.Token); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task RunUdpAsync()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
        if (OperatingSystem.IsWindows())
            socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
        // Bind before receiving: an unbound socket cannot receive (.NET throws InvalidOperationException).
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));

        using var socketFailed = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var receive = Task.Run(() => ReceiveLoopAsync(socket, socketFailed));
        var query = UdpDiscovery.BuildQuery();
        try
        {
            var round = 0;
            while (!socketFailed.IsCancellationRequested)
            {
                if (await WaitWhilePausedAsync()) round = 0; // resumed: search quickly again
                foreach (var target in _targets())
                {
                    try { await socket.SendToAsync(query, SocketFlags.None, new IPEndPoint(target, _udpPort), socketFailed.Token); }
                    catch (SocketException) { /* network unreachable, no route etc. */ }
                }
                Publish(); // expire TVs that stopped answering
                await Task.Delay(round++ < 3 ? _fastInterval : _slowInterval, socketFailed.Token);
            }
        }
        catch (OperationCanceledException) when (socketFailed.IsCancellationRequested) { }
        finally
        {
            socketFailed.Cancel();
            await receive;
        }
        _cts.Token.ThrowIfCancellationRequested();
        throw new SocketException((int)SocketError.NotSocket); // receiving failed for good: recreate the socket
    }

    private async Task ReceiveLoopAsync(Socket socket, CancellationTokenSource failed)
    {
        var buffer = new byte[512];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);
        var errors = 0;
        while (!failed.IsCancellationRequested)
        {
            SocketReceiveFromResult result;
            try
            {
                result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, failed.Token);
                errors = 0;
            }
            catch (OperationCanceledException) { return; }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize && ++errors < 100)
            {
                continue; // a stray ICMP error or an oversized datagram: not fatal
            }
            catch (Exception)
            {
                failed.Cancel(); // anything else: let the sender loop recreate the socket
                return;
            }
            if (UdpDiscovery.ParseAnswer(buffer[..result.ReceivedBytes]) is not { } answer) continue;
            var host = ((IPEndPoint)result.RemoteEndPoint).Address.ToString();
            var name = string.IsNullOrWhiteSpace(answer.Name) ? host : answer.Name;
            _udp[host] = (new CastTarget(name, host, answer.Port), Stopwatch.GetTimestamp());
            Publish();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        lock (_lock) _resumed.TrySetResult();
    }
}
