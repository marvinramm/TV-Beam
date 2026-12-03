package app.tvbeam.sender

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** Quick Settings tile: tap to mirror to the last used TV, tap again to stop. */
class CastTileService : TileService() {

    private var scope: CoroutineScope? = null

    override fun onStartListening() {
        super.onStartListening()
        scope = MainScope().also { s -> s.launch { StreamState.status.collect(::render) } }
    }

    override fun onStopListening() {
        scope?.cancel()
        scope = null
        super.onStopListening()
    }

    override fun onClick() {
        super.onClick()
        when (StreamState.status.value) {
            is CastStatus.Live, is CastStatus.Connecting -> runCatching { CastService.stop(this) }
            else -> if (isLocked) unlockAndRun(::openQuickCast) else openQuickCast()
        }
    }

    @SuppressLint("StartActivityAndCollapseDeprecated")
    private fun openQuickCast() {
        val intent = Intent(this, QuickCastActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= 34) {
            startActivityAndCollapse(
                PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT),
            )
        } else {
            @Suppress("DEPRECATION")
            startActivityAndCollapse(intent)
        }
    }

    private fun render(status: CastStatus) {
        val tile = qsTile ?: return
        tile.label = getString(R.string.app_name)
        val subtitle = when (status) {
            is CastStatus.Live -> status.target
            is CastStatus.Connecting -> getString(R.string.tile_connecting)
            else -> Prefs(this).lastTarget?.name ?: getString(R.string.tile_pick_tv)
        }
        tile.state = if (status is CastStatus.Live || status is CastStatus.Connecting) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) tile.subtitle = subtitle
        tile.updateTile()
    }
}
