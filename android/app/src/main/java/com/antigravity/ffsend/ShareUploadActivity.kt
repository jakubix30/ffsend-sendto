package com.antigravity.ffsend

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.View
import android.widget.Button
import android.widget.EditText
import android.widget.ProgressBar
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

class ShareUploadActivity : AppCompatActivity() {

    private lateinit var tvTitle: TextView
    private lateinit var tvStatus: TextView
    private lateinit var progressBar: ProgressBar
    private lateinit var etLink: EditText
    private lateinit var btnClose: Button
    private lateinit var btnShareLink: Button

    private val cancelled = AtomicBoolean(false)
    private val mainHandler = Handler(Looper.getMainLooper())
    private var autoCloseRunnable: Runnable? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_share_upload)

        tvTitle = findViewById(R.id.tvTitle)
        tvStatus = findViewById(R.id.tvStatus)
        progressBar = findViewById(R.id.progressBar)
        etLink = findViewById(R.id.etLink)
        btnClose = findViewById(R.id.btnClose)
        btnShareLink = findViewById(R.id.btnShareLink)

        btnClose.setOnClickListener {
            cancelled.set(true)
            autoCloseRunnable?.let { mainHandler.removeCallbacks(it) }
            finish()
        }

        val uris = extractUris(intent)
        if (uris.isEmpty()) {
            showDone(false, "Brak plików do wysłania", "Wybierz co najmniej jeden plik z menu Udostępnij.")
            return
        }

        val settings = Prefs.load(this)
        thread(isDaemon = true) {
            runUpload(uris, settings)
        }
    }

    private fun extractUris(intent: Intent?): List<Uri> {
        if (intent == null) return emptyList()
        val result = ArrayList<Uri>()
        when (intent.action) {
            Intent.ACTION_SEND -> {
                val uri = if (Build.VERSION.SDK_INT >= 33) {
                    intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                } else {
                    @Suppress("DEPRECATION")
                    intent.getParcelableExtra(Intent.EXTRA_STREAM)
                }
                if (uri != null) result.add(uri)
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                val list = if (Build.VERSION.SDK_INT >= 33) {
                    intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java)
                } else {
                    @Suppress("DEPRECATION")
                    intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM)
                }
                if (list != null) result.addAll(list)
            }
        }
        return result.distinct()
    }

    private fun runUpload(uris: List<Uri>, settings: AppSettings) {
        var tempFile: File? = null
        try {
            val items = uris.map { ArchiveBuilder.queryItem(this, it) }
            val totalInputSize = items.sumOf { if (it.size > 0) it.size else 0L }

            val initialTitle = if (items.size == 1) {
                items.first().name
            } else {
                val ext = when (settings.archiveFormat) {
                    "tar" -> ".tar"
                    "tar.gz" -> ".tar.gz"
                    else -> ".zip"
                }
                val base = items.first().name.substringBeforeLast('.').ifEmpty { "paczka" }
                "${base}_paczka$ext"
            }
            runOnUiThread { tvTitle.text = initialTitle }

            // 1. Fast server discovery & ping racing BEFORE archiving
            updateStatus(
                if (settings.checkPing) "Szybki test serwerów Send (ping)..."
                else "Sprawdzanie połączenia z serwerami Send..."
            )
            var candidates = ServerPicker.discover(settings.manualInstances, false)
            if (cancelled.get()) return
            var eligible = ServerPicker.evaluate(candidates, totalInputSize, settings, cancelled)
            if (cancelled.get()) return

            if (eligible.isEmpty() && settings.useGitHubDiscovery) {
                updateStatus("Szukanie zapasowych serwerów na GitHub...")
                candidates = ServerPicker.discover(settings.manualInstances, true)
                if (cancelled.get()) return
                eligible = ServerPicker.evaluate(candidates, totalInputSize, settings, cancelled)
                if (cancelled.get()) return
            }

            if (eligible.isEmpty()) {
                val maxLimit = candidates.filter { it.isAlive }.maxOfOrNull { it.maxFileSize } ?: 0L
                if (maxLimit > 0L && totalInputSize > maxLimit) {
                    showDone(
                        false,
                        "Plik jest za duży",
                        "Rozmiar (${formatBytes(totalInputSize)}) przekracza limit największego serwera (${formatBytes(maxLimit)})."
                    )
                } else {
                    showDone(false, "Brak połączenia z serwerami Send", "Sprawdź internet lub listę instancji w ustawieniach.")
                }
                return
            }

            val best = eligible.first()

            // 2. Prepare file or archive
            val uploadFile: File
            val displayName: String
            val mimeType: String

            if (items.size > 1) {
                val fmtLabel = settings.archiveFormat.uppercase()
                updateStatus("${best.host} (${best.pingMs} ms • ${String.format("%.1f", best.uptime)}%) • Pakowanie $fmtLabel...")
                uploadFile = ArchiveBuilder.buildArchive(
                    this,
                    items,
                    settings.archiveFormat,
                    settings.compressionLevelInt,
                    cancelled
                )
                tempFile = uploadFile
                displayName = uploadFile.name
                mimeType = when (settings.archiveFormat) {
                    "tar" -> "application/x-tar"
                    "tar.gz" -> "application/gzip"
                    else -> "application/zip"
                }
                runOnUiThread { tvTitle.text = displayName }
            } else {
                updateStatus("${best.host} (${best.pingMs} ms) • Przygotowywanie pliku...")
                uploadFile = ArchiveBuilder.copyUriToTemp(this, items.first(), cancelled)
                tempFile = uploadFile
                displayName = items.first().name
                mimeType = items.first().mimeType
            }

            if (cancelled.get()) return

            // 3. Upload with automatic fallback across backup instances
            var shareUrl: String? = null
            var usedHost = ""
            var lastError = ""

            for ((idx, server) in eligible.withIndex()) {
                if (cancelled.get()) return
                usedHost = server.host

                val prefix = if (idx > 0) "Zapasowy: ${server.host} (${server.pingMs} ms)" else "${server.host} (${server.pingMs} ms)"
                updateStatus("$prefix • Szyfrowanie i wysyłanie...")
                setIndeterminate(true)

                val effectiveDl = minOf(settings.downloadLimit, if (server.maxDownloads > 0) server.maxDownloads else settings.downloadLimit).coerceAtLeast(1)
                val desiredExpSec = settings.expiryDays.toLong() * 86400L
                val effectiveExpSec = if (server.maxExpireSec in 1 until desiredExpSec) server.maxExpireSec else desiredExpSec

                try {
                    shareUrl = SendV3Uploader.upload(
                        instance = server,
                        file = uploadFile,
                        displayName = displayName,
                        mimeType = mimeType,
                        downloadLimit = effectiveDl,
                        expirySeconds = effectiveExpSec,
                        cancelled = cancelled
                    ) { up, total, pct, speed, eta ->
                        val etaText = if (eta > 0) " • ok. ${eta}s" else ""
                        val line = "${server.host} • ${formatBytes(up)} / ${formatBytes(total)} ($pct%) • ${formatBytes(speed.toLong())}/s$etaText"
                        runOnUiThread {
                            progressBar.isIndeterminate = false
                            progressBar.progress = pct
                            tvStatus.text = line
                        }
                    }
                    break
                } catch (e: InterruptedException) {
                    return
                } catch (e: Exception) {
                    lastError = e.message ?: "Błąd wysyłania"
                    if (idx + 1 < eligible.size) {
                        val next = eligible[idx + 1]
                        updateStatus("Błąd na ${server.host}! Przełączanie na: ${next.host} (${next.pingMs} ms)...")
                        Thread.sleep(400)
                    }
                }
            }

            if (shareUrl != null) {
                copyToClipboard(shareUrl)
                showDone(true, "✓ Wysłano na $usedHost! Link skopiowany do schowka.", shareUrl, settings.autoCloseMs)
            } else {
                showDone(false, "Błąd wysyłania", lastError)
            }
        } catch (_: InterruptedException) {
            // Cancelled by user
        } catch (e: Exception) {
            showDone(false, "Wystąpił błąd", e.message ?: "Nieznany błąd")
        } finally {
            tempFile?.delete()
        }
    }

    private fun copyToClipboard(text: String) {
        runOnUiThread {
            val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("Send link", text))
        }
    }

    private fun updateStatus(text: String) {
        runOnUiThread {
            tvStatus.setTextColor(Color.parseColor("#5A5A5A"))
            tvStatus.text = text
        }
    }

    private fun setIndeterminate(indeterminate: Boolean) {
        runOnUiThread {
            progressBar.isIndeterminate = indeterminate
        }
    }

    private fun showDone(success: Boolean, status: String, linkOrError: String, autoCloseMs: Int = 0) {
        runOnUiThread {
            tvStatus.setTextColor(if (success) Color.parseColor("#008C3C") else Color.parseColor("#C81E1E"))
            tvStatus.text = status
            progressBar.visibility = View.GONE
            etLink.setText(linkOrError)
            etLink.visibility = View.VISIBLE
            btnClose.text = "Zamknij"

            if (success) {
                btnShareLink.visibility = View.VISIBLE
                btnShareLink.setOnClickListener {
                    autoCloseRunnable?.let { mainHandler.removeCallbacks(it) }
                    val sendIntent = Intent(Intent.ACTION_SEND).apply {
                        type = "text/plain"
                        putExtra(Intent.EXTRA_TEXT, linkOrError)
                    }
                    startActivity(Intent.createChooser(sendIntent, "Udostępnij link Send"))
                }

                if (autoCloseMs > 0) {
                    val r = Runnable { finish() }
                    autoCloseRunnable = r
                    mainHandler.postDelayed(r, autoCloseMs.toLong())
                }
            }
        }
    }

    private fun formatBytes(bytes: Long): String = when {
        bytes >= 1024L * 1024L * 1024L -> String.format("%.2f GB", bytes / (1024.0 * 1024.0 * 1024.0))
        bytes >= 1024L * 1024L -> String.format("%.2f MB", bytes / (1024.0 * 1024.0))
        bytes >= 1024L -> String.format("%.2f KB", bytes / 1024.0)
        else -> "$bytes B"
    }

    override fun onDestroy() {
        cancelled.set(true)
        autoCloseRunnable?.let { mainHandler.removeCallbacks(it) }
        super.onDestroy()
    }
}
