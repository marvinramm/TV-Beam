package app.tvbeam.protocol

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.EOFException
import java.io.IOException
import java.nio.ByteBuffer

/**
 * Wire protocol shared by the phone (sender) and the TV (receiver).
 *
 * Connection flow (TCP, big-endian):
 *  1. sender  -> receiver : SenderHello   (magic, version, device name)
 *  2. receiver -> sender  : ReceiverHello (magic, version, TV name, display size, decoder limits)
 *  3. sender  -> receiver : stream of [Packet]s until one side closes the socket.
 *
 * Packet header: type (u8) | flags (u8) | ptsUs (i64) | length (i32) | payload
 */
object Proto {
    const val MAGIC = 0x54564231 // "TVB1"
    const val VERSION = 1
    const val DEFAULT_PORT = 47800
    const val SERVICE_TYPE = "_tvbeam._tcp"

    const val T_VIDEO_CONFIG = 1
    const val T_VIDEO_FRAME = 2
    const val T_AUDIO_CONFIG = 3
    const val T_AUDIO_DATA = 4
    const val T_PING = 5

    const val FLAG_KEYFRAME = 1

    const val MAX_PAYLOAD = 8 * 1024 * 1024

    /** The receiver closes the connection when nothing arrives for this long. */
    const val READ_TIMEOUT_MS = 6_000

    /** The sender emits a ping when it had nothing else to send for this long. */
    const val KEEPALIVE_MS = 1_000L
}

class ProtocolException(message: String) : IOException(message)

class Packet(
    val type: Int,
    val flags: Int,
    val ptsUs: Long,
    val data: ByteArray,
    val length: Int = data.size,
) {
    val isKeyFrame: Boolean get() = flags and Proto.FLAG_KEYFRAME != 0
}

data class SenderHello(val deviceName: String)

data class ReceiverHello(
    val deviceName: String,
    val displayWidth: Int,
    val displayHeight: Int,
    val maxDecodeWidth: Int,
    val maxDecodeHeight: Int,
)

/** Payload of [Proto.T_VIDEO_CONFIG]: frame size plus H.264 SPS/PPS in Annex-B format. */
class VideoConfig(val width: Int, val height: Int, val csd: ByteArray) {
    fun encode(): ByteArray =
        ByteBuffer.allocate(8 + csd.size).putInt(width).putInt(height).put(csd).array()

    override fun equals(other: Any?): Boolean =
        other is VideoConfig && other.width == width && other.height == height && other.csd.contentEquals(csd)

    override fun hashCode(): Int = (width * 31 + height) * 31 + csd.contentHashCode()

    companion object {
        fun decode(data: ByteArray, length: Int = data.size): VideoConfig {
            if (length < 8) throw ProtocolException("video config too short")
            val buf = ByteBuffer.wrap(data, 0, length)
            val w = buf.int
            val h = buf.int
            val csd = ByteArray(length - 8).also { buf.get(it) }
            if (w <= 0 || h <= 0) throw ProtocolException("invalid video size ${w}x$h")
            return VideoConfig(w, h, csd)
        }
    }
}

/** Payload of [Proto.T_AUDIO_CONFIG]: raw PCM 16-bit little-endian format description. */
data class AudioConfig(val sampleRate: Int, val channels: Int) {
    fun encode(): ByteArray = ByteBuffer.allocate(8).putInt(sampleRate).putInt(channels).array()

    companion object {
        fun decode(data: ByteArray, length: Int = data.size): AudioConfig {
            if (length < 8) throw ProtocolException("audio config too short")
            val buf = ByteBuffer.wrap(data, 0, length)
            val cfg = AudioConfig(buf.int, buf.int)
            if (cfg.sampleRate !in 8_000..192_000 || cfg.channels !in 1..2) {
                throw ProtocolException("unsupported audio format $cfg")
            }
            return cfg
        }
    }
}

object Wire {
    fun writeSenderHello(out: DataOutputStream, hello: SenderHello) {
        out.writeInt(Proto.MAGIC)
        out.writeInt(Proto.VERSION)
        out.writeUTF(hello.deviceName.take(100))
        out.flush()
    }

    fun readSenderHello(input: DataInputStream): SenderHello {
        readMagicAndVersion(input)
        return SenderHello(input.readUTF())
    }

    fun writeReceiverHello(out: DataOutputStream, hello: ReceiverHello) {
        out.writeInt(Proto.MAGIC)
        out.writeInt(Proto.VERSION)
        out.writeUTF(hello.deviceName.take(100))
        out.writeInt(hello.displayWidth)
        out.writeInt(hello.displayHeight)
        out.writeInt(hello.maxDecodeWidth)
        out.writeInt(hello.maxDecodeHeight)
        out.flush()
    }

    fun readReceiverHello(input: DataInputStream): ReceiverHello {
        readMagicAndVersion(input)
        return ReceiverHello(
            deviceName = input.readUTF(),
            displayWidth = input.readInt(),
            displayHeight = input.readInt(),
            maxDecodeWidth = input.readInt(),
            maxDecodeHeight = input.readInt(),
        )
    }

    fun writePacket(out: DataOutputStream, packet: Packet) {
        out.writeByte(packet.type)
        out.writeByte(packet.flags)
        out.writeLong(packet.ptsUs)
        out.writeInt(packet.length)
        out.write(packet.data, 0, packet.length)
    }

    fun readPacket(input: DataInputStream): Packet {
        val type = input.read()
        if (type < 0) throw EOFException("connection closed")
        val flags = input.readUnsignedByte()
        val pts = input.readLong()
        val length = input.readInt()
        if (length < 0 || length > Proto.MAX_PAYLOAD) throw ProtocolException("invalid packet length $length")
        val data = ByteArray(length)
        input.readFully(data)
        return Packet(type, flags, pts, data)
    }

    private fun readMagicAndVersion(input: DataInputStream) {
        val magic = input.readInt()
        if (magic != Proto.MAGIC) throw ProtocolException("not a TV Beam peer")
        val version = input.readInt()
        if (version != Proto.VERSION) {
            throw ProtocolException("incompatible TV Beam version $version (expected ${Proto.VERSION})")
        }
    }
}
