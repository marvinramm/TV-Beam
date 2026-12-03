package app.tvbeam.protocol

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream

class ProtocolTest {
    private fun roundTrip(write: (DataOutputStream) -> Unit): DataInputStream {
        val bytes = ByteArrayOutputStream()
        DataOutputStream(bytes).use(write)
        return DataInputStream(ByteArrayInputStream(bytes.toByteArray()))
    }

    @Test
    fun helloRoundTrip() {
        val sender = SenderHello("Galaxy S24")
        val receiver = ReceiverHello("Wohnzimmer TV", 3840, 2160, 4096, 2304)
        val input = roundTrip {
            Wire.writeSenderHello(it, sender)
            Wire.writeReceiverHello(it, receiver)
        }
        assertEquals(sender, Wire.readSenderHello(input))
        assertEquals(receiver, Wire.readReceiverHello(input))
    }

    @Test
    fun packetRoundTripHonoursLength() {
        val buffer = ByteArray(10) { it.toByte() }
        val input = roundTrip {
            Wire.writePacket(it, Packet(Proto.T_VIDEO_FRAME, Proto.FLAG_KEYFRAME, 123_456L, buffer, 4))
        }
        val p = Wire.readPacket(input)
        assertEquals(Proto.T_VIDEO_FRAME, p.type)
        assertTrue(p.isKeyFrame)
        assertEquals(123_456L, p.ptsUs)
        assertArrayEquals(byteArrayOf(0, 1, 2, 3), p.data)
    }

    @Test
    fun configsRoundTrip() {
        val video = VideoConfig(1920, 886, byteArrayOf(0, 0, 0, 1, 0x67, 0x42))
        assertEquals(video, VideoConfig.decode(video.encode()))
        val audio = AudioConfig(48_000, 2)
        assertEquals(audio, AudioConfig.decode(audio.encode()))
    }

    @Test(expected = ProtocolException::class)
    fun rejectsForeignPeer() {
        val input = roundTrip { it.writeInt(0x12345678); it.writeInt(1) }
        Wire.readSenderHello(input)
    }
}
