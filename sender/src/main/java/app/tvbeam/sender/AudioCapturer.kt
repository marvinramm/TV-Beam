package app.tvbeam.sender

import android.annotation.SuppressLint
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioPlaybackCaptureConfiguration
import android.media.AudioRecord
import android.media.projection.MediaProjection
import android.util.Log
import app.tvbeam.protocol.AudioConfig
import app.tvbeam.protocol.Packet
import app.tvbeam.protocol.Proto
import kotlin.concurrent.thread

/**
 * Captures what apps are playing (media, games) via Android 10+ playback capture and emits
 * raw 48 kHz stereo PCM in 10 ms chunks. Apps that opt out of capture (some DRM apps) stay silent.
 */
@SuppressLint("MissingPermission") // RECORD_AUDIO is checked by the caller.
class AudioCapturer(projection: MediaProjection, private val onPacket: (Packet) -> Unit) {

    private val record: AudioRecord
    @Volatile private var running = false
    private var worker: Thread? = null

    init {
        val capture = AudioPlaybackCaptureConfiguration.Builder(projection)
            .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
            .addMatchingUsage(AudioAttributes.USAGE_GAME)
            .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN)
            .build()
        val format = AudioFormat.Builder()
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .setSampleRate(SAMPLE_RATE)
            .setChannelMask(AudioFormat.CHANNEL_IN_STEREO)
            .build()
        val minBuffer = AudioRecord.getMinBufferSize(SAMPLE_RATE, AudioFormat.CHANNEL_IN_STEREO, AudioFormat.ENCODING_PCM_16BIT)
        record = AudioRecord.Builder()
            .setAudioFormat(format)
            .setBufferSizeInBytes(maxOf(minBuffer, CHUNK_BYTES * 4))
            .setAudioPlaybackCaptureConfig(capture)
            .build()
        if (record.state != AudioRecord.STATE_INITIALIZED) {
            record.release()
            throw IllegalStateException("Audio capture could not be initialized")
        }
    }

    fun start() {
        running = true
        record.startRecording()
        onPacket(Packet(Proto.T_AUDIO_CONFIG, 0, 0, AudioConfig(SAMPLE_RATE, 2).encode()))
        worker = thread(name = "tvbeam-audio") {
            var consecutiveErrors = 0
            while (running) {
                val chunk = ByteArray(CHUNK_BYTES)
                val read = record.read(chunk, 0, chunk.size)
                when {
                    read > 0 -> {
                        consecutiveErrors = 0
                        onPacket(Packet(Proto.T_AUDIO_DATA, 0, 0, chunk, read))
                    }
                    read == 0 -> Unit // empty buffer, try again immediately
                    else -> {
                        // Transient error (audio route change, BT connect/disconnect, audio server
                        // restart): back off briefly and retry. Give up after ~1 s of continuous
                        // errors so a permanent failure doesn't spin.
                        if (++consecutiveErrors > MAX_RETRIES) {
                            Log.w(TAG, "Audio capture gave up after $MAX_RETRIES consecutive errors (last=$read)")
                            break
                        }
                        Thread.sleep(10)
                    }
                }
            }
        }
    }

    fun stop() {
        running = false
        runCatching { record.stop() }
        worker?.join(300)
        record.release()
    }

    private companion object {
        const val TAG = "AudioCapturer"
        const val SAMPLE_RATE = 48_000
        const val CHUNK_BYTES = SAMPLE_RATE / 100 * 2 * 2 // 10 ms, stereo, 16 bit
        const val MAX_RETRIES = 100 // ~1 s at 10 ms sleep
    }
}
