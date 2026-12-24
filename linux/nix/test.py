import json
import shlex

TOGGLE = "Main.panel.statusArea.quickSettings._indicators.get_children().flatMap(i => i.quickSettingsItems ?? []).find(i => i.title === 'TV Beam')"


def user(command):
    return f"su - alice -c {shlex.quote('export XDG_RUNTIME_DIR=/run/user/1000 DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/1000/bus; ' + command)}"


def shell(script):
    """Runs JavaScript in GNOME Shell and returns the result."""
    reply = json.loads(pc.succeed(user(f"shell-eval {shlex.quote(script)}")))["data"]
    assert reply[0], f"{script}: {reply[1]}"
    return json.loads(reply[1]) if reply[1] else None


def wait_shell(script, expected):
    def check(_last):
        return shell(script) == expected

    retry(check, 60)


def tv_events():
    return [json.loads(line) for line in tv.succeed("cat /tmp/tv/log.jsonl").splitlines()]


def wait_frames(count):
    """Waits until the TV received that many frames in the current cast."""

    def check(_last):
        events = tv_events()
        start = max((i for i, e in enumerate(events) if e["event"] == "connected"), default=len(events))
        return any(e["event"] == "counts" and e["frames"] >= count for e in events[start:])

    retry(check, 60)


def last_size():
    event = [e for e in tv_events() if e["event"] == "video"][-1]
    return event["width"], event["height"]


def default_output():
    return pc.succeed(user("pw-metadata 0 default.audio.sink"))


start_all()
tv.wait_for_unit("fake-tv.service")
tv.wait_for_open_port(47800)
pc.wait_for_unit("graphical.target")
pc.wait_for_file("/run/user/1000/wayland-0")
pc.wait_until_succeeds(user("shell-eval 'Main.layoutManager._startingUp'") + " | grep false")
shell("Main.overview.hide()")

with subtest("The module switches the extension on"):
    wait_shell(f"{TOGGLE}?.title", "TV Beam")
    wait_shell(f"{TOGGLE}.subtitle", "TV auswählen")

with subtest("The menu finds the TV through the closed firewall"):
    shell("Main.panel.statusArea.quickSettings.menu.open()")
    pc.sleep(2)
    pc.screenshot("quick-settings")
    shell(f"{TOGGLE}.emit('clicked', 1)")  # no TV used yet, so this opens the menu
    wait_shell(f"{TOGGLE}._tvSection._getMenuItems().map(i => i.label.text)", ["Wohnzimmer"])
    pc.sleep(2)
    pc.screenshot("menu")

with subtest("Choosing the TV starts casting"):
    before = default_output()
    shell(f"{TOGGLE}._tvSection._getMenuItems()[0].activate(null)")
    wait_shell(f"{TOGGLE}.subtitle", "Wohnzimmer")
    wait_shell(f"{TOGGLE}._state", "live")
    assert shell(f"{TOGGLE}.checked")
    assert last_size() == (1728, 1080), last_size()
    wait_frames(20)
    manager = "org.gnome.SessionManager /org/gnome/SessionManager org.gnome.SessionManager"
    pc.succeed(user(f"busctl --user call {manager} IsInhibited u 8 | grep true"))  # the screen stays on

with subtest("Sound goes to the TV only"):
    retry(lambda _: "tv_beam" in default_output(), 30)
    pc.succeed(user("ffmpeg -v error -f lavfi -i sine=440:d=5 -ar 48000 -ac 2 /tmp/tone.wav && pw-play /tmp/tone.wav"))
    tv.wait_until_succeeds("test $(stat -c %s /tmp/tv/sound.raw) -gt 800000")
    volume = tv.succeed("ffmpeg -hide_banner -f s16le -ar 48000 -ac 2 -i /tmp/tv/sound.raw -af volumedetect -f null - 2>&1 | grep max_volume")
    assert "-91" not in volume, volume
    print(volume)

with subtest("The TV gets a picture it can decode"):
    pc.sleep(3)
    pc.screenshot("desktop")
    tv.succeed("cp /tmp/tv/video.h264 /tmp/tv/copy.h264")  # the original keeps growing
    tv.succeed("ffmpeg -v error -xerror -i /tmp/tv/copy.h264 -update 1 -y /tmp/tv/last.png")
    tv.copy_from_machine("/tmp/tv/last.png")
    tv.copy_from_machine("/tmp/tv/video.h264")
    tv.copy_from_machine("/tmp/tv/sound.raw")

with subtest("A setting changes the running cast"):
    shell("Main.panel.statusArea.quickSettings.menu.open()")
    shell(f"{TOGGLE}.menu.open()")
    pc.sleep(2)
    pc.screenshot("menu-live")
    shell(f"{TOGGLE}._quality.item.menu.open()")
    pc.sleep(1)
    pc.screenshot("menu-quality")
    shell(f"{TOGGLE}._quality.item.menu._getMenuItems()[0].activate(null)")
    retry(lambda _: last_size() == (1280, 800), 30)
    wait_shell(f"{TOGGLE}._state", "live")
    shell("Main.panel.closeQuickSettings()")

with subtest("Stopping puts the sound back"):
    shell(f"{TOGGLE}.emit('clicked', 1)")
    wait_shell(f"{TOGGLE}._state", "idle")
    retry(lambda _: default_output() == before, 30)
    tv.wait_until_succeeds("tail -n 1 /tmp/tv/log.jsonl | grep -q end")

with subtest("The TV becomes an extra screen"):
    monitors = "Main.layoutManager.monitors.length"
    assert shell(monitors) == 1
    pc.succeed(user("tv-beam set quality balanced && tv-beam set screen extra && tv-beam cast"))
    assert shell(monitors) == 2
    assert last_size() == (1920, 1080), last_size()
    wait_frames(20)
    pc.succeed(user("tv-beam stop"))
    wait_shell(monitors, 1)
    pc.succeed(user("tv-beam set screen ''"))

with subtest("Sound on both, moving picture at full speed"):
    pc.succeed(user("tv-beam set sound both && tv-beam cast 192.168.1.2"))
    assert "tv_beam" not in default_output()
    pc.succeed(user("pw-play /tmp/tone.wav"))
    tv.wait_until_succeeds("test $(stat -c %s /tmp/tv/sound.raw) -gt 800000")
    # By hand, because GNOME turns animations off without a graphics card.
    shell("""const {St, GLib} = imports.gi;
        const box = new St.Bin({style: 'background: red', width: 200, height: 200});
        Main.uiGroup.add_child(box);
        global.tvBeamTest = GLib.timeout_add(0, 10, () => { box.x = (box.x + 5) % 1000; return true; }); 0""")
    frames = lambda: [e["frames"] for e in tv_events() if e["event"] == "counts"][-1]

    def frame_rate():
        first = frames()
        pc.sleep(4)
        return (frames() - first) / 4

    rate = frame_rate()
    print(f"moving picture: about {rate} frames per second")
    assert rate > 20, rate  # a still picture has 10
    shell("imports.gi.GLib.source_remove(global.tvBeamTest); 0")
    pc.sleep(2)
    rate = frame_rate()
    print(f"still picture: about {rate} frames per second")
    assert 5 < rate < 20, rate
    pc.succeed(user("tv-beam stop && tv-beam set sound tv"))

with subtest("After a crash the old sound output comes back"):
    pc.succeed(user("tv-beam cast Wohnzimmer"))
    retry(lambda _: "tv_beam" in default_output(), 30)
    pc.succeed("pkill -9 -f 'tvbeam service'")
    wait_shell(f"{TOGGLE}._state", "idle")
    pc.succeed(user("tv-beam status"))
    retry(lambda _: default_output() == before, 30)
    pc.wait_until_fails("pgrep pw-record", timeout=10)

with subtest("Locking the screen ends the cast"):
    pc.succeed(user("tv-beam cast"))
    pc.succeed("loginctl lock-sessions")
    pc.wait_until_succeeds(user("tv-beam status") + " | grep 'Not casting'")
    pc.succeed("loginctl unlock-sessions")

with subtest("Errors are reported"):
    wait_shell(f"{TOGGLE}?.title", "TV Beam")
    tv.succeed("systemctl stop fake-tv")
    message = pc.fail(user("tv-beam cast 192.168.1.2 2>&1"))
    assert "is not answering" in message, message
    wait_shell(f"{TOGGLE}._state", "error")
    pc.sleep(1)
    pc.screenshot("error")

print(pc.succeed("journalctl --no-pager -b _UID=1000 | grep -i 'tvbeam\\|tv.beam\\|extension' | tail -n 80"))
