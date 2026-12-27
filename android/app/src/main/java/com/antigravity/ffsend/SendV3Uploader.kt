package com.antigravity.ffsend

import android.util.Base64
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import okio.ByteString.Companion.toByteString
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.nio.ByteBuffer
import java.security.SecureRandom
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Pure-Kotlin implementation of the Firefox Send / timvisee/send v3 E2EE WebSocket upload protocol.
 * Produces links 100% compatible with browsers, Thunderbird FileLink, and ffsend CLI.
 */
object SendV3Uploader {

    private const val ECE_RECORD_SIZE = 65536
    private const val ECE_TAG_LEN = 16
    private const val ECE_MAX_PLAIN = ECE_RECORD_SIZE - 1 - ECE_TAG_LEN // 65519 bytes

    private val wsClient = OkHttpClient.Builder()
        .connectTimeout(15, TimeUnit.SECONDS)
        .readTimeout(0, TimeUnit.MILLISECONDS)
        .writeTimeout(60, TimeUnit.SECONDS)
        .build()

    fun upload(
        instance: SendInstance,
        file: File,
        displayName: String,
        mimeType: String,
        downloadLimit: Int,
        expirySeconds: Long,
        cancelled: AtomicBoolean,
        onProgress: (uploadedBytes: Long, totalBytes: Long, percent: Int, speedBytesPerSec: Double, etaSec: Long) -> Unit
    ): String {
        val totalSize = file.length()
        val rng = SecureRandom()

        // 1. Master 16-byte secret (shared via URL #fragment)
        val rawSecret = ByteArray(16).also { rng.nextBytes(it) }

        // 2. Derive Send v3 keys via HKDF-SHA256
        val authKey = hkdfSha256(ByteArray(0), rawSecret, "authentication".toByteArray(Charsets.UTF_8), 64)
        val metaKey = hkdfSha256(ByteArray(0), rawSecret, "metadata".toByteArray(Charsets.UTF_8), 16)

        // 3. Encrypt metadata JSON with AES-128-GCM (zero 12-byte IV)
        val metaJson = JSONObject().apply {
            put("name", displayName)
            put("size", totalSize)
            put("type", mimeType)
            put("manifest", JSONObject().apply {
                put("files", JSONArray().apply {
                    put(JSONObject().apply {
                        put("name", displayName)
                        put("size", totalSize)
                        put("type", mimeType)
                    })
                })
            })
        }.toString()

        val metaCipher = Cipher.getInstance("AES/GCM/NoPadding")
        metaCipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(metaKey, "AES"), GCMParameterSpec(128, ByteArray(12)))
        val encMeta = metaCipher.doFinal(metaJson.toByteArray(Charsets.UTF_8))

        val metaB64 = Base64.encodeToString(encMeta, Base64.NO_WRAP)
        val authB64 = Base64.encodeToString(authKey, Base64.NO_WRAP)

        // 4. Open WebSocket to wss://<host>/api/ws
        val wsUrl = instance.url
            .replaceFirst("https://", "wss://")
            .replaceFirst("http://", "ws://")
            .trimEnd('/') + "/api/ws"

        val openLatch = CountDownLatch(1)
        val metaRespLatch = CountDownLatch(1)
        val doneLatch = CountDownLatch(1)
        val failureRef = AtomicReference<Throwable?>(null)
        val shareBaseUrlRef = AtomicReference<String?>(null)
        val stageRef = AtomicReference("open")

        val ws = wsClient.newWebSocket(
            Request.Builder().url(wsUrl).build(),
            object : WebSocketListener() {
                override fun onOpen(webSocket: WebSocket, response: Response) {
                    openLatch.countDown()
                }

                override fun onMessage(webSocket: WebSocket, text: String) {
                    try {
                        val json = JSONObject(text)
                        if (json.has("error")) {
                            failureRef.set(IllegalStateException("Server error: ${json.optString("error")}"))
                            metaRespLatch.countDown()
                            doneLatch.countDown()
                            return
                        }
                        if (stageRef.get() == "meta" && json.has("url")) {
                            shareBaseUrlRef.set(json.getString("url"))
                            metaRespLatch.countDown()
                        } else if (json.optBoolean("ok", false)) {
                            doneLatch.countDown()
                        }
                    } catch (e: Exception) {
                        failureRef.set(e)
                        metaRespLatch.countDown()
                        doneLatch.countDown()
                    }
                }

                override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                    failureRef.set(t)
                    openLatch.countDown()
                    metaRespLatch.countDown()
                    doneLatch.countDown()
                }

                override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                    openLatch.countDown()
                    metaRespLatch.countDown()
                    doneLatch.countDown()
                }
            }
        )

        try {
            if (!openLatch.await(15, TimeUnit.SECONDS)) {
                throw IllegalStateException("WebSocket connect timeout")
            }
            failureRef.get()?.let { throw it }

            // 5. Send upload info JSON frame
            stageRef.set("meta")
            val initFrame = JSONObject().apply {
                put("fileMetadata", metaB64)
                put("authorization", "send-v1 $authB64")
                put("timeLimit", expirySeconds)
                put("dlimit", downloadLimit)
            }.toString()
            ws.send(initFrame)

            if (!metaRespLatch.await(15, TimeUnit.SECONDS)) {
                throw IllegalStateException("Server did not respond to upload metadata")
            }
            failureRef.get()?.let { throw it }
            val baseUrl = shareBaseUrlRef.get() ?: throw IllegalStateException("Missing upload URL from server")

            // 6. ECE aes128gcm (RFC 8188) header + chunked streaming
            val salt = ByteArray(16).also { rng.nextBytes(it) }
            val cek = hkdfSha256(salt, rawSecret, "Content-Encoding: aes128gcm\u0000".toByteArray(Charsets.UTF_8), 16)
            val nonceBase = hkdfSha256(salt, rawSecret, "Content-Encoding: nonce\u0000".toByteArray(Charsets.UTF_8), 12)
            val cekSpec = SecretKeySpec(cek, "AES")

            val header = ByteBuffer.allocate(21).apply {
                put(salt)
                putInt(ECE_RECORD_SIZE)
                put(0.toByte()) // idlen = 0
            }.array()
            ws.send(header.toByteString())

            val startNs = System.nanoTime()
            var uploadedPlain = 0L
            var seq = 0L

            file.inputStream().buffered(256 * 1024).use { ins ->
                val chunkBuf = ByteArray(ECE_MAX_PLAIN)
                var currentLen = readFully(ins, chunkBuf, 0, ECE_MAX_PLAIN)
                while (true) {
                    if (cancelled.get()) {
                        ws.cancel()
                        throw InterruptedException("Cancelled")
                    }
                    // Look ahead to know if this chunk is the final record
                    val nextBuf = ByteArray(ECE_MAX_PLAIN)
                    val nextLen = if (currentLen == ECE_MAX_PLAIN) readFully(ins, nextBuf, 0, ECE_MAX_PLAIN) else 0
                    val isFinal = (nextLen <= 0)

                    val plainLen = if (currentLen > 0) currentLen else 0
                    val plainWithDelim = ByteArray(plainLen + 1)
                    if (plainLen > 0) System.arraycopy(chunkBuf, 0, plainWithDelim, 0, plainLen)
                    plainWithDelim[plainLen] = if (isFinal) 0x02 else 0x01

                    val nonce = nonceForSeq(nonceBase, seq++)
                    val cipher = Cipher.getInstance("AES/GCM/NoPadding")
                    cipher.init(Cipher.ENCRYPT_MODE, cekSpec, GCMParameterSpec(128, nonce))
                    val encryptedChunk = cipher.doFinal(plainWithDelim)

                    // Simple backpressure so we don't blow memory on large files
                    while (ws.queueSize() > 4L * 1024L * 1024L && !cancelled.get()) {
                        Thread.sleep(15)
                    }
                    if (!ws.send(encryptedChunk.toByteString())) {
                        throw IllegalStateException("WebSocket send failed")
                    }

                    uploadedPlain += plainLen
                    val elapsedSec = ((System.nanoTime() - startNs) / 1_000_000_000.0).coerceAtLeast(0.001)
                    val speed = uploadedPlain / elapsedSec
                    val pct = if (totalSize > 0) ((uploadedPlain * 100L) / totalSize).toInt().coerceIn(0, 100) else 100
                    val remainingBytes = (totalSize - uploadedPlain).coerceAtLeast(0)
                    val eta = if (speed > 1.0) (remainingBytes / speed).toLong() else 0L
                    onProgress(uploadedPlain, totalSize, pct, speed, eta)

                    if (isFinal) break
                    System.arraycopy(nextBuf, 0, chunkBuf, 0, nextLen)
                    currentLen = nextLen
                }
            }

            // 7. Send EOF marker (single 0x00 byte)
            stageRef.set("done")
            ws.send(byteArrayOf(0x00).toByteString())

            if (!doneLatch.await(30, TimeUnit.SECONDS)) {
                throw IllegalStateException("Timed out waiting for server confirmation")
            }
            failureRef.get()?.let { throw it }

            ws.close(1000, "done")

            val keyB64Url = Base64.encodeToString(rawSecret, Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)
            return if (baseUrl.endsWith("/")) "${baseUrl}#$keyB64Url" else "$baseUrl/#$keyB64Url"
        } catch (t: Throwable) {
            ws.cancel()
            throw t
        }
    }

    private fun readFully(ins: java.io.InputStream, buf: ByteArray, off: Int, len: Int): Int {
        var total = 0
        while (total < len) {
            val r = ins.read(buf, off + total, len - total)
            if (r == -1) break
            total += r
        }
        return total
    }

    private fun nonceForSeq(base: ByteArray, seq: Long): ByteArray {
        val out = base.copyOf()
        val seqBytes = ByteBuffer.allocate(8).putLong(seq).array()
        // XOR last 8 bytes (big-endian) with seq
        for (i in 0 until 8) {
            out[4 + i] = (out[4 + i].toInt() xor seqBytes[i].toInt()).toByte()
        }
        return out
    }

    private fun hkdfSha256(salt: ByteArray, ikm: ByteArray, info: ByteArray, length: Int): ByteArray {
        val actualSalt = if (salt.isEmpty()) ByteArray(32) else salt
        val prkMac = Mac.getInstance("HmacSHA256")
        prkMac.init(SecretKeySpec(actualSalt, "HmacSHA256"))
        val prk = prkMac.doFinal(ikm)

        val out = ByteArray(length)
        var t = ByteArray(0)
        var offset = 0
        var counter = 1
        while (offset < length) {
            val mac = Mac.getInstance("HmacSHA256")
            mac.init(SecretKeySpec(prk, "HmacSHA256"))
            mac.update(t)
            mac.update(info)
            mac.update(counter.toByte())
            t = mac.doFinal()
            val toCopy = minOf(t.size, length - offset)
            System.arraycopy(t, 0, out, offset, toCopy)
            offset += toCopy
            counter++
        }
        return out
    }
}
