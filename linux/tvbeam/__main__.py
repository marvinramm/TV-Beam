"""Command line: tv-beam window | list | cast | stop | status | set | encoders | service"""

import argparse
import logging
import sys
import time

import gi

gi.require_version("Gst", "1.0")
from gi.repository import Gio, GLib  # noqa: E402

from . import VERSION, capture, service  # noqa: E402

ERRORS = {
    "unreachable": "{} is not answering. Is TV Beam open on the TV?",
    "incompatible": "{} runs a different TV Beam version. Please update both apps.",
    "disconnected": "The connection to {} was lost.",
    "capture": "The screen could not be captured. Details: journalctl --user -g tvbeam",
    "unsupported": "This desktop can't share its screen. TV Beam needs Wayland and a desktop portal with screen casting.",
}


class Client:
    def call(self, method, signature=None, *args, interface=service.INTERFACE):
        parameters = GLib.Variant(signature, args) if signature else None
        flags = Gio.DBusCallFlags.NONE
        bus = Gio.bus_get_sync(Gio.BusType.SESSION)
        return bus.call_sync(
            service.NAME, service.PATH, interface, method, parameters, None, flags, 10000, None
        ).unpack()

    def get(self, name):
        properties = "org.freedesktop.DBus.Properties"
        return self.call("Get", "(ss)", service.INTERFACE, name, interface=properties)[0]

    def set(self, name, value):
        properties = "org.freedesktop.DBus.Properties"
        value = GLib.Variant("s", value)
        self.call("Set", "(ssv)", service.INTERFACE, name, value, interface=properties)

    def wait(self, done, seconds):
        """Polls until done() returns something true, at most for the given time."""
        end = time.monotonic() + seconds
        while not (result := done()) and time.monotonic() < end:
            time.sleep(0.2)
        return result


def list_tvs(client, _args):
    client.call("Search")
    time.sleep(3)
    tvs = client.get("Tvs")
    for name, host, port in tvs:
        print(f"{name}\t{host}:{port}")
    if not tvs:
        print("No TV found. Open TV Beam on the TV, in the same network.", file=sys.stderr)
    return 0 if tvs else 1


def cast(client, args):
    if not args.tv:
        client.call("CastLast")
    else:
        client.call("Search")
        wanted = args.tv.casefold()
        match = client.wait(
            lambda: next((tv for tv in client.get("Tvs") if wanted in (tv[0].casefold(), tv[1])), None), 3
        )
        if match:
            client.call("Cast", "(ssq)", *match)
        else:
            host, _, port = args.tv.partition(":")
            client.call("Cast", "(ssq)", "", host, int(port or 0))
    # The desktop may ask the user which screen to share.
    client.wait(lambda: client.get("State") != "connecting", 120)
    return status(client, args)


def stop(client, _args):
    client.call("Stop")
    return 0


def status(client, _args):
    state, target = client.get("State"), client.get("Target")
    if state == "error":
        print(ERRORS[client.get("Error")].format(target), file=sys.stderr)
        return 1
    print({"idle": "Not casting", "connecting": f"Connecting to {target}"}.get(state, f"Live on {target}"))
    screen = "chosen in the dialog of the desktop" if client.get("AsksForScreen") else "main screen"
    for name in ("Quality", "Sound", "Screen"):
        print(f"{name}: {client.get(name) or screen}")
    return 0


def set_option(client, args):
    client.set(args.option.capitalize(), args.value)
    return 0


def encoders(_client, _args):
    for encoder in capture.available_encoders():
        print(encoder.label)
    return 0


def main():
    parser = argparse.ArgumentParser(prog="tv-beam", description="Mirrors the desktop to TV Beam on a Google TV.")
    parser.add_argument("--version", action="version", version=VERSION)
    commands = parser.add_subparsers(required=True, metavar="command")

    def command(name, action, text):
        sub = commands.add_parser(name, help=text, description=text)
        sub.set_defaults(action=action)
        return sub

    command("window", None, "open the window").add_argument(
        "--hidden", action="store_true", help="only show the icon in the system tray"
    )
    command("list", list_tvs, "search for TVs")
    command("cast", cast, "start casting").add_argument(
        "tv", nargs="?", help="name or address, without it the TV used last"
    )
    command("stop", stop, "stop casting")
    command("status", status, "show what is going on")
    option = command("set", set_option, "change a setting")
    option.add_argument("option", choices=["quality", "sound", "screen"])
    option.add_argument(
        "value",
        help="quality: smooth, balanced, maximum; sound: tv, both, pc; "
        'screen: extra, a connector like HDMI-1, or "" for the main screen',
    )
    command("encoders", encoders, "show the video encoders that GStreamer finds")
    command("service", None, "run the background service (started by D-Bus)").add_argument(
        "--debug", action="store_true"
    )

    args = parser.parse_args()
    if args.action is None:
        level = logging.DEBUG if getattr(args, "debug", False) else logging.INFO
        logging.basicConfig(level=level, format="%(name)s: %(message)s")
        if "hidden" in args:
            from . import window  # needs GTK, which the rest does not

            return window.run(args.hidden)
        return service.run()
    try:
        return args.action(Client(), args)
    except GLib.Error as e:
        print(e.message.split("Error: ", 1)[-1], file=sys.stderr)
        return 1
    except ValueError as e:
        print(e, file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
