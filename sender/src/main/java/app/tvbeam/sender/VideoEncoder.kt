package app.tvbeam.sender

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Bundle
import android.util.Log
import android.view.Surface
import app.tvbeam.protocol.Packet
import app.tvbeam.protocol.Proto
import app.tvbeam.protocol.VideoConfig
import kotlin.concurrent.thread

/**
 * Hardware H.264 encoder fed by a [Surface] (the virtual display renders into it).
 * Construction configures and starts the codec; [startDrain] begins emitting packets.
 */
class VideoEncoder(
    val width: Int,
    val height: Int,
    bitrate: Int,
    fps: Int,
    private val onPacket: (Packet) -> Unit,
) {
    private val codec = MediaCodec.createEncoderByType(MIME)
    val surface: Surface
    @Volatile private var running = false
    private var drainThread: Thread? = null

    init {
        try {
            try {
                codec.configure(buildFormat(bitrate, fps, tuned = true), null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            } catch (e: Exception) {
                Log.w(TAG, "Encoder rejected tuned format, retrying with defaults", e)
                codec.reset()
                codec.configure(buildFormat(bitrate, fps, tuned = false), null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            }
            surface = codec.createInputSurface()
            codec.start()
        } catch (e: Exception) {
            codec.release()
            throw e
        }
    }

    private fun buildFormat(bitrate: Int, fps: Int, tuned: Boolean) =
        MediaFormat.createVideoFormat(MIME, width, height).apply {
            setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
            setInteger(MediaFormat.KEY_BIT_RATE, bitrate)
            setInteger(MediaFormat.KEY_FRAME_RATE, fps)
            setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 2)
            // Keep frames flowing while the screen is static (a new frame every 100 ms).
            setLong(MediaFormat.KEY_REPEAT_PREVIOUS_FRAME_AFTER, 100_000L)
            if (tuned) {
                setInteger(MediaFormat.KEY_PRIORITY, 0) // real-time
                setInteger(MediaFormat.KEY_MAX_B_FRAMES, 0)
                setInteger(MediaFormat.KEY_PREPEND_HEADER_TO_SYNC_FRAMES, 1)
            }
        }

    fun startDrain() {
        if (running) return
        running = true
        drainThread = thread(name = "tvbeam-encoder") { drainLoop() }
    }

    private fun drainLoop() {
        val info = MediaCodec.BufferInfo()
        while (running) {
            val index = try {
                codec.dequeueOutputBuffer(info, 50_000)
            } catch (e: IllegalStateException) {
                Log.w(TAG, "Encoder stopped", e)
                break
            }
            if (index < 0) continue
            if (info.size > 0) {
                val buffer = codec.getOutputBuffer(index)
                if (buffer != null) {
                    buffer.position(info.offset)
                    buffer.limit(info.offset + info.size)
                    val bytes = ByteArray(info.size).also { buffer.get(it) }
                    if (info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG != 0) {
                        onPacket(Packet(Proto.T_VIDEO_CONFIG, 0, 0, VideoConfig(width, height, bytes).encode()))
                    } else {
                        val key = info.flags and MediaCodec.BUFFER_FLAG_KEY_FRAME != 0
                        onPacket(Packet(Proto.T_VIDEO_FRAME, if (key) Proto.FLAG_KEYFRAME else 0, info.presentationTimeUs, bytes))
                    }
                }
            }
            codec.releaseOutputBuffer(index, false)
        }
    }

    fun requestKeyFrame() {
        runCatching {
            codec.setParameters(Bundle().apply { putInt(MediaCodec.PARAMETER_KEY_REQUEST_SYNC_FRAME, 0) })
        }
    }

    fun release() {
        running = false
        drainThread?.join(500)
        runCatching { codec.stop() }
        runCatching { codec.release() }
        surface.release()
    }

    companion object {
        private const val TAG = "VideoEncoder"
        const val MIME = MediaFormat.MIMETYPE_VIDEO_AVC

        /** Capabilities of the encoder [MediaCodec.createEncoderByType] will most likely pick. */
        fun capabilities(): MediaCodecInfo.VideoCapabilities? =
            MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
                .filter { it.isEncoder && it.supportedTypes.any { t -> t.equals(MIME, ignoreCase = true) } }
                .sortedByDescending { it.isHardwareAccelerated }
                .firstOrNull()
                ?.getCapabilitiesForType(MIME)
                ?.videoCapabilities
    }
}
