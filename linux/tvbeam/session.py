"""One cast: connection to the TV → screen cast with the first encoder that works → sound."""

import logging
import subprocess
import threading

from gi.repository import Gio, GLib

from . import capture, protocol, quality
from .connection import StreamConnection, now_us
from .mutter import MutterCast
from .portal import PortalCast
from .screencast import Unsupported, uses_mutter

log = logging.getLogger(__name__)

EXTRA_SCREEN = "extra"
FIRST_FRAME_TIMEOUT_S = 5


class CastSession:
    """All methods and callbacks run in the main loop.

    on_state("live" | "idle" | "error", error) with error = unreachable, incompatible,
    disconnected, capture or unsupported. After idle and error the session is over.
    """

    def __init__(self, bus, target, settings, output_switch, on_state):
        self._bus = bus
        self._target = target
        self._settings = settings
        self._output_switch = output_switch
        self._on_state = on_state
        self._encoders = []
        self._hello = None
        self._size = None
        self._csd = None
        self._screen_cast = self._pipeline = self._recorder = None
        self._timers = set()
        self._inhibited = None
        self._attempt = 0
        self._live = self._over = False
        self._connection = StreamConnection(
            target.host,
            target.port,
            on_closed=lambda: GLib.idle_add(self._finish, "error", "disconnected"),
            on_key_frame_needed=lambda: GLib.idle_add(self._request_key_frame),
        )

    def start(self):
        threading.Thread(target=self._connect, name="tvbeam-connect", daemon=True).start()

    def stop(self):
        self._finish("idle", "")

    def _connect(self):
        try:
            hello = self._connection.connect(GLib.get_host_name())
        except protocol.ProtocolError as e:
            log.info("%s", e)
            GLib.idle_add(self._finish, "error", "incompatible")
        except OSError as e:
            log.info("%s: %s", self._target.host, e)
            GLib.idle_add(self._finish, "error", "unreachable")
        else:
            GLib.idle_add(self._connected, hello)

    def _connected(self, hello):
        if self._over:
            return
        log.info("connected to %s", hello)
        self._hello = hello
        self._encoders = capture.available_encoders()
        if self._settings.screen == EXTRA_SCREEN:
            self._encoders = capture.processor_first(self._encoders)
        try:
            self._screen_cast = self._create_screen_cast()
        except (Unsupported, GLib.Error) as e:
            log.error("%s", e)
            self._finish("error", "unsupported")
            return
        self._next_encoder("no H.264 encoder found")

    # Video

    def _create_screen_cast(self):
        settings = self._settings
        extra = settings.screen == EXTRA_SCREEN
        # on_closed: the user stopped sharing in the top bar, or GNOME locked the screen.
        if uses_mutter(self._bus):
            size = quality.extra_screen(settings.quality, self._hello)
            connector = None if extra else settings.screen
            return MutterCast(self._bus, connector, size, capture.FPS, on_closed=self.stop)
        return PortalCast(
            self._bus,
            extra,
            settings.portal_tokens,
            on_token=settings.save,
            on_cancelled=self.stop,
            on_closed=self.stop,
        )

    def _next_encoder(self, reason):
        self._stop_pipeline()
        if not self._encoders:
            log.error("no picture: %s", reason)
            self._finish("error", "capture")
            return
        encoder = self._encoders.pop(0)
        self._attempt += 1
        attempt = self._attempt

        def failed(why):
            if attempt != self._attempt or self._over:
                return
            log.warning("%s: %s", encoder.label, why)
            if self._live:
                self._finish("error", "capture")
            else:
                self._next_encoder(why)

        def stream_ready(stream):
            if attempt != self._attempt or self._over:
                return
            self._size = quality.fit(stream.width, stream.height, self._settings.quality, self._hello)
            log.info("trying %s with %d × %d", encoder.label, *self._size)
            bitrate = quality.QUALITIES[self._settings.quality][1]
            try:
                self._pipeline = capture.Pipeline(
                    capture.video_description(stream, encoder, self._size, bitrate),
                    on_data=lambda data: self._send_frame(data, attempt, encoder),
                    on_error=failed,
                )
            except GLib.Error as e:
                failed(e.message)
                return
            self._after(FIRST_FRAME_TIMEOUT_S, lambda: None if self._live else failed("no picture"))

        def no_stream(why):
            # Another encoder would not help.
            log.error("no screen: %s", why)
            self._finish("error", "capture")

        self._screen_cast.open(stream_ready, no_stream)

    def _send_frame(self, data, attempt, encoder):
        """Runs in the streaming thread."""
        frame, csd = protocol.repack_access_unit(data)
        if csd and csd != self._csd:
            self._csd = csd
            self._connection.send_config(protocol.video_config(*self._size, csd))
        if not self._csd:
            return  # nothing decodable before the first key frame
        flags = protocol.FLAG_KEYFRAME if csd else 0
        self._connection.send_frame(protocol.Packet(protocol.VIDEO_FRAME, frame, flags, now_us()))
        if not self._live:
            GLib.idle_add(self._started, attempt, encoder)

    def _started(self, attempt, encoder):
        if self._live or self._over or attempt != self._attempt:
            return
        self._live = True
        log.info("live with %s, %d × %d", encoder.label, *self._size)
        self._every(capture.KEY_FRAME_SECONDS, self._request_key_frame)
        self._start_sound()
        self._keep_awake()
        self._on_state("live", "")

    def _request_key_frame(self):
        if self._pipeline and self._live:
            self._pipeline.request_key_frame()

    def _stop_pipeline(self):
        if self._pipeline:
            self._pipeline.stop()
            self._pipeline = None
        if self._screen_cast:
            self._screen_cast.release()

    def _stop_video(self):
        self._stop_pipeline()
        if self._screen_cast:
            self._screen_cast.stop()
            self._screen_cast = None

    # Sound

    def _start_sound(self):
        if self._settings.sound == "pc":
            return
        only_tv = self._settings.sound == "tv"
        try:
            self._connection.send_config(
                protocol.audio_config(capture.AUDIO_RATE, capture.AUDIO_CHANNELS)
            )
            self._recorder = capture.SoundRecorder(only_tv, self._connection.send_audio)
            if only_tv:
                self._output_switch.use_tv_beam()
        except (OSError, subprocess.SubprocessError) as e:
            log.warning("no sound: %s", e)  # the picture alone is still useful

    def _stop_sound(self):
        if self._recorder:
            self._output_switch.restore()
            self._recorder.stop()
            self._recorder = None

    # Otherwise the screen would turn off and lock, which ends the cast.

    def _keep_awake(self):
        gnome, others = "org.gnome.SessionManager", "org.freedesktop.ScreenSaver"
        inhibit_idle = 8
        for name, args in (
            (gnome, GLib.Variant("(susu)", ("app.tvbeam", 0, "TV Beam", inhibit_idle))),
            (others, GLib.Variant("(ss)", ("TV Beam", "TV Beam"))),
        ):
            if cookie := self._power_call(name, "Inhibit", args):
                undo = "Uninhibit" if name == gnome else "UnInhibit"
                self._inhibited = (name, undo, GLib.Variant("(u)", cookie))
                return
        log.info("the screen may turn off while casting")

    def _allow_sleep(self):
        if self._inhibited:
            self._power_call(*self._inhibited)
            self._inhibited = None

    def _power_call(self, name, method, args):
        path = "/" + name.replace(".", "/")
        flags = Gio.DBusCallFlags.NONE
        try:
            return self._bus.call_sync(name, path, name, method, args, None, flags, 2000, None).unpack()
        except GLib.Error as e:
            log.debug("%s: %s", method, e.message)
            return None

    # End

    def _finish(self, state, error):
        if self._over:
            return
        self._over = True
        for timer in self._timers:
            GLib.source_remove(timer)
        self._timers.clear()
        self._stop_sound()
        self._stop_video()
        self._allow_sleep()
        self._connection.close()
        log.info(
            "%s %s, %d frames sent, %d dropped",
            state, error, self._connection.frames_sent, self._connection.frames_dropped,
        )
        self._on_state(state, error)

    def _after(self, seconds, callback):
        def run():
            self._timers.discard(timer)
            callback()
            return GLib.SOURCE_REMOVE

        timer = GLib.timeout_add_seconds(seconds, run)
        self._timers.add(timer)

    def _every(self, seconds, callback):
        def run():
            callback()
            return GLib.SOURCE_CONTINUE

        self._timers.add(GLib.timeout_add_seconds(seconds, run))
