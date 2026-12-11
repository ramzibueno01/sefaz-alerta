package br.com.sefazalerta

import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

/**
 * Serviço em primeiro plano que mantém uma conexão de streaming com o ntfy
 * e transforma cada alerta em uma notificação do sistema.
 *
 * Foreground service garante que o Android não mate o processo enquanto o app
 * está fechado (sujeito à otimização de bateria do fabricante — o app pede
 * isenção na primeira ativação).
 */
class MonitorService : Service() {

    companion object {
        const val ACTION_START = "br.com.sefazalerta.START"
        const val ACTION_STOP = "br.com.sefazalerta.STOP"

        fun start(c: Context) {
            val i = Intent(c, MonitorService::class.java).setAction(ACTION_START)
            c.startForegroundService(i)
        }

        fun stop(c: Context) {
            c.stopService(Intent(c, MonitorService::class.java))
        }
    }

    private var worker: Thread? = null

    @Volatile
    private var running = false

    @Volatile
    private var connection: HttpURLConnection? = null

    override fun onCreate() {
        super.onCreate()
        Notifier.ensureChannels(this)
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            running = false
            stopSelf()
            return START_NOT_STICKY
        }

        goForeground("Conectando ao servidor de alertas…")
        if (!running) startWorker()
        return START_STICKY
    }

    override fun onBind(intent: Intent?): IBinder? = null

    private fun goForeground(text: String) {
        val n = Notifier.serviceNotification(this, text)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(1, n)
        }
    }

    private fun startWorker() {
        running = true
        worker = Thread {
            var backoff = 3_000L
            while (running) {
                try {
                    catchUp()
                    stream()
                    backoff = 3_000L
                } catch (e: Exception) {
                    if (!running) break
                    goForeground("Sem conexão. Reconectando…")
                    try {
                        Thread.sleep(backoff)
                    } catch (ie: InterruptedException) {
                        break
                    }
                    backoff = (backoff * 2).coerceAtMost(60_000L)
                }
            }
        }.apply {
            isDaemon = true
            start()
        }
    }

    /**
     * Busca o que chegou enquanto o celular estava sem rede/desligado (48h),
     * para preencher o histórico e avisar sobre alertas perdidos.
     * Não usa streaming: retorna tudo de uma vez e desconecta.
     */
    private fun catchUp() {
        val topic = Store.topic(this)
        if (topic.isBlank()) return

        val url = URL("${Store.server(this).trimEnd('/')}/$topic/json?poll=1&since=48h")
        val conn = url.openConnection() as HttpURLConnection
        conn.connectTimeout = 15_000
        conn.readTimeout = 20_000
        conn.setRequestProperty("Accept", "application/json")
        conn.setRequestProperty("User-Agent", "alerta-sefaz-android/1.0")

        try {
            conn.inputStream.bufferedReader(Charsets.UTF_8).use { reader ->
                while (true) {
                    val line = reader.readLine() ?: break
                    handle(line, live = false)
                }
            }
        } finally {
            try {
                conn.disconnect()
            } catch (_: Exception) {
            }
        }
    }

    private fun stream() {
        val topic = Store.topic(this)
        if (topic.isBlank()) {
            goForeground("Configure o tópico no app para ativar")
            Thread.sleep(30_000L)
            return
        }

        // Pede o que chegou desde a última mensagem processada: cobre o intervalo
        // entre o catch-up e a abertura do stream (o app não perde alerta).
        val last = Store.lastTs(this)
        val suffix = if (last > 0) "?since=${last + 1}" else ""
        val url = URL("${Store.server(this).trimEnd('/')}/$topic/json$suffix")
        val conn = url.openConnection() as HttpURLConnection
        connection = conn
        conn.connectTimeout = 15_000
        conn.readTimeout = 0
        conn.setRequestProperty("Accept", "application/json")
        conn.setRequestProperty("User-Agent", "alerta-sefaz-android/1.0")

        try {
            conn.inputStream.bufferedReader(Charsets.UTF_8).use { reader ->
                goForeground("Monitorando a SEFAZ em segundo plano")
                while (running) {
                    val line = reader.readLine() ?: break
                    handle(line, live = true)
                }
            }
        } finally {
            connection = null
            try {
                conn.disconnect()
            } catch (_: Exception) {
            }
        }
    }

    private fun handle(line: String, live: Boolean) {
        if (line.isBlank()) return
        val obj = try {
            JSONObject(line)
        } catch (e: Exception) {
            return
        }
        if (obj.optString("event") != "message") return

        val timeSec = obj.optLong("time", System.currentTimeMillis() / 1000L)

        // Já processado (reconexão, catch-up, mensagem repetida pelo servidor).
        val previous = Store.lastTs(this)
        if (timeSec <= previous) return

        val tags = obj.optJSONArray("tags") ?: JSONArray()
        var isSnapshot = false
        for (i in 0 until tags.length()) {
            if (tags.optString(i) == "snapshot") isSnapshot = true
        }

        val title = obj.optString("title", "Alerta SEFAZ")
        val message = obj.optString("message", "")
        val iso = java.time.Instant.ofEpochSecond(timeSec).toString()

        if (isSnapshot) {
            Store.setSnapshot(this, title, message, iso)
        } else {
            Store.addAlert(this, title, message, iso)
            // Na primeira sincronização o histórico antigo é só carregado, sem
            // disparar uma enxurrada de notificações atrasadas.
            if (live || previous > 0L) {
                Notifier.alert(this, title, message, (timeSec % Int.MAX_VALUE).toInt())
            }
        }

        Store.setLastTs(this, timeSec)
    }

    override fun onDestroy() {
        running = false
        try {
            connection?.disconnect()
        } catch (_: Exception) {
        }
        worker?.interrupt()
        worker = null
        super.onDestroy()
    }
}
