import * as THREE from 'three';

let cachedMetalBump: THREE.CanvasTexture | null = null;
let cachedCarbonTex: THREE.CanvasTexture | null = null;
let cachedReticleTex: THREE.CanvasTexture | null = null;
let cachedMuzzleFlashTex: THREE.CanvasTexture | null = null;

export function getBrushedMetalBump(): THREE.CanvasTexture {
  if (cachedMetalBump) return cachedMetalBump;
  const canvas = document.createElement('canvas');
  canvas.width = 256;
  canvas.height = 256;
  const ctx = canvas.getContext('2d')!;
  ctx.fillStyle = '#808080';
  ctx.fillRect(0, 0, 256, 256);

  // Fine horizontal brushed CNC lines
  for (let y = 0; y < 256; y++) {
    const v = 116 + Math.floor(Math.random() * 26);
    ctx.fillStyle = `rgb(${v},${v},${v})`;
    ctx.fillRect(0, y, 256, 1);
  }
  // Machined panel seams
  ctx.strokeStyle = '#383838';
  ctx.lineWidth = 2;
  ctx.strokeRect(12, 18, 232, 220);
  ctx.beginPath();
  ctx.moveTo(12, 128);
  ctx.lineTo(244, 128);
  ctx.stroke();

  // Hex screw heads
  ctx.fillStyle = '#505050';
  [
    [24, 30],
    [232, 30],
    [24, 226],
    [232, 226],
  ].forEach(([x, y]) => {
    ctx.beginPath();
    ctx.arc(x, y, 4, 0, Math.PI * 2);
    ctx.fill();
  });

  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  cachedMetalBump = tex;
  return tex;
}

export function getCarbonWeaveTexture(): THREE.CanvasTexture {
  if (cachedCarbonTex) return cachedCarbonTex;
  const canvas = document.createElement('canvas');
  canvas.width = 128;
  canvas.height = 128;
  const ctx = canvas.getContext('2d')!;
  ctx.fillStyle = '#111622';
  ctx.fillRect(0, 0, 128, 128);

  const step = 16;
  for (let y = 0; y < 128; y += step) {
    for (let x = 0; x < 128; x += step) {
      const alt = ((x + y) / step) % 2 === 0;
      ctx.fillStyle = alt ? '#1d2638' : '#0b0f18';
      ctx.fillRect(x, y, step - 1, step - 1);
    }
  }
  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(4, 4);
  cachedCarbonTex = tex;
  return tex;
}

export function getHoloReticleTexture(colorHex = '#38BDF8'): THREE.CanvasTexture {
  if (cachedReticleTex) return cachedReticleTex;
  const canvas = document.createElement('canvas');
  canvas.width = 128;
  canvas.height = 128;
  const ctx = canvas.getContext('2d')!;
  ctx.clearRect(0, 0, 128, 128);

  ctx.strokeStyle = colorHex;
  ctx.lineWidth = 4;
  ctx.beginPath();
  ctx.arc(64, 64, 34, 0, Math.PI * 2);
  ctx.stroke();

  ctx.fillStyle = colorHex;
  ctx.beginPath();
  ctx.arc(64, 64, 5, 0, Math.PI * 2);
  ctx.fill();

  ctx.lineWidth = 3;
  [
    [64, 16, 64, 34],
    [64, 94, 64, 112],
    [16, 64, 34, 64],
    [94, 64, 112, 64],
  ].forEach(([x1, y1, x2, y2]) => {
    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2, y2);
    ctx.stroke();
  });

  const tex = new THREE.CanvasTexture(canvas);
  cachedReticleTex = tex;
  return tex;
}

export function getMuzzleFlashTexture(): THREE.CanvasTexture {
  if (cachedMuzzleFlashTex) return cachedMuzzleFlashTex;
  const canvas = document.createElement('canvas');
  canvas.width = 128;
  canvas.height = 128;
  const ctx = canvas.getContext('2d')!;
  const grad = ctx.createRadialGradient(64, 64, 2, 64, 64, 60);
  grad.addColorStop(0, 'rgba(255,255,255,1)');
  grad.addColorStop(0.25, 'rgba(56,189,248,0.95)');
  grad.addColorStop(0.6, 'rgba(56,189,248,0.35)');
  grad.addColorStop(1, 'rgba(56,189,248,0)');
  ctx.fillStyle = grad;
  ctx.fillRect(0, 0, 128, 128);

  // Star spikes
  ctx.fillStyle = 'rgba(255,255,255,0.85)';
  for (let i = 0; i < 4; i++) {
    ctx.save();
    ctx.translate(64, 64);
    ctx.rotate((i * Math.PI) / 4);
    ctx.fillRect(-3, -52, 6, 104);
    ctx.restore();
  }

  const tex = new THREE.CanvasTexture(canvas);
  cachedMuzzleFlashTex = tex;
  return tex;
}
