use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MatchMode {
    Ffa,
    Teams,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Team {
    None,
    Cyan,
    Gold,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum RoomStatus {
    Lobby,
    Active,
    Ended,
}

#[derive(Debug, Clone, Copy, Serialize, Deserialize)]
pub struct RgbColor {
    pub r: u8,
    pub g: u8,
    pub b: u8,
}

impl RgbColor {
    /// Returns normalized similarity in [0.0, 1.0] using Euclidean RGB distance.
    pub fn similarity(&self, other: &RgbColor) -> f32 {
        let dr = (self.r as f32) - (other.r as f32);
        let dg = (self.g as f32) - (other.g as f32);
        let db = (self.b as f32) - (other.b as f32);
        let max_dist = (255.0_f32 * 255.0_f32 * 3.0).sqrt();
        let dist = (dr * dr + dg * dg + db * db).sqrt();
        (1.0 - (dist / max_dist)).clamp(0.0, 1.0)
    }
}

fn default_skin() -> String {
    "skin_tactical".to_string()
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PlayerSnapshot {
    pub id: String,
    pub name: String,
    pub team: Team,
    pub health: i32,
    pub max_health: i32,
    pub ammo: u32,
    pub max_ammo: u32,
    pub reloading: bool,
    pub kills: u32,
    pub deaths: u32,
    pub assists: u32,
    pub score: i32,
    pub alive: bool,
    pub weapon_id: String,
    pub skin_id: String,
    pub tag_card_id: String,
    pub jersey_rgb: RgbColor,
    pub is_host: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct RoomSnapshot {
    pub code: String,
    pub mode: MatchMode,
    pub even_footing: bool,
    pub status: RoomStatus,
    pub duration_sec: u64,
    pub remaining_sec: u64,
    pub players: Vec<PlayerSnapshot>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct PodiumEntry {
    pub rank: usize,
    pub player_id: String,
    pub name: String,
    pub team: Team,
    pub kills: u32,
    pub deaths: u32,
    pub score: i32,
    pub tag_card_id: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum ClientMessage {
    CreateRoom {
        player_name: String,
        mode: MatchMode,
        even_footing: bool,
        weapon_id: String,
        #[serde(default)]
        attachments: Vec<String>,
        #[serde(default = "default_skin")]
        skin_id: String,
        tag_card_id: String,
        jersey_rgb: RgbColor,
    },
    JoinRoom {
        code: String,
        player_name: String,
        #[serde(default)]
        team: Option<Team>,
        weapon_id: String,
        #[serde(default)]
        attachments: Vec<String>,
        #[serde(default = "default_skin")]
        skin_id: String,
        tag_card_id: String,
        jersey_rgb: RgbColor,
    },
    UpdateLoadout {
        weapon_id: String,
        #[serde(default)]
        attachments: Vec<String>,
        #[serde(default = "default_skin")]
        skin_id: String,
        tag_card_id: String,
        jersey_rgb: RgbColor,
    },
    StartMatch,
    Fire {
        seq: u64,
        target_player_id: Option<String>,
        detected_pose_confidence: f32,
        target_clothing_rgb: Option<RgbColor>,
        distance_meters: f32,
        #[serde(default)]
        pellets_hit: Option<u32>,
    },
    ThrowGadget {
        gadget_id: String,
        target_player_ids: Vec<String>,
    },
    Reload,
    Respawn,
    LeaveRoom,
    Ping {
        client_time_ms: u64,
    },
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum ServerMessage {
    Welcome {
        player_id: String,
        room: RoomSnapshot,
    },
    RoomState {
        room: RoomSnapshot,
    },
    MatchStarted {
        room: RoomSnapshot,
    },
    ShotFired {
        shooter_id: String,
        weapon_id: String,
        ammo_remaining: u32,
        seq: u64,
    },
    PlayerHit {
        attacker_id: String,
        target_id: String,
        damage: i32,
        target_health: i32,
        clothing_similarity: f32,
        weapon_id: String,
    },
    PlayerTagged {
        attacker_id: String,
        attacker_name: String,
        target_id: String,
        target_name: String,
        weapon_id: String,
        tag_card_id: String,
        respawn_delay_ms: u64,
    },
    PlayerRespawned {
        player_id: String,
        health: i32,
        ammo: u32,
    },
    ReloadStarted {
        player_id: String,
        reload_ms: u64,
    },
    PlayerReloaded {
        player_id: String,
        ammo: u32,
    },
    GadgetTriggered {
        attacker_id: String,
        gadget_id: String,
        affected_player_ids: Vec<String>,
        effect: String,
    },
    MatchEnded {
        room: RoomSnapshot,
        podium: Vec<PodiumEntry>,
    },
    Pong {
        client_time_ms: u64,
        server_time_ms: u64,
    },
    Error {
        code: String,
        message: String,
    },
}
