"""Small window and tray icon, for KDE Plasma and other desktops without the GNOME extension."""

import logging
from pathlib import Path

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
from gi.repository import Adw, Gdk, Gio, GLib, Gtk  # noqa: E402

from . import service  # noqa: E402
from .i18n import text  # noqa: E402
from .portal import APP_ID  # noqa: E402
from .tray import Tray  # noqa: E402

log = logging.getLogger(__name__)

# Not "tv-beam-…": KDE shortens names at the dashes and would show its own icon named "tv".
ICON = "tvbeam-symbolic"
LIVE_ICON = "tvbeam-live-symbolic"
SEARCH_AGAIN_S = 20  # the service stops searching after 30 seconds
WAIT_FOR_TRAY_S = 60


class Client:
    """The background service. on_change() after every change, on_error(text) for a failed call."""

    def __init__(self, on_change, on_error):
        self._on_error = on_error
        self._last_tv = ""
        self._proxy = Gio.DBusProxy.new_for_bus_sync(
            Gio.BusType.SESSION,
            Gio.DBusProxyFlags.NONE,
            None,
            service.NAME,
            service.PATH,
            service.INTERFACE,
            None,
        )
        # The service quits when it is idle, then the owner of the name changes.
        self._proxy.connect("g-properties-changed", lambda *_: on_change())
        self._proxy.connect("notify::g-name-owner", lambda *_: on_change())

    def get(self, name, default=""):
        value = self._proxy.get_cached_property(name)
        return value.unpack() if value else default

    @property
    def state(self):
        return self.get("State", "idle") if self._proxy.get_name_owner() else "idle"

    @property
    def last_tv(self):
        self._last_tv = self.get("LastTv") or self._last_tv  # the service is not always running
        return self._last_tv

    def call(self, method, parameters=None, on_result=None):
        def done(proxy, result):
            try:
                value = proxy.call_finish(result).unpack()
            except GLib.Error as e:
                self._on_error(f"{text('serviceMissing')} {e.message}")
                return
            if on_result:
                on_result(value)

        self._proxy.call(method, parameters, Gio.DBusCallFlags.NONE, 10000, None, done)

    def cast(self, name, host, port=0):
        self.call("Cast", GLib.Variant("(ssq)", (name, host, port)))

    def set(self, name, value):
        args = GLib.Variant("(ssv)", (service.INTERFACE, name, GLib.Variant("s", value)))
        self.call("org.freedesktop.DBus.Properties.Set", args)


class ChoiceRow(Adw.ComboRow):
    """A setting of the service with a fixed list of choices."""

    def __init__(self, title, on_chosen):
        super().__init__(title=title)
        self._choices = []
        self._updating = False
        self._on_chosen = on_chosen
        self.connect("notify::selected", self._selected)

    def update(self, choices, current):
        """choices: list of (value, label)"""
        self._updating = True
        if choices != self._choices:
            self._choices = choices
            self.set_model(Gtk.StringList.new([label for _value, label in choices]))
        values = [value for value, _label in choices]
        self.set_selected(values.index(current) if current in values else 0)
        self._updating = False

    def _selected(self, *_):
        if not self._updating and self.get_selected() < len(self._choices):
            self._on_chosen(self._choices[self.get_selected()][0])


class Window(Adw.ApplicationWindow):
    def __init__(self, app, client):
        super().__init__(application=app, title="TV Beam", default_width=500, default_height=660)
        self.set_icon_name(APP_ID)
        self._client = client
        self._rows = []
        self._shown_tvs = None
        self._screens = []
        self._search_timer = 0

        self._tvs = Adw.PreferencesGroup(title=text("tvs"), description=text("openOnTv"))
        address = Adw.EntryRow(title=text("enterAddress"), show_apply_button=True)
        address.connect("apply", self._address_entered)
        by_address = Adw.PreferencesGroup(description=text("addressHint"))
        by_address.add(address)

        settings = Adw.PreferencesGroup(title=text("settings"))
        self._screen = ChoiceRow(text("screen"), lambda value: client.set("Screen", value))
        self._quality = ChoiceRow(text("quality"), lambda value: client.set("Quality", value))
        self._sound = ChoiceRow(text("sound"), lambda value: client.set("Sound", value))
        self._other_screen = Adw.ActionRow(title=text("chooseScreen"), activatable=True)
        self._other_screen.connect("activated", lambda _row: client.call("ChooseScreen"))
        for row in (self._screen, self._other_screen, self._quality, self._sound):
            settings.add(row)
        self._autostart = Adw.SwitchRow(title=text("autostart"), active=autostart_file().exists())
        self._autostart.connect("notify::active", lambda row, _: set_autostart(row.get_active()))
        settings.add(self._autostart)

        page = Adw.PreferencesPage()
        for group in (self._tvs, by_address, settings):
            page.add(group)
        self._toasts = Adw.ToastOverlay(child=page)
        view = Adw.ToolbarView(content=self._toasts)
        view.add_top_bar(Adw.HeaderBar())
        self.set_content(view)
        self.connect("map", lambda _: self._start_search())
        self.connect("unmap", lambda _: self._stop_search())
        self.sync()

    def show_error(self, message):
        toast = Adw.Toast(title=GLib.markup_escape_text(message), timeout=8)
        self._toasts.add_toast(toast)

    def sync(self):
        client = self._client
        self._sync_tvs()
        self._autostart.set_visible(self.get_application().tray.available)

        asks = client.get("AsksForScreen", False)
        screens = [("", text("screenShared" if asks else "screenMain"))]
        if client.get("HasExtraScreen", False):
            screens.append(("extra", text("screenExtra")))
        if len(self._screens) > 1:
            screens += self._screens
        self._screen.update(screens, client.get("Screen"))
        self._screen.set_visible(len(screens) > 1)
        self._other_screen.set_visible(asks)
        self._quality.update(
            [(value, text(value)) for value in ("smooth", "balanced", "maximum")],
            client.get("Quality", "balanced"),
        )
        self._sound.update(
            [("tv", text("soundTv")), ("both", text("soundBoth")), ("pc", text("soundPc"))],
            client.get("Sound", "tv"),
        )

    def _sync_tvs(self):
        client = self._client
        state = client.state
        host_in_use = client.get("TargetHost") if state in ("connecting", "live") else None
        tvs = client.get("Tvs", [])
        # The TV in use stays in the list, also when it was entered by hand.
        if host_in_use and host_in_use not in [host for _name, host, _port in tvs]:
            tvs = [(client.get("Target"), host_in_use, 0), *tvs]
        shown = (tvs, state, host_in_use)
        if shown == self._shown_tvs:
            return  # keeps the keyboard focus while searching
        self._shown_tvs = shown

        for row in self._rows:
            self._tvs.remove(row)
        self._rows = [self._tv_row(*tv, state if tv[1] == host_in_use else None) for tv in tvs]
        if not tvs:
            row = Adw.ActionRow(title=text("searching"))
            row.add_prefix(Gtk.Spinner(spinning=True))
            self._rows = [row]
        for row in self._rows:
            self._tvs.add(row)

    def _tv_row(self, name, host, port, state):
        row = Adw.ActionRow(title=GLib.markup_escape_text(name), subtitle=host, activatable=True)
        row.add_prefix(Gtk.Image(icon_name=LIVE_ICON if state == "live" else ICON))
        if state:
            row.set_subtitle(text("connecting") if state == "connecting" else text("liveOn", host))
            button = Gtk.Button(label=text("stop"), valign=Gtk.Align.CENTER)
            button.add_css_class("destructive-action")
            button.connect("clicked", lambda _: self._client.call("Stop"))
            row.add_suffix(button)
            row.set_activatable(False)
        else:
            row.add_suffix(Gtk.Image(icon_name="go-next-symbolic"))
            row.connect("activated", lambda _: self._client.cast(name, host, port))
        return row

    def _address_entered(self, row):
        host, _, port = row.get_text().strip().partition(":")
        if host and (not port or port.isdigit() and int(port) < 65536):
            self._client.cast("", host, int(port or 0))
            row.set_text("")

    def _start_search(self):
        def search():
            self._client.call("Search")
            return GLib.SOURCE_CONTINUE

        def screens(result):
            self._screens = result[0]
            self.sync()

        self._stop_search()
        search()
        self._search_timer = GLib.timeout_add_seconds(SEARCH_AGAIN_S, search)
        self._client.call("ListScreens", on_result=screens)

    def _stop_search(self):
        if self._search_timer:
            GLib.source_remove(self._search_timer)
            self._search_timer = 0


class App(Adw.Application):
    """hidden: start with the tray icon only."""

    def __init__(self, hidden):
        super().__init__(application_id=APP_ID)
        self.tray = None
        self._hidden = hidden
        self._client = None
        self._window = None
        self._state = "idle"

    def do_startup(self):
        Adw.Application.do_startup(self)
        self.tray = Tray("TV Beam", on_activate=self.activate)
        self._client = Client(self._sync, self._show_error)
        self._sync()

    def do_activate(self):
        if self._hidden:  # only the first time, a second start opens the window
            self._hidden = False
            self.hold()
            GLib.timeout_add_seconds(WAIT_FOR_TRAY_S, self._quit_without_tray)
            return
        if not self._window:
            self._window = Window(self, self._client)
            self._window.connect("close-request", self._closing)
        self._window.present()

    def _closing(self, window):
        if not self.tray.available:
            return False  # the app ends, but the service goes on casting
        window.set_visible(False)
        return True

    def _quit_without_tray(self):
        if not self.tray.available and not self._window:
            self.quit()
        return GLib.SOURCE_REMOVE

    def _sync(self):
        if not self._client:
            return
        client, state = self._client, self._client.state
        target = client.get("Target")
        if state in ("connecting", "live"):
            status = text("connecting") if state == "connecting" else text("liveOn", target)
            entries = [(status, None), (text("stop"), lambda: client.call("Stop"))]
        elif client.last_tv:
            status = text("castTo", client.last_tv)
            entries = [(status, lambda: client.call("CastLast"))]
        else:
            status, entries = text("pickTv"), []
        entries += [(text("open"), self.activate), None, (text("quit"), self._quit)]
        self.tray.update(LIVE_ICON if state == "live" else ICON, status, entries)
        if self._window:
            self._window.sync()
        before, self._state = self._state, state
        if state == "error" and before != "error":
            self._show_error(text(client.get("Error"), target))

    def _show_error(self, message):
        if self._window and self._window.is_visible():
            self._window.show_error(message)
        else:
            notification = Gio.Notification.new("TV Beam")
            notification.set_body(message)
            self.send_notification("error", notification)

    def _quit(self):
        if self._client.state in ("connecting", "live"):
            self._client.call("Stop", on_result=lambda _: self.quit())
        else:
            self.quit()


def autostart_file():
    return Path(GLib.get_user_config_dir()) / "autostart" / f"{APP_ID}.desktop"


def set_autostart(active):
    path = autostart_file()
    if active:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(
            "[Desktop Entry]\nType=Application\nName=TV Beam\n"
            f"Exec=tv-beam window --hidden\nIcon={APP_ID}\n"
        )
    else:
        path.unlink(missing_ok=True)


def run(hidden):
    GLib.set_prgname(APP_ID)
    if not Gdk.Display.get_default():
        log.error("no desktop to show the window on")
        return 1
    return App(hidden).run([])
