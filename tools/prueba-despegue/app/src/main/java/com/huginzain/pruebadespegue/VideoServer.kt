package com.huginzain.pruebadespegue

import android.graphics.Bitmap
import android.os.SystemClock
import android.util.Log
import dji.v5.manager.interfaces.ICameraStreamManager
import java.io.ByteArrayOutputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.nio.ByteBuffer
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/**
 * Sirve el vídeo del dron como MJPEG en http://127.0.0.1:8096/ para GestorCamaras (PC).
 * Solo escucha en el propio mando: el PC llega por USB con `adb forward tcp:8096 tcp:8096`.
 * Sin nadie conectado no comprime nada. Las imágenes solo pasan por memoria.
 */
class VideoServer(private val link: MuninLink) : ICameraStreamManager.CameraFrameListener {
    private val clients = AtomicInteger()
    private val busy = AtomicBoolean()
    private val encoder = Executors.newSingleThreadExecutor()
    private val lock = Object()
    @Volatile private var jpeg: ByteArray? = null
    private var seq = 0L
    private var lastMs = 0L
    private var bitmap: Bitmap? = null
    private var server: ServerSocket? = null

    fun start() {
        thread(isDaemon = true, name = "VideoServer") {
            try {
                val s = ServerSocket(PORT, 2, InetAddress.getByName("127.0.0.1")).also { server = it }
                Log.i(PruebaApp.TAG, "Vídeo para el PC: http://127.0.0.1:$PORT/")
                while (!s.isClosed) {
                    val c = s.accept()
                    thread(isDaemon = true, name = "VideoClient") { serve(c) }
                }
            } catch (e: Exception) {
                if (server?.isClosed != true) Log.w(PruebaApp.TAG, "Vídeo para el PC: ${e.message}")
            }
        }
    }

    fun stop() {
        server?.close()
        encoder.shutdownNow()
    }

    override fun onFrame(
        data: ByteArray, offset: Int, length: Int, width: Int, height: Int,
        format: ICameraStreamManager.FrameFormat,
    ) {
        val now = SystemClock.elapsedRealtime()
        if (clients.get() == 0 || now - lastMs < FRAME_MS) return
        if (width <= 0 || height <= 0 || length < width.toLong() * height * 4) return
        if (!busy.compareAndSet(false, true)) return
        lastMs = now
        try {
            // El MSDK reutiliza `data`: se copia aquí y se comprime en otro hilo.
            val frame = bitmap?.takeIf { it.width == width && it.height == height }
                ?: Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888).also { bitmap = it }
            frame.copyPixelsFromBuffer(ByteBuffer.wrap(data, offset, length))
            encoder.execute {
                try {
                    val out = ByteArrayOutputStream(256 * 1024)
                    frame.compress(Bitmap.CompressFormat.JPEG, QUALITY, out)
                    synchronized(lock) { jpeg = out.toByteArray(); seq++; lock.notifyAll() }
                } finally {
                    busy.set(false)
                }
            }
        } catch (e: Exception) {
            busy.set(false)
        }
    }

    private fun serve(c: Socket) {
        var counted = false
        try {
            c.tcpNoDelay = true
            val buf = ByteArray(1024)
            val n = c.getInputStream().read(buf)
            val path = String(buf, 0, maxOf(0, n)).split(' ').getOrElse(1) { "/" }
            val out = c.getOutputStream()
            // /id: quién es este mando, para que Munin sepa qué dron hay detrás de cada cable USB.
            if (path.startsWith("/id")) {
                val body = """{"id":"${link.id}","nombre":"${link.name}","enrolado":${link.enrolled}}""".toByteArray()
                out.write("HTTP/1.0 200 OK\r\nContent-Type: application/json\r\nContent-Length: ${body.size}\r\nConnection: close\r\n\r\n".toByteArray())
                out.write(body)
                out.flush()
                return
            }
            // Sin enrolar en Munin, ni una imagen.
            if (!link.enrolled) {
                out.write("HTTP/1.0 403 Forbidden\r\nConnection: close\r\n\r\nMando no enrolado en Zentinel Camara\r\n".toByteArray())
                out.flush()
                return
            }
            clients.incrementAndGet()
            counted = true
            out.write(("HTTP/1.0 200 OK\r\nCache-Control: no-cache\r\nConnection: close\r\n" +
                "Content-Type: multipart/x-mixed-replace; boundary=$BOUNDARY\r\n\r\n").toByteArray())
            var sent = -1L
            while (!c.isClosed && link.enrolled) { // desenrolado: se corta el vídeo
                val img = synchronized(lock) {
                    while (seq == sent) lock.wait(2_000)
                    sent = seq
                    jpeg
                } ?: continue
                out.write("--$BOUNDARY\r\nContent-Type: image/jpeg\r\nContent-Length: ${img.size}\r\n\r\n".toByteArray())
                out.write(img)
                out.write("\r\n".toByteArray())
                out.flush()
            }
        } catch (_: Exception) {
            // el PC se desconectó
        } finally {
            if (counted) clients.decrementAndGet()
            try { c.close() } catch (_: Exception) {}
        }
    }

    companion object {
        const val PORT = 8096
        const val FRAME_MS = 80L   // ~12 fps: de sobra para ver y detectar personas
        const val QUALITY = 70
        const val BOUNDARY = "huginframe"
    }
}
