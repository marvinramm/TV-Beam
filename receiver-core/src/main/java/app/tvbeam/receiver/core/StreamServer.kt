package app.tvbeam.receiver.core

import android.util.Log
import app.tvbeam.protocol.AudioConfig
import app.tvbeam.protocol.Packet
import app.tvbeam.protocol.Proto
import app.tvbeam.protocol.ReceiverHello
import app.tvbeam.protocol.VideoConfig
import app.tvbeam.protocol.Wire
import java.io.BufferedInputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import kotlin.concurrent.thread

/**
 * Accepts one phone at a time. A dead phone (no data for [Proto.READ_TIMEOUT_MS]) is dropped,
 * so the next connection gets through.
 */
class StreamServer(
    private val port: Int,
    private val hello: ReceiverHello,
    private val listener: Listener,
) {
    interface Listener {
        fun onServerError(message: String)
        fun onClientConnected(name: String)
        fun onVideoConfig(config: VideoConfig)
        fun onVideoFrame(packet: Packet)
        fun onAudioConfig(config: AudioConfig)
        fun onAudioData(packet: Packet)
        fun onClientDisconnected()
    }

    @Volatile private var running = false
    @Volatile private var serverSocket: ServerSocket? = null
    @Volatile private var client: Socket? = null

    fun start() {
        running = true
        thread(name = "tvbeam-server") {
            try {
                val ss = ServerSocket().apply {
                    reuseAddress = true
                    receiveBufferSize = 1 shl 20
                    bind(InetSocketAddress(port))
                }
                serverSocket = ss
                if (!running) ss.close()
                while (running) {
                    val socket = ss.accept()
                    client = socket
                    handle(socket)
                    client = null
                }
            } catch (e: IOException) {
                if (running) {
                    Log.e(TAG, "Server failed", e)
                    listener.onServerError(e.message ?: e.javaClass.simpleName)
                }
            }
        }
    }

    private fun handle(socket: Socket) {
        var connected = false
        try {
            socket.tcpNoDelay = true
            socket.soTimeout = Proto.READ_TIMEOUT_MS
            val input = DataInputStream(BufferedInputStream(socket.getInputStream(), 256 * 1024))
            val output = DataOutputStream(socket.getOutputStream())
            val sender = Wire.readSenderHello(input)
            Wire.writeReceiverHello(output, hello)
            connected = true
            listener.onClientConnected(sender.deviceName)
            while (running) {
                val packet = Wire.readPacket(input)
                when (packet.type) {
                    Proto.T_VIDEO_FRAME -> listener.onVideoFrame(packet)
                    Proto.T_AUDIO_DATA -> listener.onAudioData(packet)
                    Proto.T_VIDEO_CONFIG -> listener.onVideoConfig(VideoConfig.decode(packet.data, packet.length))
                    Proto.T_AUDIO_CONFIG -> listener.onAudioConfig(AudioConfig.decode(packet.data, packet.length))
                    else -> Unit // ping or unknown: ignore
                }
            }
        } catch (e: IOException) {
            Log.i(TAG, "Client gone: ${e.message}")
        } finally {
            runCatching { socket.close() }
            if (connected) listener.onClientDisconnected()
        }
    }

    fun stop() {
        running = false
        runCatching { serverSocket?.close() }
        runCatching { client?.close() }
    }

    private companion object {
        const val TAG = "StreamServer"
    }
}
