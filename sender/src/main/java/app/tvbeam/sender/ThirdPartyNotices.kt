package app.tvbeam.sender

import android.app.AlertDialog
import android.content.Context

/** Shows the licenses of the libraries in the APK (assets/third_party_notices.txt). Works offline. */
fun showThirdPartyNotices(context: Context) {
    val text = context.assets.open("third_party_notices.txt").bufferedReader().use { it.readText() }
    AlertDialog.Builder(context)
        .setTitle(R.string.open_source_licenses)
        .setMessage(text)
        .setPositiveButton(android.R.string.ok, null)
        .show()
}
