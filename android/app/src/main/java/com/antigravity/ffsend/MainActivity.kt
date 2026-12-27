package com.antigravity.ffsend

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.Spinner
import android.widget.Switch
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity

class MainActivity : AppCompatActivity() {

    private val formats = listOf("zip", "tar", "tar.gz")
    private val formatLabels = listOf(
        ".zip (uniwersalny)",
        ".tar (bez kompresji, najszybszy)",
        ".tar.gz (kompresja gzip)"
    )

    private val levels = listOf("store", "fast", "normal", "ultra")
    private val levelLabels = listOf(
        "0 - Brak / Store (natychmiast)",
        "1 - Szybka",
        "5 - Normalna",
        "9 - Ultra (najmniejszy plik)"
    )

    private val pickFilesLauncher = registerForActivityResult(
        ActivityResultContracts.OpenMultipleDocuments()
    ) { uris: List<Uri> ->
        if (uris.isNotEmpty()) {
            val intent = Intent(this, ShareUploadActivity::class.java).apply {
                if (uris.size == 1) {
                    action = Intent.ACTION_SEND
                    putExtra(Intent.EXTRA_STREAM, uris.first())
                } else {
                    action = Intent.ACTION_SEND_MULTIPLE
                    putParcelableArrayListExtra(Intent.EXTRA_STREAM, ArrayList(uris))
                }
                type = "*/*"
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            startActivity(intent)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        val spFormat = findViewById<Spinner>(R.id.spArchiveFormat)
        val spCompression = findViewById<Spinner>(R.id.spCompression)
        val etDownloadLimit = findViewById<EditText>(R.id.etDownloadLimit)
        val etExpiryDays = findViewById<EditText>(R.id.etExpiryDays)
        val swCheckPing = findViewById<Switch>(R.id.swCheckPing)
        val swCheckUptime = findViewById<Switch>(R.id.swCheckUptime)
        val swUseGitHub = findViewById<Switch>(R.id.swUseGitHub)
        val etMinUptime = findViewById<EditText>(R.id.etMinUptime)
        val etAutoCloseMs = findViewById<EditText>(R.id.etAutoCloseMs)
        val etManualInstances = findViewById<EditText>(R.id.etManualInstances)
        val btnSave = findViewById<Button>(R.id.btnSave)
        val btnPickFiles = findViewById<Button>(R.id.btnPickFiles)

        spFormat.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, formatLabels)
        spCompression.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, levelLabels)

        val s = Prefs.load(this)
        spFormat.setSelection(formats.indexOf(s.archiveFormat).coerceAtLeast(0))
        spCompression.setSelection(levels.indexOf(s.compressionLevel).coerceAtLeast(0))
        etDownloadLimit.setText(s.downloadLimit.toString())
        etExpiryDays.setText(s.expiryDays.toString())
        swCheckPing.isChecked = s.checkPing
        swCheckUptime.isChecked = s.checkUptime
        swUseGitHub.isChecked = s.useGitHubDiscovery
        etMinUptime.setText(s.minUptimePercent.toString())
        etAutoCloseMs.setText(s.autoCloseMs.toString())
        etManualInstances.setText(s.manualInstances.joinToString("\n"))

        btnSave.setOnClickListener {
            val updated = AppSettings(
                archiveFormat = formats[spFormat.selectedItemPosition],
                compressionLevel = levels[spCompression.selectedItemPosition],
                downloadLimit = (etDownloadLimit.text.toString().toIntOrNull() ?: 10).coerceIn(1, 1000),
                expiryDays = (etExpiryDays.text.toString().toIntOrNull() ?: 2).coerceIn(1, 30),
                checkPing = swCheckPing.isChecked,
                checkUptime = swCheckUptime.isChecked,
                minUptimePercent = (etMinUptime.text.toString().toIntOrNull() ?: 80).coerceIn(0, 100),
                useGitHubDiscovery = swUseGitHub.isChecked,
                autoCloseMs = (etAutoCloseMs.text.toString().toIntOrNull() ?: 1500).coerceIn(0, 60000),
                manualInstances = etManualInstances.text.toString()
                    .lines()
                    .map { it.trim() }
                    .filter { it.isNotEmpty() && !it.startsWith("#") }
                    .ifEmpty { Prefs.DEFAULT_INSTANCES }
            )
            Prefs.save(this, updated)
            Toast.makeText(this, "Ustawienia zapisane", Toast.LENGTH_SHORT).show()
        }

        btnPickFiles.setOnClickListener {
            pickFilesLauncher.launch(arrayOf("*/*"))
        }
    }
}
