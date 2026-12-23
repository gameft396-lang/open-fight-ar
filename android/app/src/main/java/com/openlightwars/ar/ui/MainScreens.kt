package com.openlightwars.ar.ui

import android.content.Intent
import android.net.Uri

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.Image
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Build
import androidx.compose.material.icons.filled.CardGiftcard
import androidx.compose.material.icons.filled.Leaderboard
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.openlightwars.ar.R
import com.openlightwars.ar.audio.BlasterAudio
import com.openlightwars.ar.model.GameSpec
import com.openlightwars.ar.model.PlayerProfile
import com.openlightwars.ar.model.ProfileStore
import com.openlightwars.ar.model.RgbColor
import com.openlightwars.ar.model.SpecEngine
import com.openlightwars.ar.model.getWeaponCoinCost
import com.openlightwars.ar.network.LeaderboardEntry
import com.openlightwars.ar.network.PodiumEntry
import com.openlightwars.ar.network.RoomSnapshot
import com.openlightwars.ar.network.ServerEvent
import com.openlightwars.ar.network.SquadNetworkClient
import com.openlightwars.ar.update.UpdateCheckerDialog
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

// Premium dark-navy neon theme (ChatGPT Main Menu reference, Part 1)
private val LightBg = Color(0xFF050B1A)
private val LightCard = Color(0xFF0B1730)
private val LightBorder = Color(0xFF164E63)
private val TextPrimary = Color(0xFFF8FAFC)
private val TextMuted = Color(0xFF94A3B8)
private val AccentBlue = Color(0xFF22D3EE)
private val NeonEmerald = Color(0xFF10E07A)
private val GoldCoin = Color(0xFFFBBF24)

@Composable
fun OpenLightWarsApp() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val spec: GameSpec = remember { SpecEngine.loadFromAssets(context) }
    val network = remember { SquadNetworkClient() }
    val audio = remember { BlasterAudio(context) }

    var tab by remember { mutableIntStateOf(0) }
    var profile by remember { mutableStateOf(ProfileStore.load(context)) }

    var wsState by remember { mutableStateOf("closed") }
    var room by remember { mutableStateOf<RoomSnapshot?>(null) }
    var playerId by remember { mutableStateOf<String?>(null) }
    var podium by remember { mutableStateOf<List<PodiumEntry>?>(null) }
    var lastEvent by remember { mutableStateOf<ServerEvent?>(null) }
    var leaderboard by remember { mutableStateOf<List<LeaderboardEntry>>(emptyList()) }
    var arenaMode by remember { mutableStateOf<String?>(null) }
    var showSplash by remember { mutableStateOf(true) }
    LaunchedEffect(Unit) { delay(1600); showSplash = false }
    if (showSplash) {
        Box(Modifier.fillMaxSize().background(LightBg), contentAlignment = Alignment.Center) {
            Image(painterResource(R.drawable.ic_launcher_foreground), "Open Fight", Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
            Column(Modifier.align(Alignment.BottomCenter).padding(bottom = 64.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Text("OPEN FIGHT", color = TextPrimary, fontWeight = FontWeight.Black, fontSize = 38.sp, letterSpacing = 3.sp)
                Text("AR LASER TAG ARENA", color = NeonEmerald, fontWeight = FontWeight.Bold, letterSpacing = 4.sp, fontSize = 12.sp)
                Spacer(Modifier.height(16.dp))
                LinearProgressIndicator(color = NeonEmerald, trackColor = Color(0xFF1E293B))
            }
        }
        return
    }

    // Auto-update: popup when a newer GitHub Release exists.
    UpdateCheckerDialog()

    fun updateProfile(next: PlayerProfile) {
        profile = next
        ProfileStore.save(context, next)
        if (room?.status == "lobby" && wsState == "open") {
            network.updateLoadout(
                weaponId = next.selectedWeaponId,
                attachments = next.selectedAttachments.values.toList(),
                skinId = next.selectedSkinId,
                tagCardId = next.selectedTagCardId,
                jerseyRgb = next.jerseyRgb,
            )
        }
    }

    fun connectWs() {
        network.connect(
            profile.serverUrl,
            onState = { wsState = it },
            onEvent = { ev ->
                lastEvent = ev
                when (ev) {
                    is ServerEvent.Welcome -> {
                        playerId = ev.playerId
                        room = ev.room
                        podium = null
                    }
                    is ServerEvent.RoomState -> room = ev.room
                    is ServerEvent.MatchStarted -> {
                        room = ev.room
                        podium = null
                        arenaMode = "squad"
                    }
                    is ServerEvent.ShotFired -> {
                        room = room?.let { r ->
                            r.copy(players = r.players.map { p ->
                                if (p.id == ev.shooterId) p.copy(ammo = ev.ammoRemaining) else p
                            })
                        }
                    }
                    is ServerEvent.ReloadStarted -> {
                        room = room?.let { r ->
                            r.copy(players = r.players.map { p ->
                                if (p.id == ev.playerId) p.copy(reloading = true) else p
                            })
                        }
                    }
                    is ServerEvent.PlayerReloaded -> {
                        room = room?.let { r ->
                            r.copy(players = r.players.map { p ->
                                if (p.id == ev.playerId) p.copy(reloading = false, ammo = ev.ammo) else p
                            })
                        }
                    }
                    is ServerEvent.PlayerHit -> {
                        room = room?.let { r ->
                            r.copy(players = r.players.map { p ->
                                if (p.id == ev.targetId) p.copy(health = ev.targetHealth, alive = ev.targetHealth > 0) else p
                            })
                        }
                    }
                    is ServerEvent.PlayerTagged -> {
                        room = room?.let { r ->
                            r.copy(players = r.players.map { p ->
                                when (p.id) {
                                    ev.targetId -> p.copy(health = 0, alive = false, deaths = p.deaths + 1)
                                    ev.attackerId -> p.copy(kills = p.kills + 1, score = p.score + 100)
                                    else -> p
                                }
                            })
                        }
                    }
                    is ServerEvent.PlayerRespawned -> {
                        room = room?.let { r ->
                            r.copy(players = r.players.map { p ->
                                if (p.id == ev.playerId) p.copy(alive = true, health = ev.health, ammo = ev.ammo, reloading = false) else p
                            })
                        }
                    }
                    is ServerEvent.MatchEnded -> {
                        room = ev.room
                        podium = ev.podium
                        arenaMode = null
                        val me = ev.room.players.find { it.id == playerId }
                        if (me != null && (me.kills > 0 || me.score > 0)) {
                            val earnedCoins = ((me.score + me.kills * 40) / 8).coerceAtLeast(15)
                            val earnedXp = (me.score / 5 + me.kills * 30).coerceAtLeast(25)
                            updateProfile(profile.copy(xp = profile.xp + earnedXp, coins = profile.coins + earnedCoins))
                        }
                    }
                    else -> Unit
                }
            },
        )
    }

    LaunchedEffect(tab) {
        if (tab == 3) {
            leaderboard = network.fetchLeaderboard(profile.serverUrl)
        }
    }

    if (arenaMode != null) {
        ArArenaScreen(
            mode = arenaMode!!,
            spec = spec,
            weaponId = profile.selectedWeaponId,
            attachmentIds = profile.selectedAttachments.values.toList(),
            skinId = profile.selectedSkinId,
            gadgetId = profile.selectedGadgetId,
            hideFlashes = profile.hideFlashes,
            hapticsEnabled = profile.hapticsEnabled,
            room = room,
            playerId = playerId,
            network = network,
            lastEvent = lastEvent,
            onExit = { score, kills, wave ->
                val wasSolo = arenaMode == "solo"
                arenaMode = null
                if (wasSolo && (score > 0 || kills > 0)) {
                    val gainedXp = (score / 10).coerceAtLeast(20)
                    val gainedCoins = (score / 15).coerceAtLeast(10)
                    updateProfile(profile.copy(xp = profile.xp + gainedXp, coins = profile.coins + gainedCoins))
                    scope.launch {
                        network.submitScore(
                            profile.serverUrl,
                            profile.playerName,
                            "solo",
                            score,
                            wave,
                            kills,
                            profile.selectedWeaponId,
                        )
                    }
                }
            },
        )
        return
    }

    val bn = profile.language == "bn"
    val navItems = listOf(
        (if (bn) "খেলুন" else "Play") to Icons.Default.PlayArrow,
        (if (bn) "বন্দুক" else "Gunsmith") to Icons.Default.Build,
        (if (bn) "বাক্স" else "Chests") to Icons.Default.CardGiftcard,
        (if (bn) "র‍্যাংক" else "Ranks") to Icons.Default.Leaderboard,
        (if (bn) "সেটিংস" else "Settings") to Icons.Default.Settings,
    )

    Scaffold(
        containerColor = LightBg,
        bottomBar = {
            NavigationBar(containerColor = LightCard) {
                navItems.forEachIndexed { idx, (label, icon) ->
                    NavigationBarItem(
                        selected = tab == idx,
                        onClick = { tab = idx },
                        icon = {
                            Icon(
                                icon,
                                contentDescription = label,
                                tint = if (tab == idx) NeonEmerald else TextMuted,
                            )
                        },
                        label = { Text(label, fontSize = 11.sp, color = if (tab == idx) NeonEmerald else TextMuted) },
                    )
                }
            }
        },
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
                .padding(16.dp)
                .verticalScroll(rememberScrollState()),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column {
                    Text("OPEN FIGHT", color = TextPrimary, fontWeight = FontWeight.Black, fontSize = 26.sp, letterSpacing = 2.sp)
                    Text("AR LASER TAG ARENA", color = NeonEmerald, fontWeight = FontWeight.Bold, fontSize = 11.sp, letterSpacing = 3.sp)
                    Text(
                        "Tier ${SpecEngine.xpToTier(profile.xp)} • ${profile.xp} XP • ${profile.coins} COINS",
                        color = GoldCoin,
                        fontWeight = FontWeight.Bold,
                        fontSize = 12.sp,
                    )
                }
                Text(
                    wsState.uppercase(),
                    color = if (wsState == "open") Color(0xFF059669) else Color(0xFFD97706),
                    fontWeight = FontWeight.Bold,
                    fontSize = 12.sp,
                )
            }

            if (tab == 0) {
                Box(
                    modifier = Modifier.fillMaxWidth().height(210.dp)
                        .clip(RoundedCornerShape(24.dp))
                        .border(1.dp, NeonEmerald.copy(alpha = 0.55f), RoundedCornerShape(24.dp)),
                ) {
                    Image(
                        painter = painterResource(R.drawable.ic_launcher_foreground),
                        contentDescription = "Open Fight laser blaster",
                        contentScale = ContentScale.Crop,
                        modifier = Modifier.fillMaxSize(),
                    )
                    Box(
                        modifier = Modifier.fillMaxSize().background(
                            Brush.verticalGradient(listOf(Color.Transparent, LightBg.copy(alpha = 0.88f)))
                        )
                    )
                    Column(modifier = Modifier.align(Alignment.BottomStart).padding(16.dp)) {
                        Text("YOUR PHONE. YOUR BLASTER.", color = TextPrimary, fontWeight = FontWeight.Black, fontSize = 18.sp)
                        Text("Solo drones • Squad rooms • 23 guns", color = AccentBlue, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }

            when (tab) {
                0 -> PlayTab(
                    playerName = profile.playerName,
                    wsState = wsState,
                    room = room,
                    playerId = playerId,
                    podium = podium,
                    onLaunchSolo = { arenaMode = "solo" },
                    onConnect = { connectWs() },
                    onCreateRoom = { mode, even ->
                        network.createRoom(
                            profile.playerName,
                            mode,
                            even,
                            profile.selectedWeaponId,
                            profile.selectedAttachments.values.toList(),
                            profile.selectedSkinId,
                            profile.selectedTagCardId,
                            profile.jerseyRgb,
                        )
                    },
                    onJoinRoom = { code ->
                        network.joinRoom(
                            code,
                            profile.playerName,
                            profile.selectedWeaponId,
                            profile.selectedAttachments.values.toList(),
                            profile.selectedSkinId,
                            profile.selectedTagCardId,
                            profile.jerseyRgb,
                        )
                    },
                    onStartMatch = { network.startMatch() },
                    onLeaveRoom = {
                        network.leaveRoom()
                        room = null
                    },
                    onClearPodium = {
                        podium = null
                        room = null
                    },
                )
                1 -> GunsmithTab(
                    spec = spec,
                    profile = profile,
                    audio = audio,
                    onUpdateProfile = ::updateProfile,
                )
                2 -> DropsTab(
                    spec = spec,
                    profile = profile,
                    audio = audio,
                    onUpdateProfile = ::updateProfile,
                )
                3 -> LeaderboardTab(entries = leaderboard, onRefresh = {
                    scope.launch { leaderboard = network.fetchLeaderboard(profile.serverUrl) }
                })
                4 -> SettingsTab(
                    profile = profile,
                    onUpdateProfile = ::updateProfile,
                )
            }
        }
    }
}

@Composable
private fun PlayTab(
    playerName: String,
    wsState: String,
    room: RoomSnapshot?,
    playerId: String?,
    podium: List<PodiumEntry>?,
    onLaunchSolo: () -> Unit,
    onConnect: () -> Unit,
    onCreateRoom: (mode: String, evenFooting: Boolean) -> Unit,
    onJoinRoom: (String) -> Unit,
    onStartMatch: () -> Unit,
    onLeaveRoom: () -> Unit,
    onClearPodium: () -> Unit,
) {
    var joinCode by remember { mutableStateOf("") }
    var hostMode by remember { mutableStateOf("ffa") }
    var evenFooting by remember { mutableStateOf(true) }

    CardBox {
        Text("SOLO AR DRONE & BOSS WAVES", color = AccentBlue, fontWeight = FontWeight.Bold, fontSize = 12.sp)
        Text("Battle 5 drone types + 11 bosses in your room to earn Coins & XP.", color = TextMuted, fontSize = 13.sp)
        Spacer(Modifier.height(4.dp))
        Button(
            onClick = onLaunchSolo,
            modifier = Modifier.fillMaxWidth().height(54.dp),
            shape = RoundedCornerShape(16.dp),
            colors = ButtonDefaults.buttonColors(containerColor = NeonEmerald, contentColor = Color(0xFF04150B)),
        ) {
            Text("▶  PLAY SOLO AR", fontWeight = FontWeight.Black, fontSize = 16.sp, letterSpacing = 1.sp)
        }
    }

    if (podium != null && room != null) {
        CardBox {
            Text("VICTORY PODIUM — ${room.code}", color = GoldCoin, fontWeight = FontWeight.Black)
            podium.forEach { e ->
                Text("#${e.rank} ${e.name} — ${e.score} PTS (${e.kills}K/${e.deaths}D)", color = TextPrimary)
            }
            Button(onClick = onClearPodium, modifier = Modifier.fillMaxWidth()) { Text("Done") }
        }
        return
    }

    if (room != null) {
        val me = room.players.find { it.id == playerId }
        CardBox {
            Text("SQUAD CODE: ${room.code}", color = GoldCoin, fontWeight = FontWeight.Black, fontSize = 20.sp)
            Text("${room.mode.uppercase()} • Even Footing: ${room.evenFooting}", color = TextMuted, fontSize = 12.sp)
            room.players.forEach { p ->
                Text("• ${p.name}${if (p.isHost) " (HOST)" else ""} — ${p.weaponId}", color = TextPrimary, fontSize = 13.sp)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (me?.isHost == true) {
                    Button(onClick = onStartMatch) { Text("Start Match") }
                }
                OutlinedButton(onClick = onLeaveRoom) { Text("Leave") }
            }
        }
        return
    }

    CardBox {
        Text("SQUAD MULTIPLAYER ($playerName)", color = TextPrimary, fontWeight = FontWeight.Bold)
        if (wsState != "open") {
            Button(onClick = onConnect, modifier = Modifier.fillMaxWidth()) { Text("Connect to Server") }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(selected = hostMode == "ffa", onClick = { hostMode = "ffa" }, label = { Text("FFA (4P)") })
            FilterChip(selected = hostMode == "teams", onClick = { hostMode = "teams" }, label = { Text("Teams 3v3") })
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = evenFooting, onCheckedChange = { evenFooting = it })
            Text("Even Footing (Base Stats)", color = TextPrimary, fontSize = 13.sp)
        }
        Button(onClick = { onCreateRoom(hostMode, evenFooting) }, enabled = wsState == "open", modifier = Modifier.fillMaxWidth()) {
            Text("Host Squad Room")
        }
        Spacer(Modifier.height(4.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(
                value = joinCode,
                onValueChange = { joinCode = it.uppercase().take(4) },
                label = { Text("4-Letter Code") },
                modifier = Modifier.weight(1f),
            )
            Button(onClick = { onJoinRoom(joinCode) }, enabled = wsState == "open" && joinCode.length == 4) {
                Text("Join")
            }
        }
    }
}

@Composable
private fun GunsmithTab(
    spec: GameSpec,
    profile: PlayerProfile,
    audio: BlasterAudio,
    onUpdateProfile: (PlayerProfile) -> Unit,
) {
    var inspectedId by remember { mutableStateOf(profile.selectedWeaponId) }
    val weapon = spec.weapons.find { it.id == inspectedId } ?: spec.weapons.first()
    val skin = spec.skins.find { it.id == profile.selectedSkinId } ?: spec.skins.firstOrNull()
    var activeSlot by remember { mutableStateOf("optic") }
    var evenPreview by remember { mutableStateOf(false) }

    val coinCost = getWeaponCoinCost(weapon)
    val isUnlocked = profile.unlockedWeapons.contains(weapon.id) || coinCost == 0
    val isEquipped = profile.selectedWeaponId == weapon.id

    val stats = SpecEngine.computeEffectiveStats(
        spec,
        weapon.id,
        profile.selectedAttachments.values.toList(),
        evenPreview,
    )!!

    CardBox {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
            Column {
                Text(weapon.name, color = TextPrimary, fontWeight = FontWeight.Black, fontSize = 18.sp)
                Text("${weapon.category.uppercase()} • ${stats.damage} DMG • ${stats.rpm} RPM", color = AccentBlue, fontSize = 12.sp)
            }
            FilterChip(selected = evenPreview, onClick = { evenPreview = !evenPreview }, label = { Text("Even Footing", fontSize = 11.sp) })
        }

        Box(
            modifier = Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(12.dp))
                .background(Color(0xFF1E293B))
                .padding(8.dp),
        ) {
            GunPreviewCanvas(
                weapon = weapon,
                attachments = if (evenPreview) emptyList() else profile.selectedAttachments.values.toList(),
                skin = skin,
                modifier = Modifier.fillMaxWidth().height(155.dp),
            )
        }

        // Explicit Equip / Unlock button + Test Fire
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (isUnlocked) {
                Button(
                    enabled = !isEquipped,
                    onClick = {
                        audio.playReload(weapon.category)
                        onUpdateProfile(profile.copy(selectedWeaponId = weapon.id))
                    },
                    modifier = Modifier.weight(1f),
                ) {
                    Text(if (isEquipped) "Equipped" else "Equip Gun")
                }
            } else {
                Button(
                    enabled = profile.coins >= coinCost,
                    onClick = {
                        audio.playCrateOpen()
                        onUpdateProfile(
                            profile.copy(
                                coins = profile.coins - coinCost,
                                unlockedWeapons = profile.unlockedWeapons + weapon.id,
                                selectedWeaponId = weapon.id,
                            )
                        )
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = GoldCoin),
                    modifier = Modifier.weight(1f),
                ) {
                    Text("Unlock ($coinCost Coins)", color = Color.White)
                }
            }
            OutlinedButton(onClick = {
                audio.playShot(
                    weapon.category,
                    profile.hapticsEnabled,
                    weapon.id,
                    profile.selectedAttachments.values.contains("muzzle_supp"),
                )
            }) {
                Text("Test Fire")
            }
        }

        StatBar("Damage", (stats.damage * stats.burst).toFloat(), 400f)
        StatBar("Fire Rate", stats.rpm.toFloat(), 1000f)
        StatBar("Range", stats.rangeMeters, 100f)
        StatBar("Mag Size", stats.magSize.toFloat(), 105f)

        Row(modifier = Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            spec.skins.forEach { s ->
                val ok = profile.unlockedSkins.contains(s.id)
                FilterChip(
                    selected = profile.selectedSkinId == s.id,
                    enabled = ok,
                    onClick = { onUpdateProfile(profile.copy(selectedSkinId = s.id)) },
                    label = { Text(if (ok) s.name else "${s.name} (Chest)", fontSize = 11.sp) },
                )
            }
        }
    }

    CardBox {
        Text("Arsenal (${spec.weapons.size} Guns — Tap any gun to view)", color = TextPrimary, fontWeight = FontWeight.Bold)
        Row(modifier = Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            spec.weapons.forEach { w ->
                val cost = getWeaponCoinCost(w)
                val unlocked = profile.unlockedWeapons.contains(w.id) || cost == 0
                val eq = w.id == profile.selectedWeaponId
                FilterChip(
                    selected = w.id == inspectedId,
                    onClick = { inspectedId = w.id },
                    label = {
                        Text(
                            if (eq) "${w.name} ✓" else if (unlocked) w.name else "${w.name} (${cost}c)",
                            fontSize = 11.sp,
                        )
                    },
                )
            }
        }
    }

    CardBox {
        Text("9-Slot Gunsmith", color = TextPrimary, fontWeight = FontWeight.Bold)
        Row(modifier = Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            spec.attachmentSlots.forEach { slot ->
                FilterChip(
                    selected = activeSlot == slot,
                    onClick = { activeSlot = slot },
                    label = { Text(slot.uppercase(), fontSize = 11.sp) },
                )
            }
        }
        spec.attachments.filter { it.slot == activeSlot }.forEach { att ->
            val unlocked = profile.unlockedAttachments.contains(att.id)
            val eq = profile.selectedAttachments[activeSlot] == att.id
            Button(
                enabled = unlocked,
                onClick = {
                    val nextMap = profile.selectedAttachments.toMutableMap()
                    if (eq) nextMap.remove(activeSlot) else nextMap[activeSlot] = att.id
                    onUpdateProfile(profile.copy(selectedAttachments = nextMap))
                },
                colors = ButtonDefaults.buttonColors(
                    containerColor = if (eq) AccentBlue else Color(0xFF1E293B),
                    contentColor = if (eq) Color.White else TextPrimary,
                ),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text("${att.name} ${if (!unlocked) "(CHEST)" else if (eq) "(EQUIPPED)" else ""}")
            }
        }
    }
}

@Composable
private fun StatBar(label: String, value: Float, max: Float) {
    Column {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(label, color = TextMuted, fontSize = 11.sp)
            Text("${value.toInt()}", color = TextPrimary, fontSize = 11.sp, fontWeight = FontWeight.Bold)
        }
        LinearProgressIndicator(
            progress = { (value / max).coerceIn(0f, 1f) },
            modifier = Modifier.fillMaxWidth().height(5.dp),
            color = AccentBlue,
            trackColor = Color(0xFF1E293B),
        )
    }
}

@Composable
private fun DropsTab(
    spec: GameSpec,
    profile: PlayerProfile,
    audio: BlasterAudio,
    onUpdateProfile: (PlayerProfile) -> Unit,
) {
    val scope = rememberCoroutineScope()
    var opening by remember { mutableStateOf(false) }
    var resultText by remember { mutableStateOf<String?>(null) }
    val scaleAnim by animateFloatAsState(
        targetValue = if (opening) 1.15f else 1.0f,
        animationSpec = tween(durationMillis = 450),
        label = "chestScale",
    )

    CardBox {
        Text("Supply Chests (${profile.coins} Coins — Earned Only by Playing)", color = GoldCoin, fontWeight = FontWeight.Bold)
        if (opening || resultText != null) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .scale(scaleAnim)
                    .clip(RoundedCornerShape(12.dp))
                    .background(Color(0xFF33270A))
                    .border(1.dp, GoldCoin, RoundedCornerShape(12.dp))
                    .padding(14.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    if (opening) "OPENING SUPPLY CHEST..." else resultText ?: "",
                    color = TextPrimary,
                    fontWeight = FontWeight.ExtraBold,
                )
            }
        }
        spec.supplyDrops.forEach { drop ->
            Button(
                onClick = {
                    if (opening) return@Button
                    opening = true
                    audio.playCrateOpen()
                    val roll = Math.random()
                    var next = profile.copy(coins = profile.coins - drop.xpCost)
                    val msg = if (roll < 0.48 && spec.skins.isNotEmpty()) {
                        val skin = spec.skins.random()
                        val already = next.unlockedSkins.contains(skin.id)
                        next = if (!already) next.copy(unlockedSkins = next.unlockedSkins + skin.id)
                        else next.copy(xp = next.xp + 120)
                        if (!already) "Unlocked ${skin.name} Skin!" else "Duplicate Skin -> +120 Bonus XP"
                    } else if (roll < 0.80 && spec.attachments.isNotEmpty()) {
                        val att = spec.attachments.random()
                        val already = next.unlockedAttachments.contains(att.id)
                        next = if (!already) next.copy(unlockedAttachments = next.unlockedAttachments + att.id)
                        else next.copy(xp = next.xp + 100)
                        if (!already) "Unlocked ${att.name}!" else "Duplicate Part -> +100 Bonus XP"
                    } else {
                        val card = spec.tagCards.random()
                        val already = next.unlockedTagCards.contains(card.id)
                        next = if (!already) next.copy(unlockedTagCards = next.unlockedTagCards + card.id)
                        else next.copy(xp = next.xp + 150)
                        if (!already) "Unlocked ${card.title} Tag Card!" else "Duplicate Card -> +150 Bonus XP"
                    }
                    onUpdateProfile(next)
                    scope.launch {
                        delay(850)
                        opening = false
                        resultText = msg
                    }
                },
                enabled = profile.coins >= drop.xpCost && !opening,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text("Open ${drop.name} (${drop.xpCost} Coins)")
            }
        }
    }

    CardBox {
        Text("Tactical Power-Up", color = TextPrimary, fontWeight = FontWeight.Bold)
        spec.throwables.forEach { t ->
            Row(
                modifier = Modifier.fillMaxWidth().clickable { onUpdateProfile(profile.copy(selectedGadgetId = t.id)) }.padding(vertical = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(t.name, color = if (profile.selectedGadgetId == t.id) AccentBlue else TextPrimary)
                Text(if (profile.selectedGadgetId == t.id) "EQUIPPED" else "SELECT", color = TextMuted, fontSize = 12.sp)
            }
        }
    }

    CardBox {
        Text("Tag Cards", color = TextPrimary, fontWeight = FontWeight.Bold)
        spec.tagCards.forEach { card ->
            val unlocked = profile.unlockedTagCards.contains(card.id)
            val active = profile.selectedTagCardId == card.id
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable(enabled = unlocked) { onUpdateProfile(profile.copy(selectedTagCardId = card.id)) }
                    .padding(vertical = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(card.title, color = if (unlocked) parseHexColor(card.accent) else TextMuted)
                Text(if (!unlocked) "CHEST" else if (active) "ACTIVE" else "EQUIP", color = TextMuted, fontSize = 12.sp)
            }
        }
    }
}

@Composable
private fun LeaderboardTab(entries: List<LeaderboardEntry>, onRefresh: () -> Unit) {
    CardBox {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text("Global Leaderboard", color = TextPrimary, fontWeight = FontWeight.Bold)
            OutlinedButton(onClick = onRefresh) { Text("Refresh") }
        }
        if (entries.isEmpty()) {
            Text("No scores recorded yet. Play Solo or Squad matches to set the first record!", color = TextMuted)
        } else {
            entries.forEachIndexed { i, e ->
                Text("#${i + 1} ${e.playerName} (${e.mode.uppercase()}) — ${e.score} PTS", color = TextPrimary, fontSize = 13.sp)
            }
        }
    }
}

@Composable
private fun SettingsTab(
    profile: PlayerProfile,
    onUpdateProfile: (PlayerProfile) -> Unit,
) {
    val jerseyPresets = listOf(
        "Cyan" to RgbColor(56, 189, 248),
        "Gold" to RgbColor(250, 204, 21),
        "Crimson" to RgbColor(239, 68, 68),
        "Emerald" to RgbColor(52, 211, 153),
        "Black" to RgbColor(24, 24, 27),
        "White" to RgbColor(241, 245, 249),
    )

    CardBox {
        Text(if (profile.language == "bn") "ভাষা / Language" else "Language / ভাষা", color = TextPrimary, fontWeight = FontWeight.Bold)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(selected = profile.language == "bn", onClick = { onUpdateProfile(profile.copy(language = "bn")) }, label = { Text("🇧🇩 বাংলা") })
            FilterChip(selected = profile.language == "en", onClick = { onUpdateProfile(profile.copy(language = "en")) }, label = { Text("🇬🇧 English") })
        }
    }
    CardBox {
        Text("Operator & Server", color = TextPrimary, fontWeight = FontWeight.Bold)
        OutlinedTextField(
            value = profile.playerName,
            onValueChange = { onUpdateProfile(profile.copy(playerName = it)) },
            label = { Text("Callsign") },
            modifier = Modifier.fillMaxWidth(),
        )
        OutlinedTextField(
            value = profile.serverUrl,
            onValueChange = { onUpdateProfile(profile.copy(serverUrl = it)) },
            label = { Text("Server URL (Cloudflare Workers or LAN)") },
            modifier = Modifier.fillMaxWidth(),
        )
        Text("Your Jersey / Shirt Color (AR PvP Verification)", color = TextMuted, fontSize = 12.sp)
        Row(modifier = Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            jerseyPresets.forEach { (name, rgb) ->
                val selected = profile.jerseyRgb == rgb
                FilterChip(
                    selected = selected,
                    onClick = { onUpdateProfile(profile.copy(jerseyRgb = rgb)) },
                    leadingIcon = {
                        Box(
                            modifier = Modifier
                                .size(12.dp)
                                .clip(CircleShape)
                                .background(Color(rgb.r, rgb.g, rgb.b)),
                        )
                    },
                    label = { Text(name, fontSize = 11.sp) },
                )
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
            Text("Hide Flashes", color = TextPrimary)
            Switch(checked = profile.hideFlashes, onCheckedChange = { onUpdateProfile(profile.copy(hideFlashes = it)) })
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
            Text("Haptic Vibration", color = TextPrimary)
            Switch(checked = profile.hapticsEnabled, onCheckedChange = { onUpdateProfile(profile.copy(hapticsEnabled = it)) })
        }
    }

    AboutDeveloperCard()
}

@Composable
private fun AboutDeveloperCard() {
    val context = LocalContext.current
    fun openLink(url: String) {
        try {
            context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        } catch (_: Exception) {
        }
    }
    CardBox {
        Text("About / Developer", color = TextPrimary, fontWeight = FontWeight.Bold)
        Text("Open Fight", color = TextPrimary, fontWeight = FontWeight.Black, fontSize = 16.sp)
        Image(
            painter = painterResource(id = R.drawable.developer_photo),
            contentDescription = "Zobayer",
            contentScale = ContentScale.Crop,
            modifier = Modifier.size(96.dp).clip(CircleShape).border(3.dp, Color(0xFF10B981), CircleShape),
        )
        Text("Zobayer", color = TextPrimary, fontWeight = FontWeight.Bold)
        Text("Founder & Developer", color = TextMuted, fontSize = 12.sp)
        Text(
            "Sherwood International Private School and College • HSC Science",
            color = TextMuted, fontSize = 12.sp,
        )
        Text("Sherpur, Bogura", color = TextMuted, fontSize = 12.sp)
        Text("WhatsApp: 01611649753", color = TextMuted, fontSize = 12.sp)
        Text("Email: zobayerbt2026@gmail.com", color = TextMuted, fontSize = 12.sp)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { openLink("https://wa.me/8801611649753") }) { Text("WhatsApp") }
            OutlinedButton(onClick = { openLink("mailto:zobayerbt2026@gmail.com") }) { Text("Email") }
            OutlinedButton(onClick = { openLink("https://facebook.com/61596358304735") }) { Text("Facebook") }
        }
        Text(
            "Based on OpenLightWars AR by HrshD1eux (MIT License)",
            color = TextMuted, fontSize = 11.sp,
        )
        Text(
            "Original project: github.com/HrshD1eux/open-light-wars-ar",
            color = TextMuted, fontSize = 11.sp,
        )
    }
}

@Composable
private fun CardBox(content: @Composable () -> Unit) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(20.dp))
            .background(Brush.verticalGradient(listOf(Color(0xFF10233F), LightCard)))
            .border(1.dp, AccentBlue.copy(alpha = 0.35f), RoundedCornerShape(20.dp))
            .padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        content()
    }
}
