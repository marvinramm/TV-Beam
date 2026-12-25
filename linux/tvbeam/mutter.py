"""Screen recording on GNOME, through the interface of its window manager Mutter."""

import logging
from dataclasses import dataclass

from gi.repository import Gio, GLib

from .screencast import Stream, get_property

log = logging.getLogger(__name__)

_PHYSICAL_LAYOUT = 2


@dataclass(frozen=True)
class Monitor:
    connector: str
    name: str
    width: int
    height: int
    primary: bool
    area: tuple  # x, y, width and height on the desktop, which may be scaled


def list_monitors(bus):
    """Active monitors, the main one first."""
    _serial, monitors, logical, properties = bus.call_sync(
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
    return parse_monitors(monitors, logical, properties)


def parse_monitors(monitors, logical, properties):
    scaled = properties.get("layout-mode") != _PHYSICAL_LAYOUT
    placement = {spec[0]: entry for entry in logical for spec in entry[5]}
    found = []
    for (connector, *_), modes, props in monitors:
        mode = next((m for m in modes if m[6].get("is-current")), None)
        if connector not in placement or mode is None:
            continue
        x, y, scale, transform, primary, *_ = placement[connector]
        width, height = mode[1], mode[2]
        if transform % 2:  # rotated by 90 or 270 degrees
            width, height = height, width
        factor = scale if scaled else 1
        area = (x, y, round(width / factor), round(height / factor))
        name = props.get("display-name", connector)
        found.append(Monitor(connector, name, width, height, primary, area))
    return sorted(found, key=lambda m: not m.primary)


def takes_every_frame(shell_version):
    """Whether a monitor can be recorded without a frame rate limit.

    With one, GNOME skips every frame that comes a microsecond early, which leaves about 40 of 60
    frames per second. Without the limit, videorate drops what a faster monitor delivers too much.
    """
    major = shell_version.split(".")[0]
    return major == "49" or (major.isdigit() and int(major) >= 51)


class MutterCast:
    """Records a monitor, or adds an extra (virtual) one.

    connector: "" for the main screen, None for an extra screen of the size extra_size.
    """

    _NAME = "org.gnome.Mutter.ScreenCast"
    _CURSOR_EMBEDDED = 1

    def __init__(self, bus, connector, extra_size, fps, on_closed):
        self._bus = bus
        self._connector = connector
        self._extra_size = extra_size
        self._fps = fps
        self._on_closed = on_closed
        self._session = None
        self._subscriptions = []

    def open(self, on_stream, on_failed):
        """Starts a new recording. on_stream(Stream) or on_failed(reason) run in the main loop."""
        self.release()
        try:
            self._open(on_stream)
        except GLib.Error as e:
            self.release()
            on_failed(e.message)

    def release(self):
        """Ends the recording. open() can be called again."""
        for subscription in self._subscriptions:
            self._bus.signal_unsubscribe(subscription)
        self._subscriptions = []
        if self._session:
            try:
                self._call(self._session, self._NAME + ".Session", "Stop")
            except GLib.Error:
                pass  # already closed by GNOME
            self._session = None

    stop = release

    def _open(self, on_stream):
        path, interface = "/org/gnome/Mutter/ScreenCast", self._NAME + ".Session"
        self._session = self._call(path, self._NAME, "CreateSession", "(a{sv})", ({},))
        options = {"cursor-mode": GLib.Variant("u", self._CURSOR_EMBEDDED)}
        if self._connector is None:
            width, height = self._extra_size
            # This becomes the mode of the extra screen.
            caps = f"max-framerate={self._fps}/1,width={width},height={height}"
            method, signature, args = "RecordVirtual", "(a{sv})", (options,)
        else:
            monitor = self._monitor()
            width, height = monitor.width, monitor.height
            if takes_every_frame(self._shell_version()):
                caps = "max-framerate=0/1"
                method, signature, args = "RecordMonitor", "(sa{sv})", (monitor.connector, options)
            else:
                # Up to GNOME 48, an area makes up for some of the skipped frames.
                caps = ""
                method, signature, args = "RecordArea", "(iiiia{sv})", (*monitor.area, options)
        stream = self._call(self._session, interface, method, signature, args)
        self._listen(
            stream,
            self._NAME + ".Stream",
            "PipeWireStreamAdded",
            lambda node: on_stream(Stream(node, width, height, caps)),
        )
        self._listen(self._session, interface, "Closed", self._on_closed)
        self._call(self._session, interface, "Start")

    def _monitor(self):
        monitors = list_monitors(self._bus)
        if not monitors:
            raise GLib.Error("no monitor is on")
        # The chosen monitor may be unplugged now. The main one comes first.
        return next((m for m in monitors if m.connector == self._connector), monitors[0])

    def _shell_version(self):
        name = "org.gnome.Shell"
        try:
            return get_property(self._bus, name, "/org/gnome/Shell", name, "ShellVersion")
        except GLib.Error as e:
            log.info("unknown GNOME version: %s", e.message)
            return ""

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
