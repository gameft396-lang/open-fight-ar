use crate::protocol::{
    MatchMode, PlayerSnapshot, PodiumEntry, RgbColor, RoomSnapshot, RoomStatus, ServerMessage, Team,
};
use crate::spec::{compute_effective_stats, get_spec, EffectiveWeaponStats};
use dashmap::DashMap;
use rand::Rng;
use serde::Serialize;
use std::collections::HashMap;
use std::sync::Arc;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};
use tokio::sync::{mpsc, Mutex};

const CODE_CHARS: &[u8] = b"ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

pub fn now_unix_ms() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis() as u64
}

#[derive(Debug, Clone)]
pub struct PlayerState {
    pub id: String,
    pub name: String,
    pub team: Team,
    pub health: i32,
    pub max_health: i32,
    pub ammo: u32,
    pub stats: EffectiveWeaponStats,
    pub attachments: Vec<String>,
    pub kills: u32,
    pub deaths: u32,
    pub assists: u32,
    pub score: i32,
    pub alive: bool,
    pub skin_id: String,
    pub tag_card_id: String,
    pub jersey_rgb: RgbColor,
    pub is_host: bool,
    pub last_shot_at: Option<Instant>,
    pub reloading_until: Option<Instant>,
    pub last_gadget_at: HashMap<String, Instant>,
    pub recent_damagers: HashMap<String, Instant>,
    pub dead_since: Option<Instant>,
    pub tx: Option<mpsc::UnboundedSender<ServerMessage>>,
}

impl PlayerState {
    pub fn snapshot(&self) -> PlayerSnapshot {
        PlayerSnapshot {
            id: self.id.clone(),
            name: self.name.clone(),
            team: self.team,
            health: self.health,
            max_health: self.max_health,
            ammo: self.ammo,
            max_ammo: self.stats.mag_size,
            reloading: self
                .reloading_until
                .map(|until| Instant::now() < until)
                .unwrap_or(false),
            kills: self.kills,
            deaths: self.deaths,
            assists: self.assists,
            score: self.score,
            alive: self.alive,
            weapon_id: self.stats.weapon_id.clone(),
            skin_id: self.skin_id.clone(),
            tag_card_id: self.tag_card_id.clone(),
            jersey_rgb: self.jersey_rgb,
            is_host: self.is_host,
        }
    }
}

#[derive(Debug)]
pub struct Room {
    pub code: String,
    pub mode: MatchMode,
    pub even_footing: bool,
    pub status: RoomStatus,
    pub duration_sec: u64,
    pub started_at: Option<Instant>,
    pub players: Vec<PlayerState>,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PublicRoomSummary {
    pub code: String,
    pub mode: MatchMode,
    pub even_footing: bool,
    pub status: RoomStatus,
    pub player_count: usize,
    pub max_players: usize,
}

impl Room {
    pub fn new(code: String, mode: MatchMode, even_footing: bool) -> Self {
        Self {
            code,
            mode,
            even_footing,
            status: RoomStatus::Lobby,
            duration_sec: get_spec().rules.match_duration_sec,
            started_at: None,
            players: Vec::new(),
        }
    }

    pub fn max_players(&self) -> usize {
        let rules = &get_spec().rules;
        match self.mode {
            MatchMode::Ffa => rules.max_players_ffa,
            MatchMode::Teams => rules.max_players_teams,
        }
    }

    pub fn remaining_sec(&self) -> u64 {
        match (self.status, self.started_at) {
            (RoomStatus::Active, Some(start)) => {
                let elapsed = start.elapsed().as_secs();
                self.duration_sec.saturating_sub(elapsed)
            }
            (RoomStatus::Ended, _) => 0,
            _ => self.duration_sec,
        }
    }

    pub fn snapshot(&self) -> RoomSnapshot {
        RoomSnapshot {
            code: self.code.clone(),
            mode: self.mode,
            even_footing: self.even_footing,
            status: self.status,
            duration_sec: self.duration_sec,
            remaining_sec: self.remaining_sec(),
            players: self.players.iter().map(PlayerState::snapshot).collect(),
        }
    }

    pub fn broadcast(&self, msg: &ServerMessage) {
        for p in &self.players {
            if let Some(tx) = &p.tx {
                let _ = tx.send(msg.clone());
            }
        }
    }

    pub fn assign_team(&self, requested: Option<Team>) -> Team {
        match self.mode {
            MatchMode::Ffa => Team::None,
            MatchMode::Teams => {
                if let Some(t @ (Team::Cyan | Team::Gold)) = requested {
                    let count = self.players.iter().filter(|p| p.team == t).count();
                    if count < 3 {
                        return t;
                    }
                }
                let cyan_count = self.players.iter().filter(|p| p.team == Team::Cyan).count();
                let gold_count = self.players.iter().filter(|p| p.team == Team::Gold).count();
                if cyan_count <= gold_count {
                    Team::Cyan
                } else {
                    Team::Gold
                }
            }
        }
    }

    pub fn podium(&self) -> Vec<PodiumEntry> {
        let mut sorted = self.players.clone();
        sorted.sort_by(|a, b| {
            b.score
                .cmp(&a.score)
                .then_with(|| b.kills.cmp(&a.kills))
                .then_with(|| a.deaths.cmp(&b.deaths))
        });

        sorted
            .into_iter()
            .take(3)
            .enumerate()
            .map(|(idx, p)| PodiumEntry {
                rank: idx + 1,
                player_id: p.id,
                name: p.name,
                team: p.team,
                kills: p.kills,
                deaths: p.deaths,
                score: p.score,
                tag_card_id: p.tag_card_id,
            })
            .collect()
    }

    #[allow(clippy::too_many_arguments)]
    pub fn handle_fire(
        &mut self,
        shooter_id: &str,
        seq: u64,
        target_player_id: Option<&str>,
        detected_pose_confidence: f32,
        target_clothing_rgb: Option<RgbColor>,
        distance_meters: f32,
        pellets_hit: Option<u32>,
    ) -> Result<(), (String, String)> {
        if self.status != RoomStatus::Active {
            return Err(("match_not_active".into(), "Match is not active".into()));
        }

        let spec = get_spec();
        let now = Instant::now();

        let shooter_idx = self
            .players
            .iter()
            .position(|p| p.id == shooter_id)
            .ok_or_else(|| ("player_not_found".into(), "Shooter not in room".into()))?;

        if !self.players[shooter_idx].alive {
            return Err(("player_dead".into(), "Cannot fire while tagged".into()));
        }

        if let Some(until) = self.players[shooter_idx].reloading_until {
            if now < until {
                return Err(("reloading".into(), "Blaster is reloading".into()));
            }
            self.players[shooter_idx].reloading_until = None;
            let full_mag = self.players[shooter_idx].stats.mag_size;
            self.players[shooter_idx].ammo = full_mag;
            self.broadcast(&ServerMessage::PlayerReloaded {
                player_id: shooter_id.to_string(),
                ammo: full_mag,
            });
        }

        if let Some(last) = self.players[shooter_idx].last_shot_at {
            let min_interval = self.players[shooter_idx].stats.min_fire_interval_ms;
            // Allow small 12% jitter tolerance for network/frame timing
            let tolerant_ms = (min_interval as f32 * 0.88) as u128;
            if last.elapsed().as_millis() < tolerant_ms {
                return Err(("rate_limited".into(), "Fire rate exceeded".into()));
            }
        }

        if self.players[shooter_idx].ammo == 0 {
            let reload_ms = self.players[shooter_idx].stats.reload_ms;
            self.players[shooter_idx].reloading_until =
                Some(now + Duration::from_millis(reload_ms));
            self.broadcast(&ServerMessage::ReloadStarted {
                player_id: shooter_id.to_string(),
                reload_ms,
            });
            return Err(("reloading".into(), "Magazine empty; reloading".into()));
        }

        self.players[shooter_idx].ammo -= 1;
        self.players[shooter_idx].last_shot_at = Some(now);
        let shooter_weapon_id = self.players[shooter_idx].stats.weapon_id.clone();
        let shooter_name = self.players[shooter_idx].name.clone();
        let shooter_team = self.players[shooter_idx].team;
        let shooter_damage = self.players[shooter_idx].stats.damage;
        let shooter_burst = self.players[shooter_idx].stats.burst.max(1);
        let shooter_range = self.players[shooter_idx].stats.range_meters;
        let shooter_reload_ms = self.players[shooter_idx].stats.reload_ms;
        let shooter_tag_card = self.players[shooter_idx].tag_card_id.clone();
        let ammo_remaining = self.players[shooter_idx].ammo;

        let started_auto_reload = ammo_remaining == 0 && spec.rules.auto_reload_on_empty;
        if started_auto_reload {
            self.players[shooter_idx].reloading_until =
                Some(now + Duration::from_millis(shooter_reload_ms));
        }

        self.broadcast(&ServerMessage::ShotFired {
            shooter_id: shooter_id.to_string(),
            weapon_id: shooter_weapon_id.clone(),
            ammo_remaining,
            seq,
        });

        if started_auto_reload {
            self.broadcast(&ServerMessage::ReloadStarted {
                player_id: shooter_id.to_string(),
                reload_ms: shooter_reload_ms,
            });
        }

        let Some(target_id) = target_player_id else {
            return Ok(());
        };

        if target_id == shooter_id || distance_meters < 0.0 || distance_meters > shooter_range * 1.15
        {
            return Ok(());
        }

        let Some(target_idx) = self.players.iter().position(|p| p.id == target_id) else {
            return Ok(());
        };

        if !self.players[target_idx].alive {
            return Ok(());
        }

        if self.mode == MatchMode::Teams
            && shooter_team != Team::None
            && shooter_team == self.players[target_idx].team
        {
            return Ok(());
        }

        // Require on-device clothing RGB sample + pose confidence verification (no bypass)
        let Some(rgb) = target_clothing_rgb else {
            return Ok(());
        };
        let clothing_sim = rgb.similarity(&self.players[target_idx].jersey_rgb);

        if detected_pose_confidence < spec.rules.safety.person_guard_min_confidence * 0.6 {
            return Ok(());
        }

        if clothing_sim < spec.rules.safety.clothing_similarity_threshold {
            return Ok(());
        }

        let falloff = if distance_meters > shooter_range * 0.75 {
            0.75
        } else {
            1.0
        };
        let pellets = pellets_hit.unwrap_or(shooter_burst).clamp(1, shooter_burst) as i32;
        let actual_damage =
            (((shooter_damage * pellets) as f32) * falloff).round().max(1.0) as i32;

        self.players[target_idx].health = (self.players[target_idx].health - actual_damage).max(0);
        self.players[target_idx]
            .recent_damagers
            .insert(shooter_id.to_string(), now);
        let target_health = self.players[target_idx].health;
        let target_name = self.players[target_idx].name.clone();

        self.broadcast(&ServerMessage::PlayerHit {
            attacker_id: shooter_id.to_string(),
            target_id: target_id.to_string(),
            damage: actual_damage,
            target_health,
            clothing_similarity: clothing_sim,
            weapon_id: shooter_weapon_id.clone(),
        });

        if target_health == 0 {
            let assist_ids: Vec<String> = self.players[target_idx]
                .recent_damagers
                .iter()
                .filter(|(id, at)| {
                    id.as_str() != shooter_id && now.duration_since(**at) <= Duration::from_secs(10)
                })
                .map(|(id, _)| id.clone())
                .collect();

            self.players[target_idx].alive = false;
            self.players[target_idx].deaths += 1;
            self.players[target_idx].dead_since = Some(now);
            self.players[target_idx].reloading_until = None;
            self.players[target_idx].recent_damagers.clear();
            self.players[shooter_idx].kills += 1;
            self.players[shooter_idx].score += 100;

            for aid in assist_ids {
                if let Some(a_idx) = self.players.iter().position(|p| p.id == aid) {
                    self.players[a_idx].assists += 1;
                    self.players[a_idx].score += 25;
                }
            }

            self.broadcast(&ServerMessage::PlayerTagged {
                attacker_id: shooter_id.to_string(),
                attacker_name: shooter_name,
                target_id: target_id.to_string(),
                target_name,
                weapon_id: shooter_weapon_id,
                tag_card_id: shooter_tag_card,
                respawn_delay_ms: spec.rules.respawn_delay_ms,
            });
        }

        Ok(())
    }

    pub fn handle_reload(&mut self, player_id: &str) -> Result<(), (String, String)> {
        if self.status != RoomStatus::Active {
            return Err(("match_not_active".into(), "Match is not active".into()));
        }
        let now = Instant::now();
        let idx = self
            .players
            .iter()
            .position(|p| p.id == player_id)
            .ok_or_else(|| ("player_not_found".into(), "Player not in room".into()))?;
        if !self.players[idx].alive {
            return Err(("player_dead".into(), "Cannot reload while tagged".into()));
        }
        if self.players[idx].ammo >= self.players[idx].stats.mag_size {
            return Ok(());
        }
        if let Some(until) = self.players[idx].reloading_until {
            if now < until {
                return Ok(());
            }
        }
        let reload_ms = self.players[idx].stats.reload_ms;
        self.players[idx].reloading_until = Some(now + Duration::from_millis(reload_ms));
        self.broadcast(&ServerMessage::ReloadStarted {
            player_id: player_id.to_string(),
            reload_ms,
        });
        Ok(())
    }

    pub fn handle_gadget(
        &mut self,
        attacker_id: &str,
        gadget_id: &str,
        target_player_ids: &[String],
    ) -> Result<(), (String, String)> {
        if self.status != RoomStatus::Active {
            return Err(("match_not_active".into(), "Match is not active".into()));
        }

        let spec = get_spec();
        let gadget = spec
            .throwables
            .iter()
            .find(|g| g.id == gadget_id)
            .ok_or_else(|| ("invalid_gadget".into(), "Unknown gadget".into()))?;

        let now = Instant::now();
        let attacker_idx = self
            .players
            .iter()
            .position(|p| p.id == attacker_id)
            .ok_or_else(|| ("player_not_found".into(), "Player not in room".into()))?;

        if !self.players[attacker_idx].alive {
            return Err(("player_dead".into(), "Cannot throw while tagged".into()));
        }

        if let Some(last) = self.players[attacker_idx].last_gadget_at.get(gadget_id) {
            if (last.elapsed().as_millis() as u64) < gadget.cooldown_ms {
                return Err(("gadget_cooldown".into(), "Gadget is on cooldown".into()));
            }
        }
        self.players[attacker_idx]
            .last_gadget_at
            .insert(gadget_id.to_string(), now);

        if gadget.effect == "instant_cooldown" {
            let full_mag = self.players[attacker_idx].stats.mag_size;
            self.players[attacker_idx].ammo = full_mag;
            self.players[attacker_idx].reloading_until = None;
            self.players[attacker_idx].last_shot_at = None;
            self.broadcast(&ServerMessage::PlayerReloaded {
                player_id: attacker_id.to_string(),
                ammo: full_mag,
            });
            self.broadcast(&ServerMessage::GadgetTriggered {
                attacker_id: attacker_id.to_string(),
                gadget_id: gadget.id.clone(),
                affected_player_ids: vec![attacker_id.to_string()],
                effect: gadget.effect.clone(),
            });
            return Ok(());
        }

        let attacker_team = self.players[attacker_idx].team;
        let attacker_name = self.players[attacker_idx].name.clone();
        let attacker_tag_card = self.players[attacker_idx].tag_card_id.clone();

        let mut affected = Vec::new();
        for tid in target_player_ids {
            if tid == attacker_id {
                continue;
            }
            if let Some(t_idx) = self.players.iter().position(|p| p.id == *tid) {
                if !self.players[t_idx].alive {
                    continue;
                }
                if self.mode == MatchMode::Teams
                    && attacker_team != Team::None
                    && attacker_team == self.players[t_idx].team
                {
                    continue;
                }
                affected.push(tid.clone());
                if gadget.damage > 0 {
                    self.players[t_idx].health =
                        (self.players[t_idx].health - gadget.damage).max(0);
                    let hp = self.players[t_idx].health;
                    let t_name = self.players[t_idx].name.clone();
                    self.broadcast(&ServerMessage::PlayerHit {
                        attacker_id: attacker_id.to_string(),
                        target_id: tid.clone(),
                        damage: gadget.damage,
                        target_health: hp,
                        clothing_similarity: 1.0,
                        weapon_id: gadget.id.clone(),
                    });
                    if hp == 0 {
                        self.players[t_idx].alive = false;
                        self.players[t_idx].deaths += 1;
                        self.players[t_idx].dead_since = Some(now);
                        self.players[attacker_idx].kills += 1;
                        self.players[attacker_idx].score += 100;
                        self.broadcast(&ServerMessage::PlayerTagged {
                            attacker_id: attacker_id.to_string(),
                            attacker_name: attacker_name.clone(),
                            target_id: tid.clone(),
                            target_name: t_name,
                            weapon_id: gadget.id.clone(),
                            tag_card_id: attacker_tag_card.clone(),
                            respawn_delay_ms: spec.rules.respawn_delay_ms,
                        });
                    }
                }
            }
        }

        self.broadcast(&ServerMessage::GadgetTriggered {
            attacker_id: attacker_id.to_string(),
            gadget_id: gadget.id.clone(),
            affected_player_ids: affected,
            effect: gadget.effect.clone(),
        });

        Ok(())
    }
}

#[derive(Clone, Default)]
pub struct RoomRegistry {
    rooms: Arc<DashMap<String, Arc<Mutex<Room>>>>,
}

impl RoomRegistry {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn generate_code(&self) -> String {
        let mut rng = rand::rng();
        let len = get_spec().rules.squad_code_length;
        loop {
            let code: String = (0..len)
                .map(|_| CODE_CHARS[rng.random_range(0..CODE_CHARS.len())] as char)
                .collect();
            if !self.rooms.contains_key(&code) {
                return code;
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub async fn create_room(
        &self,
        player_id: String,
        player_name: String,
        mode: MatchMode,
        even_footing: bool,
        weapon_id: String,
        attachments: Vec<String>,
        skin_id: String,
        tag_card_id: String,
        jersey_rgb: RgbColor,
        tx: Option<mpsc::UnboundedSender<ServerMessage>>,
    ) -> Result<(Arc<Mutex<Room>>, RoomSnapshot), String> {
        let stats = compute_effective_stats(&weapon_id, &attachments, even_footing)
            .ok_or_else(|| format!("Unknown weapon: {weapon_id}"))?;
        let code = self.generate_code();
        let mut room = Room::new(code.clone(), mode, even_footing);
        let base_hp = get_spec().rules.base_health;
        let team = room.assign_team(None);

        room.players.push(PlayerState {
            id: player_id,
            name: player_name,
            team,
            health: base_hp,
            max_health: base_hp,
            ammo: stats.mag_size,
            stats,
            attachments,
            kills: 0,
            deaths: 0,
            assists: 0,
            score: 0,
            alive: true,
            skin_id,
            tag_card_id,
            jersey_rgb,
            is_host: true,
            last_shot_at: None,
            reloading_until: None,
            last_gadget_at: HashMap::new(),
            recent_damagers: HashMap::new(),
            dead_since: None,
            tx,
        });

        let snapshot = room.snapshot();
        let arc = Arc::new(Mutex::new(room));
        self.rooms.insert(code, arc.clone());
        Ok((arc, snapshot))
    }

    pub fn get_room(&self, code: &str) -> Option<Arc<Mutex<Room>>> {
        self.rooms.get(&code.to_uppercase()).map(|r| r.clone())
    }

    pub fn remove_if_empty(&self, code: &str, is_empty: bool) {
        if is_empty {
            self.rooms.remove(code);
        }
    }

    pub async fn list_public_rooms(&self) -> Vec<PublicRoomSummary> {
        let arcs: Vec<Arc<Mutex<Room>>> = self.rooms.iter().map(|e| e.value().clone()).collect();
        let mut out = Vec::with_capacity(arcs.len());
        for arc in arcs {
            let room = arc.lock().await;
            out.push(PublicRoomSummary {
                code: room.code.clone(),
                mode: room.mode,
                even_footing: room.even_footing,
                status: room.status,
                player_count: room.players.len(),
                max_players: room.max_players(),
            });
        }
        out
    }

    pub async fn tick_all_rooms(&self) {
        let arcs: Vec<Arc<Mutex<Room>>> = self.rooms.iter().map(|e| e.value().clone()).collect();
        let respawn_ms = get_spec().rules.respawn_delay_ms as u128;

        for arc in arcs {
            let mut room = arc.lock().await;
            if room.status != RoomStatus::Active {
                continue;
            }

            if room.remaining_sec() == 0 {
                room.status = RoomStatus::Ended;
                let snap = room.snapshot();
                let podium = room.podium();
                room.broadcast(&ServerMessage::MatchEnded { room: snap, podium });
                continue;
            }

            let mut respawned = Vec::new();
            let mut reloaded = Vec::new();
            let now = Instant::now();
            for p in &mut room.players {
                if !p.alive {
                    if let Some(dead_at) = p.dead_since {
                        if dead_at.elapsed().as_millis() >= respawn_ms {
                            p.alive = true;
                            p.health = p.max_health;
                            p.ammo = p.stats.mag_size;
                            p.reloading_until = None;
                            p.dead_since = None;
                            respawned.push((p.id.clone(), p.health, p.ammo));
                        }
                    }
                } else if let Some(until) = p.reloading_until {
                    if now >= until {
                        p.reloading_until = None;
                        p.ammo = p.stats.mag_size;
                        reloaded.push((p.id.clone(), p.ammo));
                    }
                }
            }
            for (pid, hp, ammo) in respawned {
                room.broadcast(&ServerMessage::PlayerRespawned {
                    player_id: pid,
                    health: hp,
                    ammo,
                });
            }
            for (pid, ammo) in reloaded {
                room.broadcast(&ServerMessage::PlayerReloaded {
                    player_id: pid,
                    ammo,
                });
            }
        }
    }
}
