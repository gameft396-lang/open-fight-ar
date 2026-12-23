import React, { useEffect, useMemo, useRef, useState } from 'react';
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { Check, Coins, Crosshair, Lock, RotateCw, Shield, Sparkles, Volume2 } from 'lucide-react';
import type { AttachmentSlot, GameSpec, PlayerProfile } from '../types/game';
import { computeEffectiveStats } from '../services/spec';
import { buildModularWeapon, isWeaponGlbCached, preloadWeaponModels, type BuiltWeapon } from '../three/weaponBuilder';
import { soundEngine } from '../services/audio';
import { getWeaponCoinCost } from '../services/profile';

interface GunsmithViewProps {
  spec: GameSpec;
  profile: PlayerProfile;
  onUpdateProfile: (next: PlayerProfile) => void;
}

const CATEGORIES = ['all', 'pistol', 'smg', 'rifle', 'shotgun', 'heavy'] as const;

export const GunsmithView: React.FC<GunsmithViewProps> = ({
  spec,
  profile,
  onUpdateProfile,
}) => {
  const mountRef = useRef<HTMLDivElement | null>(null);
  const weaponSlotRef = useRef<THREE.Group | null>(null);
  const ringMatRef = useRef<THREE.MeshBasicMaterial | null>(null);
  const autoSpinRef = useRef(true);
  const [category, setCategory] = useState<(typeof CATEGORIES)[number]>('all');
  const [activeSlot, setActiveSlot] = useState<AttachmentSlot>('optic');
  const [inspectedWeaponId, setInspectedWeaponId] = useState(profile.selectedWeaponId);
  const [autoSpin, setAutoSpin] = useState(true);
  autoSpinRef.current = autoSpin;
  const [evenPreview, setEvenPreview] = useState(false);
  const [modelLoading, setModelLoading] = useState(() => !isWeaponGlbCached(profile.selectedWeaponId));

  const inspectedWeapon = useMemo(
    () => spec.weapons.find((w) => w.id === inspectedWeaponId) || spec.weapons[0],
    [spec.weapons, inspectedWeaponId]
  );

  const isUnlocked = useMemo(
    () =>
      profile.unlockedWeapons.includes(inspectedWeapon.id) ||
      getWeaponCoinCost(inspectedWeapon) === 0,
    [profile.unlockedWeapons, inspectedWeapon]
  );
  const isEquipped = profile.selectedWeaponId === inspectedWeapon.id;
  const coinCost = getWeaponCoinCost(inspectedWeapon);

  const selectedSkin = useMemo(
    () => spec.skins.find((s) => s.id === profile.selectedSkinId) || spec.skins[0],
    [spec.skins, profile.selectedSkinId]
  );

  const equippedAttachmentIds = useMemo(
    () => Object.values(profile.selectedAttachments).filter((x): x is string => Boolean(x)),
    [profile.selectedAttachments]
  );

  const baseStats = useMemo(
    () => computeEffectiveStats(spec, inspectedWeapon.id, [], true)!,
    [spec, inspectedWeapon.id]
  );

  const moddedStats = useMemo(
    () =>
      computeEffectiveStats(
        spec,
        inspectedWeapon.id,
        equippedAttachmentIds,
        evenPreview
      )!,
    [spec, inspectedWeapon.id, equippedAttachmentIds, evenPreview]
  );

  const filteredWeapons = useMemo(
    () =>
      category === 'all'
        ? spec.weapons
        : spec.weapons.filter((w) => w.category === category),
    [spec.weapons, category]
  );

  const slotAttachments = useMemo(
    () => spec.attachments.filter((a) => a.slot === activeSlot),
    [spec.attachments, activeSlot]
  );

  // Preload remaining firearm .glbs quietly in background once Gunsmith opens
  useEffect(() => {
    preloadWeaponModels([profile.selectedWeaponId, ...spec.weapons.map((w) => w.id)]);
  }, [profile.selectedWeaponId, spec.weapons]);

  // Persistent 3D WebGL stage (created ONCE on mount so switching weapons/attachments is instant)
  useEffect(() => {
    const container = mountRef.current;
    if (!container) return;

    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(
      42,
      container.clientWidth / Math.max(1, container.clientHeight),
      0.05,
      50
    );
    camera.position.set(0.42, 0.22, 0.65);
    camera.lookAt(0, 0, -0.05);

    const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, powerPreference: 'high-performance' });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.5));
    renderer.setSize(container.clientWidth, container.clientHeight);
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.4;
    container.innerHTML = '';
    container.appendChild(renderer.domElement);

    const pmrem = new THREE.PMREMGenerator(renderer);
    const envTarget = pmrem.fromScene(new RoomEnvironment(), 0.04);
    scene.environment = envTarget.texture;

    const ambient = new THREE.HemisphereLight(0xffffff, 0x94a3b8, 1.15);
    scene.add(ambient);
    const key = new THREE.DirectionalLight(0xffffff, 2.6);
    key.position.set(1.8, 3.2, 2.4);
    scene.add(key);
    const rim = new THREE.DirectionalLight(0x0284c7, 1.1);
    rim.position.set(-2.2, 0.8, -2.0);
    scene.add(rim);

    const floorGeo = new THREE.CircleGeometry(0.4, 48);
    const floorMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.75, metalness: 0.1 });
    const floor = new THREE.Mesh(floorGeo, floorMat);
    floor.rotation.x = -Math.PI / 2;
    floor.position.y = -0.22;
    scene.add(floor);

    const ringGeo = new THREE.RingGeometry(0.39, 0.405, 48);
    const ringMat = new THREE.MeshBasicMaterial({
      color: new THREE.Color('#38BDF8'),
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0.7,
    });
    ringMatRef.current = ringMat;
    const ring = new THREE.Mesh(ringGeo, ringMat);
    ring.rotation.x = Math.PI / 2;
    ring.position.y = -0.219;
    scene.add(ring);

    const weaponSlot = new THREE.Group();
    weaponSlot.rotation.y = Math.PI / 4;
    scene.add(weaponSlot);
    weaponSlotRef.current = weaponSlot;

    let dragging = false;
    let lastX = 0;
    let lastY = 0;

    const onDown = (e: PointerEvent) => {
      dragging = true;
      lastX = e.clientX;
      lastY = e.clientY;
    };
    const onMove = (e: PointerEvent) => {
      if (!dragging) return;
      const dx = e.clientX - lastX;
      const dy = e.clientY - lastY;
      lastX = e.clientX;
      lastY = e.clientY;
      weaponSlot.rotation.y += dx * 0.012;
      weaponSlot.rotation.x = Math.max(-0.5, Math.min(0.5, weaponSlot.rotation.x + dy * 0.008));
    };
    const onUp = () => {
      dragging = false;
    };

    const dom = renderer.domElement;
    dom.addEventListener('pointerdown', onDown);
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);

    let raf = 0;
    const animate = () => {
      raf = requestAnimationFrame(animate);
      if (autoSpinRef.current && !dragging) {
        weaponSlot.rotation.y += 0.006;
      }
      renderer.render(scene, camera);
    };
    animate();

    const onResize = () => {
      if (!container) return;
      camera.aspect = container.clientWidth / Math.max(1, container.clientHeight);
      camera.updateProjectionMatrix();
      renderer.setSize(container.clientWidth, container.clientHeight);
    };
    window.addEventListener('resize', onResize);

    return () => {
      cancelAnimationFrame(raf);
      dom.removeEventListener('pointerdown', onDown);
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('resize', onResize);
      weaponSlotRef.current = null;
      ringMatRef.current = null;
      floorGeo.dispose();
      floorMat.dispose();
      ringGeo.dispose();
      ringMat.dispose();
      envTarget.dispose();
      pmrem.dispose();
      renderer.dispose();
    };
  }, []);

  // Swap only the firearm mesh when changing weapon, skin, or attachments
  useEffect(() => {
    const slot = weaponSlotRef.current;
    if (!slot) return;

    if (ringMatRef.current) {
      ringMatRef.current.color.set(inspectedWeapon.accent);
    }

    const cached = isWeaponGlbCached(inspectedWeapon.id);
    setModelLoading(!cached);

    let built: BuiltWeapon | null = buildModularWeapon(
      inspectedWeapon,
      evenPreview ? [] : equippedAttachmentIds,
      selectedSkin,
      () => setModelLoading(false)
    );
    slot.clear();
    slot.add(built.root);

    return () => {
      built?.cancel();
      built = null;
      slot.clear();
    };
  }, [inspectedWeapon, selectedSkin, equippedAttachmentIds, evenPreview]);

  const toggleAttachment = (slot: AttachmentSlot, attId: string) => {
    const current = profile.selectedAttachments[slot];
    const nextMap = { ...profile.selectedAttachments };
    if (current === attId) {
      delete nextMap[slot];
    } else {
      nextMap[slot] = attId;
    }
    onUpdateProfile({ ...profile, selectedAttachments: nextMap });
  };

  const handleEquip = () => {
    if (!isUnlocked) return;
    soundEngine.playReload(inspectedWeapon.category);
    onUpdateProfile({ ...profile, selectedWeaponId: inspectedWeapon.id });
  };

  const handleUnlockWithCoins = () => {
    if (isUnlocked || profile.coins < coinCost) return;
    soundEngine.playCrateOpen();
    onUpdateProfile({
      ...profile,
      coins: profile.coins - coinCost,
      unlockedWeapons: [...profile.unlockedWeapons, inspectedWeapon.id],
      selectedWeaponId: inspectedWeapon.id,
    });
  };

  return (
    <div className="gunsmith-grid">
      {/* Left: 3D Preview, Equip/Unlock Action & Stats */}
      <div className="panel preview-panel">
        <div className="preview-header">
          <div>
            <span className="badge">
              {inspectedWeapon.category.toUpperCase()} • {inspectedWeapon.fireMode.toUpperCase()}
            </span>
            <h2>{inspectedWeapon.name}</h2>
            <p className="muted">
              Skin: <strong>{selectedSkin.name}</strong> •{' '}
              {isUnlocked ? 'Unlocked' : `Locked (${coinCost} Coins)`}
            </p>
          </div>
          <div className="preview-actions">
            {isUnlocked ? (
              <button
                className={isEquipped ? 'btn-secondary' : 'btn-primary'}
                disabled={isEquipped}
                onClick={handleEquip}
              >
                <Check size={15} /> {isEquipped ? 'Equipped' : 'Equip Gun'}
              </button>
            ) : (
              <button
                className="btn-primary"
                disabled={profile.coins < coinCost}
                onClick={handleUnlockWithCoins}
              >
                <Coins size={15} /> Unlock ({coinCost} Coins)
              </button>
            )}
            <button
              className={`chip ${evenPreview ? 'chip-active' : ''}`}
              onClick={() => setEvenPreview((v) => !v)}
            >
              <Shield size={14} /> Even Footing
            </button>
            <button
              className={`chip ${autoSpin ? 'chip-active' : ''}`}
              onClick={() => setAutoSpin((v) => !v)}
            >
              <RotateCw size={14} /> Spin
            </button>
            <button
              className="chip"
              onClick={() =>
                soundEngine.playShot(
                  inspectedWeapon.category,
                  profile.hapticsEnabled,
                  inspectedWeapon.id,
                  equippedAttachmentIds.includes('muzzle_supp')
                )
              }
            >
              <Volume2 size={14} /> Test Fire
            </button>
          </div>
        </div>

        <div className="stage-wrap">
          <div ref={mountRef} className="three-stage" />
          {modelLoading && (
            <div className="stage-loading-pill">Loading 3D weapon model...</div>
          )}
          {!isUnlocked && (
            <div className="stage-lock-pill">
              <Lock size={13} /> Previewing Locked Gun — Earn Coins by playing to unlock ({profile.coins}/{coinCost} Coins)
            </div>
          )}
        </div>
        <p className="hint-text">Drag to rotate 3D firearm • Locked guns can be inspected freely</p>

        {/* Stat Bars */}
        <div className="stats-list">
          <StatRow label="Damage" base={baseStats.damage * baseStats.burst} modded={moddedStats.damage * moddedStats.burst} max={400} />
          <StatRow label="Fire Rate (RPM)" base={baseStats.rpm} modded={moddedStats.rpm} max={1000} />
          <StatRow label="Range (m)" base={baseStats.rangeMeters} modded={moddedStats.rangeMeters} max={100} />
          <StatRow label="Mag Capacity" base={baseStats.magSize} modded={moddedStats.magSize} max={105} />
          <StatRow label="Reload (ms)" base={baseStats.reloadMs} modded={moddedStats.reloadMs} max={3500} invert />
        </div>

        {/* Skins Strip */}
        <div className="section-block">
          <h3><Sparkles size={14} /> Blaster Skins</h3>
          <div className="skin-row">
            {spec.skins.map((skin) => {
              const unlocked = profile.unlockedSkins.includes(skin.id);
              const active = profile.selectedSkinId === skin.id;
              return (
                <button
                  key={skin.id}
                  disabled={!unlocked}
                  onClick={() => onUpdateProfile({ ...profile, selectedSkinId: skin.id })}
                  className={`skin-pill ${active ? 'active' : ''}`}
                  style={{
                    borderColor: active ? skin.emissiveHex : undefined,
                  }}
                >
                  <span
                    className="swatch"
                    style={{ background: `linear-gradient(135deg, ${skin.secondaryHex}, ${skin.emissiveHex})` }}
                  />
                  <span>{skin.name}</span>
                  {!unlocked && <small>Drop</small>}
                </button>
              );
            })}
          </div>
        </div>
      </div>

      {/* Right: 23-Weapon Arsenal & 9-Slot Gunsmith */}
      <div className="panel arsenal-panel">
        <div className="section-block">
          <h3><Crosshair size={14} /> Arsenal ({spec.weapons.length} Guns)</h3>
          <div className="cat-tabs">
            {CATEGORIES.map((cat) => (
              <button
                key={cat}
                className={`chip ${category === cat ? 'chip-active' : ''}`}
                onClick={() => setCategory(cat)}
              >
                {cat.toUpperCase()}
              </button>
            ))}
          </div>

          <div className="weapon-list">
            {filteredWeapons.map((w) => {
              const inspecting = w.id === inspectedWeapon.id;
              const equipped = w.id === profile.selectedWeaponId;
              const cost = getWeaponCoinCost(w);
              const unlocked = profile.unlockedWeapons.includes(w.id) || cost === 0;
              return (
                <button
                  key={w.id}
                  onClick={() => setInspectedWeaponId(w.id)}
                  className={`weapon-card ${inspecting ? 'active' : ''} ${!unlocked ? 'locked-preview' : ''}`}
                >
                  <div className="wc-top">
                    <strong>{w.name}</strong>
                    <span
                      className="tier-pill"
                      style={{
                        color: equipped ? '#059669' : unlocked ? '#0284C7' : '#D97706',
                      }}
                    >
                      {equipped ? 'EQUIPPED' : unlocked ? 'OWNED' : `${cost} COINS`}
                    </span>
                  </div>
                  <div className="wc-meta">
                    <span>{w.damage}{w.burst > 1 ? `×${w.burst}` : ''} DMG</span>
                    <span>{w.rpm} RPM</span>
                    <span>{w.magSize} MAG</span>
                  </div>
                </button>
              );
            })}
          </div>
        </div>

        <div className="section-block">
          <h3>9-Slot Gunsmith</h3>
          <div className="slot-tabs">
            {spec.attachmentSlots.map((slot) => {
              const equipped = Boolean(profile.selectedAttachments[slot]);
              return (
                <button
                  key={slot}
                  className={`chip ${activeSlot === slot ? 'chip-active' : ''} ${equipped ? 'chip-equipped' : ''}`}
                  onClick={() => setActiveSlot(slot)}
                >
                  {slot.toUpperCase()}
                </button>
              );
            })}
          </div>

          <div className="att-list">
            {slotAttachments.map((att) => {
              const unlocked = profile.unlockedAttachments.includes(att.id);
              const equipped = profile.selectedAttachments[activeSlot] === att.id;
              return (
                <button
                  key={att.id}
                  disabled={!unlocked}
                  onClick={() => toggleAttachment(activeSlot, att.id)}
                  className={`att-card ${equipped ? 'active' : ''}`}
                >
                  <div>
                    <strong>{att.name}</strong>
                    <p className="muted">
                      {[
                        att.damageMult && `DMG ×${att.damageMult}`,
                        att.rpmMult && `RPM ×${att.rpmMult}`,
                        att.rangeMult && `RNG ×${att.rangeMult}`,
                        att.magMult && `MAG ×${att.magMult}`,
                        att.reloadMult && `RLD ×${att.reloadMult}`,
                        att.recoilMult && `REC ×${att.recoilMult}`,
                        att.adsSpreadMult && `SPR ×${att.adsSpreadMult}`,
                        att.adsZoom && `ZOOM ${att.adsZoom}×`,
                      ]
                        .filter(Boolean)
                        .join(' • ')}
                    </p>
                  </div>
                  <span className="tier-pill">
                    {!unlocked ? 'DROP' : equipped ? 'EQUIPPED' : 'EQUIP'}
                  </span>
                </button>
              );
            })}
          </div>
        </div>
      </div>
    </div>
  );
};

const StatRow: React.FC<{
  label: string;
  base: number;
  modded: number;
  max: number;
  invert?: boolean;
}> = ({ label, base, modded, max, invert }) => {
  const diff = modded - base;
  const better = invert ? diff < 0 : diff > 0;
  const pct = Math.min(100, Math.round((modded / max) * 100));

  return (
    <div className="stat-row">
      <div className="stat-labels">
        <span>{label}</span>
        <span>
          <strong>{modded}</strong>
          {diff !== 0 && (
            <small style={{ color: better ? '#059669' : '#DC2626', marginLeft: 6 }}>
              ({diff > 0 ? `+${diff}` : diff})
            </small>
          )}
        </span>
      </div>
      <div className="stat-bar">
        <div
          className="stat-fill"
          style={{
            width: `${pct}%`,
            background: better ? '#059669' : '#0284C7',
          }}
        />
      </div>
    </div>
  );
};
