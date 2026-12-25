"""D-Bus service behind the quick settings menu, the window and the command line.

D-Bus starts it on demand, and it quits by itself when it has nothing to do.
"""

import logging
import signal
import time
from pathlib import Path

from gi.repository import Gio, GLib

from . import VERSION, portal
from .discovery import DeviceList, UdpSearch
from .mdns import MdnsSearch
from .mutter import list_monitors
from .protocol import DEFAULT_PORT
from .screencast import uses_mutter
from .session import CastSession
from .settings import Settings, Tv
from .sound import OutputSwitch

log = logging.getLogger(__name__)

NAME = "app.tvbeam.TvBeam"
PATH = "/app/tvbeam/TvBeam"
INTERFACE = "app.tvbeam.TvBeam1"
SEARCH_S = 30
QUIT_AFTER_S = 60
# When a cast starts right after the last one, a real TV shows the first picture and then freezes.
# With this pause, it was fine.
PAUSE_BETWEEN_CASTS_S = 5

XML = f"""
<node>
  <interface name="{INTERFACE}">
    <!-- Port 0 is the default port, an empty name shows the address. -->
    <method name="Cast">
      <arg name="name" type="s" direction="in"/>
      <arg name="host" type="s" direction="in"/>
      <arg name="port" type="q" direction="in"/>
    </method>
    <!-- Casts to the TV used last. -->
    <method name="CastLast"/>
    <method name="Stop"/>
    <!-- Searches for {SEARCH_S} seconds. Call it again to go on. -->
    <method name="Search"/>
    <!-- Connector and description, the main screen first. Empty if the desktop asks the user. -->
    <method name="ListScreens">
      <arg name="screens" type="a(ss)" direction="out"/>
    </method>
    <!-- Lets the desktop ask again which screen to share. -->
    <method name="ChooseScreen"/>
    <!-- idle, connecting, live or error -->
    <property name="State" type="s" access="read"/>
    <!-- unreachable, incompatible, disconnected, capture or unsupported -->
    <property name="Error" type="s" access="read"/>
    <!-- Name of the TV the state is about -->
    <property name="Target" type="s" access="read"/>
    <property name="TargetHost" type="s" access="read"/>
    <property name="LastTv" type="s" access="read"/>
    <!-- Name, address and port -->
    <property name="Tvs" type="a(ssq)" access="read"/>
    <!-- smooth, balanced or maximum -->
    <property name="Quality" type="s" access="readwrite"/>
    <!-- tv, both or pc -->
    <property name="Sound" type="s" access="readwrite"/>
    <!-- Empty for the main screen, extra, or a connector -->
    <property name="Screen" type="s" access="readwrite"/>
    <!-- Whether the desktop asks the user which screen to share -->
    <property name="AsksForScreen" type="b" access="read"/>
    <property name="HasExtraScreen" type="b" access="read"/>
    <property name="Version" type="s" access="read"/>
  </interface>
</node>
"""


class Service:
    def __init__(self, loop, config_dir, state_dir):
        self._loop = loop
        self._settings = Settings(Path(config_dir) / "settings.json")
        self._output_switch = OutputSwitch(state_dir)
        self._bus = None
        self._mutter = self._has_extra_screen = False
        self._session = None
        self._started = False  # the session has contacted the TV
        self._last_end = ("", 0.0)  # address of the TV and time
        self._state, self._error, self._tv = "idle", "", None
        self._devices = DeviceList()
        self._mdns_tvs = []
        self._searches = []
        self._tvs = []
        self._search_ends = self._refresh = self._quit = 0

    def export(self, bus):
        self._bus = bus
        self._mutter = uses_mutter(bus)
        if not self._mutter:
            portal.register(bus)
        self._has_extra_screen = self._mutter or portal.has_extra_screen(bus)
        info = Gio.DBusNodeInfo.new_for_xml(XML).interfaces[0]
        bus.register_object(PATH, info, self._method_call, self._get_property, self._set_property)
        self._output_switch.restore()  # after a crash
        self._quit_later()

    def shut_down(self):
        self._stop()
        self._end_search()
        self._loop.quit()

    # Casting

    def _cast(self, tv):
        self._stop()
        self._settings.last_tv = tv
        self._settings.save()
        self._tv = tv
        self._set_state("connecting")
        session = CastSession(
            self._bus,
            tv,
            self._settings,
            self._output_switch,
            on_state=lambda state, error: self._session_state(session, state, error),
        )
        self._session = session

        def start():
            if session is self._session:  # not stopped or replaced while waiting
                self._started = True
                session.start()
            return GLib.SOURCE_REMOVE

        host, ended = self._last_end
        wait = ended + PAUSE_BETWEEN_CASTS_S - time.monotonic() if host == tv.host else 0
        if wait > 0:
            GLib.timeout_add(int(wait * 1000), start)
        else:
            start()

    def _stop(self):
        if self._session:
            self._session.stop()

    def _session_state(self, session, state, error):
        if session is not self._session:
            return
        if state != "live":
            self._session = None
            if self._started:
                self._started = False
                self._last_end = (self._tv.host, time.monotonic())
        self._set_state(state, error)

    def _set_state(self, state, error=""):
        self._state, self._error = state, error
        self._changed("State", "Error", "Target", "TargetHost", "LastTv")
        self._quit_later()

    # Search

    def _search(self):
        if self._search_ends:
            GLib.source_remove(self._search_ends)
        self._search_ends = GLib.timeout_add_seconds(SEARCH_S, self._search_timeout)
        if self._searches:
            return
        found = lambda *tv: GLib.idle_add(self._found, tv)  # noqa: E731
        self._searches = [UdpSearch(found), MdnsSearch(self._found_mdns)]
        self._refresh = GLib.timeout_add_seconds(2, self._refresh_tvs)

    def _search_timeout(self):
        self._search_ends = 0
        self._end_search()
        return GLib.SOURCE_REMOVE

    def _end_search(self):
        for search in self._searches:
            search.stop()
        self._searches = []
        for source in (self._refresh, self._search_ends):
            if source:
                GLib.source_remove(source)
        self._refresh = self._search_ends = 0
        self._quit_later()

    def _found(self, tv):
        self._devices.add(*tv)
        self._refresh_tvs()

    def _found_mdns(self, tvs):
        self._mdns_tvs = tvs
        self._refresh_tvs()

    def _refresh_tvs(self):
        by_host = {host: (name, host, port) for name, host, port in self._mdns_tvs}
        by_host.update({tv[1]: tv for tv in self._devices.current()})
        tvs = sorted(by_host.values(), key=lambda tv: (tv[0].casefold(), tv[1]))
        if tvs != self._tvs:
            self._tvs = tvs
            self._changed("Tvs")
        return GLib.SOURCE_CONTINUE

    def _quit_later(self):
        if self._quit:
            GLib.source_remove(self._quit)
            self._quit = 0
        if not self._session and not self._searches:
            self._quit = GLib.timeout_add_seconds(QUIT_AFTER_S, self.shut_down)

    # D-Bus

    def _method_call(self, _bus, _sender, _path, _interface, method, parameters, invocation):
        args = parameters.unpack()
        try:
            result = None
            if method == "Cast":
                name, host, port = args
                host = host.strip()
                if not host:
                    raise ValueError("the address is missing")
                self._cast(Tv(name.strip() or host, host, port or DEFAULT_PORT))
            elif method == "CastLast":
                if not self._settings.last_tv:
                    raise ValueError("no TV was used yet")
                self._cast(self._settings.last_tv)
            elif method == "Stop":
                self._stop()
                self._set_state("idle")  # also clears an error
            elif method == "Search":
                self._search()
                self._quit_later()
            elif method == "ChooseScreen":
                self._settings.portal_tokens.clear()
                self._settings.save()
                if self._session:
                    self._cast(self._tv)
            elif method == "ListScreens":
                screens = [
                    (m.connector, f"{m.name} · {m.width} × {m.height}")
                    for m in (list_monitors(self._bus) if self._mutter else [])
                ]
                result = GLib.Variant("(a(ss))", (screens,))
            invocation.return_value(result)
        except (ValueError, GLib.Error) as e:
            message = e.message if isinstance(e, GLib.Error) else str(e)
            invocation.return_dbus_error(INTERFACE + ".Error", message)

    def _get_property(self, _bus, _sender, _path, _interface, name):
        last = self._settings.last_tv
        tv = self._tv
        return {
            "State": lambda: GLib.Variant("s", self._state),
            "Error": lambda: GLib.Variant("s", self._error),
            "Target": lambda: GLib.Variant("s", tv.name if tv else ""),
            "TargetHost": lambda: GLib.Variant("s", tv.host if tv else ""),
            "LastTv": lambda: GLib.Variant("s", last.name if last else ""),
            "Tvs": lambda: GLib.Variant("a(ssq)", self._tvs),
            "Quality": lambda: GLib.Variant("s", self._settings.quality),
            "Sound": lambda: GLib.Variant("s", self._settings.sound),
            "Screen": lambda: GLib.Variant("s", self._settings.screen),
            "AsksForScreen": lambda: GLib.Variant("b", not self._mutter),
            "HasExtraScreen": lambda: GLib.Variant("b", self._has_extra_screen),
            "Version": lambda: GLib.Variant("s", VERSION),
        }[name]()

    def _set_property(self, _bus, _sender, _path, _interface, name, value):
        try:
            changed = self._settings.set(name.lower(), value.unpack())
        except ValueError as e:
            log.warning("%s", e)
            return False
        if changed:
            self._changed(name)
            if self._session:  # restart with the new setting
                self._cast(self._tv)
        return True

    def _changed(self, *names):
        values = {name: self._get_property(None, None, None, None, name) for name in names}
        self._bus.emit_signal(
            None,
            PATH,
            "org.freedesktop.DBus.Properties",
            "PropertiesChanged",
            GLib.Variant("(sa{sv}as)", (INTERFACE, values, [])),
        )


def run():
    loop = GLib.MainLoop()
    service = Service(
        loop,
        Path(GLib.get_user_config_dir()) / "tv-beam",
        Path(GLib.get_user_state_dir()) / "tv-beam",
    )
    lost = []

    def name_lost(_bus, _name):
        log.error("the D-Bus name is taken, or there is no session bus")
        lost.append(True)
        loop.quit()

    Gio.bus_own_name(
        Gio.BusType.SESSION,
        NAME,
        Gio.BusNameOwnerFlags.NONE,
        lambda bus, _name: service.export(bus),
        None,
        name_lost,
    )
    for number in (signal.SIGINT, signal.SIGTERM):
        GLib.unix_signal_add(GLib.PRIORITY_DEFAULT, number, service.shut_down)
    loop.run()
    return 1 if lost else 0
