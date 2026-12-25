"""What the ways to record the screen have in common, and the choice between them.

GNOME offers its own interface, which needs no dialog. Every other Wayland desktop is asked through
the desktop portal, where the user picks the screen.
"""

from dataclasses import dataclass

from gi.repository import Gio, GLib

_MUTTER = "org.gnome.Mutter.ScreenCast"


@dataclass(frozen=True)
class Stream:
    """A PipeWire stream of a screen."""

    node: int
    width: int
    height: int
    caps: str = ""  # what to ask the desktop for
    fd: int = -1  # PipeWire connection, -1 for the normal one


class Unsupported(Exception):
    """The desktop has no way to record the screen."""


def uses_mutter(bus):
    return bus.call_sync(
        "org.freedesktop.DBus",
        "/org/freedesktop/DBus",
        "org.freedesktop.DBus",
        "NameHasOwner",
        GLib.Variant("(s)", (_MUTTER,)),
        None,
        Gio.DBusCallFlags.NONE,
        2000,
        None,
    ).unpack()[0]


def get_property(bus, name, path, interface, key):
    return bus.call_sync(
        name,
        path,
        "org.freedesktop.DBus.Properties",
        "Get",
        GLib.Variant("(ss)", (interface, key)),
        None,
        Gio.DBusCallFlags.NONE,
        10000,
        None,
    ).unpack()[0]
