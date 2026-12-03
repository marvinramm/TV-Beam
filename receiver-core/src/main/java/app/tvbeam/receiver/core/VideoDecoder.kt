package app.tvbeam.receiver.core

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Build
import android.util.Log
import android.view.Surface
import app.tvbeam.protocol.VideoConfig
import kotlin.concurrent.thread

/** Hardware H.264 decoder that renders straight to a [Surface] as soon as frames are ready. */
class VideoDecoder(surface: Surface, val config: VideoConfig) {

    private val codec = MediaCodec.createDecoderByType(MIME)
    @Volatile private var running = true
    private val renderThread: Thread

    init {
        try {
            val format = MediaFormat.createVideoFormat(MIME, config.width, config.height).apply {
                setInteger(MediaFormat.KEY_PRIORITY, 0)
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R &&
                    codec.codecInfo.getCapabilitiesForType(MIME)
                        .isFeatureSupported(MediaCodecInfo.CodecCapabilities.FEATURE_LowLatency)
                ) {
                    setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
                }
            }
            codec.configure(format, surface, null, 0)
            codec.start()
        } catch (e: Exception) {
            codec.release()
            throw e
        }
        queue(config.csd, config.csd.size, 0, MediaCodec.BUFFER_FLAG_CODEC_CONFIG)
        renderThread = thread(name = "tvbeam-render") { renderLoop() }
    }

    /** Returns false if the frame had to be dropped. */
    fun queue(data: ByteArray, length: Int, ptsUs: Long, flags: Int = 0): Boolean {
        return try {
            val index = codec.dequeueInputBuffer(INPUT_TIMEOUT_US)
            if (index < 0) return false
            val buffer = codec.getInputBuffer(index) ?: return false
            buffer.clear()
            if (length > buffer.remaining()) {
                codec.queueInputBuffer(index, 0, 0, ptsUs, 0)
                return false
            }
            buffer.put(data, 0, length)
            codec.queueInputBuffer(index, 0, length, ptsUs, flags)
            true
        } catch (e: IllegalStateException) {
            Log.w(TAG, "Decoder rejected input", e)
            false
        }
    }

    private fun renderLoop() {
        val info = MediaCodec.BufferInfo()
        while (running) {
            val index = try {
                codec.dequeueOutputBuffer(info, 20_000)
            } catch (e: IllegalStateException) {
                break
            }
            if (index >= 0) codec.releaseOutputBuffer(index, true)
        }
    }

    fun release() {
        running = false
        renderThread.join(300)
        runCatching { codec.stop() }
        runCatching { codec.release() }
    }

    companion object {
        private const val TAG = "VideoDecoder"
        private const val MIME = MediaFormat.MIMETYPE_VIDEO_AVC
        private const val INPUT_TIMEOUT_US = 50_000L

        /** Largest frame the TV's best H.264 decoder accepts, as (width, height). */
        fun maxSize(): Pair<Int, Int> {
            val decoders = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
                .filter { !it.isEncoder && it.supportedTypes.any { t -> t.equals(MIME, ignoreCase = true) } }
            val preferred = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                decoders.filter { it.isHardwareAccelerated }.ifEmpty { decoders }
            } else {
                decoders
            }
            var best = 0 to 0
            for (info in preferred) {
                val caps = runCatching { info.getCapabilitiesForType(MIME).videoCapabilities }.getOrNull() ?: continue
                val w = caps.supportedWidths.upper
                val h = caps.supportedHeights.upper
                if (w.toLong() * h > best.first.toLong() * best.second) best = w to h
            }
            return best
        }
    }
}
