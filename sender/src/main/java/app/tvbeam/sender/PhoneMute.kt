package app.tvbeam.sender

import android.content.Context
import android.media.AudioManager
import android.util.Log

/**
 * Silences the phone's own media sound while the TV plays it ("Sound plays on: TV").
 *
 * Playback capture records the apps' audio at full level whatever the media volume is (Android
 * gives the capture path a fixed volume), so the TV keeps its sound while the phone is muted.
 * The mute is remembered in [Prefs.phoneMuted] and undone by [restore], which also runs when the
 * app or service starts, so a crash never leaves the phone silent.
 */
class PhoneMute(context: Context) {
    private val audioManager = context.getSystemService(AudioManager::class.java)
    private val prefs = Prefs(context)

    fun mute() {
        val am = audioManager ?: return
        if (am.isVolumeFixed || am.isStreamMute(STREAM)) return // nothing to do, or the user muted it already
        runCatching { am.adjustStreamVolume(STREAM, AudioManager.ADJUST_MUTE, 0) }
            .onSuccess { prefs.phoneMuted = true }
            .onFailure { Log.w(TAG, "Could not mute the phone", it) }
    }

    fun restore() {
        if (!prefs.phoneMuted) return
        prefs.phoneMuted = false
        runCatching { audioManager?.adjustStreamVolume(STREAM, AudioManager.ADJUST_UNMUTE, 0) }
            .onFailure { Log.w(TAG, "Could not unmute the phone", it) }
    }

    private companion object {
        const val TAG = "PhoneMute"
        const val STREAM = AudioManager.STREAM_MUSIC
    }
}
