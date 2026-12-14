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
    [InlineData(2560, 1440, Quality.Balanced, 1920, 1080)]  // exactly the panel: no second scaling on the TV
    [InlineData(1920, 1080, Quality.Sharp, 1920, 1080)]     // 1:1
    [InlineData(1920, 1080, Quality.Balanced, 1920, 1080)]
    [InlineData(3840, 2160, Quality.Smooth, 1280, 720)]     // the preset caps the size
    [InlineData(1366, 768, Quality.Balanced, 1920, 1080)]   // scaled up on the PC (Lanczos), not on the TV
    [InlineData(1366, 768, Quality.Smooth, 1280, 720)]      // ... unless the preset is smaller
    [InlineData(1600, 900, Quality.Smooth, 1280, 720)]
    [InlineData(1920, 1200, Quality.Balanced, 1728, 1080)]  // 16:10: full panel height, bars at the sides
    [InlineData(3440, 1440, Quality.Sharp, 1920, 804)]      // ultrawide: full panel width
    [InlineData(1280, 1024, Quality.Balanced, 1350, 1080)]  // 5:4
    public void FitsStreamToPresetAndTv(int sw, int sh, Quality q, int w, int h)
    {
        var tv = new ReceiverHello("TV", 1920, 1080, 4096, 2304);
        Assert.Equal((w, h), StreamSizing.Fit(sw, sh, q, tv));
    }

    [Theory]
    [InlineData(1920, 1080, Quality.Sharp, 1920, 1080)]  // 4K TV out of the preset's reach: 1:1, no upscaling
    [InlineData(1366, 768, Quality.Balanced, 1366, 768)] // 1:1, the TV scales by itself
    [InlineData(3840, 2160, Quality.Sharp, 2560, 1440)]
    public void DoesNotUpscaleToAnIntermediateSize(int sw, int sh, Quality q, int w, int h)
    {
        var tv = new ReceiverHello("TV", 3840, 2160, 4096, 2304);
        Assert.Equal((w, h), StreamSizing.Fit(sw, sh, q, tv));
    }

    [Theory]
    [InlineData(1920, 1080, Quality.Balanced, 1920, 1080)]
    [InlineData(1920, 1080, Quality.Sharp, 1920, 1080)]   // never larger than the TV
    [InlineData(3840, 2160, Quality.Sharp, 2560, 1440)]   // 4K TV: the preset caps it
    [InlineData(3840, 2160, Quality.Balanced, 1920, 1080)]
    [InlineData(1920, 1080, Quality.Smooth, 1280, 720)]
    [InlineData(1366, 768, Quality.Balanced, 1280, 720)]  // HD-ready TV
    public void PicksVirtualScreenModeForTheTv(int tvW, int tvH, Quality q, int w, int h)
    {
        var tv = new ReceiverHello("TV", tvW, tvH, 4096, 2304);
        Assert.Equal((w, h), StreamSizing.VirtualScreenMode(tv, q));
    }

    [Fact]
    public void StreamsTheVirtualScreenWithoutScaling()
    {
        var tv = new ReceiverHello("TV", 1920, 1080, 4096, 2304);
        var mode = StreamSizing.VirtualScreenMode(tv, Quality.Balanced);
        Assert.Equal(mode, StreamSizing.Fit(mode.Width, mode.Height, Quality.Balanced, tv));
    }

    [Fact]
    public void RespectsTheDecoderLimit() =>
        Assert.Equal((1280, 720), StreamSizing.Fit(2560, 1440, Quality.Sharp, new ReceiverHello("TV", 1920, 1080, 1280, 720)));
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
