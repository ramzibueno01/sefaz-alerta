package br.com.sefazalerta

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED) return
        if (Store.enabled(context) && Store.topic(context).isNotBlank()) {
            try {
                MonitorService.start(context)
            } catch (_: Exception) {
            }
        }
    }
}
