package com.antigravity.ffsend

import android.content.ContentResolver
import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import java.io.BufferedOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.OutputStream
import java.util.concurrent.atomic.AtomicBoolean
import java.util.zip.CRC32
import java.util.zip.Deflater
import java.util.zip.GZIPOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

data class SharedItem(
    val uri: Uri,
    val name: String,
    val size: Long,
    val mimeType: String
)

object ArchiveBuilder {

    fun queryItem(context: Context, uri: Uri): SharedItem {
        val resolver: ContentResolver = context.contentResolver
        var name = "plik"
        var size = -1L

        resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                val nIdx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                if (nIdx >= 0 && !c.isNull(nIdx)) name = c.getString(nIdx)
                val sIdx = c.getColumnIndex(OpenableColumns.SIZE)
                if (sIdx >= 0 && !c.isNull(sIdx)) size = c.getLong(sIdx)
            }
        }
        if (name.isBlank()) {
            name = uri.lastPathSegment?.substringAfterLast('/') ?: "plik"
        }
        val mime = resolver.getType(uri) ?: "application/octet-stream"
        return SharedItem(uri, name, size, mime)
    }

    fun copyUriToTemp(context: Context, item: SharedItem, cancelled: AtomicBoolean): File {
        val out = File(context.cacheDir, "upload_${System.currentTimeMillis()}_${sanitize(item.name)}")
        context.contentResolver.openInputStream(item.uri)?.use { input ->
            BufferedOutputStream(FileOutputStream(out), 256 * 1024).use { output ->
                val buf = ByteArray(256 * 1024)
                var read: Int
                while (input.read(buf).also { read = it } != -1) {
                    if (cancelled.get()) throw InterruptedException("Cancelled")
                    output.write(buf, 0, read)
                }
            }
        } ?: throw IllegalStateException("Cannot open input stream for ${item.name}")
        return out
    }

    fun buildArchive(
        context: Context,
        items: List<SharedItem>,
        format: String, // "zip", "tar", "tar.gz"
        compressionLevel: Int, // 0, 1, 5, 9
        cancelled: AtomicBoolean
    ): File {
        val base = items.first().name.substringBeforeLast('.').ifEmpty { "paczka" }
        val ext = when (format) {
            "tar" -> ".tar"
            "tar.gz" -> ".tar.gz"
            else -> ".zip"
        }
        val outFile = File(context.cacheDir, "${sanitize(base)}_paczka$ext")
        if (outFile.exists()) outFile.delete()

        when (format) {
            "tar" -> BufferedOutputStream(FileOutputStream(outFile), 256 * 1024).use { os ->
                writeTar(context, items, os, cancelled)
            }
            "tar.gz" -> {
                val gzLvl = if (compressionLevel <= 0) 1 else compressionLevel
                val rawOut = FileOutputStream(outFile)
                val gzOut = object : GZIPOutputStream(rawOut, 65536) {
                    init { def.setLevel(gzLvl) }
                }
                BufferedOutputStream(gzOut, 256 * 1024).use { os ->
                    writeTar(context, items, os, cancelled)
                }
            }
            else -> {
                ZipOutputStream(BufferedOutputStream(FileOutputStream(outFile), 256 * 1024)).use { zos ->
                    if (compressionLevel <= 0) {
                        zos.setMethod(ZipOutputStream.STORED)
                        zos.setLevel(Deflater.NO_COMPRESSION)
                    } else {
                        zos.setMethod(ZipOutputStream.DEFLATED)
                        zos.setLevel(compressionLevel.coerceIn(1, 9))
                    }

                    val usedNames = HashSet<String>()
                    val buf = ByteArray(256 * 1024)

                    for (item in items) {
                        if (cancelled.get()) throw InterruptedException("Cancelled")
                        val entryName = uniqueName(item.name, usedNames)

                        if (compressionLevel <= 0) {
                            // STORED requires pre-computing size + CRC32
                            val crc = CRC32()
                            var totalLen = 0L
                            val tmp = copyUriToTemp(context, item, cancelled)
                            try {
                                tmp.inputStream().buffered(256 * 1024).use { ins ->
                                    var r: Int
                                    while (ins.read(buf).also { r = it } != -1) {
                                        if (cancelled.get()) throw InterruptedException("Cancelled")
                                        crc.update(buf, 0, r)
                                        totalLen += r
                                    }
                                }
                                val entry = ZipEntry(entryName)
                                entry.method = ZipEntry.STORED
                                entry.size = totalLen
                                entry.compressedSize = totalLen
                                entry.crc = crc.value
                                zos.putNextEntry(entry)
                                tmp.inputStream().buffered(256 * 1024).use { ins ->
                                    var r: Int
                                    while (ins.read(buf).also { r = it } != -1) {
                                        if (cancelled.get()) throw InterruptedException("Cancelled")
                                        zos.write(buf, 0, r)
                                    }
                                }
                                zos.closeEntry()
                            } finally {
                                tmp.delete()
                            }
                        } else {
                            val entry = ZipEntry(entryName)
                            zos.putNextEntry(entry)
                            context.contentResolver.openInputStream(item.uri)?.use { ins ->
                                var r: Int
                                while (ins.read(buf).also { r = it } != -1) {
                                    if (cancelled.get()) throw InterruptedException("Cancelled")
                                    zos.write(buf, 0, r)
                                }
                            }
                            zos.closeEntry()
                        }
                    }
                }
            }
        }
        return outFile
    }

    private fun writeTar(context: Context, items: List<SharedItem>, os: OutputStream, cancelled: AtomicBoolean) {
        val usedNames = HashSet<String>()
        val buf = ByteArray(256 * 1024)

        for (item in items) {
            if (cancelled.get()) throw InterruptedException("Cancelled")
            val entryName = uniqueName(item.name, usedNames)
            val tmp = if (item.size < 0) copyUriToTemp(context, item, cancelled) else null
            try {
                val fileSize = tmp?.length() ?: item.size
                val nameBytes = entryName.toByteArray(Charsets.UTF_8)

                if (nameBytes.size > 100) {
                    writeTarLongLinkHeader(os, nameBytes)
                }

                val hdr = ByteArray(512)
                System.arraycopy(nameBytes, 0, hdr, 0, minOf(nameBytes.size, 100))
                writeOctal(hdr, 100, 8, 0b100_000_000_000_000L.let { 420L }) // 0644
                writeOctal(hdr, 100, 8, 0x1A4L) // 0644 octal = 420
                writeOctal(hdr, 108, 8, 0)
                writeOctal(hdr, 116, 8, 0)
                writeOctal(hdr, 124, 12, fileSize)
                writeOctal(hdr, 136, 12, System.currentTimeMillis() / 1000L)
                hdr[156] = '0'.code.toByte()
                System.arraycopy("ustar".toByteArray(Charsets.US_ASCII), 0, hdr, 257, 5)
                hdr[263] = '0'.code.toByte()
                hdr[264] = '0'.code.toByte()
                finalizeTarChecksum(hdr)
                os.write(hdr)

                var written = 0L
                val stream = tmp?.inputStream() ?: context.contentResolver.openInputStream(item.uri)
                stream?.use { ins ->
                    var r: Int
                    while (ins.read(buf).also { r = it } != -1) {
                        if (cancelled.get()) throw InterruptedException("Cancelled")
                        os.write(buf, 0, r)
                        written += r
                    }
                }
                val rem = (written % 512L).toInt()
                if (rem != 0) os.write(ByteArray(512 - rem))
            } finally {
                tmp?.delete()
            }
        }
        os.write(ByteArray(1024)) // EOF blocks
    }

    private fun writeTarLongLinkHeader(os: OutputStream, nameBytes: ByteArray) {
        val hdr = ByteArray(512)
        System.arraycopy("././@LongLink".toByteArray(Charsets.US_ASCII), 0, hdr, 0, 13)
        writeOctal(hdr, 100, 8, 420L)
        writeOctal(hdr, 108, 8, 0)
        writeOctal(hdr, 116, 8, 0)
        writeOctal(hdr, 124, 12, (nameBytes.size + 1).toLong())
        writeOctal(hdr, 136, 12, 0)
        hdr[156] = 'L'.code.toByte()
        System.arraycopy("ustar  ".toByteArray(Charsets.US_ASCII), 0, hdr, 257, 7)
        finalizeTarChecksum(hdr)
        os.write(hdr)
        os.write(nameBytes)
        os.write(0)
        val rem = (nameBytes.size + 1) % 512
        if (rem != 0) os.write(ByteArray(512 - rem))
    }

    private fun writeOctal(dst: ByteArray, offset: Int, width: Int, value: Long) {
        val s = value.toString(8).padStart(width - 1, '0').takeLast(width - 1)
        System.arraycopy(s.toByteArray(Charsets.US_ASCII), 0, dst, offset, width - 1)
        dst[offset + width - 1] = 0
    }

    private fun finalizeTarChecksum(hdr: ByteArray) {
        for (i in 148 until 156) hdr[i] = ' '.code.toByte()
        var sum = 0
        for (b in hdr) sum += (b.toInt() and 0xFF)
        val s = sum.toString(8).padStart(6, '0').takeLast(6)
        System.arraycopy(s.toByteArray(Charsets.US_ASCII), 0, hdr, 148, 6)
        hdr[154] = 0
        hdr[155] = ' '.code.toByte()
    }

    private fun uniqueName(name: String, used: MutableSet<String>): String {
        if (used.add(name)) return name
        val dot = name.lastIndexOf('.')
        val stem = if (dot > 0) name.substring(0, dot) else name
        val ext = if (dot > 0) name.substring(dot) else ""
        var i = 1
        while (!used.add("${stem}_$i$ext")) i++
        return "${stem}_$i$ext"
    }

    private fun sanitize(name: String): String = name.replace(Regex("""[\\/:*?"<>|]"""), "_")
}
