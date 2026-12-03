using System.Net;
using System.Net.Sockets;
using TvBeam.Core;
using Xunit;

namespace TvBeam.Core.Tests;

public class TvDiscoveryTests
{
    /// <summary>A TV that answers discovery queries on a loopback port, like the Android receiver.</summary>
    private sealed class FakeTv : IDisposable
    {
        private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
        private int _queries;

        public FakeTv(string name)
        {
            var answer = UdpDiscovery.BuildAnswer(name, 47800);
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var r = await _udp.ReceiveAsync();
                        if (!r.Buffer.SequenceEqual(UdpDiscovery.BuildQuery())) continue;
                        Interlocked.Increment(ref _queries);
                        await _udp.SendAsync(answer, r.RemoteEndPoint);
                    }
                }
                catch (Exception e) when (e is ObjectDisposedException or SocketException) { }
            });
        }

        public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        public int Queries => Volatile.Read(ref _queries);
        public void Dispose() => _udp.Dispose();
    }

    private static TvDiscovery Create(FakeTv tv) => new(tv.Port,
        // 127.0.0.2 has no listener: on Windows its "port unreachable" must not break receiving.
        () => [IPAddress.Parse("127.0.0.2"), IPAddress.Loopback],
        useMdns: false, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100));

    private static async Task<IReadOnlyList<CastTarget>> WaitForDevicesAsync(TvDiscovery discovery)
    {
        var found = new TaskCompletionSource<IReadOnlyList<CastTarget>>(TaskCreationOptions.RunContinuationsAsynchronously);
        discovery.DevicesChanged += list => { if (list.Count > 0) found.TrySetResult(list); };
        if (discovery.Devices.Count > 0) return discovery.Devices;
        return await found.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task FindsTvThatAnswersUdpQueries()
    {
        using var tv = new FakeTv("Wohnzimmer TV");
        using var discovery = Create(tv);
        discovery.Start();
        var device = Assert.Single(await WaitForDevicesAsync(discovery));
        Assert.Equal(new CastTarget("Wohnzimmer TV", "127.0.0.1", 47800), device);
    }

    [Fact]
    public async Task SendsNothingWhilePaused()
    {
        using var tv = new FakeTv("TV");
        using var discovery = Create(tv);
        discovery.Start();
        await WaitForDevicesAsync(discovery);

        discovery.Paused = true;
        await Task.Delay(300); // a round that was already running may still finish
        var before = tv.Queries;
        await Task.Delay(600);
        Assert.Equal(before, tv.Queries);
        Assert.Single(discovery.Devices); // the list is kept while paused

        discovery.Paused = false;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (tv.Queries == before && DateTime.UtcNow < deadline) await Task.Delay(50);
        Assert.True(tv.Queries > before);
    }
}
