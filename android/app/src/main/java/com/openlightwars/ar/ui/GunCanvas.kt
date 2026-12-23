package com.openlightwars.ar.ui

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.withTransform
import kotlin.math.PI
import kotlin.math.sin
import com.openlightwars.ar.model.SkinSpec
import com.openlightwars.ar.model.WeaponSpec

fun parseHexColor(hex: String, fallback: Color = Color(0xFF38BDF8)): Color = try {
    Color(android.graphics.Color.parseColor(hex))
} catch (_: Exception) {
    fallback
}

@Composable
fun GunPreviewCanvas(
    weapon: WeaponSpec,
    attachments: List<String>,
    skin: SkinSpec?,
    modifier: Modifier = Modifier,
    reloadProgress: Float = 0f,
) {
    val primary = parseHexColor(skin?.primaryHex ?: "#1E293B", Color(0xFF1E293B))
    val secondary = parseHexColor(skin?.secondaryHex ?: "#475569", Color(0xFF475569))
    val accentHex = if (skin == null || skin.id == "skin_tactical") weapon.accent else skin.emissiveHex
    val glow = parseHexColor(accentHex, Color(0xFF38BDF8))
    val has = { id: String -> attachments.contains(id) }

    Canvas(modifier = modifier) {
        val w = size.width
        val h = size.height
        val cy = h * 0.52f

        val p = reloadProgress.coerceIn(0f, 1f)
        val tiltEnvelope = when {
            p <= 0f || p >= 1f -> 0f
            p < 0.18f -> p / 0.18f
            p > 0.78f -> (1f - p) / 0.22f
            else -> 1f
        }
        val boltKick = if (p in 0.76f..0.90f) sin(((p - 0.76f) / 0.14f) * PI).toFloat() * 10f else 0f
        val magDrop = when {
            p <= 0f -> 0f
            p in 0.16f..0.45f -> {
                val t = (p - 0.16f) / 0.29f
                h * 0.34f * t * t
            }
            p in 0.45f..0.72f -> {
                val t = 1f - (1f - (p - 0.45f) / 0.27f) * (1f - (p - 0.45f) / 0.27f)
                h * 0.34f * (1f - t)
            }
            p in 0.72f..0.80f -> -sin(((p - 0.72f) / 0.08f) * PI).toFloat() * 4f
            else -> 0f
        }

        withTransform({
            rotate(degrees = -16f * tiltEnvelope - boltKick * 0.35f, pivot = Offset(w * 0.48f, cy))
            translate(left = -boltKick * 0.5f, top = -tiltEnvelope * 10f - boltKick * 0.4f)
        }) {
            val isPistol = weapon.category == "pistol"
        val isHeavy = weapon.category == "heavy"
        val bodyLeft = if (isPistol) w * 0.34f else w * 0.24f
        val bodyRight = if (isHeavy) w * 0.66f else w * 0.60f
        val bodyTop = cy - h * (if (isHeavy) 0.16f else 0.11f)
        val bodyH = h * (if (isHeavy) 0.26f else 0.19f)

        // Stock
        if (!isPistol) {
            val stockBrush = Brush.linearGradient(listOf(primary, secondary))
            if (has("stock_light")) {
                drawLine(secondary, Offset(bodyLeft, bodyTop + 14f), Offset(w * 0.08f, bodyTop + 14f), 8f)
                drawLine(secondary, Offset(bodyLeft, bodyTop + bodyH - 12f), Offset(w * 0.08f, bodyTop + bodyH - 4f), 8f)
                drawRoundRect(primary, Offset(w * 0.06f, bodyTop + 8f), Size(18f, bodyH + 10f), CornerRadius(6f))
            } else {
                val stockPath = Path().apply {
                    moveTo(bodyLeft, bodyTop + 6f)
                    lineTo(w * 0.06f, bodyTop + 12f)
                    lineTo(w * 0.06f, bodyTop + bodyH + 26f)
                    lineTo(bodyLeft - 10f, bodyTop + bodyH)
                    close()
                }
                drawPath(stockPath, brush = stockBrush)
            }
        }

        // Barrel & Shroud
        val barrelMult = when {
            has("barrel_heavy") -> 1.25f
            has("barrel_short") -> 0.72f
            else -> 1f
        }
        val barrelLen = (if (isPistol) w * 0.18f else w * 0.24f) * barrelMult
        val barrelEnd = (bodyRight + barrelLen).coerceAtMost(w * 0.90f)
        drawRoundRect(
            Color(0xFF0C111D),
            Offset(bodyRight - 8f, bodyTop + bodyH * 0.28f),
            Size(barrelEnd - bodyRight + 8f, bodyH * 0.34f),
            CornerRadius(6f),
        )
        // Shroud + cooling vents
        val shroudEnd = bodyRight + (barrelEnd - bodyRight) * 0.65f
        drawRoundRect(
            secondary,
            Offset(bodyRight - 4f, bodyTop + bodyH * 0.18f),
            Size(shroudEnd - bodyRight + 4f, bodyH * 0.56f),
            CornerRadius(8f),
        )
        for (i in 0..2) {
            val vx = bodyRight + 14f + i * ((shroudEnd - bodyRight - 20f) / 3f).coerceAtLeast(14f)
            drawRoundRect(glow, Offset(vx, bodyTop + bodyH * 0.32f), Size(10f, bodyH * 0.24f), CornerRadius(3f))
        }

        // Muzzle attachment
        if (has("muzzle_supp")) {
            drawRoundRect(
                Color(0xFF1E293B),
                Offset(barrelEnd - 4f, bodyTop + bodyH * 0.18f),
                Size(48f, bodyH * 0.52f),
                CornerRadius(10f),
            )
            drawLine(glow, Offset(barrelEnd + 14f, bodyTop + bodyH * 0.2f), Offset(barrelEnd + 14f, bodyTop + bodyH * 0.68f), 4f)
        } else if (has("muzzle_comp")) {
            drawRoundRect(
                secondary,
                Offset(barrelEnd - 4f, bodyTop + bodyH * 0.22f),
                Size(26f, bodyH * 0.44f),
                CornerRadius(4f),
            )
        }

        // IR Laser beam
        if (has("laser_ir")) {
            drawRect(Color(0xFF0F172A), Offset(bodyRight + 10f, bodyTop + bodyH * 0.72f), Size(28f, 14f))
            drawLine(glow.copy(alpha = 0.65f), Offset(bodyRight + 38f, bodyTop + bodyH * 0.79f), Offset(w, bodyTop + bodyH * 0.79f), 3f)
        }

        // Main Receiver
        drawRoundRect(
            brush = Brush.verticalGradient(listOf(secondary, primary)),
            topLeft = Offset(bodyLeft, bodyTop),
            size = Size(bodyRight - bodyLeft, bodyH),
            cornerRadius = CornerRadius(14f),
        )
        // Energy rail
        drawRoundRect(
            glow,
            Offset(bodyLeft + 18f, bodyTop + bodyH * 0.38f),
            Size((bodyRight - bodyLeft - 36f).coerceAtLeast(24f), 9f),
            CornerRadius(4f),
        )
        // Picatinny teeth
        var rx = bodyLeft + 14f
        while (rx < bodyRight - 14f) {
            drawRect(Color(0xFF0B101D), Offset(rx, bodyTop - 6f), Size(10f, 6f))
            rx += 16f
        }

        // Grip
        val gripX = bodyLeft + (bodyRight - bodyLeft) * 0.22f
        val gripPath = Path().apply {
            moveTo(gripX, bodyTop + bodyH - 4f)
            lineTo(gripX + 26f, bodyTop + bodyH - 4f)
            lineTo(gripX + 10f, bodyTop + bodyH + h * 0.22f)
            lineTo(gripX - 18f, bodyTop + bodyH + h * 0.21f)
            close()
        }
        drawPath(gripPath, if (has("grip_tac")) glow.copy(alpha = 0.85f) else Color(0xFF0F172A))

        // Magazine (animated eject & reinsert during reload)
        if (isPistol) {
            if (p > 0f) {
                drawRoundRect(
                    glow.copy(alpha = 0.9f),
                    Offset(gripX - 6f, bodyTop + bodyH + 6f + magDrop),
                    Size(20f, h * 0.19f),
                    CornerRadius(4f),
                )
            }
        } else {
            val magX = bodyLeft + (bodyRight - bodyLeft) * 0.56f
            val magH = if (has("mag_ext")) h * 0.24f else h * 0.16f
            if (weapon.id.contains("mammoth") || weapon.id.contains("striker")) {
                drawCircle(secondary, radius = h * 0.13f, center = Offset(magX + 14f, bodyTop + bodyH + h * 0.08f + magDrop))
                drawCircle(glow, radius = h * 0.05f, center = Offset(magX + 14f, bodyTop + bodyH + h * 0.08f + magDrop))
            } else {
                drawRoundRect(
                    Color(0xFF0F172A),
                    Offset(magX, bodyTop + bodyH - 4f + magDrop),
                    Size(28f, magH),
                    CornerRadius(6f),
                )
                if (has("mag_fast")) {
                    drawCircle(glow, radius = 9f, center = Offset(magX + 14f, bodyTop + bodyH + magH + 4f + magDrop), style = Stroke(4f))
                }
            }
        }

        // Underbarrel
        if (has("under_angled")) {
            drawRoundRect(secondary, Offset(bodyRight + 10f, bodyTop + bodyH * 0.7f), Size(22f, 26f), CornerRadius(6f))
        } else if (has("under_bipod")) {
            drawLine(secondary, Offset(bodyRight + 24f, bodyTop + bodyH * 0.7f), Offset(bodyRight + 44f, bodyTop + bodyH + 44f), 6f)
        }

        // Optics
        val opticX = bodyLeft + (bodyRight - bodyLeft) * 0.48f
        if (has("optic_holo")) {
            drawRoundRect(Color(0xFF0F172A), Offset(opticX, bodyTop - 32f), Size(44f, 26f), CornerRadius(6f))
            drawCircle(glow, radius = 7f, center = Offset(opticX + 22f, bodyTop - 19f), style = Stroke(3f))
        } else if (has("optic_acog")) {
            drawRoundRect(secondary, Offset(opticX - 16f, bodyTop - 30f), Size(86f, 22f), CornerRadius(10f))
            drawCircle(glow, radius = 8f, center = Offset(opticX + 66f, bodyTop - 19f))
        }

        // Perk Overclock
        if (has("perk_overclock")) {
            drawRoundRect(glow, Offset(bodyLeft + 34f, bodyTop + bodyH * 0.16f), Size(38f, 12f), CornerRadius(6f))
        }
        }
    }
}
