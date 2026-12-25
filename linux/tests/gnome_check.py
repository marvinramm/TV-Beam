"""Casts from the quick settings menu of a running GNOME Shell. Started by gnome-session.sh."""

import json
import os
import subprocess
import sys
import time
from pathlib import Path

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


def screenshot(name):
    time.sleep(1.5)
    run(
        *("busctl", "--user", f"--address={BUS}", "call", "org.gnome.Shell.Screenshot"),
        *("/org/gnome/Shell/Screenshot", "org.gnome.Shell.Screenshot"),
        *("Screenshot", "bbs", "false", "false", str(OUT / f"{name}.png")),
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
    shell(
        """const {St, GLib} = imports.gi;
        const box = new St.Bin({style: 'background: red', width: 200, height: 200});
        Main.uiGroup.add_child(box);
        GLib.timeout_add(0, 5, () => { box.x = (box.x + 5) % 1000; return true; }); 0"""
    )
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
    (OUT / "video.h264").write_bytes((TV / "video.h264").read_bytes())
    shell("Main.panel.closeQuickSettings(); 0")
    shell(f"{TOGGLE}.emit('clicked', 1)")
    wait("stopped", state_is("idle"))

    run("tv-beam", "set", "quality", "balanced")
    run("tv-beam", "set", "screen", "extra")
    run("tv-beam", "cast")
    assert shell("Main.layoutManager.monitors.length") == 2
    assert last_size() == (1920, 1080), last_size()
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
