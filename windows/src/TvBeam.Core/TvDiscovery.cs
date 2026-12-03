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
    private static readonly TimeSpan UdpExpiry = TimeSpan.FromSeconds(10);
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, (CastTarget Target, long Seen)> _udp = new();
    private IReadOnlyList<CastTarget> _mdns = [];
    private IReadOnlyList<CastTarget> _devices = [];

    public event Action<IReadOnlyList<CastTarget>>? DevicesChanged;

    public IReadOnlyList<CastTarget> Devices => _devices;

    public void Start()
    {
        _ = Task.Run(MdnsLoopAsync);
        _ = Task.Run(UdpLoopAsync);
    }

    private void Publish()
    {
        List<CastTarget> merged;
        lock (_lock)
        {
            var limit = Stopwatch.GetTimestamp() - (long)(UdpExpiry.TotalSeconds * Stopwatch.Frequency);
            foreach (var (host, entry) in _udp)
                if (entry.Seen < limit) _udp.TryRemove(host, out _);
            merged = _mdns.Concat(_udp.Values.Select(v => v.Target))
                .DistinctBy(t => (t.Host, t.Port))
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (merged.SequenceEqual(_devices)) return;
            _devices = merged;
        }
        DevicesChanged?.Invoke(merged);
    }

    private async Task MdnsLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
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
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // Network changes, no interfaces etc.: just try again.
            }
            try { await Task.Delay(TimeSpan.FromSeconds(3), _cts.Token); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task UdpLoopAsync()
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        var query = UdpDiscovery.BuildQuery();
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try { result = await udp.ReceiveAsync(_cts.Token); }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (e is SocketException or ObjectDisposedException) { continue; }
                if (UdpDiscovery.ParseAnswer(result.Buffer) is not { } answer) continue;
                var host = result.RemoteEndPoint.Address.ToString();
                var name = string.IsNullOrWhiteSpace(answer.Name) ? host : answer.Name;
                _udp[host] = (new CastTarget(name, host, answer.Port), Stopwatch.GetTimestamp());
                Publish();
            }
        });
        for (var round = 0; !_cts.IsCancellationRequested; round++)
        {
            foreach (var target in UdpDiscovery.QueryTargets())
            {
                try { await udp.SendAsync(query, new IPEndPoint(target, UdpDiscovery.Port), _cts.Token); }
                catch (OperationCanceledException) { return; }
                catch (SocketException) { /* unreachable network etc. */ }
            }
            Publish(); // expire TVs that stopped answering
            try { await Task.Delay(TimeSpan.FromSeconds(round < 3 ? 1 : 3), _cts.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    public void Dispose() => _cts.Cancel();
}
