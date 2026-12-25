"""Everything that needs no desktop. The desktop is tested in nix/test.nix."""

import io
import ipaddress
import json
import socket
import tempfile
import threading
import time
import unittest
from pathlib import Path

from tests.fake_tv import FakeTv
from tvbeam import protocol as p
from tvbeam.connection import MAX_QUEUED_VIDEO_BYTES, StreamConnection
from tvbeam import i18n
from tvbeam.capture import ENCODERS, processor_first, video_description
from tvbeam.discovery import EXPIRY_S, DeviceList, UdpSearch, query_targets
from tvbeam.mutter import parse_monitors, takes_every_frame
from tvbeam.quality import extra_screen, fit
from tvbeam.screencast import Stream
from tvbeam.settings import Settings, Tv
from tvbeam.sound import parse_output


def tv(width=1920, height=1080, max_width=4096, max_height=2176):
    return p.ReceiverHello("TV", width, height, max_width, max_height)


def wait_for(condition, seconds=5):
    end = time.monotonic() + seconds
    while not condition():
        if time.monotonic() > end:
            raise AssertionError("timeout")
        time.sleep(0.01)


class ProtocolTest(unittest.TestCase):
    def test_strings_are_javas_modified_utf8(self):
        self.assertEqual(p.encode_utf("ü"), b"\x00\x02\xc3\xbc")
        self.assertEqual(p.encode_utf("\0"), b"\x00\x02\xc0\x80")
        self.assertEqual(p.encode_utf("📺"), b"\x00\x06\xed\xa0\xbd\xed\xb3\xba")
        for text in ("Wohnzimmer TV ü", "a\0b", "TV 📺", ""):
            self.assertEqual(p.decode_utf(p.encode_utf(text)[2:]), text)
        with self.assertRaises(p.ProtocolError):
            p.decode_utf(b"\xff\xff")

    def test_query_bytes_are_stable(self):
        self.assertEqual(p.discovery_query().hex(), "545642310000000101")  # as in DiscoveryTest.kt

    def test_discovery_answer(self):
        answer = p.discovery_answer("Wohnzimmer TV ü", 47800)
        self.assertEqual(p.parse_discovery_answer(answer), ("Wohnzimmer TV ü", 47800))
        for garbage in (answer[:-1], p.discovery_query(), b"", b"hello world, not TV Beam"):
            self.assertIsNone(p.parse_discovery_answer(garbage))

    def test_hello(self):
        self.assertEqual(p.read_receiver_hello(io.BytesIO(p.receiver_hello(tv()))), tv())
        with self.assertRaises(p.ProtocolError):
            p.read_receiver_hello(io.BytesIO(b"HTTP/1.1 400 Bad Request"))
        newer = bytearray(p.receiver_hello(tv()))
        newer[7] = 2
        with self.assertRaisesRegex(p.ProtocolError, "version 2"):
            p.read_receiver_hello(io.BytesIO(newer))

    def test_packet(self):
        packet = p.Packet(p.VIDEO_FRAME, b"data", p.FLAG_KEYFRAME, 123456789012)
        raw = packet.header() + packet.data
        self.assertEqual(raw[:2], b"\x02\x01")
        self.assertEqual(p.read_packet(io.BytesIO(raw)), packet)

    def test_key_frame_carries_the_configuration(self):
        delimiter, sps, pps, slice_ = b"\x09\xf0", b"\x67\x64\x00\x28", b"\x68\xee\x3c", b"\x65\x88\x00\x01"
        unit = b"\0\0\0\1" + delimiter + b"\0\0\0\1" + sps + b"\0\0\1" + pps + b"\0\0\1" + slice_
        frame, csd = p.repack_access_unit(unit)
        self.assertEqual(csd, b"\0\0\0\1" + sps + b"\0\0\0\1" + pps)
        self.assertEqual(frame, csd + b"\0\0\0\1" + slice_)
        self.assertEqual(p.repack_access_unit(b"\0\0\0\1\x41\x9a"), (b"\0\0\0\1\x41\x9a", None))


class QualityTest(unittest.TestCase):
    def test_same_sizes_as_the_windows_app(self):
        hd, uhd = tv(), tv(3840, 2160)
        for screen, quality, receiver, expected in (  # from ProtocolTests.cs
            ((2560, 1440), "balanced", hd, (1920, 1080)),
            ((1920, 1080), "maximum", hd, (1920, 1080)),
            ((3840, 2160), "smooth", hd, (1280, 720)),
            ((1366, 768), "balanced", hd, (1920, 1080)),
            ((1366, 768), "smooth", hd, (1280, 720)),
            ((1920, 1200), "balanced", hd, (1728, 1080)),
            ((3440, 1440), "maximum", hd, (1920, 804)),
            ((1280, 1024), "balanced", hd, (1350, 1080)),
            ((1920, 1080), "maximum", uhd, (1920, 1080)),
            ((1366, 768), "balanced", uhd, (1366, 768)),
            ((3840, 2160), "maximum", uhd, (2560, 1440)),
            ((2560, 1440), "maximum", tv(max_width=1280, max_height=720), (1280, 720)),
        ):
            with self.subTest(screen=screen, quality=quality):
                self.assertEqual(fit(*screen, quality, receiver), expected)

    def test_extra_screen(self):
        self.assertEqual(extra_screen("balanced", tv()), (1920, 1080))
        self.assertEqual(extra_screen("balanced", tv(3840, 2160)), (1920, 1080))
        self.assertEqual(extra_screen("maximum", tv(3840, 2160)), (2560, 1440))
        self.assertEqual(extra_screen("smooth", tv()), (1280, 720))
        self.assertEqual(extra_screen("balanced", tv(0, 0)), (1920, 1080))


class ConnectionTest(unittest.TestCase):
    def setUp(self):
        self.tv = FakeTv()
        self.addCleanup(self.tv.close)
        self.received = []
        self.tv.on_packet = self.received.append
        self.closed = threading.Event()
        self.key_frame_requests = []
        self.connection = StreamConnection(
            "127.0.0.1", self.tv.port, self.closed.set, lambda: self.key_frame_requests.append(1)
        )
        self.addCleanup(self.connection.close)

    def test_stream(self):
        self.assertEqual(self.connection.connect("Laptop ü"), self.tv.hello)
        self.assertEqual(self.tv.sender, "Laptop ü")
        config = p.video_config(1280, 720, b"csd")
        frame = p.Packet(p.VIDEO_FRAME, b"frame", p.FLAG_KEYFRAME, 5)
        self.connection.send_config(config)
        self.connection.send_frame(frame)
        self.connection.send_audio(b"\1\2")
        wait_for(lambda: len(self.received) >= 3)
        self.assertEqual(self.received[:3], [config, frame, p.Packet(p.AUDIO_DATA, b"\1\2")])
        wait_for(lambda: self.received[-1].type == p.PING)  # nothing else to send
        self.assertFalse(self.closed.is_set())

    def test_tv_goes_away(self):
        self.connection.connect("Laptop")
        self.tv.disconnect()
        self.assertTrue(self.closed.wait(5))

    def test_close_is_silent(self):
        self.connection.connect("Laptop")
        self.connection.close()
        self.assertFalse(self.closed.wait(0.3))

    def test_nobody_listens(self):
        with socket.socket() as unused:
            unused.bind(("127.0.0.1", 0))
            connection = StreamConnection("127.0.0.1", unused.getsockname()[1], self.closed.set)
            with self.assertRaises(ConnectionRefusedError):
                connection.connect("Laptop")

    def test_closed_while_connecting(self):
        self.connection.close()
        with self.assertRaises(OSError):
            self.connection.connect("Laptop")

    def test_congestion_drops_the_backlog_and_waits_for_a_key_frame(self):
        self.tv.read = False
        self.connection.connect("Laptop")
        size = 100_000
        for number in range(200):  # far more than the socket buffers and the queue take
            self.connection.send_frame(p.Packet(p.VIDEO_FRAME, bytes(size), 0, number))
            self.connection.send_audio(b"old")
        self.assertEqual(len(self.key_frame_requests), 1)
        self.assertLessEqual(self.connection._video_bytes, MAX_QUEUED_VIDEO_BYTES + size)
        self.connection.send_frame(p.Packet(p.VIDEO_FRAME, b"key", p.FLAG_KEYFRAME, 1000))
        self.connection.send_frame(p.Packet(p.VIDEO_FRAME, b"next", 0, 1001))
        self.tv.read = True
        wait_for(lambda: any(q.pts_us == 1001 for q in self.received), 10)
        frames = [q for q in self.received if q.type == p.VIDEO_FRAME]
        self.assertEqual([q.pts_us for q in frames[-2:]], [1000, 1001])
        self.assertLess(len(frames), 200)


class DiscoveryTest(unittest.TestCase):
    def test_targets(self):
        broadcasts, neighbours = query_targets([ipaddress.IPv4Interface("192.168.1.10/24")])
        self.assertEqual(broadcasts, ["255.255.255.255", "192.168.1.255"])
        self.assertEqual(len(set(neighbours)), 253)
        self.assertFalse({"192.168.1.10", "192.168.1.255"} & set(neighbours))
        everywhere = (["255.255.255.255"], [])
        for skipped in ("8.8.8.8/24", "10.0.0.1/32", "10.0.0.1/8"):
            self.assertEqual(query_targets([ipaddress.IPv4Interface(skipped)]), everywhere)

    def test_finds_a_tv(self):
        fake = FakeTv("Wohnzimmer")
        self.addCleanup(fake.close)
        port = fake.answer_searches("127.0.0.1", 0)
        found = []
        search = UdpSearch(lambda *device: found.append(device), port, lambda: (["127.0.0.1"], []))
        self.addCleanup(search.stop)
        wait_for(lambda: found)
        self.assertEqual(found[0], ("Wohnzimmer", "127.0.0.1", fake.port))

    def test_list_forgets_silent_tvs(self):
        now = [100.0]
        devices = DeviceList(lambda: now[0])
        devices.add("b", "10.0.0.2", 1)
        devices.add("A", "10.0.0.3", 1)
        self.assertEqual([d[0] for d in devices.current()], ["A", "b"])
        now[0] += EXPIRY_S - 1
        devices.add("b", "10.0.0.2", 1)
        now[0] += 2
        self.assertEqual(devices.current(), [("b", "10.0.0.2", 1)])


class SettingsTest(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / "new" / "settings.json"

    def test_round_trip(self):
        settings = Settings(self.path)
        settings.last_tv = Tv("Küche", "10.0.0.2", 47800)
        settings.portal_tokens["screen"] = "token"
        self.assertTrue(settings.set("quality", "maximum"))
        self.assertFalse(settings.set("quality", "maximum"))
        with self.assertRaises(ValueError):
            settings.set("sound", "loud")
        again = Settings(self.path)
        self.assertEqual((again.quality, again.sound, again.last_tv), ("maximum", "tv", settings.last_tv))
        self.assertEqual(again.portal_tokens, {"screen": "token"})

    def test_broken_file(self):
        self.path.parent.mkdir()
        for content in ("{", "[]", json.dumps({"quality": "best"}), json.dumps({"last_tv": {"x": 1}})):
            self.path.write_text(content)
            with self.assertLogs("tvbeam.settings"):
                settings = Settings(self.path)
            self.assertEqual(settings.quality, "balanced")


class ScreenTest(unittest.TestCase):
    def test_monitors(self):
        def monitor(connector, width, height):
            other, current = ("m1", 640, 480, 60.0, 1.0, [], {}), ("m2", width, height, 60.0, 1.0, [], {"is-current": True})
            return ((connector, "vendor", "product", "serial"), [other, current], {"display-name": connector + "!"})

        monitors = [monitor("HDMI-1", 1920, 1080), monitor("eDP-1", 2880, 1800), monitor("DP-9", 800, 600)]
        logical = [
            (1920, 0, 1.0, 1, False, [("HDMI-1", "", "", "")], {}),  # rotated
            (0, 0, 1.5, 0, True, [("eDP-1", "", "", "")], {}),
        ]
        found = parse_monitors(monitors, logical, {"layout-mode": 1})
        self.assertEqual([m.connector for m in found], ["eDP-1", "HDMI-1"])  # DP-9 is off
        self.assertEqual((found[0].name, found[0].width, found[0].height), ("eDP-1!", 2880, 1800))
        self.assertEqual(found[0].area, (0, 0, 1920, 1200))
        self.assertEqual((found[1].width, found[1].height), (1080, 1920))
        self.assertEqual(found[1].area, (1920, 0, 1080, 1920))
        unscaled = parse_monitors(monitors, logical, {"layout-mode": 2})
        self.assertEqual(unscaled[0].area, (0, 0, 2880, 1800))

    def test_frame_rate_limit_by_gnome_version(self):
        without = [v for v in ("46.2", "47.5", "48.7", "49.1", "50.1", "51.2", "52.alpha", "") if takes_every_frame(v)]
        self.assertEqual(without, ["49.1", "51.2", "52.alpha"])

    def test_pipeline(self):
        gnome = video_description(Stream(7, 1920, 1080, "max-framerate=0/1"), ENCODERS[0], (1280, 720), 4_000_000)
        self.assertIn("pipewiresrc path=7 ", gnome)
        self.assertIn("video/x-raw(memory:DMABuf),max-framerate=0/1 !", gnome)
        portal = video_description(Stream(7, 1920, 1080, fd=5), ENCODERS[-1], (1280, 720), 4_000_000)
        self.assertIn("pipewiresrc fd=5 path=7 ", portal)
        self.assertIn("! video/x-raw !", portal)


class EncoderOrderTest(unittest.TestCase):
    def test_extra_screen_uses_the_processor_first(self):
        order = processor_first(ENCODERS)
        self.assertEqual([e.label for e in order], ["x264"] + [e.label for e in ENCODERS if e.label != "x264"])
        without = [e for e in ENCODERS if e.label != "x264"]
        self.assertEqual(processor_first(without), without)


class TextTest(unittest.TestCase):
    def test_every_text_in_every_language(self):
        for key, translations in i18n._TEXTS.items():
            self.assertEqual(list(translations), ["en", "de", "fr", "es", "it", "nl"], key)
            self.assertEqual({t.count("%s") for t in translations.values()}, {translations["en"].count("%s")}, key)

    def test_language(self):
        available = ("en", "de")
        self.assertEqual(i18n.choose_language(available, {"LANG": "de_DE.UTF-8"}), "de")
        self.assertEqual(i18n.choose_language(available, {"LANG": "de_DE.UTF-8", "LANGUAGE": "en_GB:de"}), "en")
        self.assertEqual(i18n.choose_language(available, {"LANG": "ja_JP.UTF-8"}), "en")
        self.assertEqual(i18n.choose_language(available, {}), "en")


class SoundTest(unittest.TestCase):
    def test_parse_output(self):
        line = "update: id:0 key:'default.configured.audio.sink' value:'{\"name\":\"alsa_output.pci\"}' type:'Spa:String:JSON'"
        self.assertEqual(parse_output("Found \"default\" metadata 39\n" + line), "alsa_output.pci")
        self.assertIsNone(parse_output("Found \"default\" metadata 39\n"))


if __name__ == "__main__":
    unittest.main()
