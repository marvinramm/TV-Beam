package app.tvbeam.protocol

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.net.URI
import java.net.URLDecoder
import java.net.URLEncoder

/**
 * UDP discovery, used next to mDNS because many routers, mesh systems and TVs filter multicast.
 * The phone sends a query to the broadcast address and to every address of its subnet; TVs answer
 * with their name and TCP port.
 *
 * Query:  magic (i32) | version (i32) | kind = 1 (u8)
 * Answer: magic (i32) | version (i32) | kind = 2 (u8) | port (i32) | name (modified UTF-8)
 */
object Discovery {
    const val PORT = 47801
    private const val QUERY = 1
    private const val ANSWER = 2

    data class Answer(val name: String, val port: Int, val version: Int)

    fun query(): ByteArray = build { writeByte(QUERY) }

    fun answer(name: String, port: Int): ByteArray = build {
        writeByte(ANSWER)
        writeInt(port)
        writeUTF(name.take(200))
    }

    fun isQuery(data: ByteArray, length: Int = data.size): Boolean =
        parse(data, length) { _, kind -> kind == QUERY } == true

    fun parseAnswer(data: ByteArray, length: Int = data.size): Answer? =
        parse(data, length) { version, kind ->
            if (kind != ANSWER) return@parse null
            val port = readInt()
            val name = readUTF()
            if (port !in 1..65535) null else Answer(name, port, version)
        }

    private inline fun build(body: DataOutputStream.() -> Unit): ByteArray {
        val bytes = ByteArrayOutputStream(64)
        DataOutputStream(bytes).apply {
            writeInt(Proto.MAGIC)
            writeInt(Proto.VERSION)
            body()
        }
        return bytes.toByteArray()
    }

    private inline fun <T> parse(data: ByteArray, length: Int, body: DataInputStream.(version: Int, kind: Int) -> T?): T? =
        try {
            DataInputStream(ByteArrayInputStream(data, 0, length)).run {
                if (readInt() != Proto.MAGIC) return null
                val version = readInt()
                body(version, readUnsignedByte())
            }
        } catch (_: IOException) {
            null
        }
}

/**
 * The link in the QR code on the TV: tvbeam://connect?host=192.168.1.42&port=47800&name=Living%20room
 * Phones open it from the in-app scanner or from the camera app.
 */
object ConnectLink {
    const val SCHEME = "tvbeam"
    const val HOST = "connect"

    data class Target(val name: String, val host: String, val port: Int)

    fun build(name: String, host: String, port: Int = Proto.DEFAULT_PORT): String =
        "$SCHEME://$HOST?host=${encode(host)}&port=$port&name=${encode(name)}"

    fun parse(link: String): Target? {
        val uri = runCatching { URI(link.trim()) }.getOrNull() ?: return null
        if (!uri.scheme.equals(SCHEME, ignoreCase = true) || !uri.host.equals(HOST, ignoreCase = true)) return null
        val params = (uri.rawQuery ?: return null).split('&').mapNotNull { part ->
            val key = part.substringBefore('=', "")
            if (key.isEmpty()) null else key to decode(part.substringAfter('='))
        }.toMap()
        val host = params["host"]?.trim()?.takeIf { isValidHost(it) } ?: return null
        val port = params["port"]?.toIntOrNull()?.takeIf { it in 1..65535 } ?: Proto.DEFAULT_PORT
        val name = params["name"]?.trim()?.takeIf { it.isNotEmpty() } ?: host
        return Target(name.take(100), host, port)
    }

    /** IPv4 address or a plain host name; nothing that could smuggle in a path or credentials. */
    private fun isValidHost(host: String) =
        host.length in 1..253 && host.all { it.isLetterOrDigit() || it == '.' || it == '-' || it == ':' }

    private fun encode(s: String) = URLEncoder.encode(s, Charsets.UTF_8).replace("+", "%20")

    private fun decode(s: String) = runCatching { URLDecoder.decode(s, Charsets.UTF_8) }.getOrDefault("")
}
