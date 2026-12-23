import type { GameSpec, HudLayout, PlayerProfile, SupplyDropSpec, WeaponSpec } from '../types/game';

const STORAGE_KEY = 'openlightwars_profile_v2';

const CALLSIGN_PREFIXES = [
  'Viper',
  'Kestrel',
  'Orion',
  'Nova',
  'Specter',
  'Talon',
  'Apex',
  'Pulse',
  'Falcon',
  'Lynx',
  'Cobra',
  'Rogue',
];

export function generateUniqueCallsign(): string {
  let num = Math.floor(100 + Math.random() * 900);
  let idx = Math.floor(Math.random() * CALLSIGN_PREFIXES.length);
  if (typeof crypto !== 'undefined' && crypto.getRandomValues) {
    const arr = new Uint32Array(2);
    crypto.getRandomValues(arr);
    idx = arr[0] % CALLSIGN_PREFIXES.length;
    num = 100 + (arr[1] % 900);
  }
  return `${CALLSIGN_PREFIXES[idx]}-${num}`;
}

export const DEFAULT_HUD_LAYOUT: HudLayout = {
  vitals: { xPct: 16, yPct: 86, scale: 1 },
  aim: { xPct: 58, yPct: 88, scale: 1 },
  tech: { xPct: 68, yPct: 88, scale: 1 },
  reload: { xPct: 78, yPct: 88, scale: 1 },
  fire: { xPct: 90, yPct: 85, scale: 1 },
};

export function cloneDefaultHudLayout(): HudLayout {
  return {
    vitals: { ...DEFAULT_HUD_LAYOUT.vitals },
    aim: { ...DEFAULT_HUD_LAYOUT.aim },
    tech: { ...DEFAULT_HUD_LAYOUT.tech },
    reload: { ...DEFAULT_HUD_LAYOUT.reload },
    fire: { ...DEFAULT_HUD_LAYOUT.fire },
  };
}

export const STARTER_WEAPONS = [
  'pistol_spark',
  'smg_kestrel',
  'rifle_vanguard',
  'shotgun_breacher',
];

export function xpToTier(xp: number): number {
  return Math.max(1, Math.floor(xp / 180) + 1);
}

export function getWeaponCoinCost(weapon: WeaponSpec): number {
  if (STARTER_WEAPONS.includes(weapon.id) || weapon.unlockTier <= 3) return 0;
  return weapon.unlockTier * 25;
}

export function defaultServerBaseUrl(): string {
  const envUrl = import.meta.env.VITE_SERVER_URL as string | undefined;
  if (envUrl && envUrl.trim()) return envUrl.replace(/\/$/, '');
  if (typeof window !== 'undefined' && window.location.origin) {
    return window.location.origin;
  }
  return 'http://localhost:8080';
}

export function loadProfile(): PlayerProfile {
  const fallbackUrl = defaultServerBaseUrl();
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as Partial<PlayerProfile>;
      const savedUrl = parsed.serverBaseUrl;
      const isStaleLocal =
        !savedUrl ||
        savedUrl === 'http://localhost:8080' ||
        savedUrl.includes(':5173');
      const rawName = (parsed.playerName || '').trim();
      const needsUniqueName = !rawName || rawName === 'Striker-01';
      const resolvedName = needsUniqueName ? generateUniqueCallsign() : rawName;
      const hydrated: PlayerProfile = {
        playerName: resolvedName,
        xp: parsed.xp ?? 0,
        coins: parsed.coins ?? 0,
        selectedWeaponId: parsed.selectedWeaponId || 'rifle_vanguard',
        selectedSkinId: parsed.selectedSkinId || 'skin_tactical',
        selectedTagCardId: parsed.selectedTagCardId || 'card_shaka',
        selectedGadgetId: parsed.selectedGadgetId || 'cooldown_device',
        selectedAttachments: parsed.selectedAttachments || {},
        unlockedWeapons: parsed.unlockedWeapons || [...STARTER_WEAPONS],
        unlockedSkins: parsed.unlockedSkins || ['skin_tactical'],
        unlockedAttachments: parsed.unlockedAttachments || [
          'optic_holo',
          'muzzle_comp',
          'mag_fast',
          'grip_tac',
        ],
        unlockedTagCards: parsed.unlockedTagCards || ['card_shaka', 'card_neon'],
        jerseyRgb: parsed.jerseyRgb || { r: 56, g: 189, b: 248 },
        hideFlashes: parsed.hideFlashes ?? false,
        hapticsEnabled: parsed.hapticsEnabled ?? true,
        serverBaseUrl: isStaleLocal ? fallbackUrl : savedUrl,
        hudCustomized: parsed.hudCustomized ?? false,
        hudLayout: parsed.hudLayout ? { ...cloneDefaultHudLayout(), ...parsed.hudLayout } : cloneDefaultHudLayout(),
      };
      if (needsUniqueName) {
        saveProfile(hydrated);
      }
      return hydrated;
    }
  } catch {
    // Ignore corrupt local storage
  }
  const fresh: PlayerProfile = {
    playerName: generateUniqueCallsign(),
    xp: 0,
    coins: 0,
    selectedWeaponId: 'rifle_vanguard',
    selectedSkinId: 'skin_tactical',
    selectedTagCardId: 'card_shaka',
    selectedGadgetId: 'cooldown_device',
    selectedAttachments: {},
    unlockedWeapons: [...STARTER_WEAPONS],
    unlockedSkins: ['skin_tactical'],
    unlockedAttachments: ['optic_holo', 'muzzle_comp', 'mag_fast', 'grip_tac'],
    unlockedTagCards: ['card_shaka', 'card_neon'],
    jerseyRgb: { r: 56, g: 189, b: 248 },
    hideFlashes: false,
    hapticsEnabled: true,
    serverBaseUrl: fallbackUrl,
    hudCustomized: false,
    hudLayout: cloneDefaultHudLayout(),
  };
  try {
    saveProfile(fresh);
  } catch {
    // Ignore storage quota errors
  }
  return fresh;
}

export function saveProfile(profile: PlayerProfile): void {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(profile));
}

export interface DropReward {
  kind: 'skin' | 'attachment' | 'tagCard';
  id: string;
  name: string;
  rarity: string;
  color: string;
  duplicateBonusXp?: number;
}

const RARITY_RANK: Record<string, number> = {
  common: 1,
  rare: 2,
  epic: 3,
  legendary: 4,
};

export function rollSupplyDrop(
  spec: GameSpec,
  drop: SupplyDropSpec,
  profile: PlayerProfile
): { nextProfile: PlayerProfile; reward: DropReward } {
  const minRank = RARITY_RANK[drop.guaranteedMinRarity] ?? 1;
  const eligibleSkins = spec.skins.filter((s) => (RARITY_RANK[s.rarity] ?? 1) >= minRank);
  const roll = Math.random();

  let reward: DropReward;
  const next: PlayerProfile = {
    ...profile,
    coins: Math.max(0, profile.coins - drop.xpCost),
    unlockedWeapons: [...profile.unlockedWeapons],
    unlockedSkins: [...profile.unlockedSkins],
    unlockedAttachments: [...profile.unlockedAttachments],
    unlockedTagCards: [...profile.unlockedTagCards],
  };

  if (roll < 0.48 && eligibleSkins.length > 0) {
    const skin = eligibleSkins[Math.floor(Math.random() * eligibleSkins.length)];
    const already = next.unlockedSkins.includes(skin.id);
    if (!already) next.unlockedSkins.push(skin.id);
    else next.xp += 120;
    reward = {
      kind: 'skin',
      id: skin.id,
      name: `${skin.name} Skin`,
      rarity: skin.rarity,
      color: skin.emissiveHex,
      duplicateBonusXp: already ? 120 : undefined,
    };
  } else if (roll < 0.80 && spec.attachments.length > 0) {
    const att = spec.attachments[Math.floor(Math.random() * spec.attachments.length)];
    const already = next.unlockedAttachments.includes(att.id);
    if (!already) next.unlockedAttachments.push(att.id);
    else next.xp += 100;
    reward = {
      kind: 'attachment',
      id: att.id,
      name: `${att.name} (${att.slot.toUpperCase()})`,
      rarity: drop.rarity,
      color: drop.color,
      duplicateBonusXp: already ? 100 : undefined,
    };
  } else {
    const card = spec.tagCards[Math.floor(Math.random() * spec.tagCards.length)];
    const already = next.unlockedTagCards.includes(card.id);
    if (!already) next.unlockedTagCards.push(card.id);
    else next.xp += 150;
    reward = {
      kind: 'tagCard',
      id: card.id,
      name: `${card.title} Tag Card`,
      rarity: drop.rarity,
      color: card.accent,
      duplicateBonusXp: already ? 150 : undefined,
    };
  }

  return { nextProfile: next, reward };
}
