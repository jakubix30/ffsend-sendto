package com.antigravity.ffsend

import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONObject
import java.net.URI
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

data class SendInstance(
    val url: String,
    val host: String,
    val country: String = "",
    val slug: String = "",
    @Volatile var uptime: Double = 99.0,
    @Volatile var pingMs: Long = 9999L,
    @Volatile var isAlive: Boolean = false,
    @Volatile var maxDownloads: Int = 10,
    @Volatile var maxExpireSec: Long = 172800L,
    @Volatile var maxFileSize: Long = 2684354560L
)

object ServerPicker {

    private val probeClient = OkHttpClient.Builder()
        .connectTimeout(1500, TimeUnit.MILLISECONDS)
        .readTimeout(1500, TimeUnit.MILLISECONDS)
        .writeTimeout(1500, TimeUnit.MILLISECONDS)
        .build()

    private fun hostToSlug(host: String): String = host.replace('.', '-')

    fun discover(manualList: List<String>, useGitHub: Boolean): List<SendInstance> {
        val seen = HashSet<String>()
        val list = ArrayList<SendInstance>()

        fun add(rawUrl: String, country: String, slug: String, defaultUptime: Double) {
            var clean = rawUrl.trim().trimEnd('/')
            if (clean.isEmpty()) return
            if (!clean.startsWith("http://") && !clean.startsWith("https://")) {
                clean = "https://$clean"
            }
            if (seen.add(clean.lowercase())) {
                val host = try { URI(clean).host ?: clean } catch (_: Exception) { clean }
                list.add(
                    SendInstance(
                        url = clean,
                        host = host,
                        country = country,
                        slug = slug.ifEmpty { hostToSlug(host) },
                        uptime = defaultUptime
                    )
                )
            }
        }

        // 1. User manual list (highest priority)
        for (u in manualList) {
            if (u.isNotBlank() && !u.trim().startsWith("#")) {
                add(u, "Manual", "", 99.0)
            }
        }

        // 2. Built-in EU fallbacks closest to Poland
        add("https://send.turingpoint.de", "Germany", "send-turingpoint-de", 99.24)
        add("https://send.codespace.cz", "Czechia", "send-codespace-cz", 99.42)
        add("https://upload.nolog.cz", "Czechia", "upload-nolog-cz", 99.93)
        add("https://drop.chapril.org", "Germany", "drop-chapril-org", 99.49)
        add("https://send.vis.ee", "Netherlands", "send-vis-ee", 99.75)

        if (useGitHub) {
            try {
                val req = Request.Builder()
                    .url("https://raw.githubusercontent.com/timvisee/send-instances/master/README.md")
                    .header("User-Agent", "ffsend-android/0.1")
                    .build()
                probeClient.newCall(req).execute().use { resp ->
                    if (resp.isSuccessful) {
                        val md = resp.body?.string() ?: ""
                        val regex = Regex("""<img[^>]+>\s*(https?://[^\s|]+)\s*\|[^|]+\|[^|]+\|[^|]+\|[^|]*\|\s*([^|]+)\|.*?api%2F([^%]+)%2Fuptime\.json""")
                        for (m in regex.findAll(md)) {
                            val url = m.groupValues[1].trim()
                            val country = m.groupValues[2].filter { it.code < 128 }.trim()
                            val slug = m.groupValues[3].trim()
                            add(url, country, slug, 99.0)
                        }
                    }
                }
            } catch (_: Exception) {
            }
        }

        return list
    }

    fun evaluate(
        candidates: List<SendInstance>,
        totalInputSize: Long,
        settings: AppSettings,
        cancelled: AtomicBoolean
    ): List<SendInstance> {
        if (candidates.isEmpty()) return emptyList()

        // Sequential fast path when ping test is disabled
        if (!settings.checkPing) {
            for (item in candidates) {
                if (cancelled.get()) break
                if (probeConfig(item)) {
                    if (settings.checkUptime) probeUptime(item)
                    val sizeOk = totalInputSize <= 0 || item.maxFileSize <= 0 || item.maxFileSize >= totalInputSize
                    val uptimeOk = !settings.checkUptime || item.uptime >= settings.minUptimePercent
                    if (sizeOk && uptimeOk) return listOf(item)
                }
            }
            return emptyList()
        }

        // Parallel racing with early exit (180ms grace window after first eligible server responds)
        val items = CopyOnWriteArrayList(candidates)
        val totalTasks = items.size * (if (settings.checkUptime) 2 else 1)
        val remaining = AtomicInteger(totalTasks)
        val aliveEligible = AtomicInteger(0)

        for (item in items) {
            thread(isDaemon = true) {
                try {
                    if (!cancelled.get() && probeConfig(item)) {
                        val sizeOk = totalInputSize <= 0 || item.maxFileSize <= 0 || item.maxFileSize >= totalInputSize
                        val uptimeOk = !settings.checkUptime || item.uptime >= settings.minUptimePercent
                        if (sizeOk && uptimeOk) {
                            aliveEligible.incrementAndGet()
                        }
                    }
                } finally {
                    remaining.decrementAndGet()
                }
            }

            if (settings.checkUptime) {
                thread(isDaemon = true) {
                    try {
                        if (!cancelled.get()) probeUptime(item)
                    } finally {
                        remaining.decrementAndGet()
                    }
                }
            }
        }

        val start = System.currentTimeMillis()
        var firstAliveTime = 0L
        while (!cancelled.get()) {
            if (remaining.get() <= 0) break
            val now = System.currentTimeMillis()
            if (aliveEligible.get() > 0) {
                if (firstAliveTime == 0L) firstAliveTime = now
                if (now - firstAliveTime >= 180L) break
            }
            if (now - start >= 1800L) break
            Thread.sleep(20L)
        }

        return items
            .filter {
                it.isAlive &&
                    (!settings.checkUptime || it.uptime >= settings.minUptimePercent) &&
                    (totalInputSize <= 0 || it.maxFileSize <= 0 || it.maxFileSize >= totalInputSize)
            }
            .sortedBy { it.pingMs }
    }

    private fun probeConfig(item: SendInstance): Boolean {
        val start = System.nanoTime()
        return try {
            val req = Request.Builder()
                .url("${item.url}/config")
                .header("User-Agent", "ffsend-android/0.1")
                .build()
            probeClient.newCall(req).execute().use { resp ->
                item.pingMs = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start)
                if (resp.isSuccessful) {
                    val body = resp.body?.string() ?: "{}"
                    val json = JSONObject(body)
                    val limits = json.optJSONObject("LIMITS")
                    if (limits != null) {
                        val dl = limits.optInt("MAX_DOWNLOADS", item.maxDownloads)
                        val exp = limits.optLong("MAX_EXPIRE_SECONDS", item.maxExpireSec)
                        val sz = limits.optLong("MAX_FILE_SIZE", item.maxFileSize)
                        if (dl > 0) item.maxDownloads = dl
                        if (exp > 0) item.maxExpireSec = exp
                        if (sz > 0) item.maxFileSize = sz
                    }
                    item.isAlive = true
                    true
                } else {
                    false
                }
            }
        } catch (_: Exception) {
            item.pingMs = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start)
            false
        }
    }

    private fun probeUptime(item: SendInstance) {
        if (item.slug.isEmpty()) return
        try {
            val req = Request.Builder()
                .url("https://raw.githubusercontent.com/tdulcet/send-instances-status/HEAD/api/${item.slug}/uptime.json")
                .header("User-Agent", "ffsend-android/0.1")
                .build()
            probeClient.newCall(req).execute().use { resp ->
                if (resp.isSuccessful) {
                    val json = JSONObject(resp.body?.string() ?: "{}")
                    val msg = json.optString("message", "").removeSuffix("%").trim()
                    val parsed = msg.toDoubleOrNull()
                    if (parsed != null && parsed > 0.0) {
                        item.uptime = parsed
                    }
                    if (json.optString("color", "") == "red") {
                        item.uptime = 30.0
                    }
                }
            }
        } catch (_: Exception) {
        }
    }
}
