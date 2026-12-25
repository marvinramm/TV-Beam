"""Screen recording on every other Wayland desktop, through the desktop portal.

The desktop asks the user which screen to share. It hands out a token with the answer, so it only
has to ask once.
"""

import itertools
import logging
import os

from gi.repository import Gio, GLib

from .screencast import Stream, Unsupported, get_property

log = logging.getLogger(__name__)

APP_ID = "app.tvbeam.Window"  # name of the desktop file

_NAME = "org.freedesktop.portal.Desktop"
_PATH = "/org/freedesktop/portal/desktop"
_SCREEN_CAST = "org.freedesktop.portal.ScreenCast"
_MONITOR, _VIRTUAL = 1, 4
_CURSOR_EMBEDDED = 2
_UNTIL_REVOKED = 2
_CANCELLED = 1

_tokens = itertools.count(1)


def source_types(bus):
    """Bit mask of what can be recorded, 0 without screen casting."""
    try:
        return get_property(bus, _NAME, _PATH, _SCREEN_CAST, "AvailableSourceTypes")
    except GLib.Error as e:
        log.info("no screen cast portal: %s", e.message)
        return 0


def has_extra_screen(bus):
    return bool(source_types(bus) & _VIRTUAL)


def register(bus):
    """Tells the portal the name of the app. Older versions don't have this and don't need it."""
    interface = "org.freedesktop.host.portal.Registry"
    args = GLib.Variant("(sa{sv})", (APP_ID, {}))
    flags = Gio.DBusCallFlags.NONE
    try:
        bus.call_sync(_NAME, _PATH, interface, "Register", args, None, flags, 5000, None)
    except GLib.Error as e:
        log.debug("portal registry: %s", e.message)


class PortalCast:
    """tokens: dict with the restore tokens, changed in place, followed by a call of on_token()."""

    def __init__(self, bus, extra_screen, tokens, on_token, on_cancelled, on_closed):
        types = source_types(bus)
        self._type = _VIRTUAL if extra_screen and types & _VIRTUAL else _MONITOR
        if not types & self._type:
            raise Unsupported("the desktop portal can't record the screen")
        self._bus = bus
        self._key = "extra" if self._type == _VIRTUAL else "screen"
        self._tokens = tokens
        self._on_token = on_token
        self._on_cancelled = on_cancelled
        self._on_closed = on_closed
        self._on_failed = None
        self._session = None
        self._stream = None  # node, width and height
        self._fd = -1
        self._subscriptions = set()

    def open(self, on_stream, on_failed):
        """Asks the user the first time, then hands out the same recording again."""
        self._on_failed = on_failed
        if self._stream:
            self._connect(on_stream)
            return
        options = {"session_handle_token": GLib.Variant("s", f"tvbeam{next(_tokens)}")}
        self._request("CreateSession", "(a{sv})", (), options, lambda r: self._created(r, on_stream))

    def release(self):
        """Closes the connection to PipeWire. The recording goes on for the next open()."""
        if self._fd >= 0:
            os.close(self._fd)
            self._fd = -1

    def stop(self):
        self.release()
        for subscription in self._subscriptions:
            self._bus.signal_unsubscribe(subscription)
        self._subscriptions.clear()
        if self._session:
            interface = "org.freedesktop.portal.Session"
            flags = Gio.DBusCallFlags.NONE
            self._bus.call(_NAME, self._session, interface, "Close", None, None, flags, 5000, None, None)
            self._session = None

    def _created(self, result, on_stream):
        self._session = result["session_handle"]
        interface = "org.freedesktop.portal.Session"
        self._listen(self._session, interface, "Closed", lambda *_: self._on_closed())
        options = {
            "types": GLib.Variant("u", self._type),
            "cursor_mode": GLib.Variant("u", _CURSOR_EMBEDDED),
            "persist_mode": GLib.Variant("u", _UNTIL_REVOKED),
        }
        if token := self._tokens.get(self._key):
            options["restore_token"] = GLib.Variant("s", token)

        def start(_result):
            args = (self._session, "")
            self._request("Start", "(osa{sv})", args, {}, lambda r: self._started(r, on_stream))

        self._request("SelectSources", "(oa{sv})", (self._session,), options, start)

    def _started(self, result, on_stream):
        # A token works once and is replaced by a new one.
        self._tokens.pop(self._key, None)
        if token := result.get("restore_token"):
            self._tokens[self._key] = token
        self._on_token()
        if not result.get("streams"):
            self._on_failed("the desktop portal started no stream")
            return
        node, properties = result["streams"][0]
        self._stream = (node, *properties.get("size", (1920, 1080)))
        self._connect(on_stream)

    def _connect(self, on_stream):
        self.release()
        try:
            reply, fds = self._bus.call_with_unix_fd_list_sync(
                _NAME,
                _PATH,
                _SCREEN_CAST,
                "OpenPipeWireRemote",
                GLib.Variant("(oa{sv})", (self._session, {})),
                GLib.VariantType("(h)"),
                Gio.DBusCallFlags.NONE,
                5000,
                None,
                None,
            )
            self._fd = fds.get(reply.unpack()[0])
        except GLib.Error as e:
            self._on_failed(e.message)
            return
        on_stream(Stream(*self._stream, fd=self._fd))

    def _request(self, method, signature, args, options, on_result):
        """Calls a portal method. Its result comes as a signal, after the user has answered."""
        token = f"tvbeam{next(_tokens)}"
        sender = self._bus.get_unique_name()[1:].replace(".", "_")
        path = f"{_PATH}/request/{sender}/{token}"
        options = {**options, "handle_token": GLib.Variant("s", token)}

        def response(code, result):
            self._subscriptions.discard(subscription)
            self._bus.signal_unsubscribe(subscription)
            if code == 0:
                on_result(result)
            elif code == _CANCELLED:
                self._on_cancelled()
            else:
                self._on_failed(f"{method} failed in the desktop portal")

        subscription = self._listen(path, "org.freedesktop.portal.Request", "Response", response)

        def called(bus, result):
            try:
                bus.call_finish(result)
            except GLib.Error as e:
                if subscription in self._subscriptions:
                    self._on_failed(e.message)

        self._bus.call(
            _NAME,
            _PATH,
            _SCREEN_CAST,
            method,
            GLib.Variant(signature, (*args, options)),
            None,
            Gio.DBusCallFlags.NONE,
            30000,
            None,
            called,
        )

    def _listen(self, path, interface, signal, callback):
        def handler(_bus, _sender, _path, _interface, _signal, parameters):
            callback(*parameters.unpack())

        subscription = self._bus.signal_subscribe(
            _NAME, interface, signal, path, None, Gio.DBusSignalFlags.NONE, handler
        )
        self._subscriptions.add(subscription)
        return subscription
