package app.tvbeam.sender

import android.content.Context
import android.os.Build
import android.provider.Settings
import androidx.annotation.StringRes
import androidx.core.content.edit
import app.tvbeam.protocol.Proto
import kotlinx.coroutines.flow.MutableStateFlow

data class CastTarget(val name: String, val host: String, val port: Int)

enum class Quality(
    @StringRes val label: Int,
    @StringRes val description: Int,
    val maxLongEdge: Int,
    val bitrate: Int,
) {
    SMOOTH(R.string.quality_smooth, R.string.quality_smooth_desc, 1280, 4_000_000),
    BALANCED(R.string.quality_balanced, R.string.quality_balanced_desc, 1920, 8_000_000),
    SHARP(R.string.quality_sharp, R.string.quality_sharp_desc, 2560, 16_000_000),
}

/** Where the sound plays while mirroring. */
enum class AudioOutput(@StringRes val label: Int, @StringRes val description: Int) {
    TV(R.string.audio_tv, R.string.audio_tv_desc),
    BOTH(R.string.audio_both, R.string.audio_both_desc),
    PHONE(R.string.audio_phone, R.string.audio_phone_desc),
    ;

    val sendsAudio: Boolean get() = this != PHONE
}

sealed interface CastStatus {
    data object Idle : CastStatus
    data class Connecting(val target: String) : CastStatus
    data class Live(val target: String, val width: Int, val height: Int) : CastStatus
    data class Failed(val message: String) : CastStatus
}

/** Process-wide streaming status, written by [CastService] and observed by the UI. */
object StreamState {
    val status = MutableStateFlow<CastStatus>(CastStatus.Idle)
}

class Prefs(context: Context) {
    private val sp = context.getSharedPreferences("tvbeam", Context.MODE_PRIVATE)

    var quality: Quality
        get() = Quality.entries.getOrElse(sp.getInt("quality", Quality.BALANCED.ordinal)) { Quality.BALANCED }
        set(value) = sp.edit { putInt("quality", value.ordinal) }

    var audio: AudioOutput
        get() = AudioOutput.entries.getOrNull(sp.getInt("audioOutput", -1))
            // Before 1.3 this was an on/off switch: off = sound stays on the phone.
            ?: if (sp.getBoolean("audio", true)) AudioOutput.TV else AudioOutput.PHONE
        set(value) = sp.edit { putInt("audioOutput", value.ordinal) }

    /** Set while TV Beam has muted the phone's media sound, so it can be restored even after a crash. */
    var phoneMuted: Boolean
        get() = sp.getBoolean("phoneMuted", false)
        set(value) = sp.edit { putBoolean("phoneMuted", value) }

    var manualHost: String
        get() = sp.getString("manualHost", "") ?: ""
        set(value) = sp.edit { putString("manualHost", value) }

    /** The TV used last; the Quick Settings tile casts to it. */
    var lastTarget: CastTarget?
        get() {
            val host = sp.getString("lastHost", null) ?: return null
            return CastTarget(sp.getString("lastName", null) ?: host, host, sp.getInt("lastPort", Proto.DEFAULT_PORT))
        }
        set(value) = sp.edit {
            if (value == null) {
                remove("lastName"); remove("lastHost"); remove("lastPort")
            } else {
                putString("lastName", value.name); putString("lastHost", value.host); putInt("lastPort", value.port)
            }
        }

    var tileAdded: Boolean
        get() = sp.getBoolean("tileAdded", false)
        set(value) = sp.edit { putBoolean("tileAdded", value) }
}

fun deviceName(context: Context): String =
    Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME)
        ?.takeIf { it.isNotBlank() }
        ?: Build.MODEL
