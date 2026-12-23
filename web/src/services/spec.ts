import rawSpec from '../../../shared/game_spec.json';
import type { AttachmentSpec, EffectiveWeaponStats, GameSpec } from '../types/game';

export const BUNDLED_SPEC: GameSpec = rawSpec as GameSpec;

export function computeEffectiveStats(
  spec: GameSpec,
  weaponId: string,
  attachmentIds: string[],
  evenFooting: boolean
): EffectiveWeaponStats | null {
  const weapon = spec.weapons.find((w) => w.id === weaponId);
  if (!weapon) return null;

  if (evenFooting || attachmentIds.length === 0) {
    const interval = Math.max(30, Math.floor(60000 / Math.max(1, weapon.rpm)));
    return {
      weaponId: weapon.id,
      damage: weapon.damage,
      rpm: weapon.rpm,
      minFireIntervalMs: interval,
      magSize: weapon.magSize,
      reloadMs: weapon.reloadMs,
      rangeMeters: weapon.rangeMeters,
      recoil: weapon.recoil,
      spread: weapon.spread,
      burst: weapon.burst,
      adsZoom: 1.15,
    };
  }

  const bySlot = new Map<string, AttachmentSpec>();
  for (const attId of attachmentIds) {
    const att = spec.attachments.find((a) => a.id === attId);
    if (att) bySlot.set(att.slot, att);
  }

  let dmgMult = 1;
  let rpmMult = 1;
  let magMult = 1;
  let reloadMult = 1;
  let rangeMult = 1;
  let recoilMult = 1;
  let spreadMult = 1;
  let adsZoom = 1.15;

  for (const att of bySlot.values()) {
    dmgMult *= att.damageMult ?? 1;
    rpmMult *= att.rpmMult ?? 1;
    magMult *= att.magMult ?? 1;
    reloadMult *= att.reloadMult ?? 1;
    rangeMult *= att.rangeMult ?? 1;
    recoilMult *= att.recoilMult ?? 1;
    spreadMult *= att.adsSpreadMult ?? 1;
    if ((att.adsZoom ?? 1) > adsZoom) {
      adsZoom = att.adsZoom ?? 1;
    }
  }

  const rpm = Math.max(30, Math.round(weapon.rpm * rpmMult));
  return {
    weaponId: weapon.id,
    damage: Math.max(1, Math.round(weapon.damage * dmgMult)),
    rpm,
    minFireIntervalMs: Math.max(30, Math.floor(60000 / rpm)),
    magSize: Math.max(1, Math.round(weapon.magSize * magMult)),
    reloadMs: Math.max(400, Math.round(weapon.reloadMs * reloadMult)),
    rangeMeters: Number((weapon.rangeMeters * rangeMult).toFixed(1)),
    recoil: Number((weapon.recoil * recoilMult).toFixed(3)),
    spread: Number((weapon.spread * spreadMult).toFixed(4)),
    burst: weapon.burst,
    adsZoom,
  };
}
