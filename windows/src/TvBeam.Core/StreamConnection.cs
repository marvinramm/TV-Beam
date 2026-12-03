using System.Net.Sockets;

namespace TvBeam.Core;

/// <summary>
/// TCP link to the TV. Packets are queued and written by a dedicated thread. When video piles up
/// (weak Wi-Fi), queued frames are dropped and sending resumes at the next key frame, so latency
/// stays low instead of growing.
/// </summary>
public sealed class StreamConnection : IDisposable
{
    private const int ConnectTimeoutMs = 4000;
    private const int HandshakeTimeoutMs = 10000;
    private const long MaxQueuedVideoBytes = 1_500_000;
    private const int MaxQueuedAudioPackets = 50;
    private static readonly Packet PingPacket = new(Proto.Ping, 0, 0, []);

    private readonly string _host;
    private readonly int _port;
    private readonly TcpClient _client = new();
    private readonly LinkedList<Packet> _queue = new();
    private NetworkStream? _stream;
    private BufferedStream? _output;
    private long _queuedVideoBytes;
    private int _queuedAudioPackets;
    private bool _dropUntilKeyFrame;
    private int _closed;

    public StreamConnection(string host, int port)
    {
        _host = host;
        _port = port;
    }

    /// <summary>Raised once when the TV goes away (not when <see cref="Dispose"/> is called).</summary>
    public event Action<Exception?>? Closed;

    public long FramesDropped { get; private set; }

    public async Task<ReceiverHello> ConnectAsync(string senderName, CancellationToken ct)
    {
        _client.NoDelay = true;
        _client.SendBufferSize = 512 * 1024;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(ConnectTimeoutMs);
            try
            {
                await _client.ConnectAsync(_host, _port, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"{_host}:{_port} did not answer");
            }
        }
        _stream = _client.GetStream();
        _stream.ReadTimeout = HandshakeTimeoutMs;
        Wire.WriteSenderHello(_stream, senderName);
        var hello = Wire.ReadReceiverHello(_stream);
        _stream.ReadTimeout = Timeout.Infinite;
        _output = new BufferedStream(_stream, 64 * 1024);

        new Thread(WriteLoop) { IsBackground = true, Name = "tvbeam-writer" }.Start();
        new Thread(WatchLoop) { IsBackground = true, Name = "tvbeam-watch" }.Start();
        return hello;
    }

    public void SendConfig(Packet packet) => Enqueue(packet);

    public void SendVideoFrame(Packet packet)
    {
        lock (_queue)
        {
            if (_closed != 0) { packet.Release(); return; }
            if (_dropUntilKeyFrame)
            {
                if (!packet.IsKeyFrame) { FramesDropped++; packet.Release(); return; }
                _dropUntilKeyFrame = false;
            }
            if (_queuedVideoBytes > MaxQueuedVideoBytes)
            {
                for (var node = _queue.First; node != null;)
                {
                    var next = node.Next;
                    if (node.Value.Type == Proto.VideoFrame)
                    {
                        _queuedVideoBytes -= node.Value.Length;
                        node.Value.Release();
                        _queue.Remove(node);
                        FramesDropped++;
                    }
                    node = next;
                }
                if (!packet.IsKeyFrame)
                {
                    _dropUntilKeyFrame = true;
                    FramesDropped++;
                    packet.Release();
                    return;
                }
            }
            _queuedVideoBytes += packet.Length;
            _queue.AddLast(packet);
            Monitor.Pulse(_queue);
        }
    }

    public void SendAudio(Packet packet)
    {
        lock (_queue)
        {
            if (_closed != 0) { packet.Release(); return; }
            if (packet.Type == Proto.AudioData)
            {
                if (_queuedAudioPackets > MaxQueuedAudioPackets) { packet.Release(); return; }
                _queuedAudioPackets++;
            }
            _queue.AddLast(packet);
            Monitor.Pulse(_queue);
        }
    }

    private void Enqueue(Packet packet)
    {
        lock (_queue)
        {
            if (_closed != 0) { packet.Release(); return; }
            _queue.AddLast(packet);
            Monitor.Pulse(_queue);
        }
    }

    private void WriteLoop()
    {
        try
        {
            while (_closed == 0)
            {
                Packet packet;
                bool more;
                lock (_queue)
                {
                    if (_queue.Count == 0) Monitor.Wait(_queue, Proto.KeepaliveMs);
                    if (_closed != 0) return;
                    if (_queue.First is { } first)
                    {
                        packet = first.Value;
                        _queue.RemoveFirst();
                        if (packet.Type == Proto.VideoFrame) _queuedVideoBytes -= packet.Length;
                        else if (packet.Type == Proto.AudioData) _queuedAudioPackets--;
                    }
                    else
                    {
                        packet = PingPacket;
                    }
                    more = _queue.Count > 0;
                }
                try
                {
                    Wire.WritePacket(_output!, packet);
                }
                finally
                {
                    packet.Release();
                }
                if (!more) _output!.Flush();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
            Fail(e);
        }
    }

    private void WatchLoop()
    {
        // The TV sends nothing after its hello, so a read only returns when it disconnects.
        try
        {
            var buffer = new byte[64];
            while (_stream!.Read(buffer) > 0) { }
            Fail(new IOException("TV closed the connection"));
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void Fail(Exception? e)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        Shutdown();
        Closed?.Invoke(e);
    }

    private void Shutdown()
    {
        lock (_queue)
        {
            foreach (var p in _queue) p.Release();
            _queue.Clear();
            Monitor.PulseAll(_queue);
        }
        try { _client.Close(); } catch { /* already closed */ }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        Shutdown();
    }
}
