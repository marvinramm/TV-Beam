using TvBeam.Core;
using Xunit;

namespace TvBeam.Core.Tests;

public class ProtocolTests
{
    // Produced by Java's DataOutputStream (what the Android apps use): receiver hello with a name
    // containing umlaut, euro sign, emoji (surrogate pair) and NUL, followed by a 3-byte key frame.
    private const string JavaGolden =
        "5456423100000001001d576f686e7a696d6d657220545620c3bce282ac20eda0bdedb3ba20c08000000f000000087000" +
        "00100000000900020100000000075bcd1500000003000001";

    private const string GoldenName = "Wohnzimmer TV ü€ \U0001F4FA \0";

    [Fact]
    public void ReadsBytesWrittenByJava()
    {
        var input = new MemoryStream(Convert.FromHexString(JavaGolden));
        Assert.Equal(new ReceiverHello(GoldenName, 3840, 2160, 4096, 2304), Wire.ReadReceiverHello(input));
        var packet = Wire.ReadPacket(input);
        Assert.Equal(Proto.VideoFrame, packet.Type);
        Assert.True(packet.IsKeyFrame);
        Assert.Equal(123456789L, packet.PtsUs);
        Assert.Equal(new byte[] { 0, 0, 1 }, packet.Data);
    }

    [Fact]
    public void WritesExactlyWhatJavaWrites()
    {
        var output = new MemoryStream();
        Wire.WriteReceiverHello(output, new ReceiverHello(GoldenName, 3840, 2160, 4096, 2304));
        Wire.WritePacket(output, new Packet(Proto.VideoFrame, Proto.FlagKeyFrame, 123456789L, [0, 0, 1, 9, 9], 3));
        Assert.Equal(JavaGolden, Convert.ToHexString(output.ToArray()).ToLowerInvariant());
    }

    [Fact]
    public void SenderHelloRoundTrip()
    {
        var stream = new MemoryStream();
        Wire.WriteSenderHello(stream, "Büro-PC");
        stream.Position = 0;
        Assert.Equal("Büro-PC", Wire.ReadSenderHello(stream));
    }

    [Fact]
    public void RejectsForeignPeer()
    {
        var input = new MemoryStream(Convert.FromHexString("1234567800000001"));
        Assert.Throws<ProtocolException>(() => Wire.ReadReceiverHello(input));
    }

    [Theory]
    [InlineData(2560, 1440, Quality.Balanced, 1920, 1072)]  // preset caps the long edge
    [InlineData(1920, 1080, Quality.Sharp, 1920, 1072)]     // TV panel 1920x1080 caps 1440p
    [InlineData(3840, 2160, Quality.Smooth, 1280, 720)]
    [InlineData(1366, 768, Quality.Balanced, 1360, 768)]     // multiples of 16
    public void FitsStreamToPresetAndTv(int sw, int sh, Quality q, int w, int h)
    {
        var tv = new ReceiverHello("TV", 1920, 1080, 4096, 2304);
        Assert.Equal((w, h), StreamSizing.Fit(sw, sh, q, tv));
    }
}

public class UdpDiscoveryTests
{
    [Fact]
    public void QueryMatchesTheAndroidApp() =>
        Assert.Equal("545642310000000101", Convert.ToHexString(UdpDiscovery.BuildQuery()).ToLowerInvariant());

    [Fact]
    public void ParsesAnswers()
    {
        Assert.Equal(("Wohnzimmer TV ü", 47800), UdpDiscovery.ParseAnswer(UdpDiscovery.BuildAnswer("Wohnzimmer TV ü", 47800)));
        Assert.Null(UdpDiscovery.ParseAnswer(UdpDiscovery.BuildQuery()));
        Assert.Null(UdpDiscovery.ParseAnswer([1, 2, 3]));
    }

    [Fact]
    public async Task FindsAFakeTvOnLoopback()
    {
        // A TV answering on 127.0.0.1 is only reached via the broadcast/sweep path when on a real LAN,
        // so this test talks to it directly: query → answer → parse.
        using var tv = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var tvEndpoint = (System.Net.IPEndPoint)tv.Client.LocalEndPoint!;
        using var phone = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        await phone.SendAsync(UdpDiscovery.BuildQuery(), tvEndpoint);
        var query = await tv.ReceiveAsync();
        Assert.Equal(UdpDiscovery.BuildQuery(), query.Buffer);
        await tv.SendAsync(UdpDiscovery.BuildAnswer("Fake TV", 47800), query.RemoteEndPoint);
        var answer = await phone.ReceiveAsync();
        Assert.Equal(("Fake TV", 47800), UdpDiscovery.ParseAnswer(answer.Buffer));
        Assert.Contains(System.Net.IPAddress.Broadcast, UdpDiscovery.QueryTargets());
    }
}
