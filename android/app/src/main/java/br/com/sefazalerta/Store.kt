package br.com.sefazalerta

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

/**
 * Persistência simples em SharedPreferences: tópico, bot/telefone do Telegram,
 * histórico de alertas e o último resumo de status.
 */
object Store {
    private const val FILE = "sefaz_alerta"
    private const val MAX_ALERTS = 60

    private fun prefs(c: Context) = c.getSharedPreferences(FILE, Context.MODE_PRIVATE)

    fun topic(c: Context): String = prefs(c).getString("topic", "").orEmpty()
    fun setTopic(c: Context, v: String) = prefs(c).edit().putString("topic", v).apply()

    fun server(c: Context): String =
        prefs(c).getString("server", "https://ntfy.sh").orEmpty().ifBlank { "https://ntfy.sh" }

    fun setServer(c: Context, v: String) = prefs(c).edit().putString("server", v).apply()

    fun telegramBot(c: Context): String = prefs(c).getString("bot", "").orEmpty()
    fun setTelegramBot(c: Context, v: String) = prefs(c).edit().putString("bot", v).apply()

    fun phone(c: Context): String = prefs(c).getString("phone", "").orEmpty()
    fun setPhone(c: Context, v: String) = prefs(c).edit().putString("phone", v).apply()

    fun enabled(c: Context): Boolean = prefs(c).getBoolean("enabled", false)
    fun setEnabled(c: Context, v: Boolean) = prefs(c).edit().putBoolean("enabled", v).apply()

    /** Horário (epoch em segundos) da mensagem mais recente já processada; evita repetir alertas. */
    fun lastTs(c: Context): Long = prefs(c).getLong("lastTs", 0L)
    fun setLastTs(c: Context, v: Long) = prefs(c).edit().putLong("lastTs", v).apply()

    fun alerts(c: Context): JSONArray {
        val raw = prefs(c).getString("alerts", "[]") ?: "[]"
        return try {
            JSONArray(raw)
        } catch (e: Exception) {
            JSONArray()
        }
    }

    fun addAlert(c: Context, title: String, message: String, time: String) {
        val previous = alerts(c)
        val out = JSONArray().put(
            JSONObject()
                .put("title", title)
                .put("message", message)
                .put("time", time),
        )
        var i = 0
        while (i < previous.length() && i < MAX_ALERTS) {
            out.put(previous.get(i))
            i++
        }
        prefs(c).edit().putString("alerts", out.toString()).apply()
    }

    fun snapshot(c: Context): JSONObject? {
        val raw = prefs(c).getString("snapshot", null) ?: return null
        return try {
            JSONObject(raw)
        } catch (e: Exception) {
            null
        }
    }

    fun setSnapshot(c: Context, title: String, message: String, time: String) {
        val o = JSONObject()
            .put("title", title)
            .put("message", message)
            .put("time", time)
        prefs(c).edit().putString("snapshot", o.toString()).apply()
    }
}
