package app.tvbeam.sender

import android.Manifest
import android.app.Activity
import android.content.pm.PackageManager
import android.media.projection.MediaProjectionConfig
import android.media.projection.MediaProjectionManager
import android.os.Build
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat

/**
 * Runtime permissions -> system screen-capture dialog -> [CastService].
 * Must be created in the activity's onCreate (it registers activity-result launchers).
 */
class CastLauncher(
    private val activity: ComponentActivity,
    private val onFinished: (started: Boolean) -> Unit = {},
) {
    private val prefs = Prefs(activity)
    private var pending: CastTarget? = null

    /** Lets the caller swap in a fresher address, e.g. one found via mDNS while the dialog was open. */
    var refreshTarget: (CastTarget) -> CastTarget = { it }

    private val permissionLauncher =
        activity.registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { requestProjection() }

    private val projectionLauncher =
        activity.registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            val target = pending?.let(refreshTarget)
            pending = null
            val data = result.data
            if (target != null && result.resultCode == Activity.RESULT_OK && data != null) {
                prefs.lastTarget = target
                StreamState.status.value = CastStatus.Connecting(target.name)
                CastService.start(activity, target, prefs.quality, prefs.audio, result.resultCode, data)
                onFinished(true)
            } else {
                onFinished(false)
            }
        }

    fun launch(target: CastTarget) {
        pending = target
        val missing = buildList {
            if (Build.VERSION.SDK_INT >= 33 && !granted(Manifest.permission.POST_NOTIFICATIONS)) {
                add(Manifest.permission.POST_NOTIFICATIONS)
            }
            if (prefs.audio.sendsAudio && !granted(Manifest.permission.RECORD_AUDIO)) add(Manifest.permission.RECORD_AUDIO)
        }
        if (missing.isEmpty()) requestProjection() else permissionLauncher.launch(missing.toTypedArray())
    }

    private fun requestProjection() {
        val manager = activity.getSystemService(MediaProjectionManager::class.java)
        val intent = if (Build.VERSION.SDK_INT >= 34) {
            // Pre-select "entire screen" in the system dialog.
            manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
        } else {
            manager.createScreenCaptureIntent()
        }
        projectionLauncher.launch(intent)
    }

    private fun granted(permission: String) =
        ContextCompat.checkSelfPermission(activity, permission) == PackageManager.PERMISSION_GRANTED
}
