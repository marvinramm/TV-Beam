package app.tvbeam.receiver

import android.app.Activity
import android.app.Dialog
import android.graphics.drawable.BitmapDrawable
import android.os.Bundle
import android.view.Gravity
import android.view.KeyEvent
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.View
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.TextView
import app.tvbeam.protocol.Proto
import app.tvbeam.receiver.core.QrCode
import app.tvbeam.receiver.core.ReceiverEngine
import kotlin.math.min

/** The TV screen: idle info with QR code, and the mirrored picture. All streaming lives in [ReceiverEngine]. */
class ReceiverActivity : Activity(), SurfaceHolder.Callback, ReceiverEngine.Callback {

    private lateinit var root: FrameLayout
    private lateinit var video: SurfaceView
    private lateinit var idle: View
    private lateinit var status: TextView
    private lateinit var toast: TextView

    private var engine: ReceiverEngine? = null
    private var licenses: Dialog? = null

    private val tvName: String by lazy { ReceiverEngine.defaultDeviceName(this) }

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

    /** OK on the remote shows the licenses while the TV waits for a phone. */
    override fun onKeyUp(keyCode: Int, event: KeyEvent): Boolean {
        val ok = keyCode == KeyEvent.KEYCODE_DPAD_CENTER || keyCode == KeyEvent.KEYCODE_ENTER
        if (ok && idle.visibility == View.VISIBLE) {
            licenses = showThirdPartyNotices(this)
            return true
        }
        return super.onKeyUp(keyCode, event)
    }

    override fun onStart() {
        super.onStart()
        hideSystemBars()
        val ip = ReceiverEngine.localIpv4()
        findViewById<TextView>(R.id.address).text = ip?.let { "$it : ${Proto.DEFAULT_PORT}" } ?: getString(R.string.no_network)
        showIdle(getString(R.string.ready))

        val e = ReceiverEngine(this, tvName).also { engine = it }
        e.callback = this
        e.start()
        showQrCode(e.connectLink())
        if (video.holder.surface?.isValid == true) e.attachSurface(video.holder.surface)
    }

    override fun onStop() {
        licenses?.dismiss()
        engine?.callback = null
        engine?.stop()
        engine = null
        super.onStop()
    }

    private fun showQrCode(link: String?) {
        val panel = findViewById<View>(R.id.qr_panel)
        val bitmap = link?.let { runCatching { QrCode.render(it) }.getOrNull() }
        panel.visibility = if (bitmap == null) View.GONE else View.VISIBLE
        if (bitmap != null) {
            findViewById<ImageView>(R.id.qr).setImageDrawable(
                BitmapDrawable(resources, bitmap).apply { isFilterBitmap = false },
            )
        }
    }

    // ---- Surface ----

    override fun surfaceCreated(holder: SurfaceHolder) {
        engine?.attachSurface(holder.surface)
    }

    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit

    override fun surfaceDestroyed(holder: SurfaceHolder) {
        engine?.attachSurface(null)
    }

    // ---- Engine callbacks (main thread) ----

    override fun onServerError(message: String) {
        showIdle(getString(R.string.server_error, message))
    }

    override fun onClientConnected(name: String) {
        licenses?.dismiss()
        status.text = getString(R.string.waiting_for_image, name)
        toast.text = getString(R.string.connected_to, name)
    }

    override fun onVideoSize(width: Int, height: Int) {
        showVideo(width, height)
    }

    override fun onClientDisconnected() {
        showIdle(getString(R.string.ready))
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
}
