package app.tvbeam.receiver.core

import android.content.Context
import android.hardware.display.DisplayManager
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.Log
import android.view.Display
import android.view.Surface
import app.tvbeam.protocol.AudioConfig
import app.tvbeam.protocol.ConnectLink
import app.tvbeam.protocol.Packet
import app.tvbeam.protocol.Proto
import app.tvbeam.protocol.ReceiverHello
import app.tvbeam.protocol.VideoConfig
import java.net.Inet4Address
import java.net.NetworkInterface

/**
 * Everything a TV Beam receiver needs, without any UI: the TCP stream server, the mDNS announcement,
 * the UDP discovery responder, Wi-Fi locks, the hardware video decoder and audio playback.
 *
 * The engine can run without a picture (e.g. in a background service). Video is only decoded while a
 * [Surface] is attached with [attachSurface]; the next key frame (at most 2 s) then brings the picture.
 *
 * Callbacks are delivered on the main thread.
 */
class ReceiverEngine(
    context: Context,
    val deviceName: String = defaultDeviceName(context),
    val port: Int = Proto.DEFAULT_PORT,
) : StreamServer.Listener {

    interface Callback {
        fun onServerError(message: String) = Unit
        fun onClientConnected(name: String) = Unit
        /** The stream's picture size changed (first frame config or rotation on the phone). */
        fun onVideoSize(width: Int, height: Int) = Unit
        fun onClientDisconnected() = Unit
    }

    private val app = context.applicationContext
    private val main = Handler(Looper.getMainLooper())

    @Volatile var callback: Callback? = null

    private var server: StreamServer? = null
    private var responder: DiscoveryResponder? = null
    private var nsdListener: NsdManager.RegistrationListener? = null
    private var wifiLock: WifiManager.WifiLock? = null
    private var multicastLock: WifiManager.MulticastLock? = null

    // Touched from the network thread and the main thread.
    private val lock = Any()
    private var surface: Surface? = null
    private var currentConfig: VideoConfig? = null
    private var decoder: VideoDecoder? = null
    private var waitingForKeyFrame = true
    @Volatile private var audio: AudioPlayer? = null

    /** Name of the connected sender, or null while idle. */
    @Volatile var connectedSender: String? = null
        private set

    val isRunning: Boolean get() = server != null

    /** Current picture size of the stream as (width, height), or null. */
    val videoSize: Pair<Int, Int>? get() = synchronized(lock) { currentConfig?.let { it.width to it.height } }

    fun start() {
        if (server != null) return
        val wifi = app.getSystemService(WifiManager::class.java)
        wifiLock = wifi?.createWifiLock(wifiLockMode(), "tvbeam")
            ?.apply { setReferenceCounted(false); runCatching { acquire() } }
        // Lets broadcast/multicast discovery packets through the Wi-Fi power-save filter.
        multicastLock = wifi?.createMulticastLock("tvbeam")
            ?.apply { setReferenceCounted(false); runCatching { acquire() } }
        responder = DiscoveryResponder(deviceName, port).also { it.start() }
        server = StreamServer(port, buildHello(), this).also { it.start() }
        registerService()
    }

    fun stop() {
        unregisterService()
        responder?.stop()
        responder = null
        server?.stop()
        server = null
        synchronized(lock) {
            releaseDecoderLocked()
            currentConfig = null
            audio?.release()
            audio = null
        }
        connectedSender = null
        runCatching { wifiLock?.release() }
        runCatching { multicastLock?.release() }
        wifiLock = null
        multicastLock = null
    }

    /** Attach the surface to render into, or `null` to stop decoding (sound keeps playing). */
    fun attachSurface(target: Surface?) {
        synchronized(lock) {
            if (target === surface) return
            releaseDecoderLocked()
            surface = target
            currentConfig?.let { if (target != null) createDecoderLocked(it) }
        }
    }

    /** `tvbeam://connect?...` link for the QR code, or null without a network address. */
    fun connectLink(): String? = localIpv4()?.let { ConnectLink.build(deviceName, it, port) }

    // ---- StreamServer.Listener (network thread) ----

    override fun onServerError(message: String) {
        main.post { callback?.onServerError(message) }
    }

    override fun onClientConnected(name: String) {
        connectedSender = name
        main.post { callback?.onClientConnected(name) }
    }

    override fun onVideoConfig(config: VideoConfig) {
        synchronized(lock) {
            if (config == currentConfig && decoder != null) return
            val sizeChanged = config.width != currentConfig?.width || config.height != currentConfig?.height
            currentConfig = config
            releaseDecoderLocked()
            if (surface != null) createDecoderLocked(config)
            if (!sizeChanged) return
        }
        main.post { callback?.onVideoSize(config.width, config.height) }
    }

    override fun onVideoFrame(packet: Packet) {
        synchronized(lock) {
            val d = decoder ?: return
            if (waitingForKeyFrame) {
                if (!packet.isKeyFrame) return
                waitingForKeyFrame = false
            }
            if (!d.queue(packet.data, packet.length, packet.ptsUs)) {
                // A dropped frame corrupts the following ones until the next key frame.
                waitingForKeyFrame = true
            }
        }
    }

    override fun onAudioConfig(config: AudioConfig) {
        synchronized(lock) {
            audio?.release()
            audio = runCatching { AudioPlayer(config) }.getOrNull()
        }
    }

    override fun onAudioData(packet: Packet) {
        audio?.enqueue(packet)
    }

    override fun onClientDisconnected() {
        synchronized(lock) {
            releaseDecoderLocked()
            currentConfig = null
            audio?.release()
            audio = null
        }
        connectedSender = null
        main.post { callback?.onClientDisconnected() }
    }

    // ---- Internals ----

    private fun createDecoderLocked(config: VideoConfig) {
        val s = surface ?: return
        decoder = runCatching { VideoDecoder(s, config) }
            .onFailure { Log.e(TAG, "Decoder init failed", it) }
            .getOrNull()
        waitingForKeyFrame = true
    }

    private fun releaseDecoderLocked() {
        decoder?.release()
        decoder = null
    }

    private fun buildHello(): ReceiverHello {
        val display = app.getSystemService(DisplayManager::class.java)?.getDisplay(Display.DEFAULT_DISPLAY)
        val mode = display?.mode
        val (maxW, maxH) = VideoDecoder.maxSize()
        val w = mode?.physicalWidth ?: 1920
        val h = mode?.physicalHeight ?: 1080
        return ReceiverHello(
            deviceName = deviceName,
            displayWidth = maxOf(w, h),
            displayHeight = minOf(w, h),
            maxDecodeWidth = maxW,
            maxDecodeHeight = maxH,
        )
    }

    private fun registerService() {
        val nsd = app.getSystemService(NsdManager::class.java) ?: return
        val info = NsdServiceInfo().apply {
            serviceName = deviceName
            serviceType = Proto.SERVICE_TYPE
            port = this@ReceiverEngine.port
        }
        val listener = object : NsdManager.RegistrationListener {
            override fun onServiceRegistered(info: NsdServiceInfo) = Unit
            override fun onRegistrationFailed(info: NsdServiceInfo, errorCode: Int) {
                Log.w(TAG, "mDNS registration failed: $errorCode")
            }
            override fun onServiceUnregistered(info: NsdServiceInfo) = Unit
            override fun onUnregistrationFailed(info: NsdServiceInfo, errorCode: Int) = Unit
        }
        nsdListener = listener
        runCatching { nsd.registerService(info, NsdManager.PROTOCOL_DNS_SD, listener) }
    }

    private fun unregisterService() {
        val listener = nsdListener ?: return
        nsdListener = null
        runCatching { app.getSystemService(NsdManager::class.java)?.unregisterService(listener) }
    }

    companion object {
        private const val TAG = "TvBeamReceiver"

        /** The name set under *Settings → System → About → Device name*, or the model. */
        fun defaultDeviceName(context: Context): String =
            Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME)?.takeIf { it.isNotBlank() }
                ?: Build.MODEL

        /** First private IPv4 address of this device, or null without a network. */
        fun localIpv4(): String? = runCatching {
            NetworkInterface.getNetworkInterfaces().toList()
                .filter { it.isUp && !it.isLoopback }
                .flatMap { it.inetAddresses.toList() }
                .filterIsInstance<Inet4Address>()
                .firstOrNull { it.isSiteLocalAddress }
                ?.hostAddress
        }.getOrNull()

        @Suppress("DEPRECATION")
        private fun wifiLockMode() =
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) WifiManager.WIFI_MODE_FULL_LOW_LATENCY
            else WifiManager.WIFI_MODE_FULL_HIGH_PERF
    }
}
