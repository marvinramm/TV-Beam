"""A stand-in for the TV app: answers searches, accepts casts and stores what arrives.

python3 fake_tv.py NAME DIRECTORY → DIRECTORY/video.h264, sound.raw (48 kHz stereo) and log.jsonl
"""

import json
import socket
import struct
import sys
import threading
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from tvbeam import protocol as p  # noqa: E402


class FakeTv:
    def __init__(self, name="Living room", size=(1920, 1080), decoder=(4096, 2176), host="127.0.0.1", port=0):
        self.hello = p.ReceiverHello(name, *size, *decoder)
        self.server = socket.create_server((host, port))
        self.port = self.server.getsockname()[1]
        self.sender = None
        self.on_packet = lambda packet: None
        self.on_connection = lambda sender: None
        self.on_end = lambda: None
        self.read = True  # False: a TV that does not keep up
        self._client = None
        threading.Thread(target=self._serve, daemon=True).start()

    def close(self):
        self.server.shutdown(socket.SHUT_RDWR)  # wakes up accept()
        self.server.close()
        self.disconnect()

    def disconnect(self):
        if self._client:
            try:
                self._client.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass

    def answer_searches(self, host="", port=p.DISCOVERY_PORT):
        """Returns the port."""
        udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        udp.bind((host, port))

        def loop():
            while True:
                data, address = udp.recvfrom(512)
                if p.is_discovery_query(data):
                    udp.sendto(p.discovery_answer(self.hello.name, self.port), address)

        threading.Thread(target=loop, daemon=True).start()
        return udp.getsockname()[1]

    def _serve(self):
        while True:
            try:
                client, _address = self.server.accept()
            except OSError:
                return
            self._client = client
            with client, client.makefile("rb") as stream:
                try:
                    self.sender = p.read_sender_hello(stream)
                    client.sendall(p.receiver_hello(self.hello))
                    self.on_connection(self.sender)
                    while True:
                        while not self.read:
                            time.sleep(0.05)
                        self.on_packet(p.read_packet(stream))
                except (EOFError, OSError):
                    self.on_end()


def main():
    name, directory = sys.argv[1], Path(sys.argv[2])
    directory.mkdir(parents=True, exist_ok=True)
    log = open(directory / "log.jsonl", "a", buffering=1)
    files = {}
    counts = {}
    last_report = [0.0]

    def write(event, **details):
        log.write(json.dumps({"time": time.time(), "event": event, **details}) + "\n")

    def connected(sender):
        for file in files.values():
            file.close()
        files.update(
            video=open(directory / "video.h264", "wb", buffering=0),
            sound=open(directory / "sound.raw", "wb", buffering=0),
        )
        counts.clear()
        write("connected", sender=sender)

    def packet(received):
        counts[received.type] = counts.get(received.type, 0) + 1
        if received.type == p.VIDEO_CONFIG:
            width, height = struct.unpack_from(">ii", received.data)
            write("video", width=width, height=height)
        elif received.type == p.AUDIO_CONFIG:
            rate, channels = struct.unpack(">ii", received.data)
            write("audio", rate=rate, channels=channels)
        elif received.type == p.VIDEO_FRAME:
            files["video"].write(received.data)
        elif received.type == p.AUDIO_DATA:
            files["sound"].write(received.data)
        if time.time() - last_report[0] > 1:
            last_report[0] = time.time()
            write("counts", frames=counts.get(p.VIDEO_FRAME, 0), sound=counts.get(p.AUDIO_DATA, 0))

    tv = FakeTv(name, host="", port=p.DEFAULT_PORT)
    tv.on_connection, tv.on_packet, tv.on_end = connected, packet, lambda: write("end")
    tv.answer_searches()
    write("ready")
    threading.Event().wait()


if __name__ == "__main__":
    main()
