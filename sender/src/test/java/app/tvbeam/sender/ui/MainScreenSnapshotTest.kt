package app.tvbeam.sender.ui

import android.content.res.Configuration
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onRoot
import app.tvbeam.sender.AudioOutput
import app.tvbeam.sender.CastStatus
import app.tvbeam.sender.CastTarget
import app.tvbeam.sender.Quality
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.util.Locale

/**
 * Renders the phone UI on the JVM in every language. Without `-Pscreenshots` it only checks
 * that each screen composes; with it, the PNGs are written to docs/screenshots/compose/.
 * The animation clock is paused, so endless animations (live pulse) don't block rendering.
 */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35], qualifiers = "w393dp-h851dp-xxhdpi")
class MainScreenSnapshotTest {

    @get:Rule val compose = createComposeRule()

    private val tvs = listOf(
        CastTarget("Living Room TV", "192.168.0.42", 47800),
        CastTarget("Bedroom", "192.168.0.57", 47800),
    )
    private val live = CastStatus.Live("Living Room TV", 1920, 880)

    private var language by mutableStateOf("en")
    private var night by mutableStateOf(false)
    private var status by mutableStateOf<CastStatus>(CastStatus.Idle)

    @Test
    fun allScreens() {
        compose.mainClock.autoAdvance = false
        compose.setContent {
            val base = LocalContext.current
            val current = LocalConfiguration.current
            val config = remember(language, night) {
                Configuration(current).apply {
                    setLocale(Locale.forLanguageTag(language))
                    uiMode = (uiMode and Configuration.UI_MODE_NIGHT_MASK.inv()) or
                        if (night) Configuration.UI_MODE_NIGHT_YES else Configuration.UI_MODE_NIGHT_NO
                }
            }
            val context = remember(config) { base.createConfigurationContext(config) }
            CompositionLocalProvider(
                LocalContext provides context,
                LocalConfiguration provides config,
                LocalResources provides context.resources,
            ) {
                TvBeamTheme {
                    MainScreen(
                        status = status, devices = tvs, quality = Quality.BALANCED, audio = AudioOutput.TV,
                        manualHost = "", showAddTile = true, onQualityChange = {}, onAudioChange = {},
                        onManualHostChange = {}, onConnectManual = {}, onScanQr = {}, onCast = {}, onStop = {},
                        onDismissError = {}, onAddTile = {},
                    )
                }
            }
        }
        for (l in listOf("en", "de", "fr", "es", "it", "nl")) {
            shoot("idle-$l", l, CastStatus.Idle)
            shoot("live-$l", l, live)
        }
        shoot("live-dark", "de", live, dark = true)
    }

    private fun shoot(name: String, language: String, state: CastStatus, dark: Boolean = false) {
        this.language = language
        status = state
        night = dark
        compose.mainClock.advanceTimeBy(1_000)
        compose.waitForIdle()
        val dir = System.getProperty("tvbeam.screenshotDir") ?: "build/screenshots"
        compose.onRoot().captureRoboImage("$dir/$name.png")
    }
}
