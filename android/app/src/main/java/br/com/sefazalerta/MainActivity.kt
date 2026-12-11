package br.com.sefazalerta

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.graphics.Typeface
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.text.InputType
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class MainActivity : Activity() {

    private lateinit var topicInput: EditText
    private lateinit var phoneInput: EditText
    private lateinit var botInput: EditText
    private lateinit var toggleButton: Button
    private lateinit var statusView: TextView
    private lateinit var snapshotView: TextView
    private lateinit var historyView: LinearLayout

    private val cinza = Color.parseColor("#6B7280")
    private val escuro = Color.parseColor("#111827")
    private val fundoItem = Color.parseColor("#F4F5F7")
    private val verde = Color.parseColor("#15803D")
    private val vermelho = Color.parseColor("#B91C1C")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(buildUi())
        askNotificationPermission()
        refresh()
    }

    override fun onResume() {
        super.onResume()
        refresh()
    }

    // ---------------------------------------------------------------- UI

    private fun buildUi(): View {
        val scroll = ScrollView(this)
        val root = LinearLayout(this)
        root.orientation = LinearLayout.VERTICAL
        root.setPadding(dp(20), dp(14), dp(20), dp(32))
        scroll.addView(root)

        val logo = ImageView(this)
        logo.setImageResource(R.drawable.logo_alibem)
        logo.adjustViewBounds = true
        logo.scaleType = ImageView.ScaleType.FIT_START
        root.addView(logo, LinearLayout.LayoutParams(dp(136), ViewGroup.LayoutParams.WRAP_CONTENT))

        root.addView(
            label("Alerta SEFAZ", 24f, true).apply {
                setTextColor(escuro)
                setPadding(0, dp(10), 0, 0)
            },
        )
        root.addView(
            label("Quedas e normalizações da NF-e, direto no celular.", 14f, false).apply {
                setTextColor(cinza)
            },
        )

        // 1. Push no app
        root.addView(section("1. Push no celular"))
        root.addView(
            label(
                "Cole o mesmo tópico configurado no GitHub (secret NTFY_TOPIC). " +
                    "É ele que liga o app ao monitor.",
                12.5f,
                false,
            ).apply { setTextColor(cinza) },
        )
        topicInput = EditText(this).apply {
            hint = "sefaz-alibem-xxxxxxxx"
            setSingleLine()
            inputType = InputType.TYPE_CLASS_TEXT
            setText(Store.topic(this@MainActivity).ifBlank { BuildConfig.NTFY_TOPIC })
        }
        root.addView(topicInput)

        toggleButton = Button(this).apply {
            setOnClickListener { toggleService() }
        }
        root.addView(toggleButton)

        root.addView(
            button("Enviar notificação de teste") {
                Notifier.alert(
                    this,
                    "Teste do Alerta SEFAZ",
                    "Se você está vendo isto, as notificações estão funcionando.",
                    987654,
                )
                toast("Notificação enviada. Confira a barra de avisos.")
            },
        )

        statusView = label("", 13f, false)
        root.addView(statusView)

        // 2. Telegram
        root.addView(section("2. Telegram (opcional)"))
        root.addView(
            label(
                "Informe o nome do bot e o seu telefone. O app abre o Telegram com o pedido " +
                    "de cadastro; toque em Iniciar uma única vez e os alertas passam a chegar " +
                    "por lá também.",
                12.5f,
                false,
            ).apply { setTextColor(cinza) },
        )
        botInput = EditText(this).apply {
            hint = "@seu_bot"
            setSingleLine()
            inputType = InputType.TYPE_CLASS_TEXT
            setText(Store.telegramBot(this@MainActivity).ifBlank { BuildConfig.TELEGRAM_BOT })
        }
        root.addView(botInput)

        phoneInput = EditText(this).apply {
            hint = "DDD + número (ex.: 51 99999-0000)"
            setSingleLine()
            inputType = InputType.TYPE_CLASS_PHONE
            setText(Store.phone(this@MainActivity))
        }
        root.addView(phoneInput)

        root.addView(button("Cadastrar no Telegram") { openTelegram() })

        // 3. Histórico
        root.addView(section("3. Situação e últimos alertas"))
        snapshotView = label("", 14f, false).apply { setTextColor(escuro) }
        root.addView(snapshotView)

        root.addView(
            label("Histórico", 13f, true).apply {
                setTextColor(cinza)
                setPadding(0, dp(14), 0, dp(6))
            },
        )
        historyView = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        root.addView(historyView)

        return scroll
    }

    private fun section(title: String): TextView =
        label(title, 16f, true).apply {
            setTextColor(escuro)
            setPadding(0, dp(24), 0, dp(6))
        }

    private fun label(value: String, size: Float, bold: Boolean): TextView =
        TextView(this).apply {
            text = value
            textSize = size
            setLineSpacing(0f, 1.15f)
            if (bold) setTypeface(typeface, Typeface.BOLD)
        }

    private fun button(value: String, onClick: () -> Unit): Button =
        Button(this).apply {
            text = value
            setOnClickListener { onClick() }
        }

    // ------------------------------------------------------------ ações

    private fun toggleService() {
        if (Store.enabled(this)) {
            Store.setEnabled(this, false)
            MonitorService.stop(this)
            refresh()
            return
        }

        val topic = topicInput.text.toString().trim()
        if (!topic.matches(Regex("[A-Za-z0-9_-]{3,64}"))) {
            toast("Tópico inválido. Use letras, números, hífen ou underline (3 a 64 caracteres).")
            return
        }

        Store.setTopic(this, topic)
        Store.setServer(this, Store.server(this))
        Store.setEnabled(this, true)
        MonitorService.start(this)
        requestIgnoreBattery()
        refresh()
        toast("Monitoramento ativado. O app vai avisar quando a SEFAZ cair e quando voltar.")
    }

    private fun openTelegram() {
        val bot = botInput.text.toString().trim()
            .removePrefix("https://t.me/")
            .removePrefix("http://t.me/")
            .removePrefix("@")
            .trim()

        if (bot.isBlank() || !bot.matches(Regex("[A-Za-z0-9_]{3,64}"))) {
            toast("Informe o nome do bot do Telegram (ex.: alerta_sefaz_bot).")
            return
        }

        val digits = phoneInput.text.toString().filter { it.isDigit() }
        if (digits.length < 10) {
            toast("Informe DDD + número do Telegram.")
            return
        }

        Store.setTelegramBot(this, bot)
        Store.setPhone(this, digits)

        val url = "https://t.me/$bot?start=$digits"
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        } catch (e: Exception) {
            toast("Não foi possível abrir o Telegram. Verifique se ele está instalado.")
        }
    }

    private fun refresh() {
        val active = Store.enabled(this) && Store.topic(this).isNotBlank()
        toggleButton.text = if (active) "Parar monitoramento" else "Ativar monitoramento"
        statusView.text = if (active) {
            "● Monitoramento ativo em segundo plano.\nOs avisos chegam mesmo com o app fechado."
        } else {
            "○ Monitoramento parado."
        }
        statusView.setTextColor(if (active) verde else vermelho)

        val snap = Store.snapshot(this)
        snapshotView.text = if (snap != null) {
            val quando = formatTime(snap.optString("time"))
            "Última leitura: ${quando.ifBlank { "—" }}\n${snap.optString("title")}\n${snap.optString("message")}"
        } else {
            "Ainda sem leitura da SEFAZ. Assim que o monitor rodar, o resumo aparece aqui."
        }

        renderHistory()
    }

    private fun renderHistory() {
        historyView.removeAllViews()
        val arr = Store.alerts(this)

        if (arr.length() == 0) {
            historyView.addView(
                label("Nenhum alerta recebido ainda.", 13f, false).apply { setTextColor(cinza) },
            )
            return
        }

        for (i in 0 until minOf(arr.length(), 25)) {
            val o = arr.optJSONObject(i) ?: continue
            val tv = label(
                "${formatTime(o.optString("time"))} · ${o.optString("title")}\n${o.optString("message")}",
                13f,
                false,
            ).apply {
                setTextColor(escuro)
                setBackgroundColor(fundoItem)
                setPadding(dp(12), dp(10), dp(12), dp(10))
            }
            val lp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT,
            )
            lp.bottomMargin = dp(6)
            historyView.addView(tv, lp)
        }
    }

    // --------------------------------------------------------- permissões

    private fun askNotificationPermission() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 10)
        }
    }

    private fun requestIgnoreBattery() {
        try {
            val pm = getSystemService(PowerManager::class.java)
            if (!pm.isIgnoringBatteryOptimizations(packageName)) {
                startActivity(
                    Intent(
                        Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                        Uri.parse("package:$packageName"),
                    ),
                )
            }
        } catch (e: Exception) {
            // Alguns fabricantes não expõem a tela; o usuário pode ajustar manualmente.
        }
    }

    // ------------------------------------------------------------ helpers

    private fun formatTime(iso: String): String {
        if (iso.isBlank()) return ""
        return try {
            val instant = java.time.OffsetDateTime.parse(iso).toInstant()
            val fmt = SimpleDateFormat("dd/MM HH:mm", Locale.forLanguageTag("pt-BR"))
            fmt.format(Date.from(instant))
        } catch (e: Exception) {
            ""
        }
    }

    private fun dp(value: Int): Int = (value * resources.displayMetrics.density).toInt()

    private fun toast(message: String) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show()
    }
}
