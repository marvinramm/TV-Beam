"""Finds TVs with a UDP query to the broadcast address and to every address of the local /24 networks.

The answers to the direct queries get through a closed firewall, because it knows the connection.
mDNS runs next to it through Avahi, see service.py.
"""

import fcntl
import ipaddress
import random
import socket
import struct
import threading
import time

from . import protocol as p

EXPIRY_S = 12
_SIOCGIFFLAGS, _SIOCGIFADDR, _SIOCGIFNETMASK = 0x8913, 0x8915, 0x891B
_IFF_UP, _IFF_LOOPBACK, _IFF_POINTOPOINT = 0x1, 0x8, 0x10


def local_networks():
    """IPv4 networks of the active interfaces, without loopback and VPN tunnels."""
    networks = []
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:

        def query(request, name):
            return fcntl.ioctl(sock, request, struct.pack("256s", name.encode()[:15]))

        for _index, name in socket.if_nameindex():
            try:
                (flags,) = struct.unpack_from("H", query(_SIOCGIFFLAGS, name), 16)
                if not flags & _IFF_UP or flags & (_IFF_LOOPBACK | _IFF_POINTOPOINT):
                    continue
                address = socket.inet_ntoa(query(_SIOCGIFADDR, name)[20:24])
                mask = socket.inet_ntoa(query(_SIOCGIFNETMASK, name)[20:24])
            except OSError:
                continue  # no IPv4 address
            networks.append(ipaddress.IPv4Interface(f"{address}/{mask}"))
    return networks


def query_targets(interfaces):
    """Returns the broadcast addresses, and the neighbours in random order."""
    broadcasts, others = ["255.255.255.255"], set()
    for interface in interfaces:
        if not interface.ip.is_private or not 16 <= interface.network.prefixlen <= 30:
            continue
        broadcasts.append(str(interface.network.broadcast_address))
        neighbours = ipaddress.ip_network(f"{interface.ip}/24", strict=False)
        others.update(str(ip) for ip in neighbours.hosts() if ip != interface.ip)
    others.difference_update(broadcasts)
    return broadcasts, random.sample(sorted(others), len(others))


class UdpSearch:
    """Searches until stop() is called. on_found(name, host, port) comes from another thread."""

    def __init__(self, on_found, port=p.DISCOVERY_PORT, targets=None):
        self._on_found = on_found
        self._port = port
        self._targets = targets or (lambda: query_targets(local_networks()))
        self._stop = threading.Event()
        self._socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self._socket.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
        self._socket.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, 1024 * 1024)
        self._socket.settimeout(0.5)
        self._socket.bind(("", 0))
        for target in (self._query_loop, self._answer_loop):
            threading.Thread(target=target, name="tvbeam-search", daemon=True).start()

    def stop(self):
        self._stop.set()

    def _query_loop(self):
        query = p.discovery_query()
        rounds = 0
        while not self._stop.is_set():
            broadcasts, neighbours = self._targets()
            if 0 < rounds < 4:
                # Queries to unused addresses stay in the send buffer for about 3 seconds. Sending
                # them every second would fill it up and hold back the broadcast.
                neighbours = []
            for target in broadcasts + neighbours:
                try:
                    self._socket.sendto(query, socket.MSG_DONTWAIT, (target, self._port))
                except OSError:
                    pass  # buffer full, no route, network just changed, socket closed
            rounds += 1
            self._stop.wait(1 if rounds < 4 else 4)

    def _answer_loop(self):
        with self._socket:
            while not self._stop.is_set():
                try:
                    data, (host, _port) = self._socket.recvfrom(512)
                except OSError:
                    continue  # timeout or an ICMP error from a device without TV Beam
                answer = p.parse_discovery_answer(data)
                if answer:
                    self._on_found(answer[0].strip() or host, host, answer[1])


class DeviceList:
    """TVs by address, forgets those that stopped answering."""

    def __init__(self, clock=time.monotonic):
        self._clock = clock
        self._seen = {}

    def add(self, name, host, port):
        self._seen[host] = (name, port, self._clock())

    def current(self):
        """Sorted list of (name, host, port)."""
        limit = self._clock() - EXPIRY_S
        self._seen = {h: v for h, v in self._seen.items() if v[2] >= limit}
        return sorted(
            ((name, host, port) for host, (name, port, _) in self._seen.items()),
            key=lambda d: (d[0].casefold(), d[1]),
        )
