package app.tvbeam.sender

import android.content.Context
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.projection.MediaProjection
import android.net.wifi.WifiManager
import android.os.Handler
import android.util.DisplayMetrics
import android.util.Log
import android.view.Display
import app.tvbeam.protocol.ProtocolException
import app.tvbeam.protocol.Proto
import app.tvbeam.protocol.ReceiverHello
import java.net.ConnectException
import java.net.NoRouteToHostException
import java.net.SocketTimeoutException
import kotlin.math.max
import kotlin.math.min

/**
 * One mirroring session: MediaProjection -> VirtualDisplay -> H.264 encoder -> TCP to the TV.
 * Every method runs on [handler]'s thread.
 */
class CastSession(
    private val context: Context,
    private val projection: MediaProjection,
    private val target: CastTarget,
    private val quality: Quality,
    private val audioOutput: AudioOutput,
    private val audioAllowed: Boolean,
    private val handler: Handler,
    private val onEnded: (CastSession, error: String?) -> Unit,
) {
    private val displayManager = context.getSystemService(DisplayManager::class.java)
    private var connection: StreamConnection? = null
    private var receiver: ReceiverHello? = null
    private var virtualDisplay: VirtualDisplay? = null
    @Volatile private var encoder: VideoEncoder? = null
    private var audio: AudioCapturer? = null
    private val phoneMute = PhoneMute(context)
    private var wifiLock: WifiManager.WifiLock? = null
    private var stopped = false
    private val encoderCaps by lazy { VideoEncoder.capabilities() }

    private val projectionCallback = object : MediaProjection.Callback() {
        override fun onStop() {
            handler.post { stop(null) }
        }
    }

    private val displayListener = object : DisplayManager.DisplayListener {
        override fun onDisplayChanged(displayId: Int) {
            if (displayId == Display.DEFAULT_DISPLAY) onScreenGeometryChanged()
        }
        override fun onDisplayAdded(displayId: Int) = Unit
        override fun onDisplayRemoved(displayId: Int) = Unit
    }

    fun start() {
        // Must be registered before createVirtualDisplay() on Android 14+.
        projection.registerCallback(projectionCallback, handler)
        StreamState.status.value = CastStatus.Connecting(target.name)
        try {
            val conn = StreamConnection(target.host, target.port)
            conn.onClosed = { handler.post { stop(context.getString(R.string.error_disconnected)) } }
            conn.onKeyFrameNeeded = { encoder?.requestKeyFrame() }
            val hello = conn.connect(deviceName(context))
            connection = conn
            receiver = hello
            if (stopped) return conn.close()

            acquireWifiLock()
            val size = computeVideoSize()
            val enc = createEncoder(size)
            virtualDisplay = projection.createVirtualDisplay(
                "TV Beam", size.width, size.height, size.dpi,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, enc.surface, null, handler,
            )
            encoder = enc
            enc.startDrain()

            if (audioOutput.sendsAudio && audioAllowed) {
                audio = runCatching { AudioCapturer(projection, conn::sendAudio).also { it.start() } }
                    .onFailure { Log.w(TAG, "Audio capture unavailable", it) }
                    .getOrNull()
                // Only silence the phone if the TV really gets the sound.
                if (audio != null && audioOutput == AudioOutput.TV) phoneMute.mute()
            }
            displayManager.registerDisplayListener(displayListener, handler)
            publishLive(size)
        } catch (e: Exception) {
            Log.e(TAG, "Failed to start", e)
            stop(describe(e))
        }
    }

    /** Rotation / fold / resolution change: re-create the encoder at the new size. */
    private fun onScreenGeometryChanged() {
        if (stopped) return
        val vd = virtualDisplay ?: return
        val old = encoder ?: return
        val size = computeVideoSize()
        if (size.width == old.width && size.height == old.height) return
        val enc = try {
            createEncoder(size)
        } catch (e: Exception) {
            Log.e(TAG, "Could not reconfigure encoder", e)
            return
        }
        vd.resize(size.width, size.height, size.dpi)
        vd.surface = enc.surface
        old.release() // flushes the old encoder's last packets before the new config goes out
        encoder = enc
        enc.startDrain()
        publishLive(size)
    }

    private fun createEncoder(size: VideoSize): VideoEncoder {
        val conn = connection ?: error("not connected")
        return VideoEncoder(size.width, size.height, quality.bitrate, FPS) { packet ->
            if (packet.type == Proto.T_VIDEO_CONFIG) conn.sendConfig(packet)
            else conn.sendVideoFrame(packet)
        }
    }

    private fun publishLive(size: VideoSize) {
        StreamState.status.value = CastStatus.Live(receiver?.deviceName ?: target.name, size.width, size.height)
    }

    /**
     * Picks the stream resolution: the phone's screen scaled down so it fits the quality preset,
     * the TV's panel and the TV's decoder, and is supported by the phone's encoder.
     */
    private fun computeVideoSize(): VideoSize {
        val metrics = DisplayMetrics()
        @Suppress("DEPRECATION")
        displayManager.getDisplay(Display.DEFAULT_DISPLAY).getRealMetrics(metrics)
        val sw = metrics.widthPixels.toDouble()
        val sh = metrics.heightPixels.toDouble()

        var scale = min(1.0, quality.maxLongEdge / max(sw, sh))
        receiver?.let { r ->
            if (r.displayWidth > 0 && r.displayHeight > 0) {
                scale = min(scale, min(r.displayWidth / sw, r.displayHeight / sh))
            }
            if (r.maxDecodeWidth > 0 && r.maxDecodeHeight > 0) {
                scale = min(scale, min(r.maxDecodeWidth / sw, r.maxDecodeHeight / sh))
            }
        }

        val caps = encoderCaps
        // Round only as far as the encoder needs (usually to even numbers): rounding to 16 would turn
        // 1080 into 1072, and the TV would have to stretch the whole picture by a few pixels.
        val wa = caps?.widthAlignment?.coerceAtLeast(2) ?: 16
        val ha = caps?.heightAlignment?.coerceAtLeast(2) ?: 16
        repeat(12) {
            val w = align(sw * scale, wa)
            val h = align(sh * scale, ha)
            val ok = caps == null ||
                caps.areSizeAndRateSupported(w, h, FPS.toDouble()) ||
                caps.isSizeSupported(w, h)
            if (ok) return VideoSize(w, h, metrics.densityDpi)
            scale *= 0.85
        }
        return VideoSize(align(sw * scale, 16), align(sh * scale, 16), metrics.densityDpi)
    }

    /** Nearest multiple of [step]: 1079.6 → 1080. */
    private fun align(v: Double, step: Int) = max(16, Math.round(v / step).toInt() * step)

    private fun acquireWifiLock() {
        val wifi = context.applicationContext.getSystemService(WifiManager::class.java) ?: return
        wifiLock = wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "tvbeam").apply {
            setReferenceCounted(false)
            runCatching { acquire() }
        }
    }

    fun stop(error: String?) {
        if (stopped) return
        stopped = true
        runCatching { displayManager.unregisterDisplayListener(displayListener) }
        audio?.stop()
        audio = null
        phoneMute.restore()
        virtualDisplay?.release()
        virtualDisplay = null
        encoder?.release()
        encoder = null
        connection?.close()
        connection = null
        runCatching { wifiLock?.release() }
        runCatching { projection.unregisterCallback(projectionCallback) }
        runCatching { projection.stop() }
        onEnded(this, error)
    }

    private fun describe(e: Exception): String = when (e) {
        is ConnectException, is NoRouteToHostException, is SocketTimeoutException ->
            context.getString(R.string.error_unreachable, target.name)
        is ProtocolException -> context.getString(R.string.error_incompatible, e.message)
        else -> context.getString(R.string.error_generic, e.message ?: e.javaClass.simpleName)
    }

    private data class VideoSize(val width: Int, val height: Int, val dpi: Int)

    private companion object {
        const val TAG = "CastSession"
        const val FPS = 60
    }
}
