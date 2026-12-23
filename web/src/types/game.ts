export type MatchMode = 'ffa' | 'teams';
export type Team = 'none' | 'cyan' | 'gold';
export type RoomStatus = 'lobby' | 'active' | 'ended';
export type AttachmentSlot =
  | 'optic'
  | 'muzzle'
  | 'barrel'
  | 'underbarrel'
  | 'magazine'
  | 'stock'
  | 'grip'
  | 'laser'
  | 'perk';

export interface RgbColor {
  r: number;
  g: number;
  b: number;
}

export interface SafetyRules {
  minAge: number;
  speedLockMetersPerSec: number;
  lowLightLumaThreshold: number;
  personGuardMinConfidence: number;
  clothingSimilarityThreshold: number;
  clothingMemoryRetentionMs: number;
}

export interface GameRules {
  baseHealth: number;
  maxPlayersFfa: number;
  maxPlayersTeams: number;
  squadCodeLength: number;
  matchDurationSec: number;
  respawnDelayMs: number;
  autoReloadOnEmpty: boolean;
  safety: SafetyRules;
}

export interface AttachmentSpec {
  id: string;
  slot: AttachmentSlot;
  name: string;
  damageMult?: number;
  rpmMult?: number;
  magMult?: number;
  reloadMult?: number;
  rangeMult?: number;
  recoilMult?: number;
  adsSpreadMult?: number;
  adsZoom?: number;
}

export interface ThrowableSpec {
  id: string;
  name: string;
  damage: number;
  radiusMeters: number;
  cooldownMs: number;
  effect: string;
}

export interface SkinSpec {
  id: string;
  name: string;
  rarity: 'common' | 'rare' | 'epic' | 'legendary';
  primaryHex: string;
  secondaryHex: string;
  emissiveHex: string;
  metalness: number;
  roughness: number;
}

export interface SupplyDropSpec {
  id: string;
  name: string;
  rarity: 'common' | 'rare' | 'epic' | 'legendary';
  xpCost: number;
  color: string;
  guaranteedMinRarity: string;
}

export interface WeaponSpec {
  id: string;
  name: string;
  category: 'pistol' | 'smg' | 'rifle' | 'shotgun' | 'heavy';
  damage: number;
  rpm: number;
  magSize: number;
  reloadMs: number;
  rangeMeters: number;
  recoil: number;
  spread: number;
  burst: number;
  fireMode: 'semi' | 'auto' | 'burst' | 'bolt' | 'pump' | 'launcher';
  unlockTier: number;
  accent: string;
}

export interface SoloDroneSpec {
  id: string;
  name: string;
  hp: number;
  speed: number;
  fireIntervalMs: number;
  damage: number;
  radius: number;
  score: number;
  color: string;
}

export interface SoloBossSpec {
  id: string;
  name: string;
  wave: number;
  hp: number;
  ability: string;
  coreBonus: string;
  color: string;
}

export interface TagCardSpec {
  id: string;
  title: string;
  subtitle: string;
  accent: string;
}

export interface GameSpec {
  version: string;
  rules: GameRules;
  attachmentSlots: AttachmentSlot[];
  attachments: AttachmentSpec[];
  throwables: ThrowableSpec[];
  skins: SkinSpec[];
  supplyDrops: SupplyDropSpec[];
  weapons: WeaponSpec[];
  soloDrones: SoloDroneSpec[];
  soloBosses: SoloBossSpec[];
  tagCards: TagCardSpec[];
}

export interface EffectiveWeaponStats {
  weaponId: string;
  damage: number;
  rpm: number;
  minFireIntervalMs: number;
  magSize: number;
  reloadMs: number;
  rangeMeters: number;
  recoil: number;
  spread: number;
  burst: number;
  adsZoom: number;
}

export interface PlayerSnapshot {
  id: string;
  name: string;
  team: Team;
  health: number;
  maxHealth: number;
  ammo: number;
  maxAmmo: number;
  reloading: boolean;
  kills: number;
  deaths: number;
  assists: number;
  score: number;
  alive: boolean;
  weaponId: string;
  skinId: string;
  tagCardId: string;
  jerseyRgb: RgbColor;
  isHost: boolean;
}

export interface RoomSnapshot {
  code: string;
  mode: MatchMode;
  evenFooting: boolean;
  status: RoomStatus;
  durationSec: number;
  remainingSec: number;
  players: PlayerSnapshot[];
}

export interface PodiumEntry {
  rank: number;
  playerId: string;
  name: string;
  team: Team;
  kills: number;
  deaths: number;
  score: number;
  tagCardId: string;
}

export interface PublicRoomSummary {
  code: string;
  mode: MatchMode;
  evenFooting: boolean;
  status: RoomStatus;
  playerCount: number;
  maxPlayers: number;
}

export interface LeaderboardEntry {
  playerName: string;
  mode: string;
  score: number;
  waveReached: number;
  kills: number;
  weaponId: string;
  recordedAtMs: number;
}

export type HudControlKey = 'fire' | 'reload' | 'aim' | 'tech' | 'vitals';

export interface HudControlPos {
  xPct: number;
  yPct: number;
  scale: number;
}

export type HudLayout = Record<HudControlKey, HudControlPos>;

export interface PlayerProfile {
  playerName: string;
  xp: number;
  coins: number;
  selectedWeaponId: string;
  selectedSkinId: string;
  selectedTagCardId: string;
  selectedGadgetId: string;
  selectedAttachments: Partial<Record<AttachmentSlot, string>>;
  unlockedWeapons: string[];
  unlockedSkins: string[];
  unlockedAttachments: string[];
  unlockedTagCards: string[];
  jerseyRgb: RgbColor;
  hideFlashes: boolean;
  hapticsEnabled: boolean;
  serverBaseUrl: string;
  hudCustomized?: boolean;
  hudLayout?: HudLayout;
}

export type ServerMessage =
  | { type: 'welcome'; player_id: string; room: RoomSnapshot }
  | { type: 'left_room' }
  | { type: 'room_state'; room: RoomSnapshot }
  | { type: 'match_started'; room: RoomSnapshot }
  | { type: 'shot_fired'; shooter_id: string; weapon_id: string; ammo_remaining: number; seq: number }
  | {
      type: 'player_hit';
      attacker_id: string;
      target_id: string;
      damage: number;
      target_health: number;
      clothing_similarity: number;
      weapon_id: string;
    }
  | {
      type: 'player_tagged';
      attacker_id: string;
      attacker_name: string;
      target_id: string;
      target_name: string;
      weapon_id: string;
      tag_card_id: string;
      respawn_delay_ms: number;
    }
  | { type: 'player_respawned'; player_id: string; health: number; ammo: number }
  | { type: 'reload_started'; player_id: string; reload_ms: number }
  | { type: 'player_reloaded'; player_id: string; ammo: number }
  | {
      type: 'gadget_triggered';
      attacker_id: string;
      gadget_id: string;
      affected_player_ids: string[];
      effect: string;
    }
  | { type: 'match_ended'; room: RoomSnapshot; podium: PodiumEntry[] }
  | { type: 'pong'; client_time_ms: number; server_time_ms: number }
  | { type: 'error'; code: string; message: string };
