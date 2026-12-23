package com.openlightwars.ar.sensors

import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.Build
import android.view.Surface
import android.view.WindowManager
import androidx.annotation.OptIn
import androidx.camera.core.ExperimentalGetImage
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.pose.PoseDetection
import com.google.mlkit.vision.pose.PoseLandmark
import com.google.mlkit.vision.pose.defaults.PoseDetectorOptions
import com.openlightwars.ar.model.RgbColor
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

class SensorGuardManager(
    private val context: Context,
    private val speedLockThreshold: Float,
    private val onImuUpdate: (yawRad: Float, pitchRad: Float, speedLocked: Boolean) -> Unit,
) : SensorEventListener {
    private val sensorManager = context.getSystemService(Context.SENSOR_SERVICE) as SensorManager
    private val windowManager = context.getSystemService(Context.WINDOW_SERVICE) as WindowManager
    private val rotationSensor = sensorManager.getDefaultSensor(Sensor.TYPE_ROTATION_VECTOR)
    private val accelSensor = sensorManager.getDefaultSensor(Sensor.TYPE_LINEAR_ACCELERATION)
    // Fallback for phones without a (reliable) rotation-vector / gyroscope path,
    // e.g. devices that only expose a virtual gyroscope: derive orientation
    // from the accelerometer (gravity) + magnetometer (compass) instead.
    private val gravitySensor = sensorManager.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)
    private val magneticSensor = sensorManager.getDefaultSensor(Sensor.TYPE_MAGNETIC_FIELD)
    private val gravityValues = FloatArray(3)
    private val magneticValues = FloatArray(3)
    private var hasGravity = false
    private var hasMagnetic = false

    private var baseYaw: Float? = null
    private var yaw = 0f
    private var pitch = 0f
    private var estSpeed = 0f
    private var lastAccelNs = 0L

    private fun currentDisplayRotation(): Int {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            context.display?.rotation ?: Surface.ROTATION_0
        } else {
            @Suppress("DEPRECATION")
            windowManager.defaultDisplay?.rotation ?: Surface.ROTATION_0
        }
    }

    fun start() {
        if (rotationSensor != null) {
            sensorManager.registerListener(this, rotationSensor, SensorManager.SENSOR_DELAY_GAME)
        } else {
            // No rotation vector: accelerometer + compass fallback aiming.
            gravitySensor?.let { sensorManager.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
            magneticSensor?.let { sensorManager.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
        }
        accelSensor?.let { sensorManager.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
    }

    private fun emitOrientation(rotMatrix: FloatArray) {
        val remapped = FloatArray(9)
        val orientation = FloatArray(3)
        val axisX = when (currentDisplayRotation()) {
            Surface.ROTATION_90 -> SensorManager.AXIS_MINUS_Y
            Surface.ROTATION_180 -> SensorManager.AXIS_MINUS_X
            Surface.ROTATION_270 -> SensorManager.AXIS_Y
            else -> SensorManager.AXIS_X
        }
        SensorManager.remapCoordinateSystem(rotMatrix, axisX, SensorManager.AXIS_MINUS_Z, remapped)
        SensorManager.getOrientation(remapped, orientation)
        if (baseYaw == null) baseYaw = orientation[0]
        var dYaw = orientation[0] - (baseYaw ?: 0f)
        while (dYaw > Math.PI) dYaw -= (Math.PI * 2.0).toFloat()
        while (dYaw < -Math.PI) dYaw += (Math.PI * 2.0).toFloat()
        yaw = dYaw
        pitch = (-orientation[1]).coerceIn(-1.2f, 1.2f)
        onImuUpdate(yaw, pitch, estSpeed > speedLockThreshold)
    }

    fun stop() {
        sensorManager.unregisterListener(this)
    }

    override fun onSensorChanged(event: SensorEvent) {
        when (event.sensor.type) {
            Sensor.TYPE_ROTATION_VECTOR -> {
                val rotMatrix = FloatArray(9)
                SensorManager.getRotationMatrixFromVector(rotMatrix, event.values)
                emitOrientation(rotMatrix)
            }
            Sensor.TYPE_ACCELEROMETER -> {
                System.arraycopy(event.values, 0, gravityValues, 0, 3)
                hasGravity = true
                emitFallbackOrientation()
            }
            Sensor.TYPE_MAGNETIC_FIELD -> {
                System.arraycopy(event.values, 0, magneticValues, 0, 3)
                hasMagnetic = true
                emitFallbackOrientation()
            }
            Sensor.TYPE_LINEAR_ACCELERATION -> {
                val now = event.timestamp
                if (lastAccelNs != 0L) {
                    val dt = min(0.1f, (now - lastAccelNs) / 1_000_000_000f)
                    val mag = sqrt(
                        event.values[0] * event.values[0] +
                            event.values[1] * event.values[1] +
                            event.values[2] * event.values[2]
                    )
                    estSpeed = if (mag > 0.45f) {
                        min(4.0f, estSpeed + mag * dt)
                    } else {
                        max(0f, estSpeed - 1.6f * dt)
                    }
                    onImuUpdate(yaw, pitch, estSpeed > speedLockThreshold)
                }
                lastAccelNs = now
            }
        }
    }

    private fun emitFallbackOrientation() {
        if (!hasGravity || !hasMagnetic) return
        val rotMatrix = FloatArray(9)
        val inclination = FloatArray(9)
        if (SensorManager.getRotationMatrix(rotMatrix, inclination, gravityValues, magneticValues)) {
            emitOrientation(rotMatrix)
        }
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
}

class CameraPoseAnalyzer(
    private val lowLightThreshold: Int,
    private val onFrameStats: (
        lowLight: Boolean,
        personConfidence: Float,
        estimatedDistanceMeters: Float,
        centerRgb: RgbColor,
    ) -> Unit,
) : ImageAnalysis.Analyzer {

    private val poseDetector = PoseDetection.getClient(
        PoseDetectorOptions.Builder()
            .setDetectorMode(PoseDetectorOptions.STREAM_MODE)
            .build()
    )
    private var lastAnalyzedAtMs = 0L

    @OptIn(ExperimentalGetImage::class)
    override fun analyze(imageProxy: ImageProxy) {
        val now = System.currentTimeMillis()
        if (now - lastAnalyzedAtMs < 180L) {
            imageProxy.close()
            return
        }
        lastAnalyzedAtMs = now

        val mediaImage = imageProxy.image
        if (mediaImage == null) {
            imageProxy.close()
            return
        }

        // Compute Y-plane average luma and center-pixel YUV -> RGB sample
        val yPlane = imageProxy.planes[0]
        val uPlane = imageProxy.planes[1]
        val vPlane = imageProxy.planes[2]
        val yBuf = yPlane.buffer
        val w = imageProxy.width
        val h = imageProxy.height

        var lumaSum = 0L
        var samples = 0
        val step = max(8, w / 24)
        for (row in 0 until h step step) {
            val rowOffset = row * yPlane.rowStride
            for (col in 0 until w step step) {
                val idx = rowOffset + col * yPlane.pixelStride
                if (idx < yBuf.limit()) {
                    lumaSum += (yBuf.get(idx).toInt() and 0xFF)
                    samples++
                }
            }
        }
        val avgLuma = if (samples > 0) (lumaSum / samples).toInt() else 128
        val lowLight = avgLuma < lowLightThreshold

        // Center RGB sampling for PvP jersey verification
        val cx = w / 2
        val cy = h / 2
        val yIdx = cy * yPlane.rowStride + cx * yPlane.pixelStride
        val uvRow = cy / 2
        val uvCol = cx / 2
        val uIdx = uvRow * uPlane.rowStride + uvCol * uPlane.pixelStride
        val vIdx = uvRow * vPlane.rowStride + uvCol * vPlane.pixelStride

        val yVal = if (yIdx < yBuf.limit()) (yBuf.get(yIdx).toInt() and 0xFF) else 128
        val uVal = if (uIdx < uPlane.buffer.limit()) (uPlane.buffer.get(uIdx).toInt() and 0xFF) - 128 else 0
        val vVal = if (vIdx < vPlane.buffer.limit()) (vPlane.buffer.get(vIdx).toInt() and 0xFF) - 128 else 0

        val r = (yVal + 1.370705f * vVal).toInt().coerceIn(0, 255)
        val g = (yVal - 0.337633f * uVal - 0.698001f * vVal).toInt().coerceIn(0, 255)
        val b = (yVal + 1.732446f * uVal).toInt().coerceIn(0, 255)
        val centerRgb = RgbColor(r, g, b)

        val inputImage = InputImage.fromMediaImage(mediaImage, imageProxy.imageInfo.rotationDegrees)
        poseDetector.process(inputImage)
            .addOnSuccessListener { pose ->
                val lShoulder = pose.getPoseLandmark(PoseLandmark.LEFT_SHOULDER)
                val rShoulder = pose.getPoseLandmark(PoseLandmark.RIGHT_SHOULDER)
                val torso = listOfNotNull(
                    lShoulder,
                    rShoulder,
                    pose.getPoseLandmark(PoseLandmark.LEFT_HIP),
                    pose.getPoseLandmark(PoseLandmark.RIGHT_HIP),
                )
                val conf = if (torso.isEmpty()) 0f else torso.map { it.inFrameLikelihood }.average().toFloat()
                val distMeters = if (lShoulder != null && rShoulder != null) {
                    val dx = lShoulder.position.x - rShoulder.position.x
                    val dy = lShoulder.position.y - rShoulder.position.y
                    val spanPx = sqrt(dx * dx + dy * dy).coerceAtLeast(12f)
                    // Standard ~0.42m biacromial shoulder breadth with ~0.9*width focal approximation
                    ((0.42f * w * 0.9f) / spanPx).coerceIn(1.2f, 30.0f)
                } else {
                    6.0f
                }
                onFrameStats(lowLight, conf, distMeters, centerRgb)
            }
            .addOnFailureListener {
                onFrameStats(lowLight, 0f, 6.0f, centerRgb)
            }
            .addOnCompleteListener {
                imageProxy.close()
            }
    }
}
