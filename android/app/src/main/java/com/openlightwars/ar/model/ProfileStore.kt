package com.openlightwars.ar.model

import android.content.Context
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString

val STARTER_WEAPONS = setOf(
    "pistol_spark",
    "smg_kestrel",
    "rifle_vanguard",
    "shotgun_breacher",
)

fun getWeaponCoinCost(weapon: WeaponSpec): Int {
    if (STARTER_WEAPONS.contains(weapon.id) || weapon.unlockTier <= 3) return 0
    return weapon.unlockTier * 25
}

val CALLSIGN_PREFIXES = listOf(
    "Viper", "Kestrel", "Orion", "Nova", "Specter", "Talon",
    "Apex", "Pulse", "Falcon", "Lynx", "Cobra", "Rogue",
)

fun generateUniqueCallsign(): String {
    val prefix = CALLSIGN_PREFIXES.random()
    val num = (100..999).random()
    return "$prefix-$num"
}

@Serializable
data class PlayerProfile(
    val playerName: String = generateUniqueCallsign(),
    val serverUrl: String = "https://play.openlightwars.workers.dev",
    val xp: Int = 0,
    val coins: Int = 0,
    val selectedWeaponId: String = "rifle_vanguard",
    val selectedSkinId: String = "skin_tactical",
    val selectedTagCardId: String = "card_shaka",
    val selectedGadgetId: String = "cooldown_device",
    val selectedAttachments: Map<String, String> = emptyMap(),
    val unlockedWeapons: Set<String> = STARTER_WEAPONS,
    val unlockedSkins: Set<String> = setOf("skin_tactical"),
    val unlockedAttachments: Set<String> = setOf("optic_holo", "muzzle_comp", "mag_fast", "grip_tac"),
    val unlockedTagCards: Set<String> = setOf("card_shaka", "card_neon"),
    val jerseyRgb: RgbColor = RgbColor(56, 189, 248),
    val hideFlashes: Boolean = false,
    val hapticsEnabled: Boolean = true,
    val language: String = "en",
)

object ProfileStore {
    private const val PREFS_NAME = "openlightwars_prefs_v2"
    private const val KEY_PROFILE = "profile_json"

    fun load(context: Context): PlayerProfile {
        val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
        val raw = prefs.getString(KEY_PROFILE, null)
        if (raw == null) {
            val fresh = PlayerProfile()
            save(context, fresh)
            return fresh
        }
        return try {
            val decoded = SpecEngine.json.decodeFromString<PlayerProfile>(raw)
            if (decoded.playerName.isBlank() || decoded.playerName == "Striker-01") {
                val migrated = decoded.copy(playerName = generateUniqueCallsign())
                save(context, migrated)
                migrated
            } else {
                decoded
            }
        } catch (_: Exception) {
            PlayerProfile()
        }
    }

    fun save(context: Context, profile: PlayerProfile) {
        val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
        prefs.edit().putString(KEY_PROFILE, SpecEngine.json.encodeToString(profile)).apply()
    }
}
