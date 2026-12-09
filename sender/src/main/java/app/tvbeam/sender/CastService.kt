package app.tvbeam.sender

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** Foreground service that owns the screen capture while mirroring is active. */
class CastService : Service() {

    private lateinit var worker: HandlerThread
    private lateinit var handler: Handler
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var session: CastSession? = null

    override fun onCreate() {
        super.onCreate()
        PhoneMute(this).restore() // a fresh service has no session: undo a mute left by a crash
        worker = HandlerThread("tvbeam-control").apply { start() }
        handler = Handler(worker.looper)
        scope.launch {
            StreamState.status.collect { status ->
                if (status is CastStatus.Live) notificationManager().notify(NOTIFICATION_ID, buildNotification(status))
            }
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_START -> start(intent)
            ACTION_STOP -> handler.post { session?.stop(null) ?: finish() }
            else -> finish()
        }
        return START_NOT_STICKY
    }

    private fun start(intent: Intent) {
        val target = CastTarget(
            name = intent.getStringExtra(EXTRA_NAME) ?: "TV",
            host = intent.getStringExtra(EXTRA_HOST) ?: return finish(),
            port = intent.getIntExtra(EXTRA_PORT, 0),
        )
        val quality = Quality.entries.getOrElse(intent.getIntExtra(EXTRA_QUALITY, 1)) { Quality.BALANCED }
        val audioOutput = AudioOutput.entries.getOrElse(intent.getIntExtra(EXTRA_AUDIO, 0)) { AudioOutput.TV }
        val withAudio = audioOutput.sendsAudio &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        val resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, 0)
        val data = IntentCompat.getParcelableExtra(intent, EXTRA_RESULT_DATA, Intent::class.java) ?: return finish()

        // Android 14+: the foreground service must be running before the projection is obtained.
        var type = ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION
        if (withAudio && Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            type = type or ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE
        }
        ServiceCompat.startForeground(this, NOTIFICATION_ID, buildNotification(CastStatus.Connecting(target.name)), type)

        val projection = getSystemService(MediaProjectionManager::class.java).getMediaProjection(resultCode, data)
        if (projection == null) {
            StreamState.status.value = CastStatus.Failed(getString(R.string.error_no_projection))
            return finish()
        }

        handler.post {
            val previous = session
            session = null // so ending the old session doesn't stop the service
            previous?.stop(null)
            val newSession = CastSession(this, projection, target, quality, audioOutput, withAudio, handler) { ended, error ->
                if (session === ended) {
                    session = null
                    StreamState.status.value = error?.let { CastStatus.Failed(it) } ?: CastStatus.Idle
                    finish()
                }
            }
            session = newSession
            newSession.start()
        }
    }

    private fun finish() {
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        scope.cancel()
        handler.post { session?.stop(null) }
        worker.quitSafely()
        super.onDestroy()
    }

    private fun notificationManager() = getSystemService(NotificationManager::class.java)

    private fun buildNotification(status: CastStatus): Notification {
        val nm = notificationManager()
        if (nm.getNotificationChannel(CHANNEL_ID) == null) {
            nm.createNotificationChannel(
                NotificationChannel(CHANNEL_ID, getString(R.string.channel_name), NotificationManager.IMPORTANCE_LOW),
            )
        }
        val text = when (status) {
            is CastStatus.Live -> getString(R.string.notification_live, status.target)
            is CastStatus.Connecting -> getString(R.string.notification_connecting, status.target)
            else -> ""
        }
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE,
        )
        val stop = PendingIntent.getService(
            this, 1, Intent(this, CastService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE,
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_cast)
            .setContentTitle(getString(R.string.app_name))
            .setContentText(text)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(open)
            .addAction(0, getString(R.string.stop), stop)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    companion object {
        private const val CHANNEL_ID = "casting"
        private const val NOTIFICATION_ID = 1
        private const val ACTION_START = "app.tvbeam.START"
        private const val ACTION_STOP = "app.tvbeam.STOP"
        private const val EXTRA_RESULT_CODE = "resultCode"
        private const val EXTRA_RESULT_DATA = "resultData"
        private const val EXTRA_NAME = "name"
        private const val EXTRA_HOST = "host"
        private const val EXTRA_PORT = "port"
        private const val EXTRA_QUALITY = "quality"
        private const val EXTRA_AUDIO = "audio"

        fun start(context: Context, target: CastTarget, quality: Quality, audio: AudioOutput, resultCode: Int, data: Intent) {
            val intent = Intent(context, CastService::class.java)
                .setAction(ACTION_START)
                .putExtra(EXTRA_NAME, target.name)
                .putExtra(EXTRA_HOST, target.host)
                .putExtra(EXTRA_PORT, target.port)
                .putExtra(EXTRA_QUALITY, quality.ordinal)
                .putExtra(EXTRA_AUDIO, audio.ordinal)
                .putExtra(EXTRA_RESULT_CODE, resultCode)
                .putExtra(EXTRA_RESULT_DATA, data)
            ContextCompat.startForegroundService(context, intent)
        }

        fun stop(context: Context) {
            context.startService(Intent(context, CastService::class.java).setAction(ACTION_STOP))
        }
    }
}
