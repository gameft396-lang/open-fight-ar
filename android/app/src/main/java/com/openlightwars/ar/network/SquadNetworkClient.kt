package com.openlightwars.ar.network

import com.openlightwars.ar.model.RgbColor
import com.openlightwars.ar.model.SpecEngine
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.decodeFromJsonElement
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.util.concurrent.TimeUnit

@Serializable
data class PlayerSnapshot(
    val id: String,
    val name: String,
    val team: String,
    val health: Int,
    val maxHealth: Int,
    val ammo: Int,
    val maxAmmo: Int,
    val reloading: Boolean = false,
    val kills: Int,
    val deaths: Int,
    val assists: Int = 0,
    val score: Int,
    val alive: Boolean,
    val weaponId: String,
    val skinId: String = "skin_tactical",
    val tagCardId: String,
    val jerseyRgb: RgbColor,
    val isHost: Boolean,
)

@Serializable
data class RoomSnapshot(
    val code: String,
    val mode: String,
    val evenFooting: Boolean,
    val status: String,
    val durationSec: Long,
    val remainingSec: Long,
    val players: List<PlayerSnapshot>,
)

@Serializable
data class PodiumEntry(
    val rank: Int,
    val playerId: String,
    val name: String,
    val team: String,
    val kills: Int,
    val deaths: Int,
    val score: Int,
    val tagCardId: String,
)

@Serializable
data class LeaderboardEntry(
    val playerName: String,
    val mode: String,
    val score: Int,
    val waveReached: Int,
    val kills: Int,
    val weaponId: String,
    val recordedAtMs: Long,
)

sealed class ServerEvent {
    data class Welcome(val playerId: String, val room: RoomSnapshot) : ServerEvent()
    data class RoomState(val room: RoomSnapshot) : ServerEvent()
    data class MatchStarted(val room: RoomSnapshot) : ServerEvent()
    data class ShotFired(val shooterId: String, val ammoRemaining: Int) : ServerEvent()
    data class PlayerHit(val attackerId: String, val targetId: String, val damage: Int, val targetHealth: Int) : ServerEvent()
    data class PlayerTagged(
        val attackerId: String,
        val attackerName: String,
        val targetId: String,
        val targetName: String,
        val weaponId: String,
        val tagCardId: String,
        val respawnDelayMs: Long,
    ) : ServerEvent()
    data class PlayerRespawned(val playerId: String, val health: Int, val ammo: Int) : ServerEvent()
    data class PlayerReloaded(val playerId: String, val ammo: Int) : ServerEvent()
    data class ReloadStarted(val playerId: String, val reloadMs: Long) : ServerEvent()
    data class GadgetTriggered(val attackerId: String, val affectedIds: List<String>, val effect: String) : ServerEvent()
    data class MatchEnded(val room: RoomSnapshot, val podium: List<PodiumEntry>) : ServerEvent()
    data class ErrorMsg(val message: String) : ServerEvent()
}

class SquadNetworkClient {
    private val http = OkHttpClient.Builder()
        .connectTimeout(6, TimeUnit.SECONDS)
        .readTimeout(10, TimeUnit.SECONDS)
        .build()

    private var ws: WebSocket? = null

    // HTTPS/WSS only: plain http/ws server URLs are upgraded, never used as-is.
    private fun secureBaseUrl(baseUrl: String): String {
        val clean = baseUrl.trim().trimEnd('/')
        return when {
            clean.startsWith("https://") -> clean
            clean.startsWith("http://") -> "https://" + clean.removePrefix("http://")
            clean.startsWith("wss://") -> "https://" + clean.removePrefix("wss://").removeSuffix("/ws")
            clean.startsWith("ws://") -> "https://" + clean.removePrefix("ws://").removeSuffix("/ws")
            else -> "https://$clean"
        }
    }

    private fun toWsUrl(baseUrl: String): String =
        secureBaseUrl(baseUrl).replaceFirst("https://", "wss://") + "/ws"

    suspend fun checkHealth(baseUrl: String): Boolean = withContext(Dispatchers.IO) {
        try {
            val req = Request.Builder().url("${secureBaseUrl(baseUrl)}/api/health").get().build()
            http.newCall(req).execute().use { it.isSuccessful }
        } catch (_: Exception) {
            false
        }
    }

    suspend fun fetchLeaderboard(baseUrl: String): List<LeaderboardEntry> = withContext(Dispatchers.IO) {
        try {
            val req = Request.Builder().url("${secureBaseUrl(baseUrl)}/api/leaderboard").get().build()
            http.newCall(req).execute().use { res ->
                val body = res.body?.string() ?: return@withContext emptyList()
                SpecEngine.json.decodeFromString<List<LeaderboardEntry>>(body)
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    suspend fun submitScore(
        baseUrl: String,
        playerName: String,
        mode: String,
        score: Int,
        waveReached: Int,
        kills: Int,
        weaponId: String,
    ) = withContext(Dispatchers.IO) {
        try {
            val payload = buildJsonObject {
                put("playerName", JsonPrimitive(playerName))
                put("mode", JsonPrimitive(mode))
                put("score", JsonPrimitive(score))
                put("waveReached", JsonPrimitive(waveReached))
                put("kills", JsonPrimitive(kills))
                put("weaponId", JsonPrimitive(weaponId))
            }
            val body = payload.toString().toRequestBody("application/json".toMediaType())
            val req = Request.Builder().url("${secureBaseUrl(baseUrl)}/api/leaderboard").post(body).build()
            http.newCall(req).execute().close()
        } catch (_: Exception) {
        }
    }

    fun connect(
        baseUrl: String,
        onState: (String) -> Unit,
        onEvent: (ServerEvent) -> Unit,
    ) {
        disconnect()
        onState("connecting")
        val req = Request.Builder().url(toWsUrl(baseUrl)).build()
        ws = http.newWebSocket(
            req,
            object : WebSocketListener() {
                override fun onOpen(webSocket: WebSocket, response: Response) {
                    onState("open")
                }

                override fun onMessage(webSocket: WebSocket, text: String) {
                    parseEvent(text)?.let(onEvent)
                }

                override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                    onState("closed")
                }

                override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                    onState("closed")
                }
            }
        )
    }

    fun send(payload: JsonObject) {
        ws?.send(SpecEngine.json.encodeToString(JsonElement.serializer(), payload))
    }

    fun createRoom(
        playerName: String,
        mode: String,
        evenFooting: Boolean,
        weaponId: String,
        attachments: List<String>,
        skinId: String,
        tagCardId: String,
        jerseyRgb: RgbColor,
    ) {
        send(
            buildJsonObject {
                put("type", JsonPrimitive("create_room"))
                put("player_name", JsonPrimitive(playerName))
                put("mode", JsonPrimitive(mode))
                put("even_footing", JsonPrimitive(evenFooting))
                put("weapon_id", JsonPrimitive(weaponId))
                put("attachments", buildJsonArray { attachments.forEach { add(JsonPrimitive(it)) } })
                put("skin_id", JsonPrimitive(skinId))
                put("tag_card_id", JsonPrimitive(tagCardId))
                put(
                    "jersey_rgb",
                    buildJsonObject {
                        put("r", JsonPrimitive(jerseyRgb.r))
                        put("g", JsonPrimitive(jerseyRgb.g))
                        put("b", JsonPrimitive(jerseyRgb.b))
                    }
                )
            }
        )
    }

    fun joinRoom(
        code: String,
        playerName: String,
        weaponId: String,
        attachments: List<String>,
        skinId: String,
        tagCardId: String,
        jerseyRgb: RgbColor,
    ) {
        send(
            buildJsonObject {
                put("type", JsonPrimitive("join_room"))
                put("code", JsonPrimitive(code))
                put("player_name", JsonPrimitive(playerName))
                put("weapon_id", JsonPrimitive(weaponId))
                put("attachments", buildJsonArray { attachments.forEach { add(JsonPrimitive(it)) } })
                put("skin_id", JsonPrimitive(skinId))
                put("tag_card_id", JsonPrimitive(tagCardId))
                put(
                    "jersey_rgb",
                    buildJsonObject {
                        put("r", JsonPrimitive(jerseyRgb.r))
                        put("g", JsonPrimitive(jerseyRgb.g))
                        put("b", JsonPrimitive(jerseyRgb.b))
                    }
                )
            }
        )
    }

    fun startMatch() = send(buildJsonObject { put("type", JsonPrimitive("start_match")) })
    fun leaveRoom() = send(buildJsonObject { put("type", JsonPrimitive("leave_room")) })
    fun reload() = send(buildJsonObject { put("type", JsonPrimitive("reload")) })

    fun updateLoadout(
        weaponId: String,
        attachments: List<String>,
        skinId: String,
        tagCardId: String,
        jerseyRgb: RgbColor,
    ) {
        send(
            buildJsonObject {
                put("type", JsonPrimitive("update_loadout"))
                put("weapon_id", JsonPrimitive(weaponId))
                put("attachments", buildJsonArray { attachments.forEach { add(JsonPrimitive(it)) } })
                put("skin_id", JsonPrimitive(skinId))
                put("tag_card_id", JsonPrimitive(tagCardId))
                put(
                    "jersey_rgb",
                    buildJsonObject {
                        put("r", JsonPrimitive(jerseyRgb.r))
                        put("g", JsonPrimitive(jerseyRgb.g))
                        put("b", JsonPrimitive(jerseyRgb.b))
                    }
                )
            }
        )
    }

    fun fire(
        seq: Long,
        targetId: String?,
        poseConfidence: Float,
        rgb: RgbColor?,
        distanceMeters: Float,
        pelletsHit: Int,
    ) {
        send(
            buildJsonObject {
                put("type", JsonPrimitive("fire"))
                put("seq", JsonPrimitive(seq))
                if (targetId != null) put("target_player_id", JsonPrimitive(targetId))
                put("detected_pose_confidence", JsonPrimitive(poseConfidence))
                if (rgb != null) {
                    put(
                        "target_clothing_rgb",
                        buildJsonObject {
                            put("r", JsonPrimitive(rgb.r))
                            put("g", JsonPrimitive(rgb.g))
                            put("b", JsonPrimitive(rgb.b))
                        }
                    )
                }
                put("distance_meters", JsonPrimitive(distanceMeters))
                put("pellets_hit", JsonPrimitive(pelletsHit))
            }
        )
    }

    fun throwGadget(gadgetId: String, targetIds: List<String>) {
        send(
            buildJsonObject {
                put("type", JsonPrimitive("throw_gadget"))
                put("gadget_id", JsonPrimitive(gadgetId))
                put("target_player_ids", buildJsonArray { targetIds.forEach { add(JsonPrimitive(it)) } })
            }
        )
    }

    fun disconnect() {
        ws?.close(1000, "client_exit")
        ws = null
    }

    private fun parseEvent(raw: String): ServerEvent? {
        return try {
            val obj = SpecEngine.json.parseToJsonElement(raw).jsonObject
            when (obj["type"]?.jsonPrimitive?.content) {
                "welcome" -> ServerEvent.Welcome(
                    obj["player_id"]!!.jsonPrimitive.content,
                    SpecEngine.json.decodeFromJsonElement(obj["room"]!!)
                )
                "room_state" -> ServerEvent.RoomState(SpecEngine.json.decodeFromJsonElement(obj["room"]!!))
                "match_started" -> ServerEvent.MatchStarted(SpecEngine.json.decodeFromJsonElement(obj["room"]!!))
                "shot_fired" -> ServerEvent.ShotFired(
                    obj["shooter_id"]!!.jsonPrimitive.content,
                    obj["ammo_remaining"]!!.jsonPrimitive.int,
                )
                "player_hit" -> ServerEvent.PlayerHit(
                    obj["attacker_id"]!!.jsonPrimitive.content,
                    obj["target_id"]!!.jsonPrimitive.content,
                    obj["damage"]!!.jsonPrimitive.int,
                    obj["target_health"]!!.jsonPrimitive.int,
                )
                "player_tagged" -> ServerEvent.PlayerTagged(
                    obj["attacker_id"]!!.jsonPrimitive.content,
                    obj["attacker_name"]!!.jsonPrimitive.content,
                    obj["target_id"]!!.jsonPrimitive.content,
                    obj["target_name"]!!.jsonPrimitive.content,
                    obj["weapon_id"]!!.jsonPrimitive.content,
                    obj["tag_card_id"]!!.jsonPrimitive.content,
                    obj["respawn_delay_ms"]!!.jsonPrimitive.content.toLong(),
                )
                "player_respawned" -> ServerEvent.PlayerRespawned(
                    obj["player_id"]!!.jsonPrimitive.content,
                    obj["health"]!!.jsonPrimitive.int,
                    obj["ammo"]!!.jsonPrimitive.int,
                )
                "reload_started" -> ServerEvent.ReloadStarted(
                    obj["player_id"]!!.jsonPrimitive.content,
                    obj["reload_ms"]!!.jsonPrimitive.content.toLong(),
                )
                "player_reloaded" -> ServerEvent.PlayerReloaded(
                    obj["player_id"]!!.jsonPrimitive.content,
                    obj["ammo"]!!.jsonPrimitive.int,
                )
                "gadget_triggered" -> {
                    val arr = obj["affected_player_ids"] as? JsonArray
                    val ids = arr?.map { it.jsonPrimitive.content } ?: emptyList()
                    ServerEvent.GadgetTriggered(
                        obj["attacker_id"]!!.jsonPrimitive.content,
                        ids,
                        obj["effect"]!!.jsonPrimitive.content,
                    )
                }
                "match_ended" -> ServerEvent.MatchEnded(
                    SpecEngine.json.decodeFromJsonElement(obj["room"]!!),
                    SpecEngine.json.decodeFromJsonElement(obj["podium"]!!),
                )
                "error" -> ServerEvent.ErrorMsg(obj["message"]?.jsonPrimitive?.content ?: "Server error")
                else -> null
            }
        } catch (_: Exception) {
            null
        }
    }
}
