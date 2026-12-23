use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::sync::OnceLock;

const RAW_SPEC_JSON: &str = include_str!("../../shared/game_spec.json");

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SafetyRules {
    pub min_age: u8,
    pub speed_lock_meters_per_sec: f32,
    pub low_light_luma_threshold: u8,
    pub person_guard_min_confidence: f32,
    pub clothing_similarity_threshold: f32,
    pub clothing_memory_retention_ms: u64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct GameRules {
    pub base_health: i32,
    pub max_players_ffa: usize,
    pub max_players_teams: usize,
    pub squad_code_length: usize,
    pub match_duration_sec: u64,
    pub respawn_delay_ms: u64,
    pub auto_reload_on_empty: bool,
    pub safety: SafetyRules,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct AttachmentSpec {
    pub id: String,
    pub slot: String,
    pub name: String,
    #[serde(default = "default_one")]
    pub damage_mult: f32,
    #[serde(default = "default_one")]
    pub rpm_mult: f32,
    #[serde(default = "default_one")]
    pub mag_mult: f32,
    #[serde(default = "default_one")]
    pub reload_mult: f32,
    #[serde(default = "default_one")]
    pub range_mult: f32,
    #[serde(default = "default_one")]
    pub recoil_mult: f32,
    #[serde(default = "default_one")]
    pub ads_spread_mult: f32,
    #[serde(default = "default_one")]
    pub ads_zoom: f32,
}

fn default_one() -> f32 {
    1.0
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ThrowableSpec {
    pub id: String,
    pub name: String,
    pub damage: i32,
    pub radius_meters: f32,
    pub cooldown_ms: u64,
    pub effect: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct WeaponSpec {
    pub id: String,
    pub name: String,
    pub category: String,
    pub damage: i32,
    pub rpm: u32,
    pub mag_size: u32,
    pub reload_ms: u64,
    pub range_meters: f32,
    pub recoil: f32,
    pub spread: f32,
    pub burst: u32,
    pub fire_mode: String,
    pub unlock_tier: u32,
    pub accent: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SkinSpec {
    pub id: String,
    pub name: String,
    pub rarity: String,
    pub primary_hex: String,
    pub secondary_hex: String,
    pub emissive_hex: String,
    pub metalness: f32,
    pub roughness: f32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SupplyDropSpec {
    pub id: String,
    pub name: String,
    pub rarity: String,
    pub xp_cost: u32,
    pub color: String,
    pub guaranteed_min_rarity: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SoloDroneSpec {
    pub id: String,
    pub name: String,
    pub hp: i32,
    pub speed: f32,
    pub fire_interval_ms: u64,
    pub damage: i32,
    pub radius: f32,
    pub score: i32,
    pub color: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SoloBossSpec {
    pub id: String,
    pub name: String,
    pub wave: u32,
    pub hp: i32,
    pub ability: String,
    pub core_bonus: String,
    pub color: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct TagCardSpec {
    pub id: String,
    pub title: String,
    pub subtitle: String,
    pub accent: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct GameSpec {
    pub version: String,
    pub rules: GameRules,
    pub attachment_slots: Vec<String>,
    pub attachments: Vec<AttachmentSpec>,
    pub throwables: Vec<ThrowableSpec>,
    #[serde(default)]
    pub skins: Vec<SkinSpec>,
    #[serde(default)]
    pub supply_drops: Vec<SupplyDropSpec>,
    pub weapons: Vec<WeaponSpec>,
    #[serde(default)]
    pub solo_drones: Vec<SoloDroneSpec>,
    #[serde(default)]
    pub solo_bosses: Vec<SoloBossSpec>,
    pub tag_cards: Vec<TagCardSpec>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct EffectiveWeaponStats {
    pub weapon_id: String,
    pub damage: i32,
    pub rpm: u32,
    pub min_fire_interval_ms: u64,
    pub mag_size: u32,
    pub reload_ms: u64,
    pub range_meters: f32,
    pub burst: u32,
    pub ads_zoom: f32,
}

static SPEC: OnceLock<GameSpec> = OnceLock::new();

pub fn get_spec() -> &'static GameSpec {
    SPEC.get_or_init(|| serde_json::from_str(RAW_SPEC_JSON).expect("valid shared game_spec.json"))
}

pub fn raw_spec_json() -> &'static str {
    RAW_SPEC_JSON
}

pub fn compute_effective_stats(
    weapon_id: &str,
    attachment_ids: &[String],
    even_footing: bool,
) -> Option<EffectiveWeaponStats> {
    let spec = get_spec();
    let weapon = spec.weapons.iter().find(|w| w.id == weapon_id)?;

    if even_footing || attachment_ids.is_empty() {
        let interval = (60_000u64 / weapon.rpm.max(1) as u64).max(30);
        return Some(EffectiveWeaponStats {
            weapon_id: weapon.id.clone(),
            damage: weapon.damage,
            rpm: weapon.rpm,
            min_fire_interval_ms: interval,
            mag_size: weapon.mag_size,
            reload_ms: weapon.reload_ms,
            range_meters: weapon.range_meters,
            burst: weapon.burst,
            ads_zoom: 1.15,
        });
    }

    let mut by_slot: HashMap<&str, &AttachmentSpec> = HashMap::new();
    for att_id in attachment_ids {
        if let Some(att) = spec.attachments.iter().find(|a| a.id == *att_id) {
            by_slot.insert(att.slot.as_str(), att);
        }
    }

    let mut dmg_mult = 1.0f32;
    let mut rpm_mult = 1.0f32;
    let mut mag_mult = 1.0f32;
    let mut reload_mult = 1.0f32;
    let mut range_mult = 1.0f32;
    let mut ads_zoom = 1.15f32;

    for att in by_slot.values() {
        dmg_mult *= att.damage_mult;
        rpm_mult *= att.rpm_mult;
        mag_mult *= att.mag_mult;
        reload_mult *= att.reload_mult;
        range_mult *= att.range_mult;
        if att.ads_zoom > ads_zoom {
            ads_zoom = att.ads_zoom;
        }
    }

    let rpm = ((weapon.rpm as f32) * rpm_mult).round().max(30.0) as u32;
    let interval = (60_000u64 / rpm as u64).max(30);

    Some(EffectiveWeaponStats {
        weapon_id: weapon.id.clone(),
        damage: ((weapon.damage as f32) * dmg_mult).round().max(1.0) as i32,
        rpm,
        min_fire_interval_ms: interval,
        mag_size: ((weapon.mag_size as f32) * mag_mult).round().max(1.0) as u32,
        reload_ms: ((weapon.reload_ms as f32) * reload_mult).round().max(400.0) as u64,
        range_meters: weapon.range_meters * range_mult,
        burst: weapon.burst,
        ads_zoom,
    })
}
