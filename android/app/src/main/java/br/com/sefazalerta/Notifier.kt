package br.com.sefazalerta

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent

object Notifier {
    const val CH_ALERTS = "sefaz_alerts"
    const val CH_SERVICE = "sefaz_service"

    fun ensureChannels(c: Context) {
        val nm = c.getSystemService(NotificationManager::class.java)

        if (nm.getNotificationChannel(CH_ALERTS) == null) {
            val ch = NotificationChannel(
                CH_ALERTS,
                "Alertas da SEFAZ",
                NotificationManager.IMPORTANCE_HIGH,
            ).apply {
                description = "Avisos de queda e de normalização dos serviços da SEFAZ"
                enableVibration(true)
                enableLights(true)
            }
            nm.createNotificationChannel(ch)
        }

        if (nm.getNotificationChannel(CH_SERVICE) == null) {
            val ch = NotificationChannel(
                CH_SERVICE,
                "Monitoramento ativo",
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                description = "Notificação fixa necessária para manter o monitoramento em segundo plano"
                setShowBadge(false)
            }
            nm.createNotificationChannel(ch)
        }
    }

    private fun openApp(c: Context): PendingIntent {
        val i = Intent(c, MainActivity::class.java)
        i.flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP
        return PendingIntent.getActivity(
            c,
            0,
            i,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    fun serviceNotification(c: Context, text: String): Notification =
        Notification.Builder(c, CH_SERVICE)
            .setSmallIcon(R.drawable.ic_stat_sefaz)
            .setContentTitle("Alerta SEFAZ")
            .setContentText(text)
            .setContentIntent(openApp(c))
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .build()

    fun alert(c: Context, title: String, message: String, id: Int) {
        val n = Notification.Builder(c, CH_ALERTS)
            .setSmallIcon(R.drawable.ic_stat_sefaz)
            .setContentTitle(title)
            .setContentText(message)
            .setStyle(Notification.BigTextStyle().bigText(message))
            .setContentIntent(openApp(c))
            .setAutoCancel(true)
            .build()
        c.getSystemService(NotificationManager::class.java).notify(id, n)
    }
}
