package app.tvbeam.receiver.core

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import app.tvbeam.protocol.AudioConfig
import app.tvbeam.protocol.Packet
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/**
 * Plays raw PCM from the phone with a small jitter buffer (~30-80 ms).
 * When the buffer grows (clock drift, Wi-Fi hiccup), the oldest chunks are dropped to keep lip sync.
 */
class AudioPlayer(config: AudioConfig) {

    private val queue = ArrayBlockingQueue<ByteArray>(MAX_CHUNKS)
    private val track: AudioTrack
    @Volatile private var running = true
    private val worker: Thread

    init {
        val channelMask = if (config.channels == 1) AudioFormat.CHANNEL_OUT_MONO else AudioFormat.CHANNEL_OUT_STEREO
        val minBuffer = AudioTrack.getMinBufferSize(config.sampleRate, channelMask, AudioFormat.ENCODING_PCM_16BIT)
        track = AudioTrack.Builder()
            .setAudioAttributes(
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MOVIE)
                    .build(),
            )
            .setAudioFormat(
                AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(config.sampleRate)
                    .setChannelMask(channelMask)
                    .build(),
            )
            .setBufferSizeInBytes(maxOf(minBuffer, config.sampleRate * config.channels * 2 / 25)) // >= 40 ms
            .setTransferMode(AudioTrack.MODE_STREAM)
            .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
            .build()
        worker = thread(name = "tvbeam-audio") { playLoop() }
    }

    fun enqueue(packet: Packet) {
        val chunk = if (packet.length == packet.data.size) packet.data else packet.data.copyOf(packet.length)
        while (!queue.offer(chunk)) queue.poll()
    }

    private fun playLoop() {
        try {
            playLoopInner()
        } catch (_: InterruptedException) {
            // released
        }
    }

    private fun playLoopInner() {
        var playing = false
        var silentPolls = 0
        while (running) {
            if (!playing) {
                if (queue.size < PREBUFFER_CHUNKS) {
                    Thread.sleep(5)
                    continue
                }
                track.play()
                playing = true
                silentPolls = 0
            }
            while (queue.size > TARGET_MAX_CHUNKS) queue.poll()
            val chunk = queue.poll(100, TimeUnit.MILLISECONDS)
            if (chunk == null) {
                // Nothing arrived for 100 ms. Brief hiccups (Wi-Fi jitter, sender congestion) are
                // common: stay in play state so the AudioTrack produces silence on its own and audio
                // resumes instantly once packets arrive. Only pause after a longer gap so we don't
                // keep an AudioTrack session open for a phone that stopped sending.
                if (++silentPolls >= PAUSE_AFTER_SILENT_POLLS) {
                    track.pause()
                    track.flush()
                    playing = false
                    silentPolls = 0
                }
                continue
            }
            silentPolls = 0
            track.write(chunk, 0, chunk.size)
        }
    }

    fun release() {
        running = false
        worker.interrupt()
        runCatching { worker.join(300) }
        runCatching { track.stop() }
        track.release()
    }

    private companion object {
        const val MAX_CHUNKS = 50 // 10 ms each
        const val PREBUFFER_CHUNKS = 3
        const val TARGET_MAX_CHUNKS = 8
        const val PAUSE_AFTER_SILENT_POLLS = 10 // 10 × 100 ms = 1 s without audio before pausing
    }
}
