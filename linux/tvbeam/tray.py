"""Icon in the system tray (StatusNotifierItem) with a menu (com.canonical.dbusmenu).

Both are plain D-Bus interfaces that KDE Plasma and most bars for Sway, Hyprland etc. show.
"""

import logging
import os

from gi.repository import Gio, GLib

log = logging.getLogger(__name__)

_WATCHER = "org.kde.StatusNotifierWatcher"
_ITEM_PATH = "/StatusNotifierItem"
_MENU_PATH = "/Menu"
_ITEM = "org.kde.StatusNotifierItem"
_MENU = "com.canonical.dbusmenu"

_XML = f"""
<node>
  <interface name="{_ITEM}">
    <method name="Activate"><arg type="i" direction="in"/><arg type="i" direction="in"/></method>
    <method name="SecondaryActivate"><arg type="i" direction="in"/><arg type="i" direction="in"/></method>
    <method name="ContextMenu"><arg type="i" direction="in"/><arg type="i" direction="in"/></method>
    <method name="Scroll"><arg type="i" direction="in"/><arg type="s" direction="in"/></method>
    <property name="Category" type="s" access="read"/>
    <property name="Id" type="s" access="read"/>
    <property name="Title" type="s" access="read"/>
    <property name="Status" type="s" access="read"/>
    <property name="IconName" type="s" access="read"/>
    <property name="ToolTip" type="(sa(iiay)ss)" access="read"/>
    <property name="ItemIsMenu" type="b" access="read"/>
    <property name="Menu" type="o" access="read"/>
    <signal name="NewIcon"/>
    <signal name="NewToolTip"/>
  </interface>
  <interface name="{_MENU}">
    <method name="GetLayout">
      <arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="as" direction="in"/>
      <arg type="u" direction="out"/><arg type="(ia{{sv}}av)" direction="out"/>
    </method>
    <method name="GetGroupProperties">
      <arg type="ai" direction="in"/><arg type="as" direction="in"/>
      <arg type="a(ia{{sv}})" direction="out"/>
    </method>
    <method name="GetProperty">
      <arg type="i" direction="in"/><arg type="s" direction="in"/><arg type="v" direction="out"/>
    </method>
    <method name="Event">
      <arg type="i" direction="in"/><arg type="s" direction="in"/>
      <arg type="v" direction="in"/><arg type="u" direction="in"/>
    </method>
    <method name="EventGroup">
      <arg type="a(isvu)" direction="in"/><arg type="ai" direction="out"/>
    </method>
    <method name="AboutToShow">
      <arg type="i" direction="in"/><arg type="b" direction="out"/>
    </method>
    <method name="AboutToShowGroup">
      <arg type="ai" direction="in"/><arg type="ai" direction="out"/><arg type="ai" direction="out"/>
    </method>
    <property name="Version" type="u" access="read"/>
    <property name="TextDirection" type="s" access="read"/>
    <property name="Status" type="s" access="read"/>
    <property name="IconThemePath" type="as" access="read"/>
    <signal name="LayoutUpdated"><arg type="u"/><arg type="i"/></signal>
  </interface>
</node>
"""


class Tray:
    """on_activate() is called for a click on the icon. available: whether something shows it."""

    def __init__(self, title, on_activate):
        self.available = False
        self._title = title
        self._on_activate = on_activate
        self._icon = ""
        self._tooltip = title
        self._entries = []  # (label, callback or None), or None for a line
        self._revision = 1
        # A connection of its own, because the menu and the icon belong to the name on the bus.
        self._name = f"org.kde.StatusNotifierItem-{os.getpid()}-1"
        self._bus = Gio.bus_get_sync(Gio.BusType.SESSION)
        node = Gio.DBusNodeInfo.new_for_xml(_XML)
        for path, interface in ((_ITEM_PATH, node.interfaces[0]), (_MENU_PATH, node.interfaces[1])):
            self._bus.register_object(path, interface, self._call, self._get, None)
        Gio.bus_own_name_on_connection(self._bus, self._name, Gio.BusNameOwnerFlags.NONE, None, None)
        Gio.bus_watch_name_on_connection(
            self._bus,
            _WATCHER,
            Gio.BusNameWatcherFlags.NONE,
            lambda *_: self._register(),
            lambda *_: setattr(self, "available", False),
        )

    def update(self, icon, tooltip, entries):
        if [e and e[0] for e in entries] != [e and e[0] for e in self._entries]:
            self._revision += 1
            self._entries = entries
            self._emit(_MENU_PATH, _MENU, "LayoutUpdated", GLib.Variant("(ui)", (self._revision, 0)))
        self._entries = entries
        if icon != self._icon:
            self._icon = icon
            self._emit(_ITEM_PATH, _ITEM, "NewIcon")
        if tooltip != self._tooltip:
            self._tooltip = tooltip
            self._emit(_ITEM_PATH, _ITEM, "NewToolTip")

    def _register(self):
        def done(bus, result):
            try:
                bus.call_finish(result)
                self.available = True
            except GLib.Error as e:
                log.info("no system tray: %s", e.message)

        self._bus.call(
            _WATCHER,
            "/StatusNotifierWatcher",
            _WATCHER,
            "RegisterStatusNotifierItem",
            GLib.Variant("(s)", (self._name,)),
            None,
            Gio.DBusCallFlags.NONE,
            5000,
            None,
            done,
        )

    def _emit(self, path, interface, signal, parameters=None):
        self._bus.emit_signal(None, path, interface, signal, parameters)

    def _get(self, _bus, _sender, path, _interface, name):
        if path == _MENU_PATH:
            return {
                "Version": GLib.Variant("u", 3),
                "TextDirection": GLib.Variant("s", "ltr"),
                "Status": GLib.Variant("s", "normal"),
                "IconThemePath": GLib.Variant("as", []),
            }[name]
        return {
            "Category": GLib.Variant("s", "ApplicationStatus"),
            "Id": GLib.Variant("s", "tv-beam"),
            "Title": GLib.Variant("s", self._title),
            "Status": GLib.Variant("s", "Active"),
            "IconName": GLib.Variant("s", self._icon),
            "ToolTip": GLib.Variant("(sa(iiay)ss)", ("", [], self._title, self._tooltip)),
            "ItemIsMenu": GLib.Variant("b", False),
            "Menu": GLib.Variant("o", _MENU_PATH),
        }[name]

    def _call(self, _bus, _sender, _path, _interface, method, parameters, invocation):
        args = parameters.unpack()
        result = None
        if method == "Activate":
            self._on_activate()
        elif method == "GetLayout":
            result = GLib.Variant("(u(ia{sv}av))", (self._revision, self._layout(args[0])))
        elif method == "GetGroupProperties":
            wanted = args[0] or range(len(self._entries) + 1)
            result = GLib.Variant("(a(ia{sv}))", ([(i, self._properties(i)) for i in wanted],))
        elif method == "GetProperty":
            value = self._properties(args[0]).get(args[1], GLib.Variant("s", ""))
            result = GLib.Variant("(v)", (value,))
        elif method == "Event":
            self._event(*args[:2])
        elif method == "EventGroup":
            for event in args[0]:
                self._event(*event[:2])
            result = GLib.Variant("(ai)", ([],))
        elif method == "AboutToShow":
            result = GLib.Variant("(b)", (False,))
        elif method == "AboutToShowGroup":
            result = GLib.Variant("(aiai)", ([], []))
        invocation.return_value(result)

    # Menu entries have the numbers from 1, 0 is the menu itself.

    def _layout(self, parent):
        children = []
        if parent == 0:
            children = [
                GLib.Variant("(ia{sv}av)", (i, self._properties(i), []))
                for i in range(1, len(self._entries) + 1)
            ]
        return parent, self._properties(parent), children

    def _properties(self, number):
        if number == 0:
            return {"children-display": GLib.Variant("s", "submenu")}
        if number > len(self._entries):
            return {}
        entry = self._entries[number - 1]
        if entry is None:
            return {"type": GLib.Variant("s", "separator")}
        label, callback = entry
        return {
            "label": GLib.Variant("s", label.replace("_", "__")),  # _ marks a keyboard shortcut
            "enabled": GLib.Variant("b", callback is not None),
        }

    def _event(self, number, kind):
        if kind == "clicked" and 0 < number <= len(self._entries):
            entry = self._entries[number - 1]
            if entry and entry[1]:
                entry[1]()
