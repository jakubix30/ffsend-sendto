package com.antigravity.ffsend

import android.content.Context

data class AppSettings(
    val archiveFormat: String = "zip", // "zip", "tar", "tar.gz"
    val compressionLevel: String = "store", // "store", "fast", "normal", "ultra"
    val downloadLimit: Int = 10,
    val expiryDays: Int = 2,
    val checkPing: Boolean = true,
    val checkUptime: Boolean = true,
    val minUptimePercent: Int = 80,
    val useGitHubDiscovery: Boolean = true,
    val autoCloseMs: Int = 1500,
    val manualInstances: List<String> = Prefs.DEFAULT_INSTANCES
) {
    val compressionLevelInt: Int
        get() = when (compressionLevel) {
            "fast" -> 1
            "normal" -> 5
            "ultra" -> 9
            else -> 0
        }
}

object Prefs {
    private const val PREF_NAME = "ffsend_settings"

    val DEFAULT_INSTANCES = listOf(
        "https://send.turingpoint.de",
        "https://send.codespace.cz",
        "https://upload.nolog.cz",
        "https://send.hostnetwork.xyz",
        "https://drop.chapril.org",
        "https://send.vis.ee"
    )

    fun load(context: Context): AppSettings {
        val sp = context.getSharedPreferences(PREF_NAME, Context.MODE_PRIVATE)
        val rawInstances = sp.getString("manualInstances", DEFAULT_INSTANCES.joinToString("\n")) ?: ""
        val instances = rawInstances
            .lines()
            .map { it.trim() }
            .filter { it.isNotEmpty() && !it.startsWith("#") }
            .ifEmpty { DEFAULT_INSTANCES }

        return AppSettings(
            archiveFormat = sp.getString("archiveFormat", "zip") ?: "zip",
            compressionLevel = sp.getString("compressionLevel", "store") ?: "store",
            downloadLimit = sp.getInt("downloadLimit", 10).coerceIn(1, 1000),
            expiryDays = sp.getInt("expiryDays", 2).coerceIn(1, 30),
            checkPing = sp.getBoolean("checkPing", true),
            checkUptime = sp.getBoolean("checkUptime", true),
            minUptimePercent = sp.getInt("minUptimePercent", 80).coerceIn(0, 100),
            useGitHubDiscovery = sp.getBoolean("useGitHubDiscovery", true),
            autoCloseMs = sp.getInt("autoCloseMs", 1500).coerceIn(0, 60000),
            manualInstances = instances
        )
    }

    fun save(context: Context, s: AppSettings) {
        context.getSharedPreferences(PREF_NAME, Context.MODE_PRIVATE).edit()
            .putString("archiveFormat", s.archiveFormat)
            .putString("compressionLevel", s.compressionLevel)
            .putInt("downloadLimit", s.downloadLimit)
            .putInt("expiryDays", s.expiryDays)
            .putBoolean("checkPing", s.checkPing)
            .putBoolean("checkUptime", s.checkUptime)
            .putInt("minUptimePercent", s.minUptimePercent)
            .putBoolean("useGitHubDiscovery", s.useGitHubDiscovery)
            .putInt("autoCloseMs", s.autoCloseMs)
            .putString("manualInstances", s.manualInstances.joinToString("\n"))
            .apply()
    }
}
