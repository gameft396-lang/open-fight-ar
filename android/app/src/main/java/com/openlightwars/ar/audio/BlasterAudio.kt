package com.openlightwars.ar.audio

import android.content.Context
import android.media.AudioAttributes
import android.media.SoundPool
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import com.openlightwars.ar.R

class BlasterAudio(context: Context) {
    private val vibrator: Vibrator? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        (context.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as? VibratorManager)?.defaultVibrator
    } else {
        @Suppress("DEPRECATION")
        context.getSystemService(Context.VIBRATOR_SERVICE) as? Vibrator
    }

    private val soundPool = SoundPool.Builder()
        .setMaxStreams(8)
        .setAudioAttributes(
            AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_GAME)
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                .build()
        )
        .build()

    private val ak47Shot = soundPool.load(context, R.raw.ak47_shot, 1)
    private val ak47Silenced = soundPool.load(context, R.raw.ak47_silenced, 1)
    private val ak47Reload = soundPool.load(context, R.raw.ak47_reload, 1)
    private val ak47Click = soundPool.load(context, R.raw.ak47_click, 1)
    private val awpShot = soundPool.load(context, R.raw.awp_shot, 1)
    private val awpReload = soundPool.load(context, R.raw.awp_reload, 1)
    private val deagleShot = soundPool.load(context, R.raw.deagle_shot, 1)
    private val deagleSilenced = soundPool.load(context, R.raw.deagle_silenced, 1)
    private val deagleReload = soundPool.load(context, R.raw.deagle_reload, 1)
    private val mp5Shot = soundPool.load(context, R.raw.mp5_shot, 1)
    private val remingtonShot = soundPool.load(context, R.raw.remington_shot, 1)
    private val remingtonReload = soundPool.load(context, R.raw.remington_reload, 1)
    private val rpgShot = soundPool.load(context, R.raw.rpg_shot, 1)
    private val explosion = soundPool.load(context, R.raw.explosion, 1)
    private val flashbangBoom = soundPool.load(context, R.raw.flashbang_boom, 1)
    private val smokeHiss = soundPool.load(context, R.raw.smoke_hiss, 1)

    fun playShot(
        category: String,
        hapticsEnabled: Boolean,
        weaponId: String = "",
        suppressed: Boolean = false,
    ) {
        val (soundId, rate) = when {
            weaponId.contains("sniper") || weaponId.contains("dmr") ->
                awpShot to if (weaponId.contains("dmr")) 1.12f else 1.0f
            weaponId == "heavy_havoc" -> rpgShot to 1.0f
            suppressed || weaponId == "rifle_aurora" ->
                (if (category == "pistol") deagleSilenced else ak47Silenced) to 1.0f
            category == "pistol" ->
                deagleShot to if (weaponId == "pistol_magnum") 0.88f else 1.08f
            category == "smg" -> mp5Shot to 1.0f
            category == "shotgun" -> remingtonShot to 1.0f
            category == "heavy" -> ak47Shot to 0.86f
            else -> ak47Shot to 1.0f
        }
        soundPool.play(soundId, 0.9f, 0.9f, 1, 0, rate)
        if (hapticsEnabled) {
            val dur = if (category == "heavy" || category == "shotgun") 40L else 18L
            vibrator?.vibrate(VibrationEffect.createOneShot(dur, VibrationEffect.DEFAULT_AMPLITUDE))
        }
    }

    fun playHitMarker() = soundPool.play(ak47Click, 0.6f, 0.6f, 1, 0, 1.15f)
    fun playElimination() = soundPool.play(explosion, 0.8f, 0.8f, 1, 0, 1.1f)
    fun playReload(category: String = "rifle") {
        val id = when (category) {
            "pistol" -> deagleReload
            "shotgun" -> remingtonReload
            else -> ak47Reload
        }
        soundPool.play(id, 0.85f, 0.85f, 1, 0, 1.0f)
    }
    fun playCooldownPurge() = soundPool.play(smokeHiss, 0.7f, 0.7f, 1, 0, 1.3f)
    fun playFlashbang() = soundPool.play(flashbangBoom, 0.85f, 0.85f, 1, 0, 1.0f)
    fun playCrateOpen() = soundPool.play(awpReload, 0.8f, 0.8f, 1, 0, 1.05f)
}
