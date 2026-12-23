package com.openlightwars.ar.model

import android.content.Context
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.math.sqrt

@Serializable
data class RgbColor(val r: Int, val g: Int, val b: Int) {
    fun similarity(other: RgbColor): Float {
        val dr = (r - other.r).toFloat()
        val dg = (g - other.g).toFloat()
        val db = (b - other.b).toFloat()
        val maxDist = sqrt(255f * 255f * 3f)
        val dist = sqrt(dr * dr + dg * dg + db * db)
        return (1f - dist / maxDist).coerceIn(0f, 1f)
    }
}

@Serializable
data class SafetyRules(
    val minAge: Int,
    val speedLockMetersPerSec: Float,
    val lowLightLumaThreshold: Int,
    val personGuardMinConfidence: Float,
    val clothingSimilarityThreshold: Float,
    val clothingMemoryRetentionMs: Long,
)

@Serializable
data class GameRules(
    val baseHealth: Int,
    val maxPlayersFfa: Int,
    val maxPlayersTeams: Int,
    val squadCodeLength: Int,
    val matchDurationSec: Long,
    val respawnDelayMs: Long,
    val autoReloadOnEmpty: Boolean,
    val safety: SafetyRules,
)

@Serializable
data class AttachmentSpec(
    val id: String,
    val slot: String,
    val name: String,
    val damageMult: Float = 1f,
    val rpmMult: Float = 1f,
    val magMult: Float = 1f,
    val reloadMult: Float = 1f,
    val rangeMult: Float = 1f,
    val recoilMult: Float = 1f,
    val adsSpreadMult: Float = 1f,
    val adsZoom: Float = 1f,
)

@Serializable
data class ThrowableSpec(
    val id: String,
    val name: String,
    val damage: Int,
    val radiusMeters: Float,
    val cooldownMs: Long,
    val effect: String,
)

@Serializable
data class SkinSpec(
    val id: String,
    val name: String,
    val rarity: String,
    val primaryHex: String,
    val secondaryHex: String,
    val emissiveHex: String,
    val metalness: Float,
    val roughness: Float,
)

@Serializable
data class SupplyDropSpec(
    val id: String,
    val name: String,
    val rarity: String,
    val xpCost: Int,
    val color: String,
    val guaranteedMinRarity: String,
)

@Serializable
data class WeaponSpec(
    val id: String,
    val name: String,
    val category: String,
    val damage: Int,
    val rpm: Int,
    val magSize: Int,
    val reloadMs: Long,
    val rangeMeters: Float,
    val recoil: Float,
    val spread: Float,
    val burst: Int,
    val fireMode: String,
    val unlockTier: Int,
    val accent: String,
)

@Serializable
data class SoloDroneSpec(
    val id: String,
    val name: String,
    val hp: Int,
    val speed: Float,
    val fireIntervalMs: Long,
    val damage: Int,
    val radius: Float,
    val score: Int,
    val color: String,
)

@Serializable
data class SoloBossSpec(
    val id: String,
    val name: String,
    val wave: Int,
    val hp: Int,
    val ability: String,
    val coreBonus: String,
    val color: String,
)

@Serializable
data class TagCardSpec(
    val id: String,
    val title: String,
    val subtitle: String,
    val accent: String,
)

@Serializable
data class GameSpec(
    val version: String,
    val rules: GameRules,
    val attachmentSlots: List<String>,
    val attachments: List<AttachmentSpec>,
    val throwables: List<ThrowableSpec>,
    val skins: List<SkinSpec> = emptyList(),
    val supplyDrops: List<SupplyDropSpec> = emptyList(),
    val weapons: List<WeaponSpec>,
    val soloDrones: List<SoloDroneSpec> = emptyList(),
    val soloBosses: List<SoloBossSpec> = emptyList(),
    val tagCards: List<TagCardSpec>,
)

data class EffectiveWeaponStats(
    val weaponId: String,
    val damage: Int,
    val rpm: Int,
    val minFireIntervalMs: Long,
    val magSize: Int,
    val reloadMs: Long,
    val rangeMeters: Float,
    val burst: Int,
    val adsZoom: Float,
)

object SpecEngine {
    val json = Json { ignoreUnknownKeys = true }

    fun loadFromAssets(context: Context): GameSpec {
        val raw = context.assets.open("game_spec.json").bufferedReader().use { it.readText() }
        return json.decodeFromString<GameSpec>(raw)
    }

    fun parseJson(raw: String): GameSpec = json.decodeFromString(raw)

    fun computeEffectiveStats(
        spec: GameSpec,
        weaponId: String,
        attachmentIds: List<String>,
        evenFooting: Boolean,
    ): EffectiveWeaponStats? {
        val weapon = spec.weapons.find { it.id == weaponId } ?: return null
        if (evenFooting || attachmentIds.isEmpty()) {
            val interval = max(30L, 60_000L / max(1, weapon.rpm))
            return EffectiveWeaponStats(
                weaponId = weapon.id,
                damage = weapon.damage,
                rpm = weapon.rpm,
                minFireIntervalMs = interval,
                magSize = weapon.magSize,
                reloadMs = weapon.reloadMs,
                rangeMeters = weapon.rangeMeters,
                burst = weapon.burst,
                adsZoom = 1.15f,
            )
        }

        val bySlot = LinkedHashMap<String, AttachmentSpec>()
        for (attId in attachmentIds) {
            spec.attachments.find { it.id == attId }?.let { bySlot[it.slot] = it }
        }

        var dmgMult = 1f
        var rpmMult = 1f
        var magMult = 1f
        var reloadMult = 1f
        var rangeMult = 1f
        var adsZoom = 1.15f

        for (att in bySlot.values) {
            dmgMult *= att.damageMult
            rpmMult *= att.rpmMult
            magMult *= att.magMult
            reloadMult *= att.reloadMult
            rangeMult *= att.rangeMult
            if (att.adsZoom > adsZoom) adsZoom = att.adsZoom
        }

        val rpm = max(30, (weapon.rpm * rpmMult).roundToInt())
        return EffectiveWeaponStats(
            weaponId = weapon.id,
            damage = max(1, (weapon.damage * dmgMult).roundToInt()),
            rpm = rpm,
            minFireIntervalMs = max(30L, 60_000L / rpm),
            magSize = max(1, (weapon.magSize * magMult).roundToInt()),
            reloadMs = max(400L, (weapon.reloadMs * reloadMult).roundToInt().toLong()),
            rangeMeters = weapon.rangeMeters * rangeMult,
            burst = weapon.burst,
            adsZoom = adsZoom,
        )
    }

    fun xpToTier(xp: Int): Int = max(1, xp / 180 + 1)
}
