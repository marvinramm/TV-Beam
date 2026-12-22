package app.tvbeam.sender

import app.tvbeam.protocol.Packet
import app.tvbeam.protocol.Proto
import app.tvbeam.protocol.ReceiverHello
import app.tvbeam.protocol.SenderHello
import app.tvbeam.protocol.Wire
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.Closeable
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.LinkedBlockingDeque
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong
import kotlin.concurrent.thread

/**
 * TCP link to the TV. Packets are queued and written by a dedicated thread.
 *
 * To keep latency low on a weak Wi-Fi link, the queue never grows unbounded: when too much
 * video is pending, queued frames are discarded and the encoder is asked for a fresh key frame.
 */
class StreamConnection(private val host: String, private val port: Int) : Closeable {

    var onKeyFrameNeeded: (() -> Unit)? = null
    var onClosed: ((IOException?) -> Unit)? = null

    private val socket = Socket()
    private lateinit var out: DataOutputStream
    private val queue = LinkedBlockingDeque<Packet>()
    private val queuedVideoBytes = AtomicLong()
    private val queuedAudioPackets = AtomicInteger()
    private val closed = AtomicBoolean(false)
    @Volatile private var dropUntilKeyFrame = false

    /** Blocking: opens the socket and exchanges hellos. Call from a background thread. */
    fun connect(senderName: String): ReceiverHello {
        try {
            socket.tcpNoDelay = true
            socket.sendBufferSize = 512 * 1024
            socket.connect(InetSocketAddress(host, port), CONNECT_TIMEOUT_MS)
            socket.soTimeout = HANDSHAKE_TIMEOUT_MS
            out = DataOutputStream(BufferedOutputStream(socket.getOutputStream(), 64 * 1024))
            val input = DataInputStream(BufferedInputStream(socket.getInputStream()))
            Wire.writeSenderHello(out, SenderHello(senderName))
            val hello = Wire.readReceiverHello(input)
            socket.soTimeout = 0

            thread(name = "tvbeam-writer") { writeLoop() }
            // The TV never sends anything after the hello, so a read only returns on disconnect.
            thread(name = "tvbeam-watch", isDaemon = true) {
                try {
                    while (input.read() >= 0) Unit
                    fail(IOException("TV closed the connection"))
                } catch (e: IOException) {
                    fail(e)
                }
            }
            return hello
        } catch (e: IOException) {
            runCatching { socket.close() }
            throw e
        }
    }

    fun sendConfig(packet: Packet) {
        if (!closed.get()) queue.offer(packet)
    }

    fun sendVideoFrame(packet: Packet) {
        if (closed.get()) return
        if (dropUntilKeyFrame) {
            if (!packet.isKeyFrame) return
            dropUntilKeyFrame = false
        }
        if (queuedVideoBytes.get() > MAX_QUEUED_VIDEO_BYTES) {
            // Network can't keep up: throw away the backlog and resync with a key frame.
            // Also drop stale audio so fresh audio arrives in sync with the new key frame
            // and the audio packet counter doesn't block new audio from being queued.
            queue.filter { it.type == Proto.T_VIDEO_FRAME || it.type == Proto.T_AUDIO_DATA }.forEach { stale ->
                if (queue.removeFirstOccurrence(stale)) {
                    when (stale.type) {
                        Proto.T_VIDEO_FRAME -> queuedVideoBytes.addAndGet(-stale.length.toLong())
                        Proto.T_AUDIO_DATA -> queuedAudioPackets.decrementAndGet()
                    }
                }
            }
            if (!packet.isKeyFrame) {
                dropUntilKeyFrame = true
                onKeyFrameNeeded?.invoke()
                return
            }
        }
        queuedVideoBytes.addAndGet(packet.length.toLong())
        queue.offer(packet)
    }

    fun sendAudio(packet: Packet) {
        if (closed.get()) return
        if (packet.type == Proto.T_AUDIO_DATA) {
            if (queuedAudioPackets.get() > MAX_QUEUED_AUDIO_PACKETS) return
            queuedAudioPackets.incrementAndGet()
        }
        queue.offer(packet)
    }

    private fun writeLoop() {
        try {
            while (!closed.get()) {
                val packet = queue.poll(Proto.KEEPALIVE_MS, TimeUnit.MILLISECONDS) ?: PING
                when (packet.type) {
                    Proto.T_VIDEO_FRAME -> queuedVideoBytes.addAndGet(-packet.length.toLong())
                    Proto.T_AUDIO_DATA -> queuedAudioPackets.decrementAndGet()
                }
                Wire.writePacket(out, packet)
                if (queue.isEmpty()) out.flush()
            }
        } catch (_: InterruptedException) {
            // closing
        } catch (e: IOException) {
            fail(e)
        }
    }

    private fun fail(e: IOException?) {
        if (closed.compareAndSet(false, true)) {
            runCatching { socket.close() }
            queue.clear()
            onClosed?.invoke(e)
        }
    }

    override fun close() {
        if (closed.compareAndSet(false, true)) {
            queue.clear()
            runCatching { socket.close() }
        }
    }

    private companion object {
        const val CONNECT_TIMEOUT_MS = 4_000
        const val HANDSHAKE_TIMEOUT_MS = 10_000
        const val MAX_QUEUED_VIDEO_BYTES = 1_500_000L
        const val MAX_QUEUED_AUDIO_PACKETS = 50 // ~0.5 s
        val PING = Packet(Proto.T_PING, 0, 0, ByteArray(0))
    }
}
