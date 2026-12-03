package app.tvbeam.receiver

import android.app.Activity
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.util.Log
import android.view.Gravity
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.View
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.TextView
import android.graphics.drawable.BitmapDrawable
import app.tvbeam.protocol.AudioConfig
import app.tvbeam.protocol.ConnectLink
import app.tvbeam.protocol.Packet
import app.tvbeam.protocol.Proto
import app.tvbeam.protocol.ReceiverHello
import app.tvbeam.protocol.VideoConfig
import java.net.Inet4Address
import java.net.NetworkInterface
import kotlin.math.min

class ReceiverActivity : Activity(), SurfaceHolder.Callback, StreamServer.Listener {

    private lateinit var root: FrameLayout
    private lateinit var video: SurfaceView
    private lateinit var idle: View
    private lateinit var status: TextView
    private lateinit var toast: TextView

    private var server: StreamServer? = null
    private var nsdListener: NsdManager.RegistrationListener? = null
    private var wifiLock: WifiManager.WifiLock? = null
    private var multicastLock: WifiManager.MulticastLock? = null
    private var responder: DiscoveryResponder? = null

    // Touched from the network thread and the UI thread.
    private val lock = Any()
    private var surface: android.view.Surface? = null
    private var currentConfig: VideoConfig? = null
    private var decoder: VideoDecoder? = null
    private var waitingForKeyFrame = true
    @Volatile private var audio: AudioPlayer? = null

    private val tvName: String by lazy {
        Settings.Global.getString(contentResolver, Settings.Global.DEVICE_NAME)?.takeIf { it.isNotBlank() }
            ?: Build.MODEL
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_receiver)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        root = findViewById(R.id.root)
        video = findViewById(R.id.video)
        idle = findViewById(R.id.idle)
        status = findViewById(R.id.status)
        toast = findViewById(R.id.toast)
        video.holder.addCallback(this)
        findViewById<TextView>(R.id.device_name).text = tvName
    }

    override fun onStart() {
        super.onStart()
        hideSystemBars()
        val ip = localIpv4()
        findViewById<TextView>(R.id.address).text = ip?.let { "$it : ${Proto.DEFAULT_PORT}" } ?: getString(R.string.no_network)
        showQrCode(ip)
        showIdle(getString(R.string.ready))

        val wifi = applicationContext.getSystemService(WifiManager::class.java)
        wifiLock = wifi?.createWifiLock(wifiLockMode(), "tvbeam")
            ?.apply { setReferenceCounted(false); runCatching { acquire() } }
        // Lets broadcast/multicast discovery packets through the Wi-Fi power-save filter.
        multicastLock = wifi?.createMulticastLock("tvbeam")
            ?.apply { setReferenceCounted(false); runCatching { acquire() } }
        responder = DiscoveryResponder(tvName, Proto.DEFAULT_PORT).also { it.start() }

        server = StreamServer(Proto.DEFAULT_PORT, buildHello(), this).also { it.start() }
        registerService()
    }

    override fun onStop() {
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
        runCatching { wifiLock?.release() }
        runCatching { multicastLock?.release() }
        super.onStop()
    }

    @Suppress("DEPRECATION")
    private fun wifiLockMode() =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        else WifiManager.WIFI_MODE_FULL_HIGH_PERF

    private fun buildHello(): ReceiverHello {
        @Suppress("DEPRECATION")
        val mode = windowManager.defaultDisplay.mode
        val (maxW, maxH) = VideoDecoder.maxSize()
        return ReceiverHello(
            deviceName = tvName,
            displayWidth = maxOf(mode.physicalWidth, mode.physicalHeight),
            displayHeight = minOf(mode.physicalWidth, mode.physicalHeight),
            maxDecodeWidth = maxW,
            maxDecodeHeight = maxH,
        )
    }

    // ---- Network discovery (mDNS) ----

    private fun registerService() {
        val nsd = getSystemService(NsdManager::class.java) ?: return
        val info = NsdServiceInfo().apply {
            serviceName = tvName
            serviceType = Proto.SERVICE_TYPE
            port = Proto.DEFAULT_PORT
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
        runCatching { getSystemService(NsdManager::class.java)?.unregisterService(listener) }
    }

    private fun showQrCode(ip: String?) {
        val panel = findViewById<View>(R.id.qr_panel)
        val bitmap = ip?.let { runCatching { QrCode.render(ConnectLink.build(tvName, it, Proto.DEFAULT_PORT)) }.getOrNull() }
        panel.visibility = if (bitmap == null) View.GONE else View.VISIBLE
        if (bitmap != null) {
            findViewById<ImageView>(R.id.qr).setImageDrawable(
                BitmapDrawable(resources, bitmap).apply { isFilterBitmap = false },
            )
        }
    }

    // ---- Surface ----

    override fun surfaceCreated(holder: SurfaceHolder) {
        synchronized(lock) {
            surface = holder.surface
            currentConfig?.let { createDecoderLocked(it) }
        }
    }

    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit

    override fun surfaceDestroyed(holder: SurfaceHolder) {
        synchronized(lock) {
            releaseDecoderLocked()
            surface = null
        }
    }

    // ---- Stream callbacks (network thread) ----

    override fun onServerError(message: String) {
        runOnUiThread { showIdle(getString(R.string.server_error, message)) }
    }

    override fun onClientConnected(name: String) {
        runOnUiThread {
            status.text = getString(R.string.waiting_for_image, name)
            toast.text = getString(R.string.connected_to, name)
        }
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
        runOnUiThread { showVideo(config.width, config.height) }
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
        runOnUiThread { showIdle(getString(R.string.ready)) }
    }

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

    // ---- UI ----

    private fun showIdle(text: String) {
        status.text = text
        idle.visibility = View.VISIBLE
        toast.animate().cancel()
        toast.alpha = 0f
        video.layoutParams = FrameLayout.LayoutParams(
            FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT, Gravity.CENTER,
        )
    }

    /** Fits the video into the screen, keeping its aspect ratio (portrait phones get side bars). */
    private fun showVideo(width: Int, height: Int) {
        val pw = root.width.takeIf { it > 0 } ?: resources.displayMetrics.widthPixels
        val ph = root.height.takeIf { it > 0 } ?: resources.displayMetrics.heightPixels
        val scale = min(pw.toFloat() / width, ph.toFloat() / height)
        video.layoutParams = FrameLayout.LayoutParams((width * scale).toInt(), (height * scale).toInt(), Gravity.CENTER)
        if (idle.visibility == View.VISIBLE) {
            idle.visibility = View.GONE
            toast.alpha = 1f
            toast.animate().alpha(0f).setStartDelay(2500).setDuration(600).start()
        }
    }

    @Suppress("DEPRECATION")
    private fun hideSystemBars() {
        window.decorView.systemUiVisibility = (View.SYSTEM_UI_FLAG_FULLSCREEN
            or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
            or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
            or View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
            or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION)
    }

    private fun localIpv4(): String? = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback }
            .flatMap { it.inetAddresses.toList() }
            .filterIsInstance<Inet4Address>()
            .firstOrNull { it.isSiteLocalAddress }
            ?.hostAddress
    }.getOrNull()

    private companion object {
        const val TAG = "TvBeamReceiver"
    }
}
