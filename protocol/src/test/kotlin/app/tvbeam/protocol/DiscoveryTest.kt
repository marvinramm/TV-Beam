package app.tvbeam.protocol

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DiscoveryTest {
    @Test
    fun answerRoundTrip() {
        val bytes = Discovery.answer("Wohnzimmer TV ü", 47800)
        assertEquals(Discovery.Answer("Wohnzimmer TV ü", 47800, Proto.VERSION), Discovery.parseAnswer(bytes))
        assertFalse(Discovery.isQuery(bytes))
    }

    @Test
    fun queryIsRecognised() {
        assertTrue(Discovery.isQuery(Discovery.query()))
        assertNull(Discovery.parseAnswer(Discovery.query()))
    }

    @Test
    fun ignoresGarbage() {
        assertFalse(Discovery.isQuery(byteArrayOf(1, 2, 3)))
        assertNull(Discovery.parseAnswer("hello world, not TV Beam".toByteArray()))
        val truncated = Discovery.answer("TV", 47800).let { it.copyOf(it.size - 1) }
        assertNull(Discovery.parseAnswer(truncated))
    }

    @Test
    fun queryBytesAreStable() {
        // The Windows app sends exactly these bytes.
        assertEquals("545642310000000101", Discovery.query().joinToString("") { "%02x".format(it) })
    }

    @Test
    fun connectLinkRoundTrip() {
        val link = ConnectLink.build("Wohnzimmer & Küche", "192.168.1.42", 47800)
        assertEquals("tvbeam://connect?host=192.168.1.42&port=47800&name=Wohnzimmer%20%26%20K%C3%BCche", link)
        assertEquals(ConnectLink.Target("Wohnzimmer & Küche", "192.168.1.42", 47800), ConnectLink.parse(link))
    }

    @Test
    fun connectLinkDefaultsAndRejects() {
        assertEquals(ConnectLink.Target("10.0.0.5", "10.0.0.5", Proto.DEFAULT_PORT), ConnectLink.parse("TVBEAM://connect?host=10.0.0.5"))
        assertNull(ConnectLink.parse("https://example.com/?host=10.0.0.5"))
        assertNull(ConnectLink.parse("tvbeam://connect?port=1"))
        assertNull(ConnectLink.parse("tvbeam://connect?host=evil.com/x@y"))
        assertNull(ConnectLink.parse("not a link"))
    }
}
