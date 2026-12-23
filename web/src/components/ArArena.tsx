import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import * as THREE from 'three';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import {
  AlertTriangle,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronUp,
  Crosshair,
  Flame,
  LogOut,
  Maximize2,
  RotateCcw,
  ShieldAlert,
  SlidersHorizontal,
  Target,
  Zap,
} from 'lucide-react';
import type {
  GameSpec,
  HudControlKey,
  PlayerProfile,
  PlayerSnapshot,
  RgbColor,
  RoomSnapshot,
  ServerMessage,
  SoloBossSpec,
  SoloDroneSpec,
} from '../types/game';
import { computeEffectiveStats } from '../services/spec';
import { cloneDefaultHudLayout } from '../services/profile';
import { buildModularWeapon, preloadWeaponModels } from '../three/weaponBuilder';
import { buildDroneMesh } from '../three/droneBuilder';
import { soundEngine } from '../services/audio';
import { SquadSocketClient } from '../services/network';
import { HudLayoutEditor } from './HudLayoutEditor';

interface ArArenaProps {
  mode: 'solo' | 'squad';
  spec: GameSpec;
  profile: PlayerProfile;
  room: RoomSnapshot | null;
  playerId: string | null;
  socket: SquadSocketClient | null;
  lastServerMessage: ServerMessage | null;
  onUpdateProfile?: (next: PlayerProfile) => void;
  onExit: (summary?: { score: number; kills: number; waveReached: number }) => void;
}

interface ActiveDrone {
  uid: string;
  name: string;
  hp: number;
  maxHp: number;
  speed: number;
  damage: number;
  fireIntervalMs: number;
  lastFiredAt: number;
  score: number;
  isBoss: boolean;
  bossSpec?: SoloBossSpec;
  angle: number;
  elevation: number;
  distance: number;
  bobPhase: number;
  color: string;
  mesh: THREE.Group;
}

interface DroneRadarState {
  leftNearestDist: number | null;
  rightNearestDist: number | null;
  upNearestDist: number | null;
  downNearestDist: number | null;
  blips: Array<{ uid: string; deltaNorm: number; color: string; isBoss: boolean }>;
}

function getCameraAimBasis(camera: THREE.PerspectiveCamera | null): {
  yaw: number;
  pitchRatio: number;
} {
  if (!camera) return { yaw: 0, pitchRatio: 0 };
  const fwd = new THREE.Vector3(0, 0, -1).applyQuaternion(camera.quaternion);
  const horiz = Math.hypot(fwd.x, fwd.z);
  const yaw = horiz > 0.05 ? Math.atan2(fwd.x, -fwd.z) : 0;
  const pitchRatio = THREE.MathUtils.clamp(fwd.y / Math.max(0.25, horiz), -1.2, 1.2);
  return { yaw, pitchRatio };
}

export const ArArena: React.FC<ArArenaProps> = ({
  mode,
  spec,
  profile,
  room,
  playerId,
  socket,
  lastServerMessage,
  onUpdateProfile,
  onExit,
}) => {
  const videoRef = useRef<HTMLVideoElement | null>(null);
  const canvasHostRef = useRef<HTMLDivElement | null>(null);
  const sampleCanvasRef = useRef<HTMLCanvasElement | null>(null);

  const [hudEditorOpen, setHudEditorOpen] = useState(false);
  const [cameraActive, setCameraActive] = useState(false);
  const [cameraError, setCameraError] = useState<string | null>(null);
  const [lowLight, setLowLight] = useState(false);
  const [speedLock, setSpeedLock] = useState(false);
  const [adsActive, setAdsActive] = useState(false);
  const [hitMarker, setHitMarker] = useState<'none' | 'hit' | 'crit'>('none');
  const [flashBlind, setFlashBlind] = useState(false);
  const [damageFlash, setDamageFlash] = useState(false);
  const [statusBanner, setStatusBanner] = useState<string | null>(null);
  const [damagePopup, setDamagePopup] = useState<{ text: string; key: number } | null>(null);
  const [remainingSec, setRemainingSec] = useState(room?.remainingSec ?? spec.rules.matchDurationSec);

  // Solo state
  const [soloWave, setSoloWave] = useState(1);
  const [soloScore, setSoloScore] = useState(0);
  const [soloKills, setSoloKills] = useState(0);
  const [soloHp, setSoloHp] = useState(spec.rules.baseHealth);
  const [soloMaxHp, setSoloMaxHp] = useState(spec.rules.baseHealth);
  const [activeCoreBonus, setActiveCoreBonus] = useState<string | null>(null);
  const [soloGameOver, setSoloGameOver] = useState(false);
  const [bossHud, setBossHud] = useState<{ name: string; hp: number; maxHp: number; color: string } | null>(null);
  const [droneRadar, setDroneRadar] = useState<DroneRadarState>({
    leftNearestDist: null,
    rightNearestDist: null,
    upNearestDist: null,
    downNearestDist: null,
    blips: [],
  });

  // Ammo & reload state
  const attachmentIds = useMemo(
    () => Object.values(profile.selectedAttachments).filter((x): x is string => Boolean(x)),
    [profile.selectedAttachments]
  );
  const weaponSpec = useMemo(
    () => spec.weapons.find((w) => w.id === profile.selectedWeaponId) || spec.weapons[0],
    [spec.weapons, profile.selectedWeaponId]
  );
  const skinSpec = useMemo(
    () => spec.skins.find((s) => s.id === profile.selectedSkinId) || spec.skins[0],
    [spec.skins, profile.selectedSkinId]
  );
  const effectiveStats = useMemo(
    () =>
      computeEffectiveStats(
        spec,
        weaponSpec.id,
        attachmentIds,
        mode === 'squad' && Boolean(room?.evenFooting)
      )!,
    [spec, weaponSpec.id, attachmentIds, mode, room?.evenFooting]
  );

  const [ammo, setAmmo] = useState(effectiveStats.magSize);
  const [reloading, setReloading] = useState(false);
  const [gadgetCooldownUntil, setGadgetCooldownUntil] = useState(0);
  const [cooldownLeftSec, setCooldownLeftSec] = useState(0);

  // Squad PvP state
  const [selectedTargetId, setSelectedTargetId] = useState<string | null>(null);
  const [tagCardPopup, setTagCardPopup] = useState<{
    attackerName: string;
    weaponName: string;
    title: string;
    subtitle: string;
    accent: string;
  } | null>(null);

  const meInRoom: PlayerSnapshot | undefined = useMemo(
    () => room?.players.find((p) => p.id === playerId),
    [room, playerId]
  );
  const enemiesInRoom = useMemo(
    () =>
      (room?.players || []).filter(
        (p) =>
          p.id !== playerId &&
          (room?.mode === 'ffa' || p.team !== meInRoom?.team)
      ),
    [room, playerId, meInRoom?.team]
  );

  // Mutable refs for 60fps loop
  const yawRef = useRef(0);
  const pitchRef = useRef(0);
  const gyroQuatRef = useRef(new THREE.Quaternion());
  const hasGyroRef = useRef(false);
  const needsRecenterRef = useRef(true);
  const recoilRef = useRef(0);
  const seqRef = useRef(1);
  const lastShotAtRef = useRef(0);
  const dronesRef = useRef<ActiveDrone[]>([]);
  const sceneRef = useRef<THREE.Scene | null>(null);
  const cameraRef = useRef<THREE.PerspectiveCamera | null>(null);
  const weaponGroupRef = useRef<THREE.Group | null>(null);
  const magazineGroupRef = useRef<THREE.Group | null>(null);
  const magRestPosRef = useRef(new THREE.Vector3(0, -0.06, -0.04));
  const reloadAnimRef = useRef<{ active: boolean; startAt: number; durationMs: number }>({
    active: false,
    startAt: 0,
    durationMs: 1500,
  });
  const muzzleAnchorRef = useRef<THREE.Object3D | null>(null);
  const muzzleFlashRef = useRef<THREE.Sprite | null>(null);
  const tracersRef = useRef<Array<{ mesh: THREE.Mesh; expiresAt: number }>>([]);
  const ammoRef = useRef(ammo);
  ammoRef.current = ammo;
  const reloadingRef = useRef(reloading);
  reloadingRef.current = reloading;
  const speedLockRef = useRef(speedLock);
  speedLockRef.current = speedLock;
  const soloGameOverRef = useRef(soloGameOver);
  soloGameOverRef.current = soloGameOver;
  const fireHeldRef = useRef(false);
  const autoFireIntervalRef = useRef<number | null>(null);
  const burstBusyRef = useRef(false);
  const fireSingleShotRef = useRef<() => boolean>(() => false);
  const soloHpRef = useRef(soloHp);
  soloHpRef.current = soloHp;
  const soloWaveRef = useRef(soloWave);
  soloWaveRef.current = soloWave;
  const activeCoreRef = useRef(activeCoreBonus);
  activeCoreRef.current = activeCoreBonus;
  const adsActiveRef = useRef(adsActive);
  adsActiveRef.current = adsActive;
  const adsZoomRef = useRef(effectiveStats.adsZoom);
  adsZoomRef.current = effectiveStats.adsZoom;
  const timeoutsRef = useRef<number[]>([]);

  const scheduleTimeout = useCallback((fn: () => void, ms: number) => {
    const id = window.setTimeout(fn, ms);
    timeoutsRef.current.push(id);
    return id;
  }, []);

  useEffect(() => {
    return () => {
      for (const id of timeoutsRef.current) {
        clearTimeout(id);
      }
      timeoutsRef.current = [];
    };
  }, []);

  const recenterDrones = useCallback(() => {
    const cam = cameraRef.current;
    if (!cam || dronesRef.current.length === 0) return;
    cam.updateMatrixWorld();
    const { yaw, pitchRatio } = getCameraAimBasis(cam);
    const count = dronesRef.current.length;
    dronesRef.current.forEach((d, i) => {
      const spread = count === 1 ? 0 : ((i / (count - 1)) - 0.5) * 0.72;
      d.angle = yaw + spread;
      d.elevation = THREE.MathUtils.clamp(
        pitchRatio * d.distance + (d.isBoss ? 0.12 : ((i % 3) - 1) * 0.2),
        -3.2,
        3.6
      );
      d.mesh.position.set(
        Math.sin(d.angle) * d.distance,
        d.elevation,
        -Math.cos(d.angle) * d.distance
      );
    });
  }, []);

  // Auto-enter fullscreen + landscape orientation on arena launch, restore on exit
  const enterFullscreenLandscape = useCallback(() => {
    const el = document.documentElement;
    el.requestFullscreen?.().catch(() => {});
    const orient = screen.orientation as unknown as { lock?: (m: string) => Promise<void> };
    orient?.lock?.('landscape').catch(() => {});
    needsRecenterRef.current = true;
  }, []);

  useEffect(() => {
    enterFullscreenLandscape();
    const onOrientChange = () => {
      needsRecenterRef.current = true;
    };
    window.addEventListener('orientationchange', onOrientChange);
    screen.orientation?.addEventListener?.('change', onOrientChange);
    return () => {
      window.removeEventListener('orientationchange', onOrientChange);
      screen.orientation?.removeEventListener?.('change', onOrientChange);
      const orient = screen.orientation as unknown as { unlock?: () => void };
      orient?.unlock?.();
      if (document.fullscreenElement) {
        document.exitFullscreen?.().catch(() => {});
      }
    };
  }, [enterFullscreenLandscape]);

  // Smooth 1s match timer in Squad mode
  useEffect(() => {
    if (room?.remainingSec != null) {
      setRemainingSec(room.remainingSec);
    }
  }, [room?.remainingSec]);

  useEffect(() => {
    if (mode !== 'squad') return;
    const id = window.setInterval(() => {
      setRemainingSec((s) => Math.max(0, s - 1));
    }, 1000);
    return () => clearInterval(id);
  }, [mode]);

  // Sync selected target in Squad mode
  useEffect(() => {
    if (mode === 'squad' && enemiesInRoom.length > 0 && !enemiesInRoom.some((e) => e.id === selectedTargetId)) {
      setSelectedTargetId(enemiesInRoom[0].id);
    }
  }, [mode, enemiesInRoom, selectedTargetId]);

  // Sync server ammo/reload state in Squad mode
  useEffect(() => {
    if (mode === 'squad' && meInRoom) {
      setAmmo(meInRoom.ammo);
      setReloading(meInRoom.reloading);
    }
  }, [mode, meInRoom]);

  // Handle incoming WebSocket combat events (exact real-time server damage)
  useEffect(() => {
    if (mode !== 'squad' || !lastServerMessage) return;

    if (lastServerMessage.type === 'player_hit') {
      if (lastServerMessage.attacker_id === playerId) {
        soundEngine.playHitMarker(lastServerMessage.damage >= 140);
        setHitMarker(lastServerMessage.damage >= 140 ? 'crit' : 'hit');
        const targetName =
          room?.players.find((p) => p.id === lastServerMessage.target_id)?.name || 'Target';
        setDamagePopup({
          text: `-${lastServerMessage.damage} HP (${targetName})`,
          key: Date.now(),
        });
        scheduleTimeout(() => setHitMarker('none'), 160);
        scheduleTimeout(() => setDamagePopup(null), 900);
      } else if (lastServerMessage.target_id === playerId) {
        setDamageFlash(true);
        scheduleTimeout(() => setDamageFlash(false), 220);
      }
    } else if (lastServerMessage.type === 'player_tagged') {
      if (lastServerMessage.attacker_id === playerId) {
        soundEngine.playElimination();
        setStatusBanner(`TAGGED ${lastServerMessage.target_name}! (+100)`);
        scheduleTimeout(() => setStatusBanner(null), 2200);
      }
      if (lastServerMessage.target_id === playerId) {
        const card =
          spec.tagCards.find((c) => c.id === lastServerMessage.tag_card_id) || spec.tagCards[0];
        const wpn =
          spec.weapons.find((w) => w.id === lastServerMessage.weapon_id)?.name ||
          lastServerMessage.weapon_id;
        setTagCardPopup({
          attackerName: lastServerMessage.attacker_name,
          weaponName: wpn,
          title: card.title,
          subtitle: card.subtitle,
          accent: card.accent,
        });
        scheduleTimeout(() => setTagCardPopup(null), lastServerMessage.respawn_delay_ms);
      }
    } else if (lastServerMessage.type === 'gadget_triggered') {
      if (
        lastServerMessage.effect.startsWith('blind') &&
        lastServerMessage.affected_player_ids.includes(playerId || '') &&
        !profile.hideFlashes
      ) {
        soundEngine.playFlashbang();
        setFlashBlind(true);
        scheduleTimeout(() => setFlashBlind(false), 2800);
      } else if (
        lastServerMessage.effect === 'instant_cooldown' &&
        lastServerMessage.attacker_id === playerId
      ) {
        soundEngine.playCooldownPurge();
        reloadingRef.current = false;
        setReloading(false);
        reloadAnimRef.current.active = false;
        ammoRef.current = effectiveStats.magSize;
        setAmmo(effectiveStats.magSize);
        setStatusBanner('COOLDOWN DEVICE: BLASTER READY');
        scheduleTimeout(() => setStatusBanner(null), 1600);
      }
    } else if (lastServerMessage.type === 'reload_started' && lastServerMessage.player_id === playerId) {
      reloadingRef.current = true;
      setReloading(true);
      reloadAnimRef.current = {
        active: true,
        startAt: performance.now(),
        durationMs: Math.max(400, lastServerMessage.reload_ms || effectiveStats.reloadMs),
      };
      soundEngine.playReload(weaponSpec.category);
    } else if (lastServerMessage.type === 'player_reloaded' && lastServerMessage.player_id === playerId) {
      reloadingRef.current = false;
      setReloading(false);
      reloadAnimRef.current.active = false;
      ammoRef.current = lastServerMessage.ammo;
      setAmmo(lastServerMessage.ammo);
    } else if (lastServerMessage.type === 'error') {
      setStatusBanner(lastServerMessage.message);
      scheduleTimeout(() => setStatusBanner(null), 2000);
    }
  }, [
    lastServerMessage,
    mode,
    playerId,
    room?.players,
    profile.hideFlashes,
    spec.tagCards,
    spec.weapons,
    effectiveStats.magSize,
    weaponSpec.category,
    scheduleTimeout,
  ]);

  // Gadget cooldown ticker
  useEffect(() => {
    const id = setInterval(() => {
      const left = Math.max(0, Math.ceil((gadgetCooldownUntil - Date.now()) / 1000));
      setCooldownLeftSec(left);
    }, 250);
    return () => clearInterval(id);
  }, [gadgetCooldownUntil]);

  // Camera + Low-light Luma Guard
  useEffect(() => {
    let stream: MediaStream | null = null;
    let cancelled = false;

    async function initCamera() {
      if (!navigator.mediaDevices?.getUserMedia) {
        setCameraError('Camera API unavailable — Holo-Grid AR Simulation');
        return;
      }
      try {
        stream = await navigator.mediaDevices.getUserMedia({
          video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } },
          audio: false,
        });
        if (cancelled) {
          stream.getTracks().forEach((t) => t.stop());
          return;
        }
        if (videoRef.current) {
          videoRef.current.srcObject = stream;
          await videoRef.current.play();
          setCameraActive(true);
        }
      } catch {
        setCameraError('Camera permission denied or no webcam — Holo-Grid AR active');
      }
    }
    void initCamera();

    const lumaTimer = setInterval(() => {
      const video = videoRef.current;
      const canvas = sampleCanvasRef.current;
      if (!video || !canvas || video.readyState < 2) return;
      const ctx = canvas.getContext('2d', { willReadFrequently: true });
      if (!ctx) return;
      ctx.drawImage(video, 0, 0, 64, 36);
      const data = ctx.getImageData(0, 0, 64, 36).data;
      let sum = 0;
      for (let i = 0; i < data.length; i += 16) {
        sum += 0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2];
      }
      const avgLuma = sum / (data.length / 16);
      setLowLight(avgLuma < spec.rules.safety.lowLightLumaThreshold);
    }, 850);

    return () => {
      cancelled = true;
      clearInterval(lumaTimer);
      stream?.getTracks().forEach((t) => t.stop());
    };
  }, [spec.rules.safety.lowLightLumaThreshold]);

  // IMU DeviceOrientation (Three.js screen-orientation-aware quaternion) + Speed Lock Guard
  useEffect(() => {
    const zee = new THREE.Vector3(0, 0, 1);
    const euler = new THREE.Euler();
    const q0 = new THREE.Quaternion();
    const q1 = new THREE.Quaternion(-Math.sqrt(0.5), 0, 0, Math.sqrt(0.5));
    let speedEst = 0;
    let lastAccelTs = performance.now();

    const onOrientation = (ev: DeviceOrientationEvent) => {
      if (ev.alpha == null || ev.beta == null || ev.gamma == null) return;
      if (ev.alpha === 0 && ev.beta === 0 && ev.gamma === 0) return;

      const alpha = THREE.MathUtils.degToRad(ev.alpha);
      const beta = THREE.MathUtils.degToRad(ev.beta);
      const gamma = THREE.MathUtils.degToRad(ev.gamma);
      const screenAngle =
        screen.orientation?.angle ??
        (window as unknown as { orientation?: number }).orientation ??
        0;
      const orient = THREE.MathUtils.degToRad(screenAngle);

      // Standard W3C/Three.js DeviceOrientation quaternion adjusted for screen orientation
      euler.set(beta, alpha, -gamma, 'YXZ');
      gyroQuatRef.current
        .setFromEuler(euler)
        .multiply(q1)
        .multiply(q0.setFromAxisAngle(zee, -orient));

      if (!hasGyroRef.current) {
        hasGyroRef.current = true;
        needsRecenterRef.current = true;
      }
    };

    const onMotion = (ev: DeviceMotionEvent) => {
      const a = ev.acceleration;
      if (!a || a.x == null || a.y == null || a.z == null) return;
      const now = performance.now();
      const dt = Math.min(0.1, (now - lastAccelTs) / 1000);
      lastAccelTs = now;
      const mag = Math.sqrt(a.x * a.x + a.y * a.y + a.z * a.z);
      if (mag > 0.45) {
        speedEst = Math.min(4.0, speedEst + mag * dt);
      } else {
        speedEst = Math.max(0, speedEst - 1.6 * dt);
      }
      setSpeedLock(speedEst > spec.rules.safety.speedLockMetersPerSec);
    };

    window.addEventListener('deviceorientation', onOrientation);
    window.addEventListener('devicemotion', onMotion);
    return () => {
      window.removeEventListener('deviceorientation', onOrientation);
      window.removeEventListener('devicemotion', onMotion);
    };
  }, [spec.rules.safety.speedLockMetersPerSec]);

  // Spawn Solo Wave helper (forward-friendly spread & steady hover)
  const spawnSoloWave = useCallback(
    (waveNum: number) => {
      const scene = sceneRef.current;
      if (!scene) return;

      for (const d of dronesRef.current) {
        scene.remove(d.mesh);
      }
      dronesRef.current = [];

      const bossSpec = spec.soloBosses.find((b) => b.wave === waveNum);
      if (bossSpec) {
        const uid = `boss_${waveNum}`;
        const mesh = buildDroneMesh(bossSpec.color, 0.78, true);
        mesh.userData.droneUid = uid;
        mesh.traverse((obj) => {
          obj.userData.droneUid = uid;
        });
        const { yaw, pitchRatio } = getCameraAimBasis(cameraRef.current);
        const angle = yaw + (Math.random() - 0.5) * 0.35;
        const distance = 4.2;
        const elevation = THREE.MathUtils.clamp(pitchRatio * distance + 0.12, -3.2, 3.6);
        mesh.position.set(Math.sin(angle) * distance, elevation, -Math.cos(angle) * distance);
        scene.add(mesh);

        dronesRef.current.push({
          uid,
          name: bossSpec.name,
          hp: bossSpec.hp,
          maxHp: bossSpec.hp,
          speed: 1.0,
          damage: 55,
          fireIntervalMs: 1600,
          lastFiredAt: performance.now() + 1100,
          score: 800 + waveNum * 40,
          isBoss: true,
          bossSpec,
          angle,
          elevation: 0.25,
          distance,
          bobPhase: 0,
          color: bossSpec.color,
          mesh,
        });
        setBossHud({ name: bossSpec.name, hp: bossSpec.hp, maxHp: bossSpec.hp, color: bossSpec.color });
        setStatusBanner(`BOSS WAVE ${waveNum}: ${bossSpec.name.toUpperCase()} (${bossSpec.ability})`);
        scheduleTimeout(() => setStatusBanner(null), 2600);
        return;
      }

      setBossHud(null);
      const count = Math.min(7, 2 + Math.floor(waveNum * 0.8));
      const pool: SoloDroneSpec[] = spec.soloDrones;
      const maxUnlockedIdx = Math.min(pool.length, 1 + Math.floor(waveNum / 2));

      for (let i = 0; i < count; i++) {
        const archetype = pool[Math.floor(Math.random() * maxUnlockedIdx)];
        const scaledHp = Math.round(archetype.hp * (1 + (waveNum - 1) * 0.08));
        const uid = `drone_${waveNum}_${i}_${Math.random().toString(36).slice(2, 6)}`;
        const mesh = buildDroneMesh(archetype.color, archetype.radius, false);
        mesh.userData.droneUid = uid;
        mesh.traverse((obj) => {
          obj.userData.droneUid = uid;
        });
        // Spawn across a clear, accessible forward arc around current facing direction
        const { yaw, pitchRatio } = getCameraAimBasis(cameraRef.current);
        const angle =
          yaw + ((i / Math.max(1, count - 1)) - 0.5) * 0.72 + (Math.random() - 0.5) * 0.12;
        const distance = 3.2 + Math.random() * 1.4;
        const elevation = THREE.MathUtils.clamp(
          pitchRatio * distance + (Math.random() - 0.45) * 0.45,
          -3.2,
          3.6
        );
        mesh.position.set(Math.sin(angle) * distance, elevation, -Math.cos(angle) * distance);
        scene.add(mesh);

        dronesRef.current.push({
          uid,
          name: archetype.name,
          hp: scaledHp,
          maxHp: scaledHp,
          speed: archetype.speed,
          damage: archetype.damage,
          fireIntervalMs: archetype.fireIntervalMs + 350,
          lastFiredAt: performance.now() + 1200 + Math.random() * 1400,
          score: archetype.score,
          isBoss: false,
          angle,
          elevation,
          distance,
          bobPhase: Math.random() * Math.PI * 2,
          color: archetype.color,
          mesh,
        });
      }
      setStatusBanner(`WAVE ${waveNum} — ${count} DRONES INBOUND`);
      scheduleTimeout(() => setStatusBanner(null), 1800);
    },
    [spec.soloBosses, spec.soloDrones, scheduleTimeout]
  );

  // Main Three.js AR Overlay Scene
  useEffect(() => {
    const host = canvasHostRef.current;
    if (!host) return;

    const scene = new THREE.Scene();
    sceneRef.current = scene;

    const camera = new THREE.PerspectiveCamera(
      68,
      host.clientWidth / Math.max(1, host.clientHeight),
      0.05,
      100
    );
    cameraRef.current = camera;

    const renderer = new THREE.WebGLRenderer({
      antialias: true,
      alpha: true,
      powerPreference: 'high-performance',
    });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.5));
    renderer.setSize(host.clientWidth, host.clientHeight);
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.3;
    host.innerHTML = '';
    host.appendChild(renderer.domElement);

    const pmrem = new THREE.PMREMGenerator(renderer);
    const envTarget = pmrem.fromScene(new RoomEnvironment(), 0.04);
    scene.environment = envTarget.texture;

    scene.add(new THREE.HemisphereLight(0xffffff, 0x334155, 1.0));
    const dirLight = new THREE.DirectionalLight(0xffffff, 2.5);
    dirLight.position.set(1, 3, 2);
    scene.add(dirLight);

    preloadWeaponModels([weaponSpec.id]);
    const built = buildModularWeapon(weaponSpec, attachmentIds, skinSpec);
    built.root.scale.setScalar(0.58);
    built.root.position.set(0.18, -0.17, -0.36);
    camera.add(built.root);
    scene.add(camera);
    weaponGroupRef.current = built.root;
    magazineGroupRef.current = built.magazineGroup;
    magRestPosRef.current = built.magRestPos;
    muzzleAnchorRef.current = built.muzzleAnchor;
    muzzleFlashRef.current = built.muzzleFlash;

    // Desktop/Touch drag-to-aim fallback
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
      yawRef.current -= dx * 0.0055;
      pitchRef.current = THREE.MathUtils.clamp(pitchRef.current - dy * 0.0045, -0.95, 0.95);
    };
    const onUp = () => {
      dragging = false;
    };
    const dom = renderer.domElement;
    dom.addEventListener('pointerdown', onDown);
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);

    if (mode === 'solo') {
      spawnSoloWave(1);
    }

    let raf = 0;
    let lastTime = performance.now();
    let lastRadarSync = 0;

    const tmpLocal = new THREE.Vector3();
    const animate = (now: number) => {
      raf = requestAnimationFrame(animate);
      const dt = Math.min(0.05, (now - lastTime) / 1000);
      lastTime = now;

      if (hasGyroRef.current) {
        camera.quaternion.copy(gyroQuatRef.current);
      } else {
        camera.rotation.order = 'YXZ';
        camera.rotation.y = yawRef.current;
        camera.rotation.x = pitchRef.current;
      }
      camera.updateMatrixWorld();

      if (needsRecenterRef.current && dronesRef.current.length > 0) {
        needsRecenterRef.current = false;
        recenterDrones();
      }

      const targetFov = adsActiveRef.current ? 68 / adsZoomRef.current : 68;
      if (Math.abs(camera.fov - targetFov) > 0.2) {
        camera.fov = THREE.MathUtils.lerp(camera.fov, targetFov, 0.22);
        camera.updateProjectionMatrix();
      }

      if (weaponGroupRef.current) {
        recoilRef.current = Math.max(0, recoilRef.current - dt * 6.5);
        const isAds = adsActiveRef.current;
        const baseX = isAds ? 0.0 : 0.18;
        const baseY = isAds ? -0.115 : -0.17;
        const baseZ = (isAds ? -0.30 : -0.36) + recoilRef.current * 0.045;

        const rAnim = reloadAnimRef.current;
        if (rAnim.active) {
          const p = THREE.MathUtils.clamp(
            (now - rAnim.startAt) / Math.max(400, rAnim.durationMs),
            0,
            1
          );
          // Smooth gun tilt envelope during reload
          let tiltEnvelope = 1;
          if (p < 0.18) {
            tiltEnvelope = p / 0.18;
          } else if (p > 0.78) {
            tiltEnvelope = Math.max(0, (1 - p) / 0.22);
          }
          // Bolt-rack punch right after magazine seats
          const boltKick = p >= 0.76 && p <= 0.90 ? Math.sin(((p - 0.76) / 0.14) * Math.PI) * 0.032 : 0;

          weaponGroupRef.current.position.set(
            baseX - tiltEnvelope * 0.035,
            baseY - tiltEnvelope * 0.04 + boltKick * 0.35,
            baseZ + boltKick
          );
          weaponGroupRef.current.rotation.set(
            tiltEnvelope * 0.26 + boltKick * 1.4,
            0,
            tiltEnvelope * 0.42
          );

          if (magazineGroupRef.current) {
            const rest = magRestPosRef.current;
            let dropOffset = 0;
            let tiltMag = 0;
            if (p >= 0.16 && p < 0.45) {
              // Empty magazine drops downward out of the well
              const t = (p - 0.16) / 0.29;
              dropOffset = -0.32 * t * t;
              tiltMag = 0.42 * t;
            } else if (p >= 0.45 && p < 0.72) {
              // Fresh magazine slides upward cleanly into the well
              const t = 1 - Math.pow(1 - (p - 0.45) / 0.27, 2);
              dropOffset = -0.32 * (1 - t);
              tiltMag = 0.18 * (1 - t);
            } else if (p >= 0.72 && p < 0.80) {
              // Lock-in seat bump
              const t = Math.sin(((p - 0.72) / 0.08) * Math.PI);
              dropOffset = 0.012 * t;
            }
            magazineGroupRef.current.position.set(rest.x, rest.y + dropOffset, rest.z);
            magazineGroupRef.current.rotation.z = tiltMag;
          }

          if (p >= 1) {
            rAnim.active = false;
          }
        } else {
          weaponGroupRef.current.position.x = THREE.MathUtils.lerp(
            weaponGroupRef.current.position.x,
            baseX,
            0.25
          );
          weaponGroupRef.current.position.y = THREE.MathUtils.lerp(
            weaponGroupRef.current.position.y,
            baseY,
            0.25
          );
          weaponGroupRef.current.position.z = baseZ;
          weaponGroupRef.current.rotation.set(
            recoilRef.current * 0.14,
            0,
            THREE.MathUtils.lerp(weaponGroupRef.current.rotation.z, 0, 0.25)
          );
          if (magazineGroupRef.current) {
            magazineGroupRef.current.position.copy(magRestPosRef.current);
            magazineGroupRef.current.rotation.z = 0;
          }
        }
      }

      if (muzzleFlashRef.current) {
        muzzleFlashRef.current.material.opacity = Math.max(
          0,
          muzzleFlashRef.current.material.opacity - dt * 16
        );
      }

      for (let i = tracersRef.current.length - 1; i >= 0; i--) {
        if (now >= tracersRef.current[i].expiresAt) {
          const tracer = tracersRef.current[i].mesh;
          scene.remove(tracer);
          tracer.geometry.dispose();
          (tracer.material as THREE.Material).dispose();
          tracersRef.current.splice(i, 1);
        }
      }

      // Update Solo drones (hover steadily when inside crosshair, gentle drift otherwise)
      if (mode === 'solo' && soloHpRef.current > 0) {
        let leftDist: number | null = null;
        let rightDist: number | null = null;
        let upDist: number | null = null;
        let downDist: number | null = null;
        const blips: DroneRadarState['blips'] = [];

        for (const d of dronesRef.current) {
          const bobY = Math.sin(now * 0.002 + d.bobPhase) * 0.1;
          d.mesh.position.set(
            Math.sin(d.angle) * d.distance,
            d.elevation + bobY,
            -Math.cos(d.angle) * d.distance
          );
          tmpLocal.copy(d.mesh.position).applyMatrix4(camera.matrixWorldInverse);
          const relYaw = Math.atan2(tmpLocal.x, -tmpLocal.z);
          const relPitch = Math.atan2(tmpLocal.y, Math.hypot(tmpLocal.x, tmpLocal.z));
          const aimDist = Math.hypot(relYaw, relPitch);

          // Freeze lateral drift when aimed near the drone so shots land fairly
          if (aimDist > 0.35) {
            d.angle += Math.sin(now * 0.0005 + d.bobPhase) * d.speed * 0.055 * dt;
            d.mesh.position.set(
              Math.sin(d.angle) * d.distance,
              d.elevation + bobY,
              -Math.cos(d.angle) * d.distance
            );
          }
          d.mesh.lookAt(0, 0, 0);
          const ring = d.mesh.getObjectByName('gyro_ring');
          if (ring) ring.rotation.z += dt * 2.5;
          const halo = d.mesh.getObjectByName('boss_halo');
          if (halo) halo.rotation.x += dt * 1.4;

          if (relYaw < -0.42 && (leftDist === null || d.distance < leftDist)) {
            leftDist = d.distance;
          } else if (relYaw > 0.42 && (rightDist === null || d.distance < rightDist)) {
            rightDist = d.distance;
          }
          if (relPitch > 0.36 && (upDist === null || d.distance < upDist)) {
            upDist = d.distance;
          } else if (relPitch < -0.36 && (downDist === null || d.distance < downDist)) {
            downDist = d.distance;
          }
          blips.push({
            uid: d.uid,
            deltaNorm: THREE.MathUtils.clamp(relYaw / Math.PI, -1, 1),
            color: d.color,
            isBoss: d.isBoss,
          });

          if (now - d.lastFiredAt >= d.fireIntervalMs) {
            d.lastFiredAt = now;
            setDamageFlash(true);
            scheduleTimeout(() => setDamageFlash(false), 180);
            setSoloHp((prev) => {
              const next = Math.max(0, prev - d.damage);
              if (next === 0) {
                setSoloGameOver(true);
              }
              return next;
            });
          }
        }

        if (now - lastRadarSync > 140) {
          lastRadarSync = now;
          setDroneRadar({
            leftNearestDist: leftDist,
            rightNearestDist: rightDist,
            upNearestDist: upDist,
            downNearestDist: downDist,
            blips,
          });
        }
      }

      renderer.render(scene, camera);
    };
    raf = requestAnimationFrame(animate);

    const onResize = () => {
      if (!host) return;
      camera.aspect = host.clientWidth / Math.max(1, host.clientHeight);
      camera.updateProjectionMatrix();
      renderer.setSize(host.clientWidth, host.clientHeight);
    };
    window.addEventListener('resize', onResize);

    return () => {
      cancelAnimationFrame(raf);
      dom.removeEventListener('pointerdown', onDown);
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('resize', onResize);
      built.cancel();
      envTarget.dispose();
      pmrem.dispose();
      renderer.dispose();
    };
  }, [weaponSpec, attachmentIds, skinSpec, mode, spawnSoloWave, scheduleTimeout]);

  const analyzeReticleFrame = (): {
    hasCameraFrame: boolean;
    rgb: RgbColor | null;
    silhouetteConfidence: number;
    estimatedDistanceMeters: number;
  } => {
    const video = videoRef.current;
    const canvas = sampleCanvasRef.current;
    if (!video || !canvas || video.readyState < 2) {
      return {
        hasCameraFrame: false,
        rgb: null,
        silhouetteConfidence: 0,
        estimatedDistanceMeters: 0,
      };
    }
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    if (!ctx) {
      return {
        hasCameraFrame: false,
        rgb: null,
        silhouetteConfidence: 0,
        estimatedDistanceMeters: 0,
      };
    }
    ctx.drawImage(video, 0, 0, 64, 36);
    const centerPx = ctx.getImageData(28, 14, 8, 8).data;
    const borderPx = ctx.getImageData(4, 4, 8, 8).data;

    let r = 0;
    let g = 0;
    let b = 0;
    let centerLuma = 0;
    const count = centerPx.length / 4;
    for (let i = 0; i < centerPx.length; i += 4) {
      r += centerPx[i];
      g += centerPx[i + 1];
      b += centerPx[i + 2];
      centerLuma += 0.299 * centerPx[i] + 0.587 * centerPx[i + 1] + 0.114 * centerPx[i + 2];
    }
    let borderLuma = 0;
    for (let i = 0; i < borderPx.length; i += 4) {
      borderLuma += 0.299 * borderPx[i] + 0.587 * borderPx[i + 1] + 0.114 * borderPx[i + 2];
    }
    const avgCenterLuma = centerLuma / count;
    const avgBorderLuma = borderLuma / (borderPx.length / 4);
    const contrast = Math.min(1, Math.abs(avgCenterLuma - avgBorderLuma) / 55);
    const confidence = Number(Math.min(0.95, 0.32 + contrast * 0.63).toFixed(2));
    const estimatedDistanceMeters = Number((4.0 + (1 - contrast) * 6.0).toFixed(1));

    return {
      hasCameraFrame: true,
      rgb: {
        r: Math.round(r / count),
        g: Math.round(g / count),
        b: Math.round(b / count),
      },
      silhouetteConfidence: confidence,
      estimatedDistanceMeters,
    };
  };

  const spawnLaserTracer = (endPoint: THREE.Vector3) => {
    const scene = sceneRef.current;
    const muzzle = muzzleAnchorRef.current;
    if (!scene || !muzzle) return;

    if (muzzleFlashRef.current) {
      muzzleFlashRef.current.material.opacity = 1.0;
      muzzleFlashRef.current.material.rotation = Math.random() * Math.PI * 2;
    }

    const start = new THREE.Vector3();
    muzzle.getWorldPosition(start);

    const dist = start.distanceTo(endPoint);
    const geo = new THREE.CylinderGeometry(0.012, 0.012, dist, 6);
    geo.rotateX(Math.PI / 2);
    const mat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(weaponSpec.accent),
      transparent: true,
      opacity: 0.9,
    });
    const beam = new THREE.Mesh(geo, mat);
    beam.position.copy(start).lerp(endPoint, 0.5);
    beam.lookAt(endPoint);
    scene.add(beam);
    tracersRef.current.push({ mesh: beam, expiresAt: performance.now() + 90 });
  };

  const triggerReload = useCallback(() => {
    if (reloadingRef.current || ammoRef.current >= effectiveStats.magSize) return;
    if (autoFireIntervalRef.current !== null) {
      clearInterval(autoFireIntervalRef.current);
      autoFireIntervalRef.current = null;
    }
    fireHeldRef.current = false;
    burstBusyRef.current = false;

    if (mode === 'squad' && socket) {
      socket.send({ type: 'reload' });
      return;
    }
    const reloadDelay =
      activeCoreRef.current === 'quick_reload'
        ? effectiveStats.reloadMs * 0.55
        : effectiveStats.reloadMs;
    reloadingRef.current = true;
    setReloading(true);
    reloadAnimRef.current = {
      active: true,
      startAt: performance.now(),
      durationMs: Math.max(400, reloadDelay),
    };
    soundEngine.playReload(weaponSpec.category);
    scheduleTimeout(() => {
      ammoRef.current = effectiveStats.magSize;
      reloadingRef.current = false;
      reloadAnimRef.current.active = false;
      setAmmo(effectiveStats.magSize);
      setReloading(false);
    }, reloadDelay);
  }, [effectiveStats.magSize, effectiveStats.reloadMs, mode, socket, weaponSpec.category, scheduleTimeout]);

  const stopFiring = useCallback(() => {
    fireHeldRef.current = false;
    if (autoFireIntervalRef.current !== null) {
      clearInterval(autoFireIntervalRef.current);
      autoFireIntervalRef.current = null;
    }
  }, []);

  useEffect(() => {
    window.addEventListener('pointerup', stopFiring);
    window.addEventListener('pointercancel', stopFiring);
    window.addEventListener('blur', stopFiring);
    return () => {
      stopFiring();
      window.removeEventListener('pointerup', stopFiring);
      window.removeEventListener('pointercancel', stopFiring);
      window.removeEventListener('blur', stopFiring);
    };
  }, [stopFiring]);

  const fireSingleShot = (): boolean => {
    if (speedLockRef.current) {
      setStatusBanner('SPEED LOCK ACTIVE — Slow down below 1.65 m/s to fire');
      scheduleTimeout(() => setStatusBanner(null), 1500);
      stopFiring();
      return false;
    }
    if (reloadingRef.current || soloGameOverRef.current) {
      stopFiring();
      return false;
    }

    const now = performance.now();
    const interval =
      activeCoreRef.current === 'fire_rate_20'
        ? effectiveStats.minFireIntervalMs * 0.8
        : effectiveStats.minFireIntervalMs;
    if (now - lastShotAtRef.current < interval * 0.92) return false;

    if (ammoRef.current <= 0) {
      stopFiring();
      triggerReload();
      return false;
    }

    lastShotAtRef.current = now;
    recoilRef.current = activeCoreRef.current === 'zero_recoil' ? 0.1 : Math.min(1.5, effectiveStats.recoil * 2.8);
    soundEngine.playShot(
      weaponSpec.category,
      profile.hapticsEnabled,
      weaponSpec.id,
      attachmentIds.includes('muzzle_supp')
    );

    if (activeCoreRef.current !== 'infinite_mag_10s') {
      const nextAmmo = Math.max(0, ammoRef.current - 1);
      ammoRef.current = nextAmmo;
      setAmmo(nextAmmo);
      if (nextAmmo === 0 && spec.rules.autoReloadOnEmpty && mode === 'solo') {
        stopFiring();
        scheduleTimeout(() => triggerReload(), 60);
      }
    }

    const camera = cameraRef.current;
    const scene = sceneRef.current;
    if (camera && scene) {
      const raycaster = new THREE.Raycaster();
      raycaster.setFromCamera(new THREE.Vector2(0, 0), camera);
      const endPos = new THREE.Vector3();
      raycaster.ray.at(12, endPos);

      if (mode === 'solo') {
        const meshes = dronesRef.current.map((d) => d.mesh);
        const hits = raycaster.intersectObjects(meshes, true);
        let droneIdx = -1;

        if (hits.length > 0) {
          endPos.copy(hits[0].point);
          const hitUid = hits[0].object.userData?.droneUid as string | undefined;
          droneIdx = hitUid ? dronesRef.current.findIndex((d) => d.uid === hitUid) : -1;
        }

        // Forgiving angular cone fallback in camera space if aimed closely at drone
        if (droneIdx === -1) {
          camera.updateMatrixWorld();
          const localPos = new THREE.Vector3();
          droneIdx = dronesRef.current.findIndex((d) => {
            localPos.copy(d.mesh.position).applyMatrix4(camera.matrixWorldInverse);
            return localPos.z < -0.5 && Math.hypot(localPos.x, localPos.y) / -localPos.z < 0.28;
          });
          if (droneIdx !== -1) {
            endPos.copy(dronesRef.current[droneIdx].mesh.position);
          }
        }

        if (droneIdx !== -1) {
          const target = dronesRef.current[droneIdx];
          let dmg = effectiveStats.damage * effectiveStats.burst;
          if (activeCoreRef.current === 'damage_25') dmg = Math.round(dmg * 1.25);
          if (activeCoreRef.current === 'crit_overcharge') dmg = Math.round(dmg * 1.4);

          target.hp = Math.max(0, target.hp - dmg);
          soundEngine.playHitMarker(target.isBoss);
          setHitMarker(target.isBoss ? 'crit' : 'hit');
          setDamagePopup({ text: `-${dmg} HP`, key: Date.now() });
          scheduleTimeout(() => setHitMarker('none'), 140);
          scheduleTimeout(() => setDamagePopup(null), 700);

          if (activeCoreRef.current === 'vampiric_hit') {
            setSoloHp((hp) => Math.min(soloMaxHp, hp + 12));
          }

          if (target.isBoss) {
            setBossHud({
              name: target.name,
              hp: target.hp,
              maxHp: target.maxHp,
              color: target.bossSpec?.color || '#F43F5E',
            });
          }

          if (target.hp === 0) {
            scene.remove(target.mesh);
            dronesRef.current.splice(droneIdx, 1);
            soundEngine.playElimination();
            const mult = activeCoreRef.current === 'double_score' ? 2 : 1;
            setSoloScore((s) => s + target.score * mult);
            setSoloKills((k) => k + 1);

            if (target.bossSpec) {
              const bonus = target.bossSpec.coreBonus;
              setActiveCoreBonus(bonus);
              if (bonus === 'max_hp_650') {
                setSoloMaxHp(650);
                setSoloHp(650);
              } else if (bonus === 'shield_boost') {
                setSoloHp((hp) => Math.min(soloMaxHp, hp + 200));
              } else if (bonus === 'infinite_mag_10s') {
                scheduleTimeout(() => {
                  setActiveCoreBonus((cur) => (cur === 'infinite_mag_10s' ? null : cur));
                }, 10000);
              }
              setStatusBanner(`BOSS CORE ABSORBED: ${bonus.replace(/_/g, ' ').toUpperCase()}`);
              scheduleTimeout(() => setStatusBanner(null), 2600);
            }

            if (dronesRef.current.length === 0) {
              const nextW = soloWaveRef.current + 1;
              setSoloWave(nextW);
              scheduleTimeout(() => spawnSoloWave(nextW), 1100);
            }
          }
        }
      } else if (socket) {
        const frame = analyzeReticleFrame();
        if (!frame.hasCameraFrame && selectedTargetId) {
          setStatusBanner('Live camera required for AR PvP hit verification');
          scheduleTimeout(() => setStatusBanner(null), 1600);
        }
        const seq = seqRef.current++;
        socket.send({
          type: 'fire',
          seq,
          target_player_id: frame.hasCameraFrame ? selectedTargetId : null,
          detected_pose_confidence: frame.silhouetteConfidence,
          target_clothing_rgb: frame.hasCameraFrame && selectedTargetId ? frame.rgb : null,
          distance_meters: frame.estimatedDistanceMeters,
          pellets_hit: effectiveStats.burst,
        });
      }

      spawnLaserTracer(endPos);
    }
    return true;
  };
  fireSingleShotRef.current = fireSingleShot;

  const startFiring = () => {
    soundEngine.unlock();
    if (reloadingRef.current || soloGameOverRef.current) return;
    if (ammoRef.current <= 0) {
      triggerReload();
      return;
    }

    const baseInterval =
      activeCoreRef.current === 'fire_rate_20'
        ? effectiveStats.minFireIntervalMs * 0.8
        : effectiveStats.minFireIntervalMs;

    if (weaponSpec.fireMode === 'auto') {
      fireHeldRef.current = true;
      fireSingleShotRef.current();
      if (autoFireIntervalRef.current !== null) {
        clearInterval(autoFireIntervalRef.current);
      }
      autoFireIntervalRef.current = window.setInterval(() => {
        if (!fireHeldRef.current || reloadingRef.current || soloGameOverRef.current || ammoRef.current <= 0) {
          stopFiring();
          return;
        }
        fireSingleShotRef.current();
      }, Math.max(45, Math.round(baseInterval)));
      return;
    }

    if (weaponSpec.fireMode === 'burst') {
      if (burstBusyRef.current) return;
      const rounds = Math.min(Math.max(2, effectiveStats.burst || 3), Math.max(1, ammoRef.current));
      const stepMs = Math.max(70, Math.round(baseInterval));
      burstBusyRef.current = true;
      fireSingleShotRef.current();
      for (let i = 1; i < rounds; i++) {
        scheduleTimeout(() => {
          if (!reloadingRef.current && !soloGameOverRef.current && ammoRef.current > 0) {
            fireSingleShotRef.current();
          }
          if (i === rounds - 1) {
            burstBusyRef.current = false;
          }
        }, stepMs * i);
      }
      if (rounds === 1) {
        burstBusyRef.current = false;
      }
      return;
    }

    fireSingleShotRef.current();
  };

  const fireModeLabel =
    weaponSpec.fireMode === 'auto'
      ? 'AUTO'
      : weaponSpec.fireMode === 'burst'
        ? `${effectiveStats.burst || 3}x BURST`
        : weaponSpec.fireMode.toUpperCase();

  const handleUseGadget = () => {
    const gadget =
      spec.throwables.find((t) => t.id === profile.selectedGadgetId) || spec.throwables[0];
    if (Date.now() < gadgetCooldownUntil) return;
    setGadgetCooldownUntil(Date.now() + gadget.cooldownMs);

    if (mode === 'solo') {
      if (gadget.effect === 'instant_cooldown') {
        soundEngine.playCooldownPurge();
        setReloading(false);
        setAmmo(effectiveStats.magSize);
        setStatusBanner('COOLDOWN DEVICE ACTIVATED');
      } else if (gadget.damage > 0) {
        const scene = sceneRef.current;
        for (let i = dronesRef.current.length - 1; i >= 0; i--) {
          const d = dronesRef.current[i];
          d.hp = Math.max(0, d.hp - gadget.damage);
          if (d.hp === 0 && scene) {
            scene.remove(d.mesh);
            dronesRef.current.splice(i, 1);
            setSoloScore((s) => s + d.score);
            setSoloKills((k) => k + 1);
          }
        }
        if (dronesRef.current.length === 0) {
          const nextW = soloWave + 1;
          setSoloWave(nextW);
          scheduleTimeout(() => spawnSoloWave(nextW), 1100);
        }
        setStatusBanner(`${gadget.name.toUpperCase()} DETONATED`);
      } else {
        dronesRef.current.forEach((d) => {
          d.lastFiredAt = performance.now() + 2800;
        });
        setStatusBanner(`${gadget.name.toUpperCase()} DEPLOYED`);
      }
      scheduleTimeout(() => setStatusBanner(null), 1600);
    } else if (socket) {
      socket.send({
        type: 'throw_gadget',
        gadget_id: gadget.id,
        target_player_ids: selectedTargetId ? [selectedTargetId] : [],
      });
    }
  };

  const currentHp = mode === 'solo' ? soloHp : meInRoom?.health ?? spec.rules.baseHealth;
  const currentMaxHp = mode === 'solo' ? soloMaxHp : meInRoom?.maxHealth ?? spec.rules.baseHealth;
  const hpPct = Math.round((currentHp / Math.max(1, currentMaxHp)) * 100);

  const hudLayout = profile.hudLayout || cloneDefaultHudLayout();
  const isCustomHud = Boolean(profile.hudCustomized && profile.hudLayout);
  const customStyle = (key: HudControlKey): React.CSSProperties | undefined => {
    if (!isCustomHud) return undefined;
    const pos = hudLayout[key];
    return {
      position: 'absolute',
      left: `${pos.xPct}%`,
      top: `${pos.yPct}%`,
      transform: `translate(-50%, -50%) scale(${pos.scale})`,
      zIndex: 12,
      pointerEvents: 'auto',
    };
  };

  return (
    <div className="ar-root">
      <video
        ref={videoRef}
        playsInline
        muted
        className={`ar-video ${cameraActive ? 'visible' : 'hidden'}`}
      />
      {!cameraActive && <div className="ar-holo-grid" />}
      <canvas ref={sampleCanvasRef} width={64} height={36} style={{ display: 'none' }} />

      <div ref={canvasHostRef} className="ar-three-layer" />

      {damageFlash && !profile.hideFlashes && <div className="damage-vignette" />}
      {flashBlind && !profile.hideFlashes && <div className="flashbang-overlay">FLASHED!</div>}

      {/* Tag Card Popup */}
      {tagCardPopup && (
        <div className="tag-card-overlay" style={{ borderColor: tagCardPopup.accent }}>
          <div className="tag-card-badge" style={{ background: tagCardPopup.accent }}>
            TAGGED BY {tagCardPopup.attackerName.toUpperCase()}
          </div>
          <h2>{tagCardPopup.title}</h2>
          <p>{tagCardPopup.subtitle}</p>
          <span className="muted">Weapon: {tagCardPopup.weaponName} • Respawning...</span>
        </div>
      )}

      {/* Solo Game Over */}
      {soloGameOver && (
        <div className="tag-card-overlay" style={{ borderColor: '#DC2626' }}>
          <div className="tag-card-badge" style={{ background: '#DC2626' }}>
            SYSTEM OFFLINE
          </div>
          <h2>WAVE {soloWave} COMPLETE</h2>
          <p>Score: {soloScore} • Drones Eliminated: {soloKills}</p>
          <button
            className="btn-primary"
            onClick={() => onExit({ score: soloScore, kills: soloKills, waveReached: soloWave })}
          >
            Claim Coins & Save to Leaderboard
          </button>
        </div>
      )}

      {/* Top HUD Bar */}
      <div className="hud-top">
        <div className="hud-pill">
          {mode === 'solo' ? (
            <>
              <span>WAVE <strong>{soloWave}</strong></span>
              <span>SCORE <strong>{soloScore}</strong></span>
              <span>KILLS <strong>{soloKills}</strong></span>
            </>
          ) : (
            <>
              <span>ROOM <strong>{room?.code}</strong></span>
              <span>TIME <strong>{remainingSec}s</strong></span>
              <span>K/D <strong>{meInRoom?.kills ?? 0}/{meInRoom?.deaths ?? 0}</strong></span>
            </>
          )}
        </div>

        <div className="row-actions">
          {onUpdateProfile && (
            <button
              className="hud-exit"
              onClick={() => setHudEditorOpen(true)}
              title="Customize HUD button positions"
            >
              <SlidersHorizontal size={15} /> HUD
            </button>
          )}
          {mode === 'solo' && (
            <button
              className="hud-exit"
              onClick={() => {
                recenterDrones();
                needsRecenterRef.current = false;
              }}
              title="Bring drones in front of camera"
            >
              <RotateCcw size={15} /> Recenter
            </button>
          )}
          <button className="hud-exit" onClick={enterFullscreenLandscape} title="Fullscreen / Landscape">
            <Maximize2 size={15} />
          </button>
          <button
            className="hud-exit"
            onClick={() =>
              onExit(
                mode === 'solo'
                  ? { score: soloScore, kills: soloKills, waveReached: soloWave }
                  : undefined
              )
            }
          >
            <LogOut size={16} /> Exit
          </button>
        </div>
      </div>

      {/* Solo Compass Radar Strip showing where drones are */}
      {mode === 'solo' && droneRadar.blips.length > 0 && (
        <div className="radar-strip" aria-label="Drone Compass Radar">
          <span className="radar-label">L</span>
          <div className="radar-track">
            <div className="radar-center-tick" />
            {droneRadar.blips.map((b) => (
              <span
                key={b.uid}
                className={`radar-blip ${b.isBoss ? 'boss' : ''}`}
                style={{
                  left: `${50 + b.deltaNorm * 48}%`,
                  background: b.color,
                }}
              />
            ))}
          </div>
          <span className="radar-label">R</span>
        </div>
      )}

      {/* Left / Right / Up / Down Off-Screen Drone Alerts */}
      {mode === 'solo' && droneRadar.leftNearestDist !== null && (
        <div className="edge-indicator left">
          <ChevronLeft size={18} />
          <span>DRONE LEFT ({droneRadar.leftNearestDist.toFixed(1)}m)</span>
        </div>
      )}
      {mode === 'solo' && droneRadar.rightNearestDist !== null && (
        <div className="edge-indicator right">
          <span>DRONE RIGHT ({droneRadar.rightNearestDist.toFixed(1)}m)</span>
          <ChevronRight size={18} />
        </div>
      )}
      {mode === 'solo' && droneRadar.upNearestDist !== null && (
        <div className="edge-indicator top">
          <ChevronUp size={18} />
          <span>LOOK UP ({droneRadar.upNearestDist.toFixed(1)}m)</span>
        </div>
      )}
      {mode === 'solo' && droneRadar.downNearestDist !== null && (
        <div className="edge-indicator bottom">
          <span>LOOK DOWN ({droneRadar.downNearestDist.toFixed(1)}m)</span>
          <ChevronDown size={18} />
        </div>
      )}

      {/* Boss Health Bar */}
      {bossHud && (
        <div className="boss-bar-wrap">
          <div className="boss-bar-label">
            <span>BOSS: {bossHud.name.toUpperCase()}</span>
            <span>{bossHud.hp} / {bossHud.maxHp}</span>
          </div>
          <div className="boss-bar-track">
            <div
              className="boss-bar-fill"
              style={{
                width: `${Math.round((bossHud.hp / bossHud.maxHp) * 100)}%`,
                background: bossHud.color,
              }}
            />
          </div>
        </div>
      )}

      {/* Safety Guard Alerts */}
      <div className="safety-stack">
        {speedLock && (
          <div className="guard-alert danger">
            <ShieldAlert size={15} /> SPEED LOCK: Slow down ({'>'} {spec.rules.safety.speedLockMetersPerSec} m/s)
          </div>
        )}
        {lowLight && (
          <div className="guard-alert warn">
            <AlertTriangle size={15} /> LOW LIGHT: Move to a brighter area
          </div>
        )}
        {cameraError && <div className="guard-alert info">{cameraError}</div>}
        {statusBanner && <div className="guard-alert banner">{statusBanner}</div>}
      </div>

      {/* Live Squad Players Roster (Names + Real-Time Health Bars) */}
      {mode === 'squad' && room && (
        <div className="squad-live-roster">
          {room.players.map((p) => {
            const isMe = p.id === playerId;
            const isTarget = p.id === selectedTargetId;
            const pct = Math.round((p.health / Math.max(1, p.maxHealth)) * 100);
            return (
              <button
                key={p.id}
                disabled={isMe}
                onClick={() => !isMe && setSelectedTargetId(p.id)}
                className={`live-player-row ${isTarget ? 'targeted' : ''} ${!p.alive ? 'tagged' : ''}`}
              >
                <div className="live-player-head">
                  <span
                    className="swatch"
                    style={{
                      background: `rgb(${p.jerseyRgb.r}, ${p.jerseyRgb.g}, ${p.jerseyRgb.b})`,
                    }}
                  />
                  <strong>{p.name}{isMe ? ' (YOU)' : ''}</strong>
                  <span>{p.alive ? `${p.health}/${p.maxHealth}` : 'TAGGED'}</span>
                </div>
                <div className="live-hp-track">
                  <div
                    className="live-hp-fill"
                    style={{
                      width: `${pct}%`,
                      background: isMe ? '#0284C7' : '#DC2626',
                    }}
                  />
                </div>
              </button>
            );
          })}
        </div>
      )}

      {/* Center Reticle + Exact Damage Popup */}
      <div className={`reticle ${adsActive ? 'ads' : ''} ${hitMarker !== 'none' ? `hit-${hitMarker}` : ''}`}>
        <Crosshair size={adsActive ? 28 : 36} />
        {damagePopup && (
          <div key={damagePopup.key} className="dmg-popup">
            {damagePopup.text}
          </div>
        )}
      </div>

      {/* In-Arena Custom HUD Layout Editor */}
      {hudEditorOpen && onUpdateProfile && (
        <HudLayoutEditor
          overlayMode
          initialLayout={hudLayout}
          onSave={(nextLayout, customized) => {
            onUpdateProfile({
              ...profile,
              hudLayout: nextLayout,
              hudCustomized: customized,
            });
            setHudEditorOpen(false);
          }}
          onClose={() => setHudEditorOpen(false)}
        />
      )}

      {/* Bottom Controls */}
      <div className={isCustomHud ? 'hud-custom-layer' : 'hud-bottom'}>
        <div className="vitals-box" style={customStyle('vitals')}>
          <div className="vitals-row">
            <span>MY HEALTH</span>
            <strong>{currentHp} / {currentMaxHp}</strong>
          </div>
          <div className="hp-track">
            <div className="hp-fill" style={{ width: `${hpPct}%` }} />
          </div>
          <div className="vitals-row">
            <span>{weaponSpec.name} • {fireModeLabel}</span>
            <strong>{reloading ? 'RELOADING...' : `${ammo} / ${effectiveStats.magSize}`}</strong>
          </div>
        </div>

        <div className={isCustomHud ? 'hud-custom-layer' : 'combat-buttons'}>
          <button
            className={`hud-btn ${adsActive ? 'active' : ''}`}
            style={customStyle('aim')}
            onClick={() => setAdsActive((v) => !v)}
          >
            <Target size={18} />
            <span>AIM</span>
          </button>

          <button
            className="hud-btn"
            style={customStyle('tech')}
            disabled={cooldownLeftSec > 0}
            onClick={handleUseGadget}
          >
            <Zap size={18} />
            <span>{cooldownLeftSec > 0 ? `${cooldownLeftSec}s` : 'TECH'}</span>
          </button>

          <button
            className={`hud-btn ${reloading ? 'reloading' : ''}`}
            style={customStyle('reload')}
            onClick={triggerReload}
            disabled={reloading}
          >
            <RotateCcw size={18} className={reloading ? 'spin-icon' : ''} />
            <span>{reloading ? 'MAG...' : 'RELOAD'}</span>
          </button>

          <button
            className="hud-fire-btn"
            style={customStyle('fire')}
            onPointerDown={(e) => {
              e.preventDefault();
              e.stopPropagation();
              startFiring();
            }}
            onPointerUp={stopFiring}
            onPointerCancel={stopFiring}
            onPointerLeave={stopFiring}
          >
            <Flame size={22} />
            <span>{weaponSpec.fireMode === 'auto' ? 'HOLD' : weaponSpec.fireMode === 'burst' ? 'BURST' : 'FIRE'}</span>
          </button>
        </div>
      </div>
    </div>
  );
};
