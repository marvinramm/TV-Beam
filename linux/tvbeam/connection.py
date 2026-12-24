"""TCP link to the TV."""

import logging
import socket
import threading
import time
from collections import deque

from . import protocol as p

log = logging.getLogger(__name__)

CONNECT_TIMEOUT_S = 4
HANDSHAKE_TIMEOUT_S = 10
MAX_QUEUED_VIDEO_BYTES = 1_500_000
MAX_QUEUED_AUDIO_PACKETS = 50  # about 0.5 s
_PING = p.Packet(p.PING, b"")


class StreamConnection:
    """Queues packets and writes them from its own thread.

    When the Wi-Fi can't keep up, the backlog is thrown away and the encoder is asked for a fresh
    key frame, so the latency stays low instead of growing.
    """

    def __init__(self, host, port, on_closed, on_key_frame_needed=lambda: None):
        self._address = (host, port)
        self._on_closed = on_closed
        self._on_key_frame_needed = on_key_frame_needed
        self._queue = deque()
        self._ready = threading.Condition()
        self._video_bytes = 0
        self._audio_packets = 0
        self._wait_for_key_frame = False
        self._closed = False
        self._socket = None
        self.frames_sent = 0
        self.frames_dropped = 0

    def connect(self, sender_name):
        """Blocking: opens the socket and exchanges the hellos. Raises OSError or ProtocolError."""
        sock = socket.create_connection(self._address, CONNECT_TIMEOUT_S)
        try:
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, 512 * 1024)
            sock.settimeout(HANDSHAKE_TIMEOUT_S)
            sock.sendall(p.sender_hello(sender_name))
            with sock.makefile("rb") as stream:
                hello = p.read_receiver_hello(stream)
            sock.settimeout(None)
        except EOFError as e:
            sock.close()
            raise ConnectionError("the TV closed the connection") from e
        except BaseException:
            sock.close()
            raise
        with self._ready:
            self._socket = sock
            if self._closed:  # stopped while connecting
                sock.close()
                raise ConnectionAbortedError("stopped")
        for name, target in (("tvbeam-writer", self._write_loop), ("tvbeam-watch", self._watch_loop)):
            threading.Thread(target=target, name=name, daemon=True).start()
        return hello

    def send_config(self, packet):
        with self._ready:
            self._add(packet)

    def send_audio(self, data):
        with self._ready:
            if self._closed or self._audio_packets > MAX_QUEUED_AUDIO_PACKETS:
                return
            self._audio_packets += 1
            self._add(p.Packet(p.AUDIO_DATA, data))

    def send_frame(self, packet):
        with self._ready:
            if self._closed:
                return
            if self._wait_for_key_frame:
                if not packet.is_key_frame:
                    self.frames_dropped += 1
                    return
                self._wait_for_key_frame = False
            if self._video_bytes > MAX_QUEUED_VIDEO_BYTES:
                self._drop_backlog()
                if not packet.is_key_frame:
                    self.frames_dropped += 1
                    self._wait_for_key_frame = True
            if not self._wait_for_key_frame:
                self._video_bytes += len(packet.data)
                self._add(packet)
                return
        self._on_key_frame_needed()

    def close(self):
        """Closes without calling on_closed."""
        self._shut_down()

    def _add(self, packet):
        if not self._closed:
            self._queue.append(packet)
            self._ready.notify()

    def _drop_backlog(self):
        # Old sound goes too, so fresh sound arrives together with the new picture.
        kept = [q for q in self._queue if q.type not in (p.VIDEO_FRAME, p.AUDIO_DATA)]
        self.frames_dropped += sum(q.type == p.VIDEO_FRAME for q in self._queue)
        self._queue = deque(kept)
        self._video_bytes = self._audio_packets = 0

    def _write_loop(self):
        try:
            while True:
                with self._ready:
                    if not self._queue and not self._closed:
                        self._ready.wait(p.KEEPALIVE_S)
                    if self._closed:
                        return
                    packet = self._queue.popleft() if self._queue else _PING
                    if packet.type == p.VIDEO_FRAME:
                        self._video_bytes -= len(packet.data)
                        self.frames_sent += 1
                    elif packet.type == p.AUDIO_DATA:
                        self._audio_packets -= 1
                self._socket.sendall(packet.header() + packet.data)
        except OSError as e:
            self._fail(e)

    def _watch_loop(self):
        # The TV sends nothing after its hello, so a read only returns when it goes away.
        try:
            while self._socket.recv(64):
                pass
            self._fail(ConnectionError("the TV closed the connection"))
        except OSError as e:
            self._fail(e)

    def _fail(self, error):
        if self._shut_down():
            log.info("connection lost: %s", error)
            self._on_closed()

    def _shut_down(self):
        with self._ready:
            if self._closed:
                return False
            self._closed = True
            self._queue.clear()
            self._ready.notify_all()
            sock = self._socket
        if sock:
            try:
                sock.shutdown(socket.SHUT_RDWR)  # wakes up both threads
            except OSError:
                pass
            sock.close()
        return True


def now_us():
    return time.monotonic_ns() // 1000
