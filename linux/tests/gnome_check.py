"""Casts from the quick settings menu of a running GNOME Shell. Started by gnome-session.sh."""

import json
import os
import subprocess
import sys
import time
from pathlib import Path

from gi.repository import Gio, GLib

HERE = Path(__file__).resolve().parent
OUT = Path(sys.argv[1])
TV = Path("/tmp/tv")
BUS = os.environ["DBUS_SESSION_BUS_ADDRESS"]
TOGGLE = (
    "Main.panel.statusArea.quickSettings._indicators.get_children()"
    ".flatMap(i => i.quickSettingsItems ?? []).find(i => i.title === 'TV Beam')"
)


def run(*command, timeout=60):
    result = subprocess.run(command, capture_output=True, text=True, timeout=timeout)
    if result.returncode:
        raise AssertionError(f"{command}: {result.stdout}{result.stderr}")
    return result.stdout


def shell(script):
    """Runs JavaScript in GNOME Shell and returns the result."""
    reply = run(
        *("busctl", "--user", f"--address={BUS}", "--json=short", "call"),
        *("org.gnome.Shell", "/org/gnome/Shell", "org.gnome.Shell", "Eval", "s", script),
    )
    ok, value = json.loads(reply)["data"]
    assert ok, f"{script}: {value}"
    return json.loads(value) if value else None


def wait(what, condition, seconds=40):
    end = time.monotonic() + seconds
    last = None
    while time.monotonic() < end:
        try:
            last = condition()
            if last:
                return last
        except (AssertionError, subprocess.TimeoutExpired) as e:
            last = e
        time.sleep(0.5)
    raise AssertionError(f"timeout: {what}, last: {last}")


def events():
    return [json.loads(line) for line in (TV / "log.jsonl").read_text().splitlines()]


def count(name):
    counts = [e for e in events() if e["event"] == "counts"]
    return counts[-1][name]


def rate():
    first = count("frames")
    time.sleep(5)
    return (count("frames") - first) / 5


def last_size():
    event = [e for e in events() if e["event"] == "video"][-1]
    return event["width"], event["height"]


def check_pause():
    """A real TV freezes when the next cast starts right after the last one."""
    end = [e["time"] for e in events() if e["event"] == "end"][-1]
    start = [e["time"] for e in events() if e["event"] == "connected"][-1]
    print(f"pause between two casts: {start - end:.1f} seconds")
    assert start - end > 4.5


def screenshot(name):
    time.sleep(1.5)
    run(
        *("busctl", "--user", f"--address={BUS}", "call", "org.gnome.Shell.Screenshot"),
        *("/org/gnome/Shell/Screenshot", "org.gnome.Shell.Screenshot"),
        *("Screenshot", "bbs", "false", "false", str(OUT / f"{name}.png")),
    )


def display_config(method, signature=None, *args):
    name = "org.gnome.Mutter.DisplayConfig"
    parameters = GLib.Variant(signature, args) if signature else None
    bus = Gio.bus_get_sync(Gio.BusType.SESSION)
    return bus.call_sync(name, "/" + name.replace(".", "/"), name, method, parameters, None, 0, 10000, None).unpack()


def swap_monitors():
    """Puts the second monitor to the left of the main one, like in the display settings."""
    serial, monitors, logical, _properties = display_config("GetCurrentState")
    modes = {spec[0]: next(m for m in modes if m[6].get("is-current")) for spec, modes, _ in monitors}
    main, second = sorted(logical, key=lambda entry: not entry[4])
    layout, x = [], 0
    for _x, _y, scale, transform, primary, specs, _ in (second, main):
        mode = modes[specs[0][0]]
        layout.append((x, 0, scale, transform, primary, [(specs[0][0], mode[0], {})]))
        x += round(mode[1] / scale)
    temporary = 1
    display_config("ApplyMonitorsConfig", "(uua(iiduba(ssa{sv}))a{sv})", serial, temporary, layout, {})


def move_box(extra_screen=False):
    """Something that moves on the main or the extra screen for 15 seconds."""
    comparison = "!==" if extra_screen else "==="
    shell(
        f"""const {{St, GLib}} = imports.gi;
        const box = new St.Bin({{style: 'background: red', width: 200, height: 200}});
        Main.uiGroup.add_child(box);
        const end = Date.now() + 15000;
        GLib.timeout_add(0, 5, () => {{
            const {{monitors, primaryIndex}} = Main.layoutManager;  // the numbers may change
            const m = monitors.find(m => m.index {comparison} primaryIndex);
            if (!m) return true;
            box.set_position(m.x + (Date.now() / 3) % 1000, m.y + 100);
            if (Date.now() < end) return true;
            box.destroy();
            return false;
        }}); 0"""
    )


def state_is(state):
    return lambda: shell(f"{TOGGLE}._state") == state


def check():
    wait("GNOME Shell", lambda: shell("Main.layoutManager._startingUp") is False)
    version = run("gnome-shell", "--version").split()[-1]
    print("GNOME", version)
    service = open(OUT / "service.log", "w")
    subprocess.Popen(["tv-beam", "service"], stdout=service, stderr=service)
    shell("Main.overview.hide(); 0")

    wait("the extension is on right after installing", lambda: shell(f"{TOGGLE}?.title") == "TV Beam")
    assert shell(f"{TOGGLE}.subtitle") == "TV auswählen"

    shell("Main.panel.statusArea.quickSettings.menu.open(); 0")
    shell(f"{TOGGLE}.emit('clicked', 1)")  # no TV used yet, so this opens the menu
    run("tv-beam", "list")  # the fake TV answers on the network of the container
    names = f"{TOGGLE}._tvSection._getMenuItems().map(i => i.label.text)"
    wait("the TV is in the menu", lambda: shell(names) == ["Wohnzimmer"])
    screenshot("menu")

    shell(f"{TOGGLE}._tvSection._getMenuItems()[0].activate(null); 0")
    wait("live", state_is("live"))
    assert last_size() == (1728, 1080), last_size()
    move_box()
    run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=440:d=6", "-ar", "48000", "-ac", "2", "/tmp/tone.wav")
    player = subprocess.Popen(["pw-play", "/tmp/tone.wav"])
    time.sleep(2)
    print(f"moving picture: {rate():.0f} frames per second")
    player.wait(20)
    volume = subprocess.run(
        ["ffmpeg", "-hide_banner", "-f", "s16le", "-ar", "48000", "-ac", "2", "-i", TV / "sound.raw"]
        + ["-af", "volumedetect", "-f", "null", "-"],
        capture_output=True,
        text=True,
    ).stderr
    loudest = float(volume.split("max_volume: ")[1].split(" dB")[0])
    print(f"sound: {count('sound')} packets, {loudest} dB")
    assert count("sound") > 400 and loudest > -40

    shell("Main.panel.statusArea.quickSettings.menu.open(); 0")
    shell(f"{TOGGLE}.menu.open(); 0")
    screenshot("menu-live")
    shell(f"{TOGGLE}._quality.item.menu.open(); 0")
    shell(f"{TOGGLE}._quality.item.menu._getMenuItems()[0].activate(null); 0")
    wait("the new quality", lambda: last_size() == (1280, 800))
    wait("live again", state_is("live"))
    check_pause()
    (OUT / "video.h264").write_bytes((TV / "video.h264").read_bytes())
    shell("Main.panel.closeQuickSettings(); 0")
    shell(f"{TOGGLE}.emit('clicked', 1)")
    wait("stopped", state_is("idle"))

    # From the main to the extra screen while casting, with a second change during the pause
    run("tv-beam", "cast")
    run("tv-beam", "set", "screen", "extra")
    run("tv-beam", "set", "quality", "balanced")
    wait("live on the extra screen", lambda: "Live" in run("tv-beam", "status"))
    assert shell("Main.layoutManager.monitors.length") == 2
    assert last_size() == (1920, 1080), last_size()
    check_pause()
    move_box(extra_screen=True)
    time.sleep(1)
    before = rate()
    swap_monitors()
    time.sleep(2)
    print("monitors:", shell("Main.layoutManager.monitors.map(m => [m.index, m.x, m.width])"))
    after = rate()
    print(f"extra screen: {before:.0f} frames per second, {after:.0f} after moving it in the settings")
    # A still picture is repeated 10 times per second. GNOME 48 is slow on the test machines.
    assert min(before, after) > 15
    run("tv-beam", "stop")
    wait("the extra screen is gone", lambda: shell("Main.layoutManager.monitors.length") == 1)

    run("ffmpeg", "-v", "error", "-xerror", "-i", OUT / "video.h264", "-update", "1", "-y", OUT / "tv.png")
    print("OK, GNOME", version)


def main():
    subprocess.Popen([sys.executable, HERE / "fake_tv.py", "Wohnzimmer", TV])
    try:
        check()
    except BaseException:
        print(*(OUT / "service.log").open())
        print("\n".join((OUT / "gnome-shell.log").read_text().splitlines()[-30:]))
        raise


if __name__ == "__main__":
    main()
