package app.tvbeam.sender

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import app.tvbeam.protocol.Discovery
import app.tvbeam.protocol.Proto
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.SocketException
import java.net.SocketTimeoutException
import kotlin.concurrent.thread

/**
 * Finds TVs running the TV Beam receiver in two ways at once:
 *  - mDNS / DNS-SD (the standard way, but many routers and mesh systems filter multicast), and
 *  - a UDP query sent to the broadcast address and to every address of the phone's subnet,
 *    which the TV answers directly.
 */
class TvDiscovery(context: Context) {

    private val nsd = context.getSystemService(NsdManager::class.java)
    private val main = Handler(Looper.getMainLooper())
    private val _devices = MutableStateFlow<List<CastTarget>>(emptyList())
    val devices: StateFlow<List<CastTarget>> = _devices.asStateFlow()

    // Main thread only.
    private val nsdDevices = mutableMapOf<String, CastTarget>()          // by service name
    private val udpDevices = mutableMapOf<String, Pair<CastTarget, Long>>() // by host, with last answer time
    private var listener: NsdManager.DiscoveryListener? = null
    private val pending = ArrayDeque<NsdServiceInfo>()
    private var resolving: NsdServiceInfo? = null

    @Volatile private var udpSocket: DatagramSocket? = null

    fun start() {
        startNsd()
        startUdp()
    }

    fun stop() {
        listener?.let { runCatching { nsd.stopServiceDiscovery(it) } }
        listener = null
        pending.clear()
        resolving = null
        udpSocket?.close()
        udpSocket = null
        nsdDevices.clear()
        udpDevices.clear()
        _devices.value = emptyList()
    }

    private fun publish() {
        val byHost = LinkedHashMap<String, CastTarget>()
        nsdDevices.values.forEach { byHost[it.host] = it }
        udpDevices.values.forEach { (target, _) -> byHost.putIfAbsent(target.host, target) }
        val list = byHost.values.sortedBy { it.name.lowercase() }
        if (list != _devices.value) _devices.value = list
    }

    // ---- mDNS ----

    private fun startNsd() {
        if (listener != null || nsd == null) return
        val l = object : NsdManager.DiscoveryListener {
            override fun onDiscoveryStarted(serviceType: String) = Unit
            override fun onDiscoveryStopped(serviceType: String) = Unit
            override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) {
                Log.w(TAG, "mDNS discovery failed: $errorCode")
                main.post { if (listener === this) listener = null }
            }
            override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) = Unit
            override fun onServiceFound(info: NsdServiceInfo) {
                main.post {
                    if (listener === this) {
                        pending.addLast(info)
                        resolveNext()
                    }
                }
            }
            override fun onServiceLost(info: NsdServiceInfo) {
                main.post {
                    if (nsdDevices.remove(info.serviceName) != null) publish()
                }
            }
        }
        listener = l
        runCatching { nsd.discoverServices(Proto.SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, l) }
            .onFailure { listener = null; Log.w(TAG, "discoverServices", it) }
    }

    // Older Android versions only allow one resolve at a time, so resolve sequentially. Some devices
    // never call back, so a resolve that takes too long is given up.
    @Suppress("DEPRECATION")
    private fun resolveNext() {
        if (resolving != null || listener == null) return
        val next = pending.removeFirstOrNull() ?: return
        resolving = next
        main.postDelayed({ if (resolving === next) { resolving = null; resolveNext() } }, RESOLVE_TIMEOUT_MS)
        runCatching {
            nsd.resolveService(next, object : NsdManager.ResolveListener {
                override fun onResolveFailed(info: NsdServiceInfo, errorCode: Int) {
                    main.post { if (resolving === next) { resolving = null; resolveNext() } }
                }

                override fun onServiceResolved(info: NsdServiceInfo) {
                    main.post {
                        if (resolving === next) resolving = null
                        val host = pickAddress(info)
                        if (host != null && listener != null) {
                            nsdDevices[info.serviceName] = CastTarget(info.serviceName, host, info.port)
                            publish()
                        }
                        resolveNext()
                    }
                }
            })
        }.onFailure { resolving = null }
    }

    @Suppress("DEPRECATION")
    private fun pickAddress(info: NsdServiceInfo): String? {
        val addresses: List<InetAddress> =
            if (Build.VERSION.SDK_INT >= 34) info.hostAddresses else listOfNotNull(info.host)
        return (addresses.firstOrNull { it is Inet4Address } ?: addresses.firstOrNull())?.hostAddress
    }

    // ---- UDP ----

    private fun startUdp() {
        if (udpSocket != null) return
        val socket = runCatching { DatagramSocket().apply { broadcast = true; soTimeout = 250 } }
            .onFailure { Log.w(TAG, "UDP discovery unavailable", it) }.getOrNull() ?: return
        udpSocket = socket
        thread(name = "tvbeam-udp-discovery", isDaemon = true) {
            val query = Discovery.query()
            val buffer = ByteArray(1024)
            var round = 0
            var nextQuery = 0L
            try {
                while (udpSocket === socket) {
                    val now = SystemClock.elapsedRealtime()
                    if (now >= nextQuery) {
                        sendQueries(socket, query)
                        round++
                        nextQuery = now + if (round < 4) 1_000 else 3_000
                        main.post { expireUdp(socket) }
                    }
                    val packet = DatagramPacket(buffer, buffer.size)
                    try {
                        socket.receive(packet)
                    } catch (_: SocketTimeoutException) {
                        continue
                    }
                    val answer = Discovery.parseAnswer(packet.data, packet.length) ?: continue
                    val host = packet.address?.hostAddress ?: continue
                    val target = CastTarget(answer.name.ifBlank { host }, host, answer.port)
                    main.post {
                        if (udpSocket === socket) {
                            udpDevices[host] = target to SystemClock.elapsedRealtime()
                            publish()
                        }
                    }
                }
            } catch (_: SocketException) {
                // closed by stop()
            }
        }
    }

    private fun expireUdp(socket: DatagramSocket) {
        if (udpSocket !== socket) return
        val limit = SystemClock.elapsedRealtime() - UDP_EXPIRY_MS
        if (udpDevices.values.removeAll { (_, seen) -> seen < limit }) publish()
    }

    private fun sendQueries(socket: DatagramSocket, query: ByteArray) {
        val targets = LinkedHashSet<InetAddress>()
        runCatching { targets += InetAddress.getByName("255.255.255.255") }
        for ((address, prefix, broadcast) in localNetworks()) {
            broadcast?.let { targets += it }
            // Unicast to every neighbour in the /24: gets through even where broadcasts are filtered.
            if (prefix in 16..30) {
                val base = address.address
                for (i in 1..254) {
                    if (i == (base[3].toInt() and 0xFF)) continue
                    targets += InetAddress.getByAddress(byteArrayOf(base[0], base[1], base[2], i.toByte()))
                }
            }
        }
        for (target in targets) {
            runCatching { socket.send(DatagramPacket(query, query.size, target, Discovery.PORT)) }
        }
    }

    private data class LocalNetwork(val address: Inet4Address, val prefix: Int, val broadcast: InetAddress?)

    /** Private IPv4 networks of Wi-Fi, Ethernet and hotspot interfaces (not mobile data or VPN). */
    private fun localNetworks(): List<LocalNetwork> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback && !it.isPointToPoint && SKIPPED_INTERFACES.none(it.name::startsWith) }
            .flatMap { nif ->
                nif.interfaceAddresses.mapNotNull { ia ->
                    val a = ia.address as? Inet4Address ?: return@mapNotNull null
                    if (!a.isSiteLocalAddress) return@mapNotNull null
                    LocalNetwork(a, ia.networkPrefixLength.toInt(), ia.broadcast)
                }
            }
    }.getOrDefault(emptyList())

    private companion object {
        const val TAG = "TvDiscovery"
        const val RESOLVE_TIMEOUT_MS = 5_000L
        const val UDP_EXPIRY_MS = 10_000L
        val SKIPPED_INTERFACES = listOf("rmnet", "ccmni", "tun", "ppp", "clat", "v4-", "dummy", "ipsec")
    }
}
