import type { WeaponSpec } from '../types/game';

type SoundKey =
  | 'ak47_shot'
  | 'ak47_silenced'
  | 'ak47_reload'
  | 'ak47_click'
  | 'awp_shot'
  | 'awp_reload'
  | 'deagle_shot'
  | 'deagle_silenced'
  | 'deagle_reload'
  | 'mp5_shot'
  | 'remington_shot'
  | 'remington_reload'
  | 'rpg_shot'
  | 'explosion'
  | 'flashbang_boom'
  | 'smoke_hiss';

const ALL_SOUNDS: SoundKey[] = [
  'ak47_shot',
  'ak47_silenced',
  'ak47_reload',
  'ak47_click',
  'awp_shot',
  'awp_reload',
  'deagle_shot',
  'deagle_silenced',
  'deagle_reload',
  'mp5_shot',
  'remington_shot',
  'remington_reload',
  'rpg_shot',
  'explosion',
  'flashbang_boom',
  'smoke_hiss',
];

class SoundEngine {
  private ctx: AudioContext | null = null;
  private rawCache = new Map<SoundKey, ArrayBuffer>();
  private buffers = new Map<SoundKey, AudioBuffer>();
  private noiseBuffer: AudioBuffer | null = null;
  private prefetchPromise: Promise<void> | null = null;
  private decodingPromise: Promise<void> | null = null;

  /**
   * Downloads raw .ogg files eagerly before the first user gesture so they can be
   * decoded instantly the moment AudioContext unlocks.
   */
  prefetchAll() {
    if (typeof window === 'undefined') return;
    if (!this.prefetchPromise) {
      this.prefetchPromise = Promise.all(
        ALL_SOUNDS.map(async (key) => {
          if (this.rawCache.has(key)) return;
          try {
            const res = await fetch(`/sounds/${key}.ogg`);
            if (!res.ok) return;
            const arr = await res.arrayBuffer();
            this.rawCache.set(key, arr);
          } catch {
            // Allow retry on next unlock if offline
          }
        })
      ).then(() => {
        if (this.ctx) {
          void this.decodeAllPending(this.ctx);
        }
      });
    }
  }

  unlock() {
    const ctx = this.ensureContext();
    if (ctx) {
      void this.decodeAllPending(ctx);
    }
  }

  private ensureContext(): AudioContext | null {
    if (typeof window === 'undefined') return null;
    if (!this.ctx) {
      const AudioCtx =
        window.AudioContext ||
        (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      if (AudioCtx) {
        this.ctx = new AudioCtx({ latencyHint: 'interactive' });
      }
    }
    if (this.ctx && this.ctx.state !== 'running') {
      void this.ctx.resume().catch(() => {});
    }
    this.prefetchAll();
    if (this.ctx && this.rawCache.size > this.buffers.size && !this.decodingPromise) {
      void this.decodeAllPending(this.ctx);
    }
    return this.ctx;
  }

  private async decodeAllPending(ctx: AudioContext) {
    if (this.decodingPromise) return this.decodingPromise;
    this.decodingPromise = (async () => {
      try {
        await Promise.all(
          ALL_SOUNDS.map(async (key) => {
            if (this.buffers.has(key)) return;
            let raw = this.rawCache.get(key);
            if (!raw) {
              try {
                const res = await fetch(`/sounds/${key}.ogg`);
                if (!res.ok) return;
                raw = await res.arrayBuffer();
                this.rawCache.set(key, raw);
              } catch {
                return;
              }
            }
            try {
              const decoded = await ctx.decodeAudioData(raw.slice(0));
              this.buffers.set(key, decoded);
            } catch {
              // Codec unavailable
            }
          })
        );
      } finally {
        this.decodingPromise = null;
      }
    })();
    return this.decodingPromise;
  }

  private playSynthShotFallback(ctx: AudioContext, suppressed: boolean, rate: number) {
    const dur = suppressed ? 0.09 : 0.14;
    if (!this.noiseBuffer) {
      const len = Math.floor(ctx.sampleRate * 0.16);
      const nb = ctx.createBuffer(1, len, ctx.sampleRate);
      const data = nb.getChannelData(0);
      for (let i = 0; i < len; i++) {
        data[i] = (Math.random() * 2 - 1) * Math.exp(-i / (ctx.sampleRate * 0.032));
      }
      this.noiseBuffer = nb;
    }
    const now = ctx.currentTime;
    const src = ctx.createBufferSource();
    src.buffer = this.noiseBuffer;

    const filter = ctx.createBiquadFilter();
    filter.type = 'bandpass';
    filter.frequency.value = suppressed ? 900 : 1400 * rate;
    filter.Q.value = 0.8;

    const gain = ctx.createGain();
    gain.gain.setValueAtTime(suppressed ? 0.35 : 0.55, now);
    gain.gain.exponentialRampToValueAtTime(0.001, now + dur);

    src.connect(filter);
    filter.connect(gain);
    gain.connect(ctx.destination);
    src.onended = () => {
      src.disconnect();
      filter.disconnect();
      gain.disconnect();
    };
    src.start(now);
  }

  private schedulePlay(ctx: AudioContext, buf: AudioBuffer, rate: number, volume: number) {
    const src = ctx.createBufferSource();
    src.buffer = buf;
    src.playbackRate.value = rate * (0.97 + Math.random() * 0.06);
    const gain = ctx.createGain();
    gain.gain.value = volume;
    src.connect(gain);
    gain.connect(ctx.destination);
    src.onended = () => {
      src.disconnect();
      gain.disconnect();
    };
    src.start(ctx.currentTime);
  }

  private playBuffer(key: SoundKey, rate = 1.0, volume = 0.78, shotFallbackSuppressed?: boolean): boolean {
    const ctx = this.ensureContext();
    if (!ctx) return false;

    const trigger = () => {
      const buf = this.buffers.get(key);
      if (buf) {
        this.schedulePlay(ctx, buf, rate, volume);
        return true;
      }
      if (shotFallbackSuppressed !== undefined) {
        this.playSynthShotFallback(ctx, shotFallbackSuppressed, rate);
        return true;
      }
      return false;
    };

    if (ctx.state !== 'running') {
      void ctx.resume().then(() => {
        trigger();
      }).catch(() => {});
      return true;
    }

    return trigger();
  }

  /**
   * Plays real recorded ballistic firearm .ogg audio tailored per weapon ID,
   * category, and suppressor attachment (with instant synth fallback while decoding).
   */
  playShot(
    category: WeaponSpec['category'],
    hapticsEnabled: boolean,
    weaponId = '',
    suppressed = false
  ) {
    let key: SoundKey = 'ak47_shot';
    let rate = 1.0;

    if (weaponId.includes('sniper') || weaponId.includes('dmr')) {
      key = 'awp_shot';
      rate = weaponId.includes('dmr') ? 1.12 : 1.0;
    } else if (weaponId === 'heavy_havoc') {
      key = 'rpg_shot';
    } else if (suppressed || weaponId === 'rifle_aurora') {
      key = category === 'pistol' ? 'deagle_silenced' : 'ak47_silenced';
    } else if (category === 'pistol') {
      key = 'deagle_shot';
      rate = weaponId === 'pistol_magnum' ? 0.88 : 1.08;
    } else if (category === 'smg') {
      key = 'mp5_shot';
    } else if (category === 'shotgun') {
      key = 'remington_shot';
    } else if (category === 'heavy') {
      key = 'ak47_shot';
      rate = 0.86;
    }

    this.playBuffer(key, rate, 0.82, suppressed);

    if (hapticsEnabled && navigator.vibrate) {
      navigator.vibrate(category === 'heavy' || category === 'shotgun' ? 38 : 18);
    }
  }

  playHitMarker(critical = false) {
    this.playBuffer('ak47_click', critical ? 1.35 : 1.05, 0.45);
  }

  playElimination() {
    this.playBuffer('explosion', 1.1, 0.65);
  }

  playReload(category: WeaponSpec['category'] = 'rifle') {
    const key: SoundKey =
      category === 'pistol'
        ? 'deagle_reload'
        : category === 'shotgun'
          ? 'remington_reload'
          : 'ak47_reload';
    this.playBuffer(key, 1.0, 0.72);
  }

  playCooldownPurge() {
    this.playBuffer('smoke_hiss', 1.3, 0.55);
  }

  playFlashbang() {
    this.playBuffer('flashbang_boom', 1.0, 0.75);
  }

  playCrateOpen() {
    this.playBuffer('awp_reload', 1.05, 0.65);
    setTimeout(() => this.playBuffer('explosion', 1.25, 0.42), 550);
  }
}

export const soundEngine = new SoundEngine();
