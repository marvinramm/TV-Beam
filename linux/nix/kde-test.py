import json
import shlex
import time


def user(command):
    environment = (
        "export XDG_RUNTIME_DIR=/run/user/1000 DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/1000/bus; "
    )
    return f"su - alice -c {shlex.quote(environment + command)}"


def service(name):
    reply = pc.succeed(
        user(f"busctl --user --json=short get-property app.tvbeam.TvBeam /app/tvbeam/TvBeam app.tvbeam.TvBeam1 {name}")
    )
    return json.loads(reply)["data"]


def wait_state(expected, seconds=60):
    retry(lambda _: service("State") == expected, seconds)


def tv_events():
    return [json.loads(line) for line in tv.succeed("cat /tmp/tv/log.jsonl").splitlines()]


def frames():
    return [e["frames"] for e in tv_events() if e["event"] == "counts"][-1]


def last_size():
    event = [e for e in tv_events() if e["event"] == "video"][-1]
    return event["width"], event["height"]


def tray_item():
    """Bus name of the icon in the panel."""
    items = pc.succeed(user(
        "busctl --user --json=short get-property org.kde.StatusNotifierWatcher /StatusNotifierWatcher"
        " org.kde.StatusNotifierWatcher RegisteredStatusNotifierItems"
    ))
    for item in json.loads(items)["data"]:
        name = item.split("/")[0]
        status, title = pc.execute(user(
            f"busctl --user --json=short get-property {name} /StatusNotifierItem org.kde.StatusNotifierItem Id"
        ))
        if status == 0 and "tv-beam" in title:
            return name
    return None


def tray_menu():
    """{label: number}"""
    layout = json.loads(pc.succeed(user(
        f"busctl --user --json=short call {tray_item()} /Menu com.canonical.dbusmenu GetLayout iias 0 -- -1 0"
    )))["data"][1]
    entries = [child["data"] for child in layout[2]]
    return {entry[1].get("label", {}).get("data"): entry[0] for entry in entries}


def tray_click(label):
    pc.succeed(user(
        f"busctl --user call {tray_item()} /Menu com.canonical.dbusmenu Event isvu {tray_menu()[label]} clicked i 0 0"
    ))


start_all()
tv.wait_for_unit("fake-tv.service")
tv.wait_for_open_port(47800)
pc.wait_for_unit("graphical.target")
pc.wait_until_succeeds(user("busctl --user status org.kde.plasmashell"))
pc.sleep(20)

with subtest("The window opens and finds the TV"):
    pc.succeed(user("systemd-run --user --unit=tv-beam-window tv-beam window"))
    retry(lambda _: service("Tvs") != [], 60)
    retry(lambda _: tray_item(), 60)
    pc.sleep(6)
    pc.screenshot("kde-window")

def click(x, y):
    """Clicks at a position of the 1280 × 800 screen."""

    def send(*events):
        pc.qmp_client.send("input-send-event", {"events": list(events)})

    def move(axis, value, size):
        return {"type": "abs", "data": {"axis": axis, "value": round(value * 32767 / size)}}

    send(move("x", x, 1280), move("y", y, 800))
    pc.sleep(1)
    for down in (True, False):
        send({"type": "btn", "data": {"down": down, "button": "left"}})
        time.sleep(0.2)


with subtest("Plasma asks which screen to share"):
    pc.succeed(user("systemd-run --user --unit=tv-beam-cast tv-beam cast 'Living room'"))
    pc.sleep(10)
    assert service("State") == "connecting"
    pc.screenshot("kde-dialog")
    click(640, 230)
    wait_state("live")
    assert last_size() == (1728, 1080), last_size()
    retry(lambda _: frames() > 20, 30)
    pc.sleep(4)
    pc.screenshot("kde-live")

with subtest("Sound goes to the TV only"):
    assert "tv_beam" in pc.succeed(user("pw-metadata 0 default.audio.sink"))
    pc.succeed(user("ffmpeg -v error -f lavfi -i sine=440:d=5 -ar 48000 -ac 2 /tmp/tone.wav && pw-play /tmp/tone.wav"))
    tv.wait_until_succeeds("test $(stat -c %s /tmp/tv/sound.raw) -gt 800000")
    volume = tv.succeed("ffmpeg -hide_banner -f s16le -ar 48000 -ac 2 -i /tmp/tv/sound.raw -af volumedetect -f null - 2>&1 | grep max_volume")
    assert "-91" not in volume, volume
    print(volume)

with subtest("The TV gets a picture it can decode"):
    tv.succeed("cp /tmp/tv/video.h264 /tmp/tv/copy.h264")  # the original keeps growing
    tv.succeed("ffmpeg -v error -xerror -i /tmp/tv/copy.h264 -update 1 -y /tmp/tv/last.png")
    tv.copy_from_machine("/tmp/tv/last.png")

with subtest("The tray icon starts and stops, without another question"):
    assert "Stop streaming" in tray_menu(), tray_menu()
    print(pc.succeed(user(f"busctl --user introspect {tray_item()} /StatusNotifierItem")))
    click(1130, 769)  # the arrow next to the clock
    pc.sleep(8)
    pc.screenshot("kde-tray")
    pc.send_key("esc")
    tray_click("Stop streaming")
    wait_state("idle")
    assert "tv_beam" not in pc.succeed(user("pw-metadata 0 default.audio.sink"))
    tray_click("Cast to Living room")
    wait_state("live", 20)

with subtest("The TV becomes an extra screen"):
    pc.succeed(user("tv-beam set screen extra"))
    pc.sleep(8)
    pc.screenshot("kde-dialog-extra")
    if service("State") != "live":
        for _ in range(4):
            pc.send_key("tab")
            pc.sleep(1)
            pc.send_key("spc")
            pc.sleep(3)
            if service("State") == "live":
                break
    pc.screenshot("kde-extra")
    wait_state("live", 20)
    assert last_size() == (1920, 1080), last_size()

with subtest("The icon is visible on a dark panel"):
    pc.succeed(user("QT_QPA_PLATFORM=offscreen plasma-apply-lookandfeel -a org.kde.breezedark.desktop"))
    pc.sleep(8)
    pc.screenshot("kde-dark")

with subtest("Quit in the tray menu ends everything"):
    tray_click("Quit")
    wait_state("idle")
    pc.wait_until_fails(user("systemctl --user is-active tv-beam-window"))
    pc.wait_until_fails("pgrep pw-record", timeout=10)

print(pc.succeed("journalctl --no-pager -b _UID=1000 | grep -iE 'tvbeam|tv-beam' | tail -n 60"))
