package app.tvbeam.sender

import android.app.StatusBarManager
import android.content.ComponentName
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.DefaultLifecycleObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import app.tvbeam.protocol.ConnectLink
import app.tvbeam.protocol.Proto
import app.tvbeam.sender.ui.MainScreen
import app.tvbeam.sender.ui.TvBeamTheme
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning

class MainActivity : ComponentActivity() {

    private lateinit var prefs: Prefs
    private lateinit var discovery: TvDiscovery
    private lateinit var launcher: CastLauncher

    private var quality by mutableStateOf(Quality.BALANCED)
    private var audio by mutableStateOf(AudioOutput.TV)
    private var manualHost by mutableStateOf("")
    private var showAddTile by mutableStateOf(false)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        prefs = Prefs(this)
        launcher = CastLauncher(this)
        quality = prefs.quality
        audio = prefs.audio
        if (StreamState.status.value !is CastStatus.Live && StreamState.status.value !is CastStatus.Connecting) {
            PhoneMute(this).restore() // not casting: undo a mute left by a crash
        }
        manualHost = prefs.manualHost
        showAddTile = Build.VERSION.SDK_INT >= 33 && !prefs.tileAdded
        discovery = TvDiscovery(this)
        lifecycle.addObserver(object : DefaultLifecycleObserver {
            override fun onStart(owner: LifecycleOwner) = discovery.start()
            override fun onStop(owner: LifecycleOwner) = discovery.stop()
        })

        setContent {
            TvBeamTheme {
                val status by StreamState.status.collectAsStateWithLifecycle()
                val devices by discovery.devices.collectAsStateWithLifecycle()
                MainScreen(
                    status = status,
                    devices = devices,
                    quality = quality,
                    audio = audio,
                    manualHost = manualHost,
                    showAddTile = showAddTile,
                    onQualityChange = { quality = it; prefs.quality = it },
                    onAudioChange = { audio = it; prefs.audio = it },
                    onManualHostChange = { manualHost = it },
                    onConnectManual = ::connectManual,
                    onScanQr = ::scanQr,
                    onCast = launcher::launch,
                    onStop = { CastService.stop(this) },
                    onDismissError = { StreamState.status.value = CastStatus.Idle },
                    onAddTile = ::requestAddTile,
                )
            }
        }
    }

    override fun onPostCreate(savedInstanceState: Bundle?) {
        super.onPostCreate(savedInstanceState)
        if (savedInstanceState == null) handleLink(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleLink(intent)
    }

    /** Opened from the camera app via the QR code on the TV. */
    private fun handleLink(intent: Intent?) {
        if (intent?.action != Intent.ACTION_VIEW) return
        val link = intent.dataString ?: return
        setIntent(Intent(this, MainActivity::class.java)) // don't connect again after a rotation
        connectToLink(link)
    }

    /** In-app scanner from Google Play services: needs no camera permission. */
    private fun scanQr() {
        val options = GmsBarcodeScannerOptions.Builder()
            .setBarcodeFormats(Barcode.FORMAT_QR_CODE)
            .enableAutoZoom()
            .build()
        GmsBarcodeScanning.getClient(this, options).startScan()
            .addOnSuccessListener { barcode -> barcode.rawValue?.let(::connectToLink) }
            .addOnFailureListener { toast(R.string.qr_unavailable) }
    }

    private fun connectToLink(link: String) {
        val target = ConnectLink.parse(link) ?: return toast(R.string.qr_invalid)
        if (StreamState.status.value.let { it is CastStatus.Live || it is CastStatus.Connecting }) return
        manualHost = if (target.port == Proto.DEFAULT_PORT) target.host else "${target.host}:${target.port}"
        prefs.manualHost = manualHost
        launcher.launch(CastTarget(target.name, target.host, target.port))
    }

    private fun toast(message: Int) = Toast.makeText(this, message, Toast.LENGTH_LONG).show()

    private fun connectManual() {
        val input = manualHost.trim()
        if (input.isEmpty()) return
        prefs.manualHost = input
        val host = input.substringBefore(':')
        val port = input.substringAfter(':', "").toIntOrNull() ?: Proto.DEFAULT_PORT
        launcher.launch(CastTarget(host, host, port))
    }

    /** Android 13+: asks the system to add the TV Beam tile to Quick Settings. */
    private fun requestAddTile() {
        if (Build.VERSION.SDK_INT < 33) return
        getSystemService(StatusBarManager::class.java).requestAddTileService(
            ComponentName(this, CastTileService::class.java),
            getString(R.string.app_name),
            Icon.createWithResource(this, R.drawable.ic_cast),
            mainExecutor,
        ) { result ->
            if (result == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED ||
                result == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED
            ) {
                prefs.tileAdded = true
                showAddTile = false
            }
        }
    }
}
