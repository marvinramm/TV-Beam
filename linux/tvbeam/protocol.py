"""Wire protocol shared with the Android and Windows apps (see protocol/ in the repository root).

Big-endian, strings in Java's "modified UTF-8" (DataOutputStream.writeUTF).
"""

import struct
from dataclasses import dataclass

MAGIC = 0x54564231  # "TVB1"
VERSION = 1
DEFAULT_PORT = 47800
DISCOVERY_PORT = 47801
SERVICE_TYPE = "_tvbeam._tcp"

VIDEO_CONFIG = 1
VIDEO_FRAME = 2
AUDIO_CONFIG = 3
AUDIO_DATA = 4
PING = 5

FLAG_KEYFRAME = 1
MAX_PAYLOAD = 8 * 1024 * 1024
KEEPALIVE_S = 1.0

_QUERY = 1
_ANSWER = 2


class ProtocolError(Exception):
    """The other side is not TV Beam or speaks another version."""


@dataclass(frozen=True)
class ReceiverHello:
    name: str
    display_width: int
    display_height: int
    max_decode_width: int
    max_decode_height: int


@dataclass(frozen=True)
class Packet:
    type: int
    data: bytes
    flags: int = 0
    pts_us: int = 0

    @property
    def is_key_frame(self):
        return bool(self.flags & FLAG_KEYFRAME)

    def header(self):
        return struct.pack(">BBqi", self.type, self.flags, self.pts_us, len(self.data))


# Strings: U+0000 is C0 80, characters above U+FFFF are two 3-byte surrogates.


def encode_utf(text):
    units = text.encode("utf-16-be", "surrogatepass")
    out = bytearray()
    for (unit,) in struct.iter_unpack(">H", units):
        out += b"\xc0\x80" if unit == 0 else chr(unit).encode("utf-8", "surrogatepass")
    if len(out) > 0xFFFF:
        raise ProtocolError("string too long")
    return struct.pack(">H", len(out)) + bytes(out)


def decode_utf(raw):
    try:
        text = raw.replace(b"\xc0\x80", b"\0").decode("utf-8", "surrogatepass")
    except UnicodeDecodeError as e:
        raise ProtocolError("malformed modified UTF-8") from e
    return text.encode("utf-16-be", "surrogatepass").decode("utf-16-be", "replace")


def read_exactly(stream, count):
    data = stream.read(count)
    if data is None or len(data) < count:
        raise EOFError("connection closed")
    return data


def _read_utf(stream):
    (length,) = struct.unpack(">H", read_exactly(stream, 2))
    return decode_utf(read_exactly(stream, length))


def _read_magic_and_version(stream):
    magic, version = struct.unpack(">ii", read_exactly(stream, 8))
    if magic != MAGIC:
        raise ProtocolError("not a TV Beam peer")
    if version != VERSION:
        raise ProtocolError(f"incompatible TV Beam version {version} (expected {VERSION})")


def sender_hello(name):
    return struct.pack(">ii", MAGIC, VERSION) + encode_utf(name[:100])


def read_sender_hello(stream):
    _read_magic_and_version(stream)
    return _read_utf(stream)


def receiver_hello(hello):
    return (
        struct.pack(">ii", MAGIC, VERSION)
        + encode_utf(hello.name[:100])
        + struct.pack(
            ">iiii",
            hello.display_width,
            hello.display_height,
            hello.max_decode_width,
            hello.max_decode_height,
        )
    )


def read_receiver_hello(stream):
    _read_magic_and_version(stream)
    name = _read_utf(stream)
    return ReceiverHello(name, *struct.unpack(">iiii", read_exactly(stream, 16)))


def read_packet(stream):
    kind, flags, pts, length = struct.unpack(">BBqi", read_exactly(stream, 14))
    if not 0 <= length <= MAX_PAYLOAD:
        raise ProtocolError(f"invalid packet length {length}")
    return Packet(kind, read_exactly(stream, length), flags, pts)


def video_config(width, height, csd):
    return Packet(VIDEO_CONFIG, struct.pack(">ii", width, height) + csd)


def audio_config(rate, channels):
    return Packet(AUDIO_CONFIG, struct.pack(">ii", rate, channels))


# UDP discovery


def discovery_query():
    return struct.pack(">iiB", MAGIC, VERSION, _QUERY)


def is_discovery_query(data):
    return len(data) >= 9 and struct.unpack_from(">i", data)[0] == MAGIC and data[8] == _QUERY


def discovery_answer(name, port):
    return struct.pack(">iiBi", MAGIC, VERSION, _ANSWER, port) + encode_utf(name[:200])


def parse_discovery_answer(data):
    """Returns (name, port) or None. Another version is listed anyway and reported on connecting."""
    try:
        magic, _version, kind, port, length = struct.unpack_from(">iiBiH", data)
        if magic != MAGIC or kind != _ANSWER or not 0 < port <= 0xFFFF or len(data) < 15 + length:
            return None
        return decode_utf(data[15 : 15 + length]), port
    except (struct.error, ProtocolError):
        return None


# H.264


def split_access_unit(data):
    """Splits an Annex-B access unit into NAL units without their start codes."""
    nals = []
    start = data.find(b"\0\0\1")
    while start >= 0:
        begin = start + 3
        start = data.find(b"\0\0\1", begin)
        nal = data[begin:] if start < 0 else data[begin:start]
        nals.append(nal.rstrip(b"\0"))  # the 4th start code byte and padding belong to no NAL unit
    return [n for n in nals if n]


def repack_access_unit(data):
    """Returns (frame, csd): the frame without delimiters, and SPS + PPS if it carries both."""
    frame = bytearray()
    sps = pps = None
    for nal in split_access_unit(data):
        kind = nal[0] & 0x1F
        if kind == 9:  # access unit delimiter
            continue
        if kind == 7:
            sps = nal
        elif kind == 8:
            pps = nal
        frame += b"\0\0\0\1" + nal
    csd = b"\0\0\0\1" + sps + b"\0\0\0\1" + pps if sps and pps else None
    return bytes(frame), csd
