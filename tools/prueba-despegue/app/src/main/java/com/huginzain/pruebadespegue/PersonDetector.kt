package com.huginzain.pruebadespegue

import android.content.Context
import android.graphics.Bitmap
import android.os.SystemClock
import android.util.Log
import com.google.mediapipe.framework.image.BitmapImageBuilder
import com.google.mediapipe.tasks.core.BaseOptions
import com.google.mediapipe.tasks.vision.objectdetector.ObjectDetector
import dji.v5.manager.interfaces.ICameraStreamManager
import java.nio.ByteBuffer
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Busca personas en el vídeo del dron con MediaPipe (EfficientDet-Lite0, clase «person» de COCO).
 * Las imágenes solo pasan por memoria: no se guardan ni se registran.
 */
class PersonDetector(context: Context) : ICameraStreamManager.CameraFrameListener {

    /** Motivo por el que no hay detector, o null si está listo. */
    val error: String?

    /** Puntuación (0–1) de la última detección de persona. */
    @Volatile var lastScore = 0f
        private set
    /** Ancho y alto del recuadro de la última persona, como fracción de la imagen (0–1): calibran la distancia. */
    @Volatile var lastWidth = 0.0
        private set
    @Volatile var lastHeight = 0.0
        private set
    /**
     * Última persona elegida, todo junto para leerlo a la vez: desvío horizontal y borde de arriba del
     * recuadro (-1…+1; -1 = arriba), ancho del recuadro (0–1), si toca el borde de arriba (no se le ve la
     * cabeza), puntuación, hora y número de detección.
     */
    data class Sample(
        val offsetX: Double,
        val topY: Double,
        val width: Double,
        val topCut: Boolean,
        val score: Double,
        val seenMs: Long,
        val id: Long,
    )
    @Volatile private var last = Sample(0.0, 0.0, 0.0, false, 0.0, 0L, 0L)
    @Volatile private var lastFrameMs = 0L

    /** Recuadro de una persona, en fracción de la imagen (0–1). [chosen]: la que da [personOffsetX]. */
    data class Box(val left: Float, val top: Float, val right: Float, val bottom: Float, val chosen: Boolean)
    private data class Boxes(val list: List<Box>, val ms: Long, val aspect: Float)
    @Volatile private var boxes = Boxes(emptyList(), 0L, 16f / 9f)

    private val detector: ObjectDetector?
    private val executor = Executors.newSingleThreadExecutor()
    private val busy = AtomicBoolean()
    private var bitmap: Bitmap? = null

    init {
        var failure: String? = null
        detector = try {
            ObjectDetector.createFromOptions(
                context,
                ObjectDetector.ObjectDetectorOptions.builder()
                    .setBaseOptions(BaseOptions.builder().setModelAssetPath(MODEL).build())
                    .setCategoryAllowlist(listOf("person"))
                    .setScoreThreshold(KEEP_SCORE)
                    .setMaxResults(MAX_PEOPLE) // varias, para seguir siempre a la misma (pickPerson)
                    .build(),
            )
        } catch (e: Throwable) { // incluye UnsatisfiedLinkError si falta la librería nativa
            Log.e(PruebaApp.TAG, "No se pudo crear el detector de personas", e)
            failure = e.message ?: e.javaClass.simpleName
            null
        }
        error = failure
    }

    /**
     * Posición horizontal (-1 izquierda … +1 derecha) de la persona en una imagen de hace menos de
     * [FRESH_MS], o null si no hay; sin vídeo deja de haberla.
     */
    fun personOffsetX(nowMs: Long): Double? = last.takeIf { nowMs - it.seenMs < FRESH_MS }?.offsetX

    /** La persona elegida si se vio hace menos de [FRESH_MS]; null si no. */
    fun person(nowMs: Long): Sample? = last.takeIf { nowMs - it.seenMs < FRESH_MS }

    /** Número de la detección que da [personOffsetX]: cambia con cada imagen nueva en la que se ve a la persona. */
    fun personSampleId(): Long = last.id

    /** Personas de la última imagen analizada, si es de hace menos de [FRESH_MS]: la elegida y las que se podrían elegir. */
    fun boxes(nowMs: Long): List<Box> = boxes.takeIf { nowMs - it.ms < FRESH_MS }?.list.orEmpty()

    /** Ancho / alto de las imágenes del dron. */
    val frameAspect get() = boxes.aspect

    /** Llegan imágenes del dron. */
    fun hasVideo(nowMs: Long) = nowMs - lastFrameMs < 1_000

    override fun onFrame(
        data: ByteArray, offset: Int, length: Int, width: Int, height: Int,
        format: ICameraStreamManager.FrameFormat,
    ) {
        lastFrameMs = SystemClock.elapsedRealtime()
        val detector = detector ?: return
        // Tamaño que no cuadra con RGBA: copiarlo lanzaría una excepción en el hilo del MSDK.
        if (width <= 0 || height <= 0 || length < width.toLong() * height * 4) return
        // Si la detección anterior no ha acabado, la imagen se descarta: importa la última, no todas.
        if (!busy.compareAndSet(false, true)) return
        try {
            // El MSDK reutiliza `data`: hay que copiarlo antes de salir de esta llamada.
            val frame = bitmap?.takeIf { it.width == width && it.height == height }
                ?: Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888).also { bitmap = it }
            frame.copyPixelsFromBuffer(ByteBuffer.wrap(data, offset, length))
            executor.execute {
                try {
                    val people = detector.detect(BitmapImageBuilder(frame).build()).detections().mapNotNull { d ->
                        d.categories().firstOrNull()?.score()?.let { d to it }
                    }
                    val now = SystemClock.elapsedRealtime()
                    val offsets = people.map { (d, score) -> d.boundingBox().centerX() / width * 2.0 - 1.0 to score }
                    val prev = last
                    val chosen = pickPerson(offsets, prev.offsetX, now - prev.seenMs)
                    val chosenIndex = chosen?.let { offsets.indexOf(it) } ?: -1
                    boxes = Boxes(
                        people.mapIndexedNotNull { i, (d, score) ->
                            val b = d.boundingBox()
                            Box(b.left / width, b.top / height, b.right / width, b.bottom / height, i == chosenIndex)
                                .takeIf { i == chosenIndex || score >= ACQUIRE_SCORE } // por debajo, ruido que nunca seguiría
                        },
                        now, width.toFloat() / height,
                    )
                    if (chosen != null) {
                        val box = people[offsets.indexOf(chosen)].first.boundingBox()
                        lastScore = chosen.second
                        last = Sample(
                            offsetX = chosen.first,
                            topY = box.top / height * 2.0 - 1.0,
                            width = box.width().toDouble() / width,
                            topCut = box.top / height <= TOP_EDGE,
                            score = chosen.second.toDouble(),
                            seenMs = now,
                            id = prev.id + 1,
                        )
                        lastWidth = box.width().toDouble() / width
                        lastHeight = box.height().toDouble() / height
                    }
                } catch (e: Exception) {
                    Log.w(PruebaApp.TAG, "Detección fallida: ${e.message}")
                } finally {
                    busy.set(false)
                }
            }
        } catch (e: Exception) {
            busy.set(false)
            Log.w(PruebaApp.TAG, "Imagen descartada: ${e.message}")
        }
    }

    private companion object {
        const val MODEL = "efficientdet_lite0.tflite" // lo descarga scripts/instalar_android.sh
        const val FRESH_MS = 500L
        const val MAX_PEOPLE = 3
        /** Recuadro a menos de esto del borde de arriba (fracción de la imagen): cortado, no se le ve la cabeza. */
        const val TOP_EDGE = 0.02
    }
}
