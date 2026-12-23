package com.openlightwars.ar

import com.openlightwars.ar.model.RgbColor
import com.openlightwars.ar.model.SpecEngine
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class SpecAndCombatTest {
    @Test
    fun canonicalSpecLoads23WeaponsAndEvenFootingWorks() {
        val specFile = File("../../shared/game_spec.json").let {
            if (it.exists()) it else File("../shared/game_spec.json")
        }
        val spec = SpecEngine.parseJson(specFile.readText())
        assertEquals(23, spec.weapons.size)
        assertEquals(500, spec.rules.baseHealth)

        val modded = SpecEngine.computeEffectiveStats(
            spec,
            "rifle_caracal",
            listOf("barrel_heavy", "mag_ext", "perk_overclock"),
            evenFooting = false,
        )!!
        val even = SpecEngine.computeEffectiveStats(
            spec,
            "rifle_caracal",
            listOf("barrel_heavy", "mag_ext", "perk_overclock"),
            evenFooting = true,
        )!!
        assertTrue(modded.damage > even.damage)
        assertEquals(68, even.damage)
        assertEquals(30, even.magSize)
    }

    @Test
    fun jerseySimilarityRejectsMismatch() {
        val cyan = RgbColor(56, 189, 248)
        val nearCyan = RgbColor(64, 180, 240)
        val red = RgbColor(235, 30, 30)
        assertTrue(cyan.similarity(nearCyan) > 0.9f)
        assertTrue(cyan.similarity(red) < 0.45f)
    }
}
