import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { MeshoptDecoder } from 'three/examples/jsm/libs/meshopt_decoder.module.js';
import type { SkinSpec, WeaponSpec } from '../types/game';
import { getBrushedMetalBump, getHoloReticleTexture, getMuzzleFlashTexture } from './pbrTextures';

export interface BuiltWeapon {
  root: THREE.Group;
  modelHolder: THREE.Group;
  magazineGroup: THREE.Group;
  magRestPos: THREE.Vector3;
  muzzleAnchor: THREE.Object3D;
  muzzleFlash: THREE.Sprite;
  energyMaterial: THREE.MeshStandardMaterial;
  laserBeam: THREE.Mesh | null;
  cancel: () => void;
}

const gltfLoader = new GLTFLoader();
gltfLoader.setMeshoptDecoder(MeshoptDecoder);
const glbCache = new Map<string, THREE.Group>();
const glbPromiseCache = new Map<string, Promise<THREE.Group | null>>();
let sharedMetalMat: THREE.MeshStandardMaterial | null = null;
let preloadStarted = false;

interface WeaponGlbEntry {
  file: string;
  targetLen: number;
}

const WEAPON_GLB_MAP: Record<string, WeaponGlbEntry> = {
  pistol_spark: { file: 'zz_glock.glb', targetLen: 0.34 },
  pistol_viper: { file: 'zz_pistol.glb', targetLen: 0.34 },
  pistol_magnum: { file: 'zz_revolver.glb', targetLen: 0.38 },
  pistol_triad: { file: 'zz_deagle.glb', targetLen: 0.38 },
  pistol_ion: { file: 'zz_pistol.glb', targetLen: 0.35 },

  smg_kestrel: { file: 'zz_mp5.glb', targetLen: 0.56 },
  smg_vector: { file: 'zz_smg.glb', targetLen: 0.50 },
  smg_helix: { file: 'zz_p90.glb', targetLen: 0.50 },
  smg_mirage: { file: 'zz_mp5.glb', targetLen: 0.58 },

  rifle_caracal: { file: 'zz_scar.glb', targetLen: 0.72 },
  rifle_vanguard: { file: 'zz_m4.glb', targetLen: 0.74 },
  rifle_tempest: { file: 'zz_ak.glb', targetLen: 0.76 },
  rifle_phantom: { file: 'zz_bren.glb', targetLen: 0.70 },
  rifle_aurora: { file: 'zz_vss.glb', targetLen: 0.76 },
  rifle_scarab: { file: 'zz_scar.glb', targetLen: 0.76 },
  rifle_dmr_lynx: { file: 'zz_dmr.glb', targetLen: 0.84 },
  rifle_dmr_falcon: { file: 'zz_hunting.glb', targetLen: 0.88 },
  rifle_sniper_longbow: { file: 'zz_sniper.glb', targetLen: 0.96 },

  shotgun_breacher: { file: 'zz_shotgun.glb', targetLen: 0.78 },
  shotgun_striker: { file: 'zz_aa12.glb', targetLen: 0.74 },
  shotgun_slug: { file: 'zz_spas.glb', targetLen: 0.80 },

  heavy_mammoth: { file: 'zz_lmg.glb', targetLen: 0.88 },
  heavy_havoc: { file: 'zz_rpg.glb', targetLen: 0.92 },
};

async function ensureGlbLoaded(url: string): Promise<THREE.Group | null> {
  if (glbCache.has(url)) {
    return glbCache.get(url)!;
  }
  const existing = glbPromiseCache.get(url);
  if (existing) {
    return existing;
  }
  const pending = gltfLoader
    .loadAsync(url)
    .then((gltf) => {
      glbCache.set(url, gltf.scene);
      return gltf.scene;
    })
    .catch(() => null)
    .finally(() => {
      glbPromiseCache.delete(url);
    });
  glbPromiseCache.set(url, pending);
  return pending;
}

async function loadCachedGlb(url: string): Promise<THREE.Group | null> {
  const base = await ensureGlbLoaded(url);
  return base ? base.clone(true) : null;
}

export function isWeaponGlbCached(weaponId: string): boolean {
  const entry = WEAPON_GLB_MAP[weaponId] || { file: 'zz_m4.glb', targetLen: 0.74 };
  return glbCache.has(`/models/weapons/${entry.file}`);
}

/**
 * Gently preloads unique weapon .glb files in small batches so Gunsmith inspection
 * switches instantly without flooding mobile bandwidth.
 */
export function preloadWeaponModels(priorityWeaponIds: string[] = []): void {
  if (typeof window === 'undefined' || preloadStarted) return;
  preloadStarted = true;
  const files: string[] = [];
  const seen = new Set<string>();
  const addId = (id: string) => {
    const file = (WEAPON_GLB_MAP[id] || { file: 'zz_m4.glb' }).file;
    if (!seen.has(file)) {
      seen.add(file);
      files.push(`/models/weapons/${file}`);
    }
  };
  priorityWeaponIds.forEach(addId);
  Object.keys(WEAPON_GLB_MAP).forEach(addId);

  void (async () => {
    for (let i = 0; i < files.length; i += 3) {
      await Promise.all(files.slice(i, i + 3).map((u) => ensureGlbLoaded(u)));
    }
  })();
}

function getSharedMetalMaterial(): THREE.MeshStandardMaterial {
  if (!sharedMetalMat) {
    sharedMetalMat = new THREE.MeshStandardMaterial({
      color: 0x161b24,
      metalness: 0.85,
      roughness: 0.32,
      bumpMap: getBrushedMetalBump(),
      bumpScale: 0.002,
      envMapIntensity: 1.4,
    });
  }
  return sharedMetalMat;
}

function normalizePbrWeapon(
  scene: THREE.Group,
  targetLen: number,
  skin: SkinSpec
): { muzzleZ: number; topY: number; bottomY: number } {
  scene.updateMatrixWorld(true);

  const box = new THREE.Box3().setFromObject(scene);
  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  const maxDim = Math.max(size.x, size.y, size.z, 0.001);
  const scale = targetLen / maxDim;
  scene.scale.setScalar(scale);
  scene.updateMatrixWorld(true);

  const scaledBox = new THREE.Box3().setFromObject(scene);
  scaledBox.getCenter(center);
  scene.position.sub(center);
  scene.updateMatrixWorld(true);

  const finalBox = new THREE.Box3().setFromObject(scene);
  const tint = new THREE.Color(skin.secondaryHex);

  scene.traverse((obj) => {
    if ((obj as THREE.Mesh).isMesh) {
      const mesh = obj as THREE.Mesh;
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      const updated = mats.map((m) => {
        const cloned = m.clone() as THREE.MeshStandardMaterial;
        cloned.envMapIntensity = 1.45;
        if (skin.id !== 'skin_tactical' && cloned.color) {
          cloned.color.lerp(tint, skin.id === 'skin_gold' ? 0.55 : 0.35);
          cloned.metalness = Math.max(cloned.metalness ?? 0.4, skin.metalness * 0.85);
          cloned.roughness = Math.min(cloned.roughness ?? 0.55, skin.roughness);
        }
        return cloned;
      });
      mesh.material = updated.length === 1 ? updated[0] : updated;
    }
  });

  return {
    muzzleZ: finalBox.min.z,
    topY: finalBox.max.y,
    bottomY: finalBox.min.y,
  };
}

export function buildModularWeapon(
  weapon: WeaponSpec,
  attachmentIds: string[],
  skin: SkinSpec,
  onReady?: () => void
): BuiltWeapon {
  const root = new THREE.Group();
  root.name = `weapon_${weapon.id}`;

  const modelHolder = new THREE.Group();
  root.add(modelHolder);

  const magazineGroup = new THREE.Group();
  magazineGroup.name = 'tactical_magazine';
  const magRestPos = new THREE.Vector3(0, -0.06, -0.04);
  magazineGroup.position.copy(magRestPos);
  modelHolder.add(magazineGroup);

  const accentHex = skin.id === 'skin_tactical' ? weapon.accent : skin.emissiveHex;
  const energyMat = new THREE.MeshStandardMaterial({
    color: new THREE.Color(accentHex),
    emissive: new THREE.Color(accentHex),
    emissiveIntensity: 2.0,
    metalness: 0.2,
    roughness: 0.15,
  });

  const metalMat = getSharedMetalMaterial();

  const muzzleAnchor = new THREE.Object3D();
  muzzleAnchor.position.set(0, 0.02, -0.36);
  root.add(muzzleAnchor);

  const flashMat = new THREE.SpriteMaterial({
    map: getMuzzleFlashTexture(),
    color: new THREE.Color(0xffb74d),
    blending: THREE.AdditiveBlending,
    transparent: true,
    opacity: 0,
    depthWrite: false,
  });
  const muzzleFlash = new THREE.Sprite(flashMat);
  muzzleFlash.scale.set(0.26, 0.26, 1);
  muzzleFlash.position.set(0, 0.02, -0.4);
  root.add(muzzleFlash);

  let laserBeam: THREE.Mesh | null = null;
  if (attachmentIds.includes('laser_ir')) {
    const beamGeo = new THREE.CylinderGeometry(0.0018, 0.0018, 18, 6);
    const beamMat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(accentHex),
      transparent: true,
      opacity: 0.5,
    });
    laserBeam = new THREE.Mesh(beamGeo, beamMat);
    laserBeam.rotation.x = Math.PI / 2;
    laserBeam.position.set(0.024, 0.015, -9.2);
    root.add(laserBeam);
  }

  const entry = WEAPON_GLB_MAP[weapon.id] || { file: 'zz_m4.glb', targetLen: 0.74 };
  let isCancelled = false;

  void (async () => {
    const gunScene = await loadCachedGlb(`/models/weapons/${entry.file}`);
    if (!gunScene || isCancelled) return;

    const { muzzleZ, topY, bottomY } = normalizePbrWeapon(gunScene, entry.targetLen, skin);
    modelHolder.clear();
    modelHolder.add(gunScene);

    // Tactical detachable 3D magazine (visibly drops & reinserts on reload)
    magazineGroup.clear();
    const isDrum = weapon.id === 'shotgun_striker' || weapon.id === 'heavy_mammoth';
    const isPistol = weapon.category === 'pistol';
    const isExtMag = attachmentIds.includes('mag_ext');
    if (isDrum) {
      const drum = new THREE.Mesh(new THREE.CylinderGeometry(0.052, 0.052, 0.048, 20), metalMat);
      drum.rotation.x = Math.PI / 2;
      const cap = new THREE.Mesh(new THREE.CylinderGeometry(0.022, 0.022, 0.051, 16), energyMat);
      cap.rotation.x = Math.PI / 2;
      magazineGroup.add(drum, cap);
      magRestPos.set(0, bottomY * 0.55 - 0.02, -entry.targetLen * 0.07);
    } else if (isPistol) {
      const magH = isExtMag ? 0.11 : 0.075;
      const stick = new THREE.Mesh(new THREE.BoxGeometry(0.02, magH, 0.03), metalMat);
      const basePlate = new THREE.Mesh(new THREE.BoxGeometry(0.024, 0.012, 0.036), energyMat);
      basePlate.position.set(0, -magH * 0.5, 0);
      magazineGroup.add(stick, basePlate);
      magazineGroup.rotation.x = 0.24;
      magRestPos.set(0, bottomY * 0.65 - magH * 0.35, entry.targetLen * 0.16);
    } else {
      const magH = isExtMag ? 0.135 : 0.095;
      const body = new THREE.Mesh(new THREE.BoxGeometry(0.024, magH, 0.048), metalMat);
      const stripe = new THREE.Mesh(new THREE.BoxGeometry(0.026, magH * 0.48, 0.008), energyMat);
      stripe.position.set(0, 0, -0.018);
      const floorPlate = new THREE.Mesh(new THREE.BoxGeometry(0.028, 0.012, 0.054), metalMat);
      floorPlate.position.set(0, -magH * 0.5, 0);
      magazineGroup.add(body, stripe, floorPlate);
      magazineGroup.rotation.x = weapon.category === 'rifle' ? -0.16 : -0.06;
      magRestPos.set(0, bottomY * 0.52 - magH * 0.38, -entry.targetLen * 0.08);
    }
    magazineGroup.position.copy(magRestPos);
    modelHolder.add(magazineGroup);

    let effectiveMuzzleZ = muzzleZ;

    // Realistic tactical optic mounts
    if (attachmentIds.includes('optic_holo')) {
      const frame = new THREE.Mesh(new THREE.BoxGeometry(0.036, 0.034, 0.054), metalMat);
      frame.position.set(0, topY + 0.018, 0.01);
      modelHolder.add(frame);
      const reticle = new THREE.Mesh(
        new THREE.PlaneGeometry(0.026, 0.026),
        new THREE.MeshBasicMaterial({
          map: getHoloReticleTexture(accentHex),
          transparent: true,
          depthWrite: false,
          side: THREE.DoubleSide,
        })
      );
      reticle.position.set(0, topY + 0.02, 0.01);
      modelHolder.add(reticle);
    } else if (attachmentIds.includes('optic_acog')) {
      const scope = new THREE.Mesh(
        new THREE.CylinderGeometry(0.016, 0.019, 0.14, 18),
        metalMat
      );
      scope.rotation.x = Math.PI / 2;
      scope.position.set(0, topY + 0.022, 0.0);
      modelHolder.add(scope);
    }

    // Realistic matte suppressor or muzzle brake
    if (attachmentIds.includes('muzzle_supp')) {
      const supp = new THREE.Mesh(
        new THREE.CylinderGeometry(0.018, 0.018, 0.14, 20),
        metalMat
      );
      supp.rotation.x = Math.PI / 2;
      supp.position.set(0, 0.02, muzzleZ - 0.065);
      modelHolder.add(supp);
      effectiveMuzzleZ -= 0.13;
    } else if (attachmentIds.includes('muzzle_comp')) {
      const comp = new THREE.Mesh(new THREE.BoxGeometry(0.028, 0.028, 0.055), metalMat);
      comp.position.set(0, 0.02, muzzleZ - 0.025);
      modelHolder.add(comp);
      effectiveMuzzleZ -= 0.05;
    }

    // Underbarrel tactical grip / bipod
    if (attachmentIds.includes('under_angled')) {
      const grip = new THREE.Mesh(new THREE.BoxGeometry(0.024, 0.055, 0.038), metalMat);
      grip.position.set(0, bottomY * 0.45, muzzleZ * 0.48);
      grip.rotation.x = -0.3;
      modelHolder.add(grip);
    } else if (attachmentIds.includes('under_bipod')) {
      for (const side of [-1, 1]) {
        const leg = new THREE.Mesh(new THREE.CylinderGeometry(0.005, 0.006, 0.11, 10), metalMat);
        leg.position.set(side * 0.028, bottomY * 0.55, muzzleZ * 0.65);
        leg.rotation.z = side * 0.3;
        modelHolder.add(leg);
      }
    }

    // Overclock energy capacitor
    if (attachmentIds.includes('perk_overclock')) {
      const cell = new THREE.Mesh(new THREE.CylinderGeometry(0.009, 0.009, 0.07, 12), energyMat);
      cell.rotation.x = Math.PI / 2;
      cell.position.set(-0.036, 0.02, 0.01);
      modelHolder.add(cell);
    }

    muzzleAnchor.position.set(0, 0.02, effectiveMuzzleZ);
    muzzleFlash.position.set(0, 0.02, effectiveMuzzleZ - 0.04);
    onReady?.();
  })();

  return {
    root,
    modelHolder,
    magazineGroup,
    magRestPos,
    muzzleAnchor,
    muzzleFlash,
    energyMaterial: energyMat,
    laserBeam,
    cancel: () => {
      isCancelled = true;
    },
  };
}
