package app.tvbeam.sender

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity

/**
 * Invisible activity started by the Quick Settings tile: shows only the system dialogs and then
 * casts to the last used TV. While the dialog is open, mDNS looks for that TV in case its IP changed.
 */
class QuickCastActivity : ComponentActivity() {

    private var discovery: TvDiscovery? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val last = Prefs(this).lastTarget
        if (last == null) {
            startActivity(Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            finish()
            return
        }
        val tvs = TvDiscovery(this).also { it.start() }
        discovery = tvs
        val launcher = CastLauncher(this) { finish() }
        launcher.refreshTarget = { target -> tvs.devices.value.firstOrNull { it.name == target.name } ?: target }
        if (savedInstanceState == null) launcher.launch(last)
    }

    override fun onDestroy() {
        discovery?.stop()
        super.onDestroy()
    }
}
