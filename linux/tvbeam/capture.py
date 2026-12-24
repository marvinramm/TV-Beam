"""Screen and sound capture: Mutter (GNOME) → PipeWire → GStreamer → H.264 and PCM."""

import json
import logging
import subprocess
import threading
from dataclasses import dataclass

import gi

gi.require_version("Gst", "1.0")
gi.require_version("GstVideo", "1.0")
from gi.repository import Gio, GLib, Gst, GstVideo  # noqa: E402

from .sound import TV_BEAM_OUTPUT  # noqa: E402

log = logging.getLogger(__name__)

FPS = 60
KEY_FRAME_SECONDS = 2
# A still screen delivers no frames. Some TV decoders hold the newest picture back until the next
# one arrives, so the last one is repeated.
REPEAT_MS = 100

AUDIO_RATE = 48000
AUDIO_CHANNELS = 2
AUDIO_CHUNK_BYTES = AUDIO_RATE // 100 * AUDIO_CHANNELS * 2  # 10 ms, 16 bit


# Monitors and the screen cast session


@dataclass(frozen=True)
class Monitor:
    connector: str
    name: str
    width: int
    height: int
    primary: bool


def list_monitors(bus):
    """Active monitors, the main one first."""
    _serial, monitors, logical, _props = bus.call_sync(
        "org.gnome.Mutter.DisplayConfig",
        "/org/gnome/Mutter/DisplayConfig",
        "org.gnome.Mutter.DisplayConfig",
        "GetCurrentState",
        None,
        None,
        Gio.DBusCallFlags.NONE,
        5000,
        None,
    ).unpack()
    placement = {spec[0]: (entry[3], entry[4]) for entry in logical for spec in entry[5]}
    found = []
    for (connector, *_), modes, props in monitors:
        mode = next((m for m in modes if m[6].get("is-current")), None)
        if connector not in placement or mode is None:
            continue
        transform, primary = placement[connector]
        width, height = mode[1], mode[2]
        if transform % 2:  # rotated by 90 or 270 degrees
            width, height = height, width
        name = props.get("display-name", connector)
        found.append(Monitor(connector, name, width, height, primary))
    return sorted(found, key=lambda m: not m.primary)


class ScreenCast:
    """A Mutter screen cast session with one stream: a monitor, or an extra (virtual) one."""

    _NAME = "org.gnome.Mutter.ScreenCast"
    _CURSOR_EMBEDDED = 1

    def __init__(self, bus, connector, on_node, on_closed):
        """connector=None adds an extra screen. on_node(node_id) and on_closed() run in the main loop."""
        self._bus = bus
        self._subscriptions = []
        self._session = self._call(
            "/org/gnome/Mutter/ScreenCast", self._NAME, "CreateSession", "(a{sv})", ({},)
        )
        session = self._NAME + ".Session"
        try:
            options = {"cursor-mode": GLib.Variant("u", self._CURSOR_EMBEDDED)}
            if connector is None:
                stream = self._call(self._session, session, "RecordVirtual", "(a{sv})", (options,))
            else:
                stream = self._call(
                    self._session, session, "RecordMonitor", "(sa{sv})", (connector, options)
                )
            self._listen(stream, self._NAME + ".Stream", "PipeWireStreamAdded", on_node)
            self._listen(self._session, session, "Closed", on_closed)
            self._call(self._session, session, "Start")
        except GLib.Error:
            self.stop()
            raise

    def stop(self):
        for subscription in self._subscriptions:
            self._bus.signal_unsubscribe(subscription)
        self._subscriptions = []
        try:
            self._call(self._session, self._NAME + ".Session", "Stop")
        except GLib.Error:
            pass  # already closed by GNOME

    def _listen(self, path, interface, signal, callback):
        def handler(_bus, _sender, _path, _interface, _signal, parameters):
            callback(*parameters.unpack())

        self._subscriptions.append(
            self._bus.signal_subscribe(
                self._NAME, interface, signal, path, None, Gio.DBusSignalFlags.NONE, handler
            )
        )

    def _call(self, path, interface, method, signature=None, args=None):
        result = self._bus.call_sync(
            self._NAME,
            path,
            interface,
            method,
            GLib.Variant(signature, args) if signature else None,
            None,
            Gio.DBusCallFlags.NONE,
            10000,
            None,
        ).unpack()
        return result[0] if result else None


# Video


@dataclass(frozen=True)
class Encoder:
    label: str
    element: str
    convert: str  # scales and converts to the memory the encoder takes
    options: dict
    dmabuf: bool = False  # take the picture straight from the GPU


_VA_OPTIONS = {
    "rate-control": "cbr",
    "target-usage": 6,
    "b-frames": 0,
    "ref-frames": 1,
    "key-int-max": FPS * KEY_FRAME_SECONDS,
}
_VA_CONVERT = "vapostproc add-borders=true ! video/x-raw(memory:VAMemory),format=NV12"
_CPU_CONVERT = "videoconvertscale add-borders=true method=lanczos n-threads=4 ! video/x-raw,format={format}"

# In order of preference. One that does not deliver a picture is skipped.
ENCODERS = [
    Encoder("VA-API", "vah264enc", _VA_CONVERT, _VA_OPTIONS, dmabuf=True),
    Encoder("VA-API low power", "vah264lpenc", _VA_CONVERT, _VA_OPTIONS, dmabuf=True),
    Encoder("VA-API (copy)", "vah264enc", _VA_CONVERT, _VA_OPTIONS),
    Encoder("VA-API low power (copy)", "vah264lpenc", _VA_CONVERT, _VA_OPTIONS),
    Encoder(
        "NVIDIA NVENC",
        "nvh264enc",
        _CPU_CONVERT.format(format="NV12"),
        {
            "preset": "p2",
            "tune": "ultra-low-latency",
            "rc-mode": "cbr",
            "zerolatency": True,
            "gop-size": FPS * KEY_FRAME_SECONDS,
        },
    ),
    Encoder(
        "x264",
        "x264enc",
        _CPU_CONVERT.format(format="I420"),
        {
            "tune": "zerolatency",
            "speed-preset": "superfast",
            "vbv-buf-capacity": 500,
            "key-int-max": FPS * KEY_FRAME_SECONDS,
        },
    ),
]


def available_encoders():
    Gst.init(None)
    return [e for e in ENCODERS if Gst.ElementFactory.find(e.element)]


def video_description(node, encoder, size, bitrate, extra_screen):
    """Pipeline from the PipeWire node of a screen cast to H.264 in Annex-B format."""
    width, height = size
    features = "(memory:DMABuf)" if encoder.dmabuf else ""
    source = f"video/x-raw{features},max-framerate="
    if extra_screen:  # this becomes the mode of the extra screen
        source += f"{FPS}/1,width={width},height={height}"
    else:
        # No limit: GNOME skips every frame that comes a microsecond early, which left about 40 of
        # 60 frames per second. videorate drops what a faster monitor delivers too much.
        source += "0/1"
    options = " ".join(f"{key}={value}" for key, value in encoder.options.items())
    return (
        f"pipewiresrc path={node} do-timestamp=true keepalive-time={REPEAT_MS} ! {source}"
        " ! queue leaky=downstream max-size-buffers=2 max-size-bytes=0 max-size-time=0"
        # The rate is variable. Encoders need a number to divide the bit rate by.
        f" ! videorate drop-only=true ! video/x-raw(ANY),framerate={FPS}/1"
        f" ! {encoder.convert},width={width},height={height},pixel-aspect-ratio=1/1,colorimetry=bt709"
        f" ! {encoder.element} name=encoder bitrate={bitrate // 1000} {options}"
        " ! h264parse config-interval=-1 ! video/x-h264,stream-format=byte-stream,alignment=au"
        " ! appsink name=sink emit-signals=true sync=false max-buffers=60"
    )


class Pipeline:
    """Runs a pipeline that ends in an appsink. on_data(bytes) comes from a streaming thread."""

    def __init__(self, description, on_data, on_error):
        self._on_data = on_data
        self._on_error = on_error
        log.debug("pipeline: %s", description)
        Gst.init(None)
        self._pipeline = Gst.parse_launch(description)
        self._pipeline.get_by_name("sink").connect("new-sample", self._new_sample)
        self._encoder = self._pipeline.get_by_name("encoder")
        self._bus = self._pipeline.get_bus()
        self._bus.add_signal_watch()
        self._bus.connect("message::error", self._error)
        self._bus.connect("message::eos", lambda *_: self._fail("the stream ended"))
        self._pipeline.set_state(Gst.State.PLAYING)

    def request_key_frame(self):
        event = GstVideo.video_event_new_upstream_force_key_unit(Gst.CLOCK_TIME_NONE, True, 0)
        self._encoder.get_static_pad("src").send_event(event)

    def stop(self):
        self._on_data = self._on_error = None
        self._bus.remove_signal_watch()
        self._pipeline.set_state(Gst.State.NULL)

    def _new_sample(self, sink):
        buffer = sink.emit("pull-sample").get_buffer()
        on_data = self._on_data
        if on_data:
            on_data(buffer.extract_dup(0, buffer.get_size()))
        return Gst.FlowReturn.OK

    def _error(self, _bus, message):
        error, debug = message.parse_error()
        log.debug("%s", debug)
        self._fail(error.message)

    def _fail(self, reason):
        if self._on_error:
            self._on_error(reason)


# Sound


def record_command(own_sink):
    """own_sink: TV Beam appears as a sound output. Otherwise it listens to the current output."""
    if own_sink:
        properties = {
            "media.class": "Audio/Sink",
            "node.name": TV_BEAM_OUTPUT,
            "node.description": "TV Beam",
            "node.virtual": True,
        }
    else:
        properties = {"stream.capture.sink": True, "node.name": "tv_beam_capture"}
    return [
        # Ends together with the service, also after a crash. Otherwise the output would stay.
        *("setpriv", "--pdeathsig", "TERM", "--"),
        "pw-record",
        "--raw",
        f"--rate={AUDIO_RATE}",
        f"--channels={AUDIO_CHANNELS}",
        "--format=s16",
        "--latency=10ms",
        f"--properties={json.dumps(properties)}",
        "-",
    ]


class SoundRecorder:
    """Records with pw-record. on_chunk(bytes) comes from another thread, 10 ms each.

    That is what the TV's jitter buffer is tuned for. Without playing apps nothing may arrive.
    """

    def __init__(self, own_sink, on_chunk):
        self._process = subprocess.Popen(
            record_command(own_sink), stdin=subprocess.DEVNULL, stdout=subprocess.PIPE
        )
        self._on_chunk = on_chunk
        threading.Thread(target=self._read, name="tvbeam-sound", daemon=True).start()

    def stop(self):
        self._process.terminate()
        try:
            self._process.wait(2)
        except subprocess.TimeoutExpired:
            self._process.kill()
            self._process.wait()

    def _read(self):
        with self._process.stdout as stream:
            while len(chunk := stream.read(AUDIO_CHUNK_BYTES)) == AUDIO_CHUNK_BYTES:
                self._on_chunk(chunk)
