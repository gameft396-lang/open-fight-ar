package com.openlightwars.ar.ui

import android.Manifest
import android.app.Activity
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ChevronLeft
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.GpsFixed
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Shield
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material.icons.filled.Whatshot
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.draw.alpha
import androidx.compose.foundation.layout.offset
import com.openlightwars.ar.R
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.openlightwars.ar.audio.BlasterAudio
import com.openlightwars.ar.model.GameSpec
import com.openlightwars.ar.model.RgbColor
import com.openlightwars.ar.model.SpecEngine
import com.openlightwars.ar.network.RoomSnapshot
import com.openlightwars.ar.network.ServerEvent
import com.openlightwars.ar.network.SquadNetworkClient
import com.openlightwars.ar.sensors.CameraPoseAnalyzer
import com.openlightwars.ar.sensors.SensorGuardManager
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.util.concurrent.Executors
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.sin
import kotlin.random.Random

data class ActiveArDrone(
    val id: String,
    val name: String,
    var hp: Int,
    val maxHp: Int,
    val speed: Float,
    val damage: Int,
    val fireIntervalMs: Long,
    var lastFiredAtMs: Long,
    val score: Int,
    val color: Color,
    val isBoss: Boolean,
    var angleRad: Float,
    var pitchOffset: Float,
    val distanceMeters: Float,
)

private fun normalizeAngleRad(rad: Float): Float {
    var a = rad
    while (a > PI) a -= (2.0 * PI).toFloat()
    while (a < -PI) a += (2.0 * PI).toFloat()
    return a
}

@Composable
fun ArArenaScreen(
    mode: String,
    spec: GameSpec,
    weaponId: String,
    attachmentIds: List<String>,
    skinId: String,
    gadgetId: String,
    hideFlashes: Boolean,
    hapticsEnabled: Boolean,
    room: RoomSnapshot?,
    playerId: String?,
    network: SquadNetworkClient,
    lastEvent: ServerEvent?,
    onExit: (score: Int, kills: Int, waveReached: Int) -> Unit,
) {
    val context = LocalContext.current
    val view = LocalView.current
    val lifecycleOwner = LocalLifecycleOwner.current
    val scope = rememberCoroutineScope()
    val audio = remember { BlasterAudio(context) }

    // Enable fullscreen immersive mode + auto-rotate sensor orientation while in Arena
    DisposableEffect(Unit) {
        val activity = context as? Activity
        val window = activity?.window
        val prevOrientation = activity?.requestedOrientation ?: ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
        activity?.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_FULL_SENSOR
        if (window != null) {
            val controller = WindowCompat.getInsetsController(window, view)
            controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            controller.hide(WindowInsetsCompat.Type.systemBars())
        }
        onDispose {
            activity?.requestedOrientation = prevOrientation
            if (window != null) {
                WindowCompat.getInsetsController(window, view).show(WindowInsetsCompat.Type.systemBars())
            }
        }
    }

    var hasCameraPerm by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) ==
                PackageManager.PERMISSION_GRANTED
        )
    }
    val permLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        hasCameraPerm = granted
    }
    LaunchedEffect(Unit) {
        if (!hasCameraPerm) permLauncher.launch(Manifest.permission.CAMERA)
    }

    val weapon = remember(weaponId) { spec.weapons.find { it.id == weaponId } ?: spec.weapons.first() }
    val skin = remember(skinId) { spec.skins.find { it.id == skinId } ?: spec.skins.firstOrNull() }
    val stats = remember(weaponId, attachmentIds, room?.evenFooting) {
        SpecEngine.computeEffectiveStats(spec, weapon.id, attachmentIds, mode == "squad" && room?.evenFooting == true)!!
    }

    var yawRad by remember { mutableFloatStateOf(0f) }
    var pitchRad by remember { mutableFloatStateOf(0f) }
    var speedLocked by remember { mutableStateOf(false) }
    var lowLight by remember { mutableStateOf(false) }
    var personConf by remember { mutableFloatStateOf(0f) }
    var estimatedDistMeters by remember { mutableFloatStateOf(6.0f) }
    var centerRgb by remember { mutableStateOf(RgbColor(56, 189, 248)) }
    var laserTracerActive by remember { mutableStateOf(false) }
    var shotFxAt by remember { mutableLongStateOf(0L) }
    var hitFxAt by remember { mutableLongStateOf(0L) }
    var scorePopup by remember { mutableStateOf<String?>(null) }
    var recoil by remember { mutableFloatStateOf(0f) }
    var fxTick by remember { mutableLongStateOf(0L) }
    LaunchedEffect(Unit) { while (true) { fxTick = System.currentTimeMillis(); delay(50L) } }

    var ammo by remember { mutableIntStateOf(stats.magSize) }
    var reloading by remember { mutableStateOf(false) }
    var reloadDurationMs by remember { mutableLongStateOf(stats.reloadMs) }
    var reloadProgress by remember { mutableFloatStateOf(0f) }
    var ads by remember { mutableStateOf(false) }

    LaunchedEffect(reloading, reloadDurationMs) {
        if (!reloading) {
            reloadProgress = 0f
            return@LaunchedEffect
        }
        val start = System.currentTimeMillis()
        val dur = reloadDurationMs.coerceAtLeast(400L).toFloat()
        while (reloading) {
            val p = ((System.currentTimeMillis() - start) / dur).coerceIn(0f, 1f)
            reloadProgress = p
            if (p >= 1f) break
            delay(16L)
        }
    }
    var hitMarker by remember { mutableStateOf(false) }
    var damageFlash by remember { mutableStateOf(false) }
    var flashBlind by remember { mutableStateOf(false) }
    var bannerText by remember { mutableStateOf<String?>(null) }
    var damagePopupText by remember { mutableStateOf<String?>(null) }

    // Solo state
    var soloWave by remember { mutableIntStateOf(1) }
    var soloScore by remember { mutableIntStateOf(0) }
    var soloKills by remember { mutableIntStateOf(0) }
    var soloHp by remember { mutableIntStateOf(spec.rules.baseHealth) }
    var soloGameOver by remember { mutableStateOf(false) }
    val drones = remember { mutableStateListOf<ActiveArDrone>() }

    // Squad state
    val meInRoom = room?.players?.find { it.id == playerId }
    val enemies = remember(room, playerId) {
        room?.players?.filter { it.id != playerId && (room.mode == "ffa" || it.team != meInRoom?.team) } ?: emptyList()
    }
    var selectedTargetId by remember { mutableStateOf<String?>(null) }
    var tagCardPopup by remember { mutableStateOf<Triple<String, String, Color>?>(null) }
    var seq by remember { mutableLongStateOf(1L) }
    var lastShotAt by remember { mutableLongStateOf(0L) }
    var gadgetCooldownUntil by remember { mutableLongStateOf(0L) }
    var remainingSec by remember(room?.remainingSec) { mutableIntStateOf(room?.remainingSec?.toInt() ?: 180) }

    LaunchedEffect(mode) {
        if (mode == "squad") {
            while (true) {
                delay(1000L)
                if (remainingSec > 0) remainingSec -= 1
            }
        }
    }

    LaunchedEffect(enemies) {
        if (enemies.isNotEmpty() && enemies.none { it.id == selectedTargetId }) {
            selectedTargetId = enemies.first().id
        }
    }

    LaunchedEffect(meInRoom?.ammo, meInRoom?.reloading) {
        if (mode == "squad" && meInRoom != null) {
            ammo = meInRoom.ammo
            reloading = meInRoom.reloading
        }
    }

    // Handle WebSocket events (accurate server-reported real-time damage)
    LaunchedEffect(lastEvent) {
        when (lastEvent) {
            is ServerEvent.PlayerHit -> {
                if (lastEvent.attackerId == playerId) {
                    audio.playHitMarker()
                    hitMarker = true
                    val tName = room?.players?.find { it.id == lastEvent.targetId }?.name ?: "Target"
                    damagePopupText = "-${lastEvent.damage} HP ($tName)"
                    delay(150)
                    hitMarker = false
                    delay(700)
                    damagePopupText = null
                } else if (lastEvent.targetId == playerId) {
                    damageFlash = true
                    delay(180)
                    damageFlash = false
                }
            }
            is ServerEvent.PlayerTagged -> {
                if (lastEvent.targetId == playerId) {
                    val card = spec.tagCards.find { it.id == lastEvent.tagCardId } ?: spec.tagCards.first()
                    tagCardPopup = Triple("TAGGED BY ${lastEvent.attackerName.uppercase()}", card.title, parseHexColor(card.accent))
                    delay(lastEvent.respawnDelayMs)
                    tagCardPopup = null
                } else if (lastEvent.attackerId == playerId) {
                    audio.playElimination()
                    bannerText = "TAGGED ${lastEvent.targetName}! (+100)"
                    delay(1800)
                    bannerText = null
                }
            }
            is ServerEvent.GadgetTriggered -> {
                if (lastEvent.effect.startsWith("blind") && lastEvent.affectedIds.contains(playerId) && !hideFlashes) {
                    audio.playFlashbang()
                    flashBlind = true
                    delay(2800)
                    flashBlind = false
                } else if (lastEvent.effect == "instant_cooldown" && lastEvent.attackerId == playerId) {
                    audio.playCooldownPurge()
                    reloading = false
                    ammo = stats.magSize
                }
            }
            is ServerEvent.ReloadStarted -> {
                if (lastEvent.playerId == playerId) {
                    reloadDurationMs = lastEvent.reloadMs
                    reloading = true
                    audio.playReload(weapon.category)
                }
            }
            is ServerEvent.PlayerReloaded -> {
                if (lastEvent.playerId == playerId) {
                    reloading = false
                    ammo = lastEvent.ammo
                }
            }
            is ServerEvent.ErrorMsg -> {
                bannerText = lastEvent.message
                delay(1500)
                bannerText = null
            }
            else -> Unit
        }
    }

    // IMU sensors
    DisposableEffect(Unit) {
        val sensorMgr = SensorGuardManager(context, spec.rules.safety.speedLockMetersPerSec) { y, p, locked ->
            yawRad = y
            pitchRad = p
            speedLocked = locked
        }
        sensorMgr.start()
        onDispose { sensorMgr.stop() }
    }

    fun spawnWave(wave: Int) {
        drones.clear()
        val now = System.currentTimeMillis()
        val boss = spec.soloBosses.find { it.wave == wave }
        if (boss != null) {
            drones.add(
                ActiveArDrone(
                    id = "boss_$wave",
                    name = boss.name,
                    hp = boss.hp,
                    maxHp = boss.hp,
                    speed = 0.9f,
                    damage = 55,
                    fireIntervalMs = 1650L,
                    lastFiredAtMs = now + 1100L,
                    score = 900,
                    color = parseHexColor(boss.color, Color.Red),
                    isBoss = true,
                    angleRad = yawRad,
                    pitchOffset = pitchRad + 0.05f,
                    distanceMeters = 4.4f,
                )
            )
            return
        }
        val count = (2 + wave).coerceAtMost(7)
        val pool = spec.soloDrones
        for (i in 0 until count) {
            val arch = pool[Random.nextInt(pool.size.coerceAtMost(1 + wave / 2))]
            drones.add(
                ActiveArDrone(
                    id = "d_${wave}_$i",
                    name = arch.name,
                    hp = arch.hp,
                    maxHp = arch.hp,
                    speed = arch.speed,
                    damage = arch.damage,
                    fireIntervalMs = arch.fireIntervalMs + 350L,
                    lastFiredAtMs = now + 1200L + i * 300L,
                    score = arch.score,
                    color = parseHexColor(arch.color, Color.Cyan),
                    isBoss = false,
                    angleRad = yawRad + ((i.toFloat() / (count - 1).coerceAtLeast(1)) - 0.5f) * 0.72f,
                    pitchOffset = pitchRad + (Random.nextFloat() - 0.5f) * 0.24f,
                    distanceMeters = 3.2f + Random.nextFloat() * 1.6f,
                )
            )
        }
    }

    // Solo wave loop (drones hold steady when aimed near crosshair)
    LaunchedEffect(mode) {
        if (mode == "solo") {
            spawnWave(1)
            while (true) {
                delay(60L)
                if (soloGameOver) continue
                val now = System.currentTimeMillis()
                for (i in drones.indices) {
                    val d = drones[i]
                    val delta = abs(normalizeAngleRad(d.angleRad - yawRad))
                    val nextAngle = if (delta > 0.30f) {
                        d.angleRad + sin(now * 0.0005f + i) * 0.006f * d.speed
                    } else {
                        d.angleRad
                    }
                    drones[i] = d.copy(angleRad = nextAngle)
                    if (now - d.lastFiredAtMs >= d.fireIntervalMs) {
                        drones[i] = drones[i].copy(lastFiredAtMs = now)
                        soloHp = (soloHp - d.damage).coerceAtLeast(0)
                        scope.launch {
                            damageFlash = true
                            delay(160)
                            damageFlash = false
                        }
                        if (soloHp == 0) soloGameOver = true
                    }
                }
            }
        }
    }

    fun triggerReload() {
        if (reloading || ammo >= stats.magSize) return
        if (mode == "squad") {
            network.reload()
            return
        }
        reloadDurationMs = stats.reloadMs
        reloading = true
        audio.playReload(weapon.category)
        scope.launch {
            delay(stats.reloadMs)
            ammo = stats.magSize
            reloading = false
        }
    }

    fun handleFire() {
        if (speedLocked) {
            bannerText = "SPEED LOCK: Slow below ${spec.rules.safety.speedLockMetersPerSec} m/s"
            return
        }
        if (reloading || soloGameOver) return
        val now = System.currentTimeMillis()
        if (now - lastShotAt < stats.minFireIntervalMs) return
        if (ammo <= 0) {
            triggerReload()
            return
        }
        lastShotAt = now
        ammo -= 1
        audio.playShot(
            category = weapon.category,
            hapticsEnabled = hapticsEnabled,
            weaponId = weapon.id,
            suppressed = attachmentIds.contains("muzzle_supp"),
        )
        shotFxAt = now
        recoil = 1f
        scope.launch {
            laserTracerActive = true
            delay(120)
            laserTracerActive = false
            recoil = 0f
        }
        if (ammo == 0 && mode == "solo" && spec.rules.autoReloadOnEmpty) {
            triggerReload()
        }

        if (mode == "solo") {
            val hitIdx = drones.indexOfFirst { d ->
                abs(normalizeAngleRad(d.angleRad - yawRad)) < 0.28f &&
                    abs(d.pitchOffset - pitchRad) < 0.28f
            }
            if (hitIdx != -1) {
                val target = drones[hitIdx]
                val dmg = stats.damage * stats.burst
                val nextHp = (target.hp - dmg).coerceAtLeast(0)
                audio.playHitMarker()
                hitFxAt = System.currentTimeMillis()
                scope.launch {
                    hitMarker = true
                    damagePopupText = "-$dmg HP"
                    delay(140)
                    hitMarker = false
                    delay(450)
                    damagePopupText = null
                }
                if (nextHp == 0) {
                    scorePopup = "+${target.score}"
                    scope.launch { delay(900); scorePopup = null }
                    soloScore += target.score
                    soloKills += 1
                    drones.removeAt(hitIdx)
                    if (drones.isEmpty()) {
                        soloWave += 1
                        spawnWave(soloWave)
                    }
                } else {
                    drones[hitIdx] = target.copy(hp = nextHp)
                }
            }
        } else {
            network.fire(
                seq = seq++,
                targetId = if (personConf >= spec.rules.safety.personGuardMinConfidence * 0.6f) selectedTargetId else null,
                poseConfidence = personConf,
                rgb = if (hasCameraPerm) centerRgb else null,
                distanceMeters = estimatedDistMeters,
                pelletsHit = stats.burst,
            )
        }
    }

    val currentHp = if (mode == "solo") soloHp else meInRoom?.health ?: spec.rules.baseHealth
    val maxHp = if (mode == "solo") spec.rules.baseHealth else meInRoom?.maxHealth ?: spec.rules.baseHealth

    // Compute off-screen Left/Right drone alerts
    val leftNearest = if (mode == "solo") {
        drones.filter { normalizeAngleRad(it.angleRad - yawRad) < -0.45f }.minByOrNull { it.distanceMeters }
    } else null
    val rightNearest = if (mode == "solo") {
        drones.filter { normalizeAngleRad(it.angleRad - yawRad) > 0.45f }.minByOrNull { it.distanceMeters }
    } else null

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(Color(0xFF1E293B))
            .pointerInput(Unit) {
                detectDragGestures { _, dragAmount ->
                    yawRad -= dragAmount.x * 0.003f
                    pitchRad = (pitchRad - dragAmount.y * 0.003f).coerceIn(-1f, 1f)
                }
            },
    ) {
        if (hasCameraPerm) {
            val executor = remember { Executors.newSingleThreadExecutor() }
            AndroidView(
                modifier = Modifier.fillMaxSize(),
                factory = { ctx ->
                    val previewView = PreviewView(ctx)
                    val cameraFuture = ProcessCameraProvider.getInstance(ctx)
                    cameraFuture.addListener({
                        val provider = cameraFuture.get()
                        val preview = Preview.Builder().build().also {
                            it.surfaceProvider = previewView.surfaceProvider
                        }
                        val analysis = ImageAnalysis.Builder()
                            .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                            .build()
                            .also {
                                it.setAnalyzer(
                                    executor,
                                    CameraPoseAnalyzer(spec.rules.safety.lowLightLumaThreshold) { dark, conf, dist, rgb ->
                                        lowLight = dark
                                        personConf = conf
                                        estimatedDistMeters = dist
                                        centerRgb = rgb
                                    }
                                )
                            }
                        try {
                            provider.unbindAll()
                            provider.bindToLifecycle(lifecycleOwner, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
                        } catch (_: Exception) {
                        }
                    }, ContextCompat.getMainExecutor(ctx))
                    previewView
                },
            )
        }

        // AR Drones + Crosshair + Shooting FX Canvas
        Canvas(modifier = Modifier.fillMaxSize()) {
            val cx = size.width / 2f
            val cy = size.height / 2f
            val fovScale = if (ads) size.width * 1.25f else size.width * 0.85f
            val nowMs = fxTick
            val beamColor = parseHexColor(weapon.accent)

            if (mode == "solo") {
                for (d in drones) {
                    val dYaw = normalizeAngleRad(d.angleRad - yawRad)
                    val dx = dYaw * fovScale
                    val dy = (d.pitchOffset - pitchRad) * fovScale
                    val bob = sin(nowMs * 0.004f + d.id.hashCode()) * 8f
                    val sx = cx + dx
                    val sy = cy - dy + bob
                    val r = ((if (d.isBoss) 92f else 56f) * (4.5f / d.distanceMeters)).coerceIn(28f, 125f)

                    // glow + shadow
                    drawCircle(d.color.copy(alpha = 0.22f), r * 1.5f, Offset(sx, sy))
                    drawOval(Color.Black.copy(alpha = 0.35f), Offset(sx - r * 0.8f, sy + r * 1.15f), androidx.compose.ui.geometry.Size(r * 1.6f, r * 0.32f))
                    // rotor arms + spinning rotors
                    val spin = (nowMs % 360L) / 360f * 6.283f
                    for (side in listOf(-1f, 1f)) {
                        val rx = sx + side * r * 1.25f
                        val ry = sy - r * 0.55f
                        drawLine(Color(0xFF1E293B), Offset(sx, sy - r * 0.2f), Offset(rx, ry), r * 0.16f, StrokeCap.Round)
                        drawCircle(Color(0xFF0F172A), r * 0.30f, Offset(rx, ry))
                        for (k in 0..2) {
                            val a = spin + k * 2.094f
                            drawLine(d.color.copy(alpha = 0.85f), Offset(rx, ry),
                                Offset(rx + cos(a) * r * 0.42f, ry + sin(a) * r * 0.14f), 5f, StrokeCap.Round)
                        }
                        drawCircle(d.color, r * 0.09f, Offset(rx, ry))
                    }
                    // body
                    drawOval(
                        brush = Brush.verticalGradient(listOf(Color(0xFF334155), Color(0xFF0B1220))),
                        topLeft = Offset(sx - r, sy - r * 0.72f),
                        size = androidx.compose.ui.geometry.Size(r * 2f, r * 1.44f),
                    )
                    drawOval(d.color, Offset(sx - r, sy - r * 0.72f), androidx.compose.ui.geometry.Size(r * 2f, r * 1.44f), style = Stroke(4f))
                    // armour plates
                    drawArc(d.color.copy(alpha = 0.5f), 200f, 140f, false, Offset(sx - r * 0.8f, sy - r * 0.6f), androidx.compose.ui.geometry.Size(r * 1.6f, r * 1.2f), style = Stroke(6f))
                    // glowing eye
                    drawCircle(d.color.copy(alpha = 0.35f), r * 0.42f, Offset(sx, sy))
                    drawCircle(d.color, r * 0.26f, Offset(sx, sy))
                    drawCircle(Color.White, r * 0.10f, Offset(sx - r * 0.07f, sy - r * 0.07f))
                    drawCircle(Color(0xFF0F172A), r * 0.07f, Offset(sx, sy))
                    // side lights
                    drawCircle(beamColor, r * 0.08f, Offset(sx - r * 0.72f, sy + r * 0.25f))
                    drawCircle(beamColor, r * 0.08f, Offset(sx + r * 0.72f, sy + r * 0.25f))
                    if (d.isBoss) {
                        for (k in -2..2) {
                            val bx = sx + k * r * 0.34f
                            val spike = Path().apply {
                                moveTo(bx - r * 0.13f, sy - r * 0.62f)
                                lineTo(bx, sy - r * 1.12f)
                                lineTo(bx + r * 0.13f, sy - r * 0.62f)
                                close()
                            }
                            drawPath(spike, Color(0xFFF59E0B))
                        }
                    }
                    // HP bar
                    val barW = r * 2f
                    val hpFrac = (d.hp.toFloat() / d.maxHp).coerceIn(0f, 1f)
                    drawRoundRect(Color(0xCC0B1730), Offset(sx - r, sy - r - 26f), androidx.compose.ui.geometry.Size(barW, 11f), androidx.compose.ui.geometry.CornerRadius(6f))
                    drawRoundRect(if (hpFrac > 0.35f) Color(0xFF10B981) else Color(0xFFDC2626), Offset(sx - r, sy - r - 26f), androidx.compose.ui.geometry.Size(barW * hpFrac, 11f), androidx.compose.ui.geometry.CornerRadius(6f))
                }
            }

            // Laser beam + muzzle flash
            val shotAge = nowMs - shotFxAt
            if (laserTracerActive || shotAge in 0..140) {
                val muzzle = if (ads) Offset(cx, cy + size.height * 0.16f) else Offset(size.width * 0.80f, size.height * 0.72f)
                drawLine(beamColor.copy(alpha = 0.30f), muzzle, Offset(cx, cy), 20f, StrokeCap.Round)
                drawLine(beamColor.copy(alpha = 0.75f), muzzle, Offset(cx, cy), 9f, StrokeCap.Round)
                drawLine(Color.White, muzzle, Offset(cx, cy), 3.5f, StrokeCap.Round)
                // muzzle flash star
                val fr = 46f * (1f - (shotAge.coerceIn(0, 140) / 140f) * 0.5f)
                drawCircle(Color(0xFFFFF7CC).copy(alpha = 0.9f), fr * 0.45f, muzzle)
                drawCircle(beamColor.copy(alpha = 0.55f), fr * 0.8f, muzzle)
                for (k in 0..7) {
                    val a = k * 0.785f + 0.4f
                    drawLine(Color(0xFFFDE68A), muzzle, Offset(muzzle.x + cos(a) * fr, muzzle.y + sin(a) * fr), 6f, StrokeCap.Round)
                }
            }

            // Spark burst on hit
            val hitAge = nowMs - hitFxAt
            if (hitAge in 0..320) {
                val t = hitAge / 320f
                for (k in 0..13) {
                    val a = k * 0.449f
                    val dist = 24f + t * 95f
                    val sx2 = cx + cos(a) * dist
                    val sy2 = cy + sin(a) * dist + t * t * 42f
                    drawCircle(if (k % 3 == 0) Color.White else Color(0xFFF59E0B), (6f * (1f - t)).coerceAtLeast(1.5f), Offset(sx2, sy2))
                }
                drawCircle(Color(0xFFF59E0B).copy(alpha = 0.5f * (1f - t)), 30f + t * 60f, Offset(cx, cy), style = Stroke(4f))
            }

            // Crosshair / ADS iron sight
            if (ads) {
                // dark vignette ring + iron sight post
                drawCircle(Color.Black.copy(alpha = 0.45f), size.width * 0.42f, Offset(cx, cy), style = Stroke(size.width * 0.30f))
                drawCircle(Color(0xFF0F172A), size.width * 0.30f, Offset(cx, cy), style = Stroke(10f))
                drawLine(Color(0xFF0F172A), Offset(cx, cy + size.height * 0.10f), Offset(cx, cy + 14f), 9f, StrokeCap.Round)
                drawCircle(Color(0xFF10B981), 7f, Offset(cx, cy))
                drawLine(Color(0xFF10B981), Offset(cx - 46f, cy), Offset(cx - 16f, cy), 4f, StrokeCap.Round)
                drawLine(Color(0xFF10B981), Offset(cx + 16f, cy), Offset(cx + 46f, cy), 4f, StrokeCap.Round)
            } else {
                val retColor = if (hitMarker) Color(0xFFDC2626) else Color(0xFF22D3EE)
                val gap = 14f + recoil * 12f
                val len = 26f
                drawCircle(retColor.copy(alpha = 0.85f), 36f + recoil * 8f, Offset(cx, cy), style = Stroke(3f))
                drawLine(retColor, Offset(cx, cy - gap - len), Offset(cx, cy - gap), 4f, StrokeCap.Round)
                drawLine(retColor, Offset(cx, cy + gap), Offset(cx, cy + gap + len), 4f, StrokeCap.Round)
                drawLine(retColor, Offset(cx - gap - len, cy), Offset(cx - gap, cy), 4f, StrokeCap.Round)
                drawLine(retColor, Offset(cx + gap, cy), Offset(cx + gap + len, cy), 4f, StrokeCap.Round)
                drawCircle(Color.White, 3.5f, Offset(cx, cy))
            }
            // Hit marker X
            if (hitMarker) {
                val d0 = 20f; val d1 = 40f
                for ((sx3, sy3) in listOf(-1f to -1f, 1f to -1f, -1f to 1f, 1f to 1f)) {
                    drawLine(Color(0xFFDC2626), Offset(cx + sx3 * d0, cy + sy3 * d0), Offset(cx + sx3 * d1, cy + sy3 * d1), 6f, StrokeCap.Round)
                }
            }
        }

        // First-person blaster viewmodel (realistic render, recoil kick)
        Image(
            painter = painterResource(id = R.drawable.ic_launcher_foreground),
            contentDescription = null,
            contentScale = ContentScale.Crop,
            modifier = Modifier
                .align(if (ads) Alignment.BottomCenter else Alignment.BottomEnd)
                .offset(x = if (ads) 0.dp else 30.dp, y = (if (ads) 90 else 40).dp + (recoil * 14).dp)
                .size(width = if (ads) 300.dp else 330.dp, height = if (ads) 300.dp else 330.dp)
                .alpha(0.97f),
        )

        // Top HUD
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(
                modifier = Modifier
                    .clip(RoundedCornerShape(999.dp))
                    .background(Color(0xCC0B1730))
                    .border(1.dp, Color(0xFF164E63), RoundedCornerShape(999.dp))
                    .padding(horizontal = 14.dp, vertical = 8.dp)
            ) {
                Text(
                    if (mode == "solo") "WAVE $soloWave  •  $soloScore PTS  •  $soloKills KILLS"
                    else "ROOM ${room?.code ?: ""}  •  ${remainingSec}s  •  K/D ${meInRoom?.kills ?: 0}/${meInRoom?.deaths ?: 0}",
                    color = Color(0xFFF8FAFC),
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                )
            }
            Button(
                onClick = { onExit(soloScore, soloKills, soloWave) },
                colors = ButtonDefaults.buttonColors(containerColor = Color(0xCC0B1730), contentColor = Color(0xFFF8FAFC)),
            ) {
                Icon(Icons.Default.Close, contentDescription = "Exit")
            }
        }

        // Solo Off-Screen Left/Right Drone Arrows
        leftNearest?.let {
            Row(
                modifier = Modifier
                    .align(Alignment.CenterStart)
                    .padding(start = 10.dp)
                    .clip(RoundedCornerShape(10.dp))
                    .background(Color(0xF0F59E0B))
                    .padding(horizontal = 10.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(Icons.Default.ChevronLeft, contentDescription = null, tint = Color.Black)
                Text("DRONE LEFT (${String.format("%.1f", it.distanceMeters)}m)", color = Color.Black, fontWeight = FontWeight.ExtraBold, fontSize = 11.sp)
            }
        }
        rightNearest?.let {
            Row(
                modifier = Modifier
                    .align(Alignment.CenterEnd)
                    .padding(end = 10.dp)
                    .clip(RoundedCornerShape(10.dp))
                    .background(Color(0xF0F59E0B))
                    .padding(horizontal = 10.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text("DRONE RIGHT (${String.format("%.1f", it.distanceMeters)}m)", color = Color.Black, fontWeight = FontWeight.ExtraBold, fontSize = 11.sp)
                Icon(Icons.Default.ChevronRight, contentDescription = null, tint = Color.Black)
            }
        }

        // Live Squad Players Roster (Names + Real-Time Health Bars)
        if (mode == "squad" && room != null) {
            Column(
                modifier = Modifier
                    .align(Alignment.TopStart)
                    .padding(start = 14.dp, top = 62.dp)
                    .width(210.dp),
                verticalArrangement = Arrangement.spacedBy(5.dp),
            ) {
                room.players.forEach { p ->
                    val isMe = p.id == playerId
                    val active = selectedTargetId == p.id
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (active) Color(0xCC33270A) else Color(0xCC0B1730))
                            .border(1.dp, if (active) Color(0xFFD97706) else Color(0xFF164E63), RoundedCornerShape(10.dp))
                            .clickable(enabled = !isMe) { selectedTargetId = p.id }
                            .padding(8.dp),
                    ) {
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            Text(
                                "${p.name}${if (isMe) " (YOU)" else ""}",
                                color = Color(0xFFF8FAFC),
                                fontWeight = FontWeight.Bold,
                                fontSize = 11.sp,
                            )
                            Text(
                                if (p.alive) "${p.health}/${p.maxHealth}" else "TAGGED",
                                color = if (p.alive) Color(0xFF0F172A) else Color(0xFFDC2626),
                                fontWeight = FontWeight.Bold,
                                fontSize = 11.sp,
                            )
                        }
                        LinearProgressIndicator(
                            progress = { (p.health.toFloat() / p.maxHealth.coerceAtLeast(1)).coerceIn(0f, 1f) },
                            modifier = Modifier.fillMaxWidth().padding(top = 3.dp).height(5.dp),
                            color = if (isMe) Color(0xFF22D3EE) else Color(0xFFDC2626),
                            trackColor = Color(0xFF1E293B),
                        )
                    }
                }
            }
        }

        // Exact Real-Time Damage Popup
        damagePopupText?.let { txt ->
            Box(
                modifier = Modifier
                    .align(Alignment.Center)
                    .padding(bottom = 70.dp)
                    .clip(RoundedCornerShape(8.dp))
                    .background(Color(0xEEDC2626))
                    .padding(horizontal = 10.dp, vertical = 4.dp),
            ) {
                Text(txt, color = Color.White, fontWeight = FontWeight.ExtraBold, fontSize = 13.sp)
            }
        }

        scorePopup?.let { txt ->
            Text(
                txt,
                color = Color(0xFFFACC15),
                fontWeight = FontWeight.Black,
                fontSize = 30.sp,
                modifier = Modifier.align(Alignment.Center).padding(bottom = 150.dp),
            )
        }
        if (!reloading && ammo == 0) {
            Text("NO AMMO — RELOAD!", color = Color(0xFFDC2626), fontWeight = FontWeight.Black, fontSize = 24.sp,
                modifier = Modifier.align(Alignment.Center).padding(top = 110.dp))
        } else if (!reloading && ammo <= (stats.magSize / 4).coerceAtLeast(2)) {
            Text("LOW AMMO", color = Color(0xFFF59E0B), fontWeight = FontWeight.Black, fontSize = 20.sp,
                modifier = Modifier.align(Alignment.Center).padding(top = 110.dp))
        }
        if (reloading) {
            Text("RELOADING...", color = Color(0xFF22D3EE), fontWeight = FontWeight.Black, fontSize = 20.sp,
                modifier = Modifier.align(Alignment.Center).padding(top = 110.dp))
        }

        // Safety Guard Alerts
        Column(
            modifier = Modifier
                .align(Alignment.TopCenter)
                .padding(top = 64.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            if (speedLocked) {
                GuardBadge("SPEED LOCK: Slow down (< ${spec.rules.safety.speedLockMetersPerSec} m/s)", Color(0xFFDC2626))
            }
            if (lowLight) {
                GuardBadge("LOW LIGHT: Move to brighter area", Color(0xFFF59E0B))
            }
            if (mode == "solo" && personConf >= spec.rules.safety.personGuardMinConfidence) {
                GuardBadge("PERSON GUARD: Aim away from real people in Solo mode", Color(0xFFF59E0B))
            }
            bannerText?.let { GuardBadge(it, Color(0xFF38BDF8)) }
        }

        // Big ammo counter (right)
        Column(
            modifier = Modifier.align(Alignment.CenterEnd).padding(end = 14.dp, bottom = 190.dp)
                .clip(RoundedCornerShape(14.dp)).background(Color(0xCC0B1730))
                .border(1.dp, Color(0xFF164E63), RoundedCornerShape(14.dp)).padding(horizontal = 14.dp, vertical = 8.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Text("$ammo", color = if (ammo == 0) Color(0xFFDC2626) else Color(0xFFF8FAFC), fontWeight = FontWeight.Black, fontSize = 34.sp)
            Text("/ ${stats.magSize}", color = Color(0xFF94A3B8), fontWeight = FontWeight.Bold, fontSize = 13.sp)
            Text(weapon.name.uppercase(), color = Color(0xFF22D3EE), fontWeight = FontWeight.Bold, fontSize = 10.sp)
        }

        // Bottom Controls
        Row(
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth()
                .padding(14.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.Bottom,
        ) {
            Column(
                modifier = Modifier
                    .width(175.dp)
                    .clip(RoundedCornerShape(14.dp))
                    .background(Color(0xCC0B1730))
                    .border(1.dp, Color(0xFF164E63), RoundedCornerShape(14.dp))
                    .padding(10.dp)
            ) {
                Text("MY HEALTH $currentHp/$maxHp", color = Color(0xFFF8FAFC), fontSize = 12.sp, fontWeight = FontWeight.Bold)
                LinearProgressIndicator(
                    progress = { (currentHp.toFloat() / maxHp.coerceAtLeast(1)).coerceIn(0f, 1f) },
                    modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp),
                    color = Color(0xFF10B981),
                    trackColor = Color(0xFF1E293B),
                )
                Text(
                    if (reloading) "${weapon.name}: RELOADING..." else "${weapon.name}: $ammo/${stats.magSize}",
                    color = Color(0xFF22D3EE),
                    fontSize = 11.sp,
                    fontWeight = FontWeight.SemiBold,
                )
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(
                    modifier = Modifier.size(76.dp).clip(CircleShape)
                        .background(if (ads) Color(0xFFFACC15) else Color(0xB30B1730))
                        .border(2.dp, if (ads) Color(0xFFFDE68A) else Color(0xFF22D3EE), CircleShape)
                        .clickable { ads = !ads },
                    contentAlignment = Alignment.Center,
                ) {
                    Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Icon(Icons.Default.GpsFixed, contentDescription = "Aim", tint = if (ads) Color.Black else Color.White, modifier = Modifier.size(26.dp))
                        Text("AIM", color = if (ads) Color.Black else Color.White, fontWeight = FontWeight.Black, fontSize = 13.sp)
                    }
                }
                Button(
                    onClick = { triggerReload() },
                    enabled = !reloading,
                    colors = ButtonDefaults.buttonColors(
                        containerColor = Color(0xCC0B1730),
                        contentColor = Color(0xFFF8FAFC),
                    ),
                ) {
                    Icon(Icons.Default.Refresh, contentDescription = "Reload", modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text("RELOAD", fontSize = 11.sp, fontWeight = FontWeight.Bold)
                }
                Button(
                    onClick = {
                        val now = System.currentTimeMillis()
                        if (now >= gadgetCooldownUntil) {
                            val g = spec.throwables.find { it.id == gadgetId } ?: spec.throwables.first()
                            gadgetCooldownUntil = now + g.cooldownMs
                            if (mode == "solo" && g.effect == "instant_cooldown") {
                                audio.playCooldownPurge()
                                reloading = false
                                ammo = stats.magSize
                            } else if (mode == "squad") {
                                network.throwGadget(g.id, selectedTargetId?.let { listOf(it) } ?: emptyList())
                            }
                        }
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = Color(0xCC0B1730),
                        contentColor = Color(0xFF22D3EE),
                    ),
                ) {
                    Icon(Icons.Default.Shield, contentDescription = "Tech")
                }
                Box(
                    modifier = Modifier
                        .size(92.dp)
                        .clip(CircleShape)
                        .background(Brush.radialGradient(listOf(Color(0xFFEF4444), Color(0xFF991B1B))))
                        .border(2.dp, Color(0xFFFECACA), CircleShape)
                        .pointerInput(weapon.id, stats.minFireIntervalMs, stats.burst) {
                            awaitEachGesture {
                                awaitFirstDown(requireUnconsumed = false)
                                when (weapon.fireMode) {
                                    "auto" -> {
                                        val autoJob = scope.launch {
                                            while (true) {
                                                handleFire()
                                                delay(stats.minFireIntervalMs.coerceAtLeast(45L))
                                            }
                                        }
                                        waitForUpOrCancellation()
                                        autoJob.cancel()
                                    }
                                    "burst" -> {
                                        val rounds = stats.burst.coerceAtLeast(3).coerceAtMost(ammo.coerceAtLeast(1))
                                        val stepMs = stats.minFireIntervalMs.coerceAtLeast(70L)
                                        scope.launch {
                                            for (i in 0 until rounds) {
                                                if (reloading || soloGameOver || ammo <= 0) break
                                                handleFire()
                                                if (i < rounds - 1) delay(stepMs)
                                            }
                                        }
                                        waitForUpOrCancellation()
                                    }
                                    else -> {
                                        handleFire()
                                        waitForUpOrCancellation()
                                    }
                                }
                            }
                        },
                    contentAlignment = Alignment.Center,
                ) {
                    Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Icon(Icons.Default.Whatshot, contentDescription = "Fire", tint = Color.White, modifier = Modifier.size(28.dp))
                        Text("FIRE", color = Color.White, fontWeight = FontWeight.Black, fontSize = 13.sp)
                    }
                }
            }
        }

        // Tag Card Fullscreen Popup / Solo Game Over
        tagCardPopup?.let { (who, title, accent) ->
            Box(
                modifier = Modifier
                    .align(Alignment.Center)
                    .padding(24.dp)
                    .clip(RoundedCornerShape(18.dp))
                    .background(Color(0xE60B1730))
                    .border(2.dp, accent, RoundedCornerShape(18.dp))
                    .padding(24.dp),
            ) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(who, color = accent, fontWeight = FontWeight.ExtraBold, fontSize = 14.sp)
                    Spacer(Modifier.height(6.dp))
                    Text(title, color = Color(0xFFF8FAFC), fontWeight = FontWeight.Black, fontSize = 24.sp)
                    Text("Respawning...", color = Color(0xFF94A3B8), fontSize = 12.sp)
                }
            }
        }

        if (soloGameOver) {
            Box(
                modifier = Modifier
                    .align(Alignment.Center)
                    .padding(24.dp)
                    .clip(RoundedCornerShape(18.dp))
                    .background(Color(0xE60B1730))
                    .border(2.dp, Color(0xFFDC2626), RoundedCornerShape(18.dp))
                    .padding(24.dp),
            ) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text("WAVE $soloWave COMPLETE", color = Color(0xFFF8FAFC), fontWeight = FontWeight.Bold, fontSize = 20.sp)
                    Text("Score: $soloScore • Kills: $soloKills", color = Color(0xFF94A3B8), fontSize = 13.sp)
                    Spacer(Modifier.height(12.dp))
                    Button(onClick = { onExit(soloScore, soloKills, soloWave) }) {
                        Text("Claim Coins & Save Score")
                    }
                }
            }
        }

        if (damageFlash && !hideFlashes) {
            Canvas(Modifier.fillMaxSize()) {
                drawRect(
                    brush = Brush.radialGradient(
                        colors = listOf(Color.Transparent, Color.Transparent, Color(0xCCDC2626)),
                        center = center,
                        radius = size.maxDimension * 0.72f,
                    ),
                )
            }
        }
        if (flashBlind && !hideFlashes) {
            Box(Modifier.fillMaxSize().background(Color(0xEEFFFFFF)), contentAlignment = Alignment.Center) {
                Text("FLASHED!", color = Color.Black, fontWeight = FontWeight.Black, fontSize = 30.sp)
            }
        }
    }
}

@Composable
private fun GuardBadge(text: String, color: Color) {
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(10.dp))
            .background(color.copy(alpha = 0.92f))
            .padding(horizontal = 12.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(Icons.Default.Warning, contentDescription = null, tint = Color.Black, modifier = Modifier.size(16.dp))
        Spacer(Modifier.width(6.dp))
        Text(text, color = Color.Black, fontWeight = FontWeight.Bold, fontSize = 12.sp)
    }
}
