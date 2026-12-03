package app.tvbeam.receiver.core

import android.util.Log
import app.tvbeam.protocol.Discovery
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import java.net.SocketException
import kotlin.concurrent.thread

/** Answers UDP discovery queries from phones and PCs (works where mDNS/multicast is blocked). */
class DiscoveryResponder(private val name: String, private val tcpPort: Int) {

    @Volatile private var socket: DatagramSocket? = null

    fun start() {
        val s = runCatching {
            DatagramSocket(null).apply {
                reuseAddress = true
                broadcast = true
                bind(InetSocketAddress(Discovery.PORT))
            }
        }.onFailure { Log.w(TAG, "UDP discovery unavailable", it) }.getOrNull() ?: return
        socket = s
        val answer = Discovery.answer(name, tcpPort)
        thread(name = "tvbeam-discovery", isDaemon = true) {
            val buffer = ByteArray(512)
            try {
                while (true) {
                    val packet = DatagramPacket(buffer, buffer.size)
                    s.receive(packet)
                    if (Discovery.isQuery(packet.data, packet.length)) {
                        runCatching { s.send(DatagramPacket(answer, answer.size, packet.socketAddress)) }
                    }
                }
            } catch (_: SocketException) {
                // closed by stop()
            }
        }
    }

    fun stop() {
        socket?.close()
        socket = null
    }

    private companion object {
        const val TAG = "TvBeamDiscovery"
    }
}
