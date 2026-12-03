package app.tvbeam.sender

import android.Manifest
import android.content.pm.PackageManager
import android.media.projection.MediaProjectionConfig
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.lifecycle.DefaultLifecycleObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import app.tvbeam.protocol.Proto
import app.tvbeam.sender.ui.MainScreen
import app.tvbeam.sender.ui.TvBeamTheme

class MainActivity : ComponentActivity() {

    private lateinit var prefs: Prefs
    private lateinit var discovery: TvDiscovery
    private var pendingTarget: CastTarget? = null

    private var quality by mutableStateOf(Quality.BALANCED)
    private var audio by mutableStateOf(true)
    private var manualHost by mutableStateOf("")

    private val permissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { requestProjection() }

    private val projectionLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            val target = pendingTarget ?: return@registerForActivityResult
            pendingTarget = null
            val data = result.data
            if (result.resultCode == RESULT_OK && data != null) {
                StreamState.status.value = CastStatus.Connecting(target.name)
                CastService.start(this, target, quality, audio, result.resultCode, data)
            }
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        prefs = Prefs(this)
        quality = prefs.quality
        audio = prefs.audio
        manualHost = prefs.manualHost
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
                    onQualityChange = { quality = it; prefs.quality = it },
                    onAudioChange = { audio = it; prefs.audio = it },
                    onManualHostChange = { manualHost = it },
                    onConnectManual = ::connectManual,
                    onCast = ::beginCast,
                    onStop = { CastService.stop(this) },
                    onDismissError = { StreamState.status.value = CastStatus.Idle },
                )
            }
        }
    }

    private fun connectManual() {
        val input = manualHost.trim()
        if (input.isEmpty()) return
        prefs.manualHost = input
        val host = input.substringBefore(':')
        val port = input.substringAfter(':', "").toIntOrNull() ?: Proto.DEFAULT_PORT
        beginCast(CastTarget(host, host, port))
    }

    private fun beginCast(target: CastTarget) {
        pendingTarget = target
        val missing = buildList {
            if (Build.VERSION.SDK_INT >= 33 && !granted(Manifest.permission.POST_NOTIFICATIONS)) {
                add(Manifest.permission.POST_NOTIFICATIONS)
            }
            if (audio && !granted(Manifest.permission.RECORD_AUDIO)) add(Manifest.permission.RECORD_AUDIO)
        }
        if (missing.isEmpty()) requestProjection() else permissionLauncher.launch(missing.toTypedArray())
    }

    private fun requestProjection() {
        val manager = getSystemService(MediaProjectionManager::class.java)
        val intent = if (Build.VERSION.SDK_INT >= 34) {
            // Pre-select "entire screen" in the system dialog.
            manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
        } else {
            manager.createScreenCaptureIntent()
        }
        projectionLauncher.launch(intent)
    }

    private fun granted(permission: String) =
        ContextCompat.checkSelfPermission(this, permission) == PackageManager.PERMISSION_GRANTED
}
