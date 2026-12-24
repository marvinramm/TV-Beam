"""mDNS search through the system's Avahi. Does nothing if Avahi is not running."""

import logging

from gi.repository import Gio, GLib

from .protocol import SERVICE_TYPE

log = logging.getLogger(__name__)

_AVAHI = "org.freedesktop.Avahi"
_ANY_INTERFACE = -1
_IPV4 = 0


class MdnsSearch:
    """on_change(list of (name, host, port)) runs in the main loop."""

    def __init__(self, on_change):
        self._on_change = on_change
        self._found = {}
        self._browser = None
        self._subscription = None
        try:
            self._bus = Gio.bus_get_sync(Gio.BusType.SYSTEM)
        except GLib.Error as e:
            log.info("no mDNS: %s", e.message)
            return
        # Subscribed first, because Avahi reports known TVs right away.
        self._subscription = self._bus.signal_subscribe(
            _AVAHI, _AVAHI + ".ServiceBrowser", None, None, None, Gio.DBusSignalFlags.NONE, self._signal
        )
        args = GLib.Variant("(iissu)", (_ANY_INTERFACE, _IPV4, SERVICE_TYPE, "", 0))
        self._call("/", ".Server", "ServiceBrowserNew", args, self._started)

    def stop(self):
        if self._subscription is not None:
            self._bus.signal_unsubscribe(self._subscription)
            self._subscription = None
        if self._browser:
            self._call(self._browser, ".ServiceBrowser", "Free", None, lambda _result: None)

    def _call(self, path, interface, method, args, on_result):
        def done(bus, result):
            try:
                on_result(bus.call_finish(result).unpack())
            except GLib.Error as e:
                log.info("Avahi: %s", e.message)

        flags = Gio.DBusCallFlags.NONE
        self._bus.call(_AVAHI, path, _AVAHI + interface, method, args, None, flags, 5000, None, done)

    def _started(self, result):
        self._browser = result[0]

    def _signal(self, _bus, _sender, _path, _interface, signal, parameters):
        if signal not in ("ItemNew", "ItemRemove"):
            return
        interface, protocol, name, kind, domain, _flags = parameters.unpack()
        if kind != SERVICE_TYPE:
            return
        key = (interface, name)
        if signal == "ItemRemove":
            if self._found.pop(key, None):
                self._on_change(list(self._found.values()))
            return

        def resolved(result):
            self._found[key] = (name, result[7], result[8])
            if self._subscription is not None:
                self._on_change(list(self._found.values()))

        args = GLib.Variant("(iisssiu)", (interface, protocol, name, kind, domain, _IPV4, 0))
        self._call("/", ".Server", "ResolveService", args, resolved)
