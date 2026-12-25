"""Screen and sound: PipeWire → GStreamer → H.264, and PipeWire → PCM."""

import functools
import json
import logging
import subprocess
import threading
from dataclasses import dataclass

import gi

gi.require_version("Gst", "1.0")
gi.require_version("GstVideo", "1.0")
from gi.repository import Gst, GstVideo  # noqa: E402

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


def processor_first(encoders):
    """The order for an extra screen.

    There, a still picture was reported with Intel graphics, which only shows after the first frame
    and so can't be skipped automatically. The graphics card is only used if x264 is missing.
    """
    return sorted(encoders, key=lambda e: e.element != "x264enc")


def video_description(stream, encoder, size, bitrate):
    """Pipeline from the PipeWire stream of a screen to H.264 in Annex-B format."""
    width, height = size
    source = "video/x-raw(memory:DMABuf)" if encoder.dmabuf else "video/x-raw"
    if stream.caps:
        source += "," + stream.caps
    connection = f"fd={stream.fd} " if stream.fd >= 0 else ""
    options = " ".join(f"{key}={value}" for key, value in encoder.options.items())
    return (
        f"pipewiresrc {connection}path={stream.node} do-timestamp=true keepalive-time={REPEAT_MS} ! {source}"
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
        # The clock that PipeWire offers starts again at 0 when GNOME changes the monitor layout. The
        # picture would then freeze until that clock has caught up.
        self._pipeline.use_clock(Gst.SystemClock.obtain())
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


@functools.cache
def _raw_option():
    """PipeWire 1.0 (Ubuntu 24.04) always writes raw samples to stdout and has no option for it."""
    text = subprocess.run(["pw-record", "--help"], capture_output=True, text=True, timeout=5).stdout
    return ["--raw"] if "--raw" in text else []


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
        *_raw_option(),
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
