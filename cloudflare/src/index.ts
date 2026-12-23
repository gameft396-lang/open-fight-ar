import rawSpec from '../../shared/game_spec.json';

export interface Env {
  SQUAD_HUB: DurableObjectNamespace;
  LEADERBOARD: DurableObjectNamespace;
  ASSETS?: Fetcher;
}

interface RgbColor {
  r: number;
  g: number;
  b: number;
}

interface LeaderboardEntry {
  playerName: string;
  mode: string;
  score: number;
  waveReached: number;
  kills: number;
  weaponId: string;
  recordedAtMs: number;
}

const CORS_HEADERS: Record<string, string> = {
  'Access-Control-Allow-Origin': '*',
  'Access-Control-Allow-Methods': 'GET, POST, OPTIONS',
  'Access-Control-Allow-Headers': 'Content-Type',
};

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json', ...CORS_HEADERS },
  });
}

function rgbSimilarity(a: RgbColor, b: RgbColor): number {
  const dr = a.r - b.r;
  const dg = a.g - b.g;
  const db = a.b - b.b;
  const maxDist = Math.sqrt(255 * 255 * 3);
  const dist = Math.sqrt(dr * dr + dg * dg + db * db);
  return Math.max(0, Math.min(1, 1 - dist / maxDist));
}

function computeStats(weaponId: string, attachments: string[], evenFooting: boolean) {
  const weapon = rawSpec.weapons.find((w) => w.id === weaponId);
  if (!weapon) return null;

  if (evenFooting || attachments.length === 0) {
    return {
      weaponId: weapon.id,
      damage: weapon.damage,
      rpm: weapon.rpm,
      minFireIntervalMs: Math.max(30, Math.floor(60000 / Math.max(1, weapon.rpm))),
      magSize: weapon.magSize,
      reloadMs: weapon.reloadMs,
      rangeMeters: weapon.rangeMeters,
      burst: weapon.burst,
    };
  }

  const bySlot = new Map<string, (typeof rawSpec.attachments)[number]>();
  for (const id of attachments) {
    const att = rawSpec.attachments.find((a) => a.id === id);
    if (att) bySlot.set(att.slot, att);
  }

  let dmgMult = 1;
  let rpmMult = 1;
  let magMult = 1;
  let reloadMult = 1;
  let rangeMult = 1;

  for (const att of bySlot.values()) {
    const a = att as Record<string, number | string | undefined>;
    dmgMult *= Number(a.damageMult ?? 1);
    rpmMult *= Number(a.rpmMult ?? 1);
    magMult *= Number(a.magMult ?? 1);
    reloadMult *= Number(a.reloadMult ?? 1);
    rangeMult *= Number(a.rangeMult ?? 1);
  }

  const rpm = Math.max(30, Math.round(weapon.rpm * rpmMult));
  return {
    weaponId: weapon.id,
    damage: Math.max(1, Math.round(weapon.damage * dmgMult)),
    rpm,
    minFireIntervalMs: Math.max(30, Math.floor(60000 / rpm)),
    magSize: Math.max(1, Math.round(weapon.magSize * magMult)),
    reloadMs: Math.max(400, Math.round(weapon.reloadMs * reloadMult)),
    rangeMeters: weapon.rangeMeters * rangeMult,
    burst: weapon.burst,
  };
}

export default {
  async fetch(request: Request, env: Env): Promise<Response> {
    if (request.method === 'OPTIONS') {
      return new Response(null, { status: 204, headers: CORS_HEADERS });
    }

    const url = new URL(request.url);

    if (url.pathname === '/api/health') {
      return jsonResponse({
        status: 'ok',
        runtime: 'cloudflare-workers',
        specVersion: rawSpec.version,
        weapons: rawSpec.weapons.length,
        serverTimeMs: Date.now(),
      });
    }

    if (url.pathname === '/api/spec') {
      return jsonResponse(rawSpec);
    }

    if (url.pathname === '/api/rooms') {
      const hub = env.SQUAD_HUB.get(env.SQUAD_HUB.idFromName('global-hub'));
      return hub.fetch(request);
    }

    if (url.pathname === '/api/leaderboard') {
      const lb = env.LEADERBOARD.get(env.LEADERBOARD.idFromName('global-lb'));
      return lb.fetch(request);
    }

    if (url.pathname === '/ws') {
      const hub = env.SQUAD_HUB.get(env.SQUAD_HUB.idFromName('global-hub'));
      return hub.fetch(request);
    }

    if (env.ASSETS) {
      return env.ASSETS.fetch(request);
    }

    return jsonResponse({ error: 'Not found' }, 404);
  },
};

export class LeaderboardDO implements DurableObject {
  private state: DurableObjectState;

  constructor(state: DurableObjectState) {
    this.state = state;
  }

  private async getEntries(): Promise<LeaderboardEntry[]> {
    const stored = await this.state.storage.get<LeaderboardEntry[]>('entries');
    return stored ?? [];
  }

  async fetch(request: Request): Promise<Response> {
    if (request.method === 'GET') {
      const entries = await this.getEntries();
      return jsonResponse(entries.slice(0, 25));
    }

    if (request.method === 'POST') {
      const body = (await request.json()) as Partial<LeaderboardEntry>;
      const name = String(body.playerName || '').trim().slice(0, 24);
      if (!name) {
        return jsonResponse({ error: 'playerName required' }, 400);
      }
      const entry: LeaderboardEntry = {
        playerName: name,
        mode: String(body.mode || 'solo'),
        score: Math.max(0, Math.round(Number(body.score || 0))),
        waveReached: Math.max(0, Math.round(Number(body.waveReached || 0))),
        kills: Math.max(0, Math.round(Number(body.kills || 0))),
        weaponId: String(body.weaponId || 'rifle_vanguard'),
        recordedAtMs: Date.now(),
      };
      const entries = await this.getEntries();
      entries.push(entry);
      entries.sort((a, b) => b.score - a.score || b.kills - a.kills);
      const trimmed = entries.slice(0, 100);
      await this.state.storage.put('entries', trimmed);
      return jsonResponse(entry, 201);
    }

    return jsonResponse({ error: 'Method not allowed' }, 405);
  }
}

interface PlayerState {
  id: string;
  name: string;
  team: 'none' | 'cyan' | 'gold';
  health: number;
  maxHealth: number;
  ammo: number;
  stats: NonNullable<ReturnType<typeof computeStats>>;
  attachments: string[];
  kills: number;
  deaths: number;
  assists: number;
  score: number;
  alive: boolean;
  skinId: string;
  tagCardId: string;
  jerseyRgb: RgbColor;
  isHost: boolean;
  lastShotAtMs: number;
  reloadingUntilMs: number | null;
  lastGadgetAtMs: Record<string, number>;
  recentDamagers: Record<string, number>;
  deadSinceMs: number | null;
}

interface RoomState {
  code: string;
  mode: 'ffa' | 'teams';
  evenFooting: boolean;
  status: 'lobby' | 'active' | 'ended';
  durationSec: number;
  startedAtMs: number | null;
  players: PlayerState[];
}

const CODE_CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';

export class SquadHubDO implements DurableObject {
  private state: DurableObjectState;
  private rooms = new Map<string, RoomState>();
  private sockets = new Map<string, WebSocket>();
  private socketToPlayer = new Map<WebSocket, { playerId: string; roomCode: string | null }>();

  constructor(state: DurableObjectState) {
    this.state = state;
  }

  private generateCode(): string {
    let code = '';
    do {
      code = Array.from({ length: rawSpec.rules.squadCodeLength }, () =>
        CODE_CHARS[Math.floor(Math.random() * CODE_CHARS.length)]
      ).join('');
    } while (this.rooms.has(code));
    return code;
  }

  private roomSnapshot(room: RoomState) {
    const remainingSec =
      room.status === 'active' && room.startedAtMs
        ? Math.max(0, room.durationSec - Math.floor((Date.now() - room.startedAtMs) / 1000))
        : room.status === 'ended'
          ? 0
          : room.durationSec;

    return {
      code: room.code,
      mode: room.mode,
      evenFooting: room.evenFooting,
      status: room.status,
      durationSec: room.durationSec,
      remainingSec,
      players: room.players.map((p) => ({
        id: p.id,
        name: p.name,
        team: p.team,
        health: p.health,
        maxHealth: p.maxHealth,
        ammo: p.ammo,
        maxAmmo: p.stats.magSize,
        reloading: p.reloadingUntilMs !== null && Date.now() < p.reloadingUntilMs,
        kills: p.kills,
        deaths: p.deaths,
        assists: p.assists,
        score: p.score,
        alive: p.alive,
        weaponId: p.stats.weaponId,
        skinId: p.skinId,
        tagCardId: p.tagCardId,
        jerseyRgb: p.jerseyRgb,
        isHost: p.isHost,
      })),
    };
  }

  private sendTo(playerId: string, msg: unknown) {
    const ws = this.sockets.get(playerId);
    if (ws) {
      try {
        ws.send(JSON.stringify(msg));
      } catch {
        // Ignore closed socket
      }
    }
  }

  private broadcast(room: RoomState, msg: unknown) {
    const raw = JSON.stringify(msg);
    for (const p of room.players) {
      const ws = this.sockets.get(p.id);
      if (ws) {
        try {
          ws.send(raw);
        } catch {
          // Ignore closed socket
        }
      }
    }
  }

  private makeUniquePlayerName(room: RoomState | null, rawName: unknown): string {
    const cleaned = String(rawName || '')
      .trim()
      .replace(/\s+/g, ' ')
      .slice(0, 20);
    const base = cleaned || 'Operator';
    if (!room) return base;
    const taken = new Set(room.players.map((p) => p.name.trim().toLowerCase()));
    if (!taken.has(base.toLowerCase())) return base;
    let idx = 2;
    while (idx < 100) {
      const suffix = ` #${idx}`;
      const candidate = `${base.slice(0, Math.max(1, 24 - suffix.length))}${suffix}`;
      if (!taken.has(candidate.toLowerCase())) {
        return candidate;
      }
      idx += 1;
    }
    return `${base.slice(0, 16)} #${Math.floor(100 + Math.random() * 900)}`;
  }

  private assignTeam(room: RoomState, requested?: 'none' | 'cyan' | 'gold' | null): 'none' | 'cyan' | 'gold' {
    if (room.mode === 'ffa') return 'none';
    if (requested === 'cyan' || requested === 'gold') {
      if (room.players.filter((p) => p.team === requested).length < 3) return requested;
    }
    const cyan = room.players.filter((p) => p.team === 'cyan').length;
    const gold = room.players.filter((p) => p.team === 'gold').length;
    return cyan <= gold ? 'cyan' : 'gold';
  }

  private leaveCurrentRoom(ws: WebSocket) {
    const meta = this.socketToPlayer.get(ws);
    if (!meta || !meta.roomCode) return;
    const room = this.rooms.get(meta.roomCode);
    meta.roomCode = null;
    if (!room) return;
    room.players = room.players.filter((p) => p.id !== meta.playerId);
    if (room.players.length > 0 && !room.players.some((p) => p.isHost)) {
      room.players[0].isHost = true;
    }
    if (room.players.length === 0) {
      this.rooms.delete(room.code);
    } else {
      this.broadcast(room, { type: 'room_state', room: this.roomSnapshot(room) });
    }
  }

  private async ensureAlarm() {
    const existing = await this.state.storage.getAlarm();
    if (!existing && this.rooms.size > 0) {
      await this.state.storage.setAlarm(Date.now() + 250);
    }
  }

  async alarm(): Promise<void> {
    const now = Date.now();
    let hasActive = false;

    for (const room of this.rooms.values()) {
      if (room.status !== 'active') continue;
      hasActive = true;

      const snap = this.roomSnapshot(room);
      if (snap.remainingSec === 0) {
        room.status = 'ended';
        const sorted = [...room.players].sort(
          (a, b) => b.score - a.score || b.kills - a.kills || a.deaths - b.deaths
        );
        const podium = sorted.slice(0, 3).map((p, i) => ({
          rank: i + 1,
          playerId: p.id,
          name: p.name,
          team: p.team,
          kills: p.kills,
          deaths: p.deaths,
          score: p.score,
          tagCardId: p.tagCardId,
        }));
        this.broadcast(room, { type: 'match_ended', room: this.roomSnapshot(room), podium });
        continue;
      }

      for (const p of room.players) {
        if (!p.alive && p.deadSinceMs !== null && now - p.deadSinceMs >= rawSpec.rules.respawnDelayMs) {
          p.alive = true;
          p.health = p.maxHealth;
          p.ammo = p.stats.magSize;
          p.reloadingUntilMs = null;
          p.deadSinceMs = null;
          this.broadcast(room, {
            type: 'player_respawned',
            player_id: p.id,
            health: p.health,
            ammo: p.ammo,
          });
        } else if (p.alive && p.reloadingUntilMs !== null && now >= p.reloadingUntilMs) {
          p.reloadingUntilMs = null;
          p.ammo = p.stats.magSize;
          this.broadcast(room, {
            type: 'player_reloaded',
            player_id: p.id,
            ammo: p.ammo,
          });
        }
      }
    }

    if (hasActive) {
      await this.state.storage.setAlarm(Date.now() + 250);
    }
  }

  async fetch(request: Request): Promise<Response> {
    const url = new URL(request.url);
    if (url.pathname === '/api/rooms') {
      const summaries = Array.from(this.rooms.values()).map((r) => ({
        code: r.code,
        mode: r.mode,
        evenFooting: r.evenFooting,
        status: r.status,
        playerCount: r.players.length,
        maxPlayers: r.mode === 'ffa' ? rawSpec.rules.maxPlayersFfa : rawSpec.rules.maxPlayersTeams,
      }));
      return jsonResponse(summaries);
    }

    if (request.headers.get('Upgrade') !== 'websocket') {
      return new Response('Expected WebSocket upgrade', { status: 426 });
    }

    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    server.accept();

    const playerId = `p_${crypto.randomUUID().slice(0, 12)}`;
    this.sockets.set(playerId, server);
    this.socketToPlayer.set(server, { playerId, roomCode: null });

    server.addEventListener('message', (event) => {
      void this.handleMessage(server, String(event.data));
    });
    server.addEventListener('close', () => {
      this.leaveCurrentRoom(server);
      this.sockets.delete(playerId);
      this.socketToPlayer.delete(server);
    });

    return new Response(null, { status: 101, webSocket: client });
  }

  private async handleMessage(ws: WebSocket, raw: string) {
    const meta = this.socketToPlayer.get(ws);
    if (!meta) return;
    const playerId = meta.playerId;

    let cmd: Record<string, unknown>;
    try {
      cmd = JSON.parse(raw) as Record<string, unknown>;
    } catch {
      this.sendTo(playerId, { type: 'error', code: 'bad_payload', message: 'Invalid JSON' });
      return;
    }

    const type = String(cmd.type || '');
    if (type === 'ping') {
      this.sendTo(playerId, {
        type: 'pong',
        client_time_ms: Number(cmd.client_time_ms || 0),
        server_time_ms: Date.now(),
      });
      return;
    }

    if (type === 'create_room') {
      this.leaveCurrentRoom(ws);
      const mode = cmd.mode === 'teams' ? 'teams' : 'ffa';
      const evenFooting = Boolean(cmd.even_footing);
      const attachments = Array.isArray(cmd.attachments) ? (cmd.attachments as string[]) : [];
      const stats = computeStats(String(cmd.weapon_id || ''), attachments, evenFooting);
      if (!stats) {
        this.sendTo(playerId, { type: 'error', code: 'create_failed', message: 'Unknown weapon' });
        return;
      }
      const code = this.generateCode();
      const room: RoomState = {
        code,
        mode,
        evenFooting,
        status: 'lobby',
        durationSec: rawSpec.rules.matchDurationSec,
        startedAtMs: null,
        players: [
          {
            id: playerId,
            name: this.makeUniquePlayerName(null, cmd.player_name),
            team: mode === 'teams' ? 'cyan' : 'none',
            health: rawSpec.rules.baseHealth,
            maxHealth: rawSpec.rules.baseHealth,
            ammo: stats.magSize,
            stats,
            attachments,
            kills: 0,
            deaths: 0,
            assists: 0,
            score: 0,
            alive: true,
            skinId: String(cmd.skin_id || 'skin_tactical'),
            tagCardId: String(cmd.tag_card_id || 'card_shaka'),
            jerseyRgb: (cmd.jersey_rgb as RgbColor) || { r: 56, g: 189, b: 248 },
            isHost: true,
            lastShotAtMs: 0,
            reloadingUntilMs: null,
            lastGadgetAtMs: {},
            recentDamagers: {},
            deadSinceMs: null,
          },
        ],
      };
      this.rooms.set(code, room);
      meta.roomCode = code;
      this.sendTo(playerId, { type: 'welcome', player_id: playerId, room: this.roomSnapshot(room) });
      return;
    }

    if (type === 'join_room') {
      this.leaveCurrentRoom(ws);
      const code = String(cmd.code || '').toUpperCase();
      const room = this.rooms.get(code);
      if (!room) {
        this.sendTo(playerId, { type: 'error', code: 'room_not_found', message: `No squad found with code ${code}` });
        return;
      }
      if (room.status !== 'lobby') {
        this.sendTo(playerId, { type: 'error', code: 'match_in_progress', message: 'Cannot join active match' });
        return;
      }
      const maxP = room.mode === 'ffa' ? rawSpec.rules.maxPlayersFfa : rawSpec.rules.maxPlayersTeams;
      if (room.players.length >= maxP) {
        this.sendTo(playerId, { type: 'error', code: 'room_full', message: 'Squad room is full' });
        return;
      }
      const attachments = Array.isArray(cmd.attachments) ? (cmd.attachments as string[]) : [];
      const stats = computeStats(String(cmd.weapon_id || ''), attachments, room.evenFooting);
      if (!stats) {
        this.sendTo(playerId, { type: 'error', code: 'invalid_weapon', message: 'Unknown weapon' });
        return;
      }
      room.players.push({
        id: playerId,
        name: this.makeUniquePlayerName(room, cmd.player_name),
        team: this.assignTeam(room, cmd.team as 'none' | 'cyan' | 'gold' | undefined),
        health: rawSpec.rules.baseHealth,
        maxHealth: rawSpec.rules.baseHealth,
        ammo: stats.magSize,
        stats,
        attachments,
        kills: 0,
        deaths: 0,
        assists: 0,
        score: 0,
        alive: true,
        skinId: String(cmd.skin_id || 'skin_tactical'),
        tagCardId: String(cmd.tag_card_id || 'card_shaka'),
        jerseyRgb: (cmd.jersey_rgb as RgbColor) || { r: 250, g: 204, b: 21 },
        isHost: false,
        lastShotAtMs: 0,
        reloadingUntilMs: null,
        lastGadgetAtMs: {},
        recentDamagers: {},
        deadSinceMs: null,
      });
      meta.roomCode = code;
      const snap = this.roomSnapshot(room);
      this.broadcast(room, { type: 'room_state', room: snap });
      this.sendTo(playerId, { type: 'welcome', player_id: playerId, room: snap });
      return;
    }

    if (type === 'leave_room') {
      this.leaveCurrentRoom(ws);
      this.sendTo(playerId, { type: 'left_room' });
      return;
    }

    const room = meta.roomCode ? this.rooms.get(meta.roomCode) : null;
    if (!room) return;
    const player = room.players.find((p) => p.id === playerId);
    if (!player) return;

    if (type === 'update_loadout') {
      if (room.status !== 'lobby') {
        this.sendTo(playerId, {
          type: 'error',
          code: 'match_in_progress',
          message: 'Cannot change loadout during an active match',
        });
        return;
      }
      const attachments = Array.isArray(cmd.attachments) ? (cmd.attachments as string[]) : [];
      const stats = computeStats(String(cmd.weapon_id || ''), attachments, room.evenFooting);
      if (stats) {
        player.stats = stats;
        player.ammo = stats.magSize;
        player.reloadingUntilMs = null;
        player.attachments = attachments;
        player.skinId = String(cmd.skin_id || player.skinId);
        player.tagCardId = String(cmd.tag_card_id || player.tagCardId);
        if (cmd.jersey_rgb) player.jerseyRgb = cmd.jersey_rgb as RgbColor;
        this.broadcast(room, { type: 'room_state', room: this.roomSnapshot(room) });
      }
      return;
    }

    if (type === 'start_match') {
      if (!player.isHost) {
        this.sendTo(playerId, { type: 'error', code: 'not_host', message: 'Only squad host can start match' });
        return;
      }
      if (room.status === 'active') {
        this.sendTo(playerId, { type: 'error', code: 'match_already_active', message: 'Match is already in progress' });
        return;
      }
      for (const p of room.players) {
        p.health = rawSpec.rules.baseHealth;
        p.maxHealth = rawSpec.rules.baseHealth;
        p.ammo = p.stats.magSize;
        p.kills = 0;
        p.deaths = 0;
        p.assists = 0;
        p.score = 0;
        p.alive = true;
        p.lastShotAtMs = 0;
        p.reloadingUntilMs = null;
        p.lastGadgetAtMs = {};
        p.recentDamagers = {};
        p.deadSinceMs = null;
      }
      room.status = 'active';
      room.startedAtMs = Date.now();
      await this.ensureAlarm();
      this.broadcast(room, { type: 'match_started', room: this.roomSnapshot(room) });
      return;
    }

    if (type === 'reload') {
      if (room.status !== 'active' || !player.alive || player.ammo >= player.stats.magSize) return;
      player.reloadingUntilMs = Date.now() + player.stats.reloadMs;
      this.broadcast(room, { type: 'reload_started', player_id: playerId, reload_ms: player.stats.reloadMs });
      return;
    }

    if (type === 'respawn') {
      if (!player.alive && player.deadSinceMs !== null && Date.now() - player.deadSinceMs >= rawSpec.rules.respawnDelayMs) {
        player.alive = true;
        player.health = player.maxHealth;
        player.ammo = player.stats.magSize;
        player.reloadingUntilMs = null;
        player.deadSinceMs = null;
        this.broadcast(room, {
          type: 'player_respawned',
          player_id: playerId,
          health: player.health,
          ammo: player.ammo,
        });
      }
      return;
    }

    if (type === 'throw_gadget') {
      if (room.status !== 'active' || !player.alive) return;
      const gadgetId = String(cmd.gadget_id || '');
      const gadget = rawSpec.throwables.find((g) => g.id === gadgetId);
      if (!gadget) return;
      const now = Date.now();
      if (player.lastGadgetAtMs[gadgetId] && now - player.lastGadgetAtMs[gadgetId] < gadget.cooldownMs) {
        this.sendTo(playerId, { type: 'error', code: 'gadget_cooldown', message: 'Gadget on cooldown' });
        return;
      }
      player.lastGadgetAtMs[gadgetId] = now;
      if (gadget.effect === 'instant_cooldown') {
        player.ammo = player.stats.magSize;
        player.reloadingUntilMs = null;
        player.lastShotAtMs = 0;
        this.broadcast(room, { type: 'player_reloaded', player_id: playerId, ammo: player.ammo });
        this.broadcast(room, {
          type: 'gadget_triggered',
          attacker_id: playerId,
          gadget_id: gadget.id,
          affected_player_ids: [playerId],
          effect: gadget.effect,
        });
        return;
      }
      const targets = Array.isArray(cmd.target_player_ids) ? (cmd.target_player_ids as string[]) : [];
      const affected: string[] = [];
      for (const tid of targets) {
        if (tid === playerId) continue;
        const t = room.players.find((p) => p.id === tid);
        if (!t || !t.alive) continue;
        if (room.mode === 'teams' && player.team !== 'none' && player.team === t.team) continue;
        affected.push(tid);
        if (gadget.damage > 0) {
          t.health = Math.max(0, t.health - gadget.damage);
          this.broadcast(room, {
            type: 'player_hit',
            attacker_id: playerId,
            target_id: tid,
            damage: gadget.damage,
            target_health: t.health,
            clothing_similarity: 1.0,
            weapon_id: gadget.id,
          });
          if (t.health === 0) {
            t.alive = false;
            t.deaths += 1;
            t.deadSinceMs = now;
            player.kills += 1;
            player.score += 100;
            this.broadcast(room, {
              type: 'player_tagged',
              attacker_id: playerId,
              attacker_name: player.name,
              target_id: tid,
              target_name: t.name,
              weapon_id: gadget.id,
              tag_card_id: player.tagCardId,
              respawn_delay_ms: rawSpec.rules.respawnDelayMs,
            });
          }
        }
      }
      this.broadcast(room, {
        type: 'gadget_triggered',
        attacker_id: playerId,
        gadget_id: gadget.id,
        affected_player_ids: affected,
        effect: gadget.effect,
      });
      return;
    }

    if (type === 'fire') {
      if (room.status !== 'active' || !player.alive) return;
      const now = Date.now();
      if (player.reloadingUntilMs !== null) {
        if (now < player.reloadingUntilMs) {
          this.sendTo(playerId, { type: 'error', code: 'reloading', message: 'Blaster is reloading' });
          return;
        }
        player.reloadingUntilMs = null;
        player.ammo = player.stats.magSize;
      }
      if (now - player.lastShotAtMs < player.stats.minFireIntervalMs * 0.88) {
        this.sendTo(playerId, { type: 'error', code: 'rate_limited', message: 'Fire rate exceeded' });
        return;
      }
      if (player.ammo <= 0) {
        player.reloadingUntilMs = now + player.stats.reloadMs;
        this.broadcast(room, { type: 'reload_started', player_id: playerId, reload_ms: player.stats.reloadMs });
        return;
      }
      player.ammo -= 1;
      player.lastShotAtMs = now;
      this.broadcast(room, {
        type: 'shot_fired',
        shooter_id: playerId,
        weapon_id: player.stats.weaponId,
        ammo_remaining: player.ammo,
        seq: Number(cmd.seq || 0),
      });
      if (player.ammo === 0 && rawSpec.rules.autoReloadOnEmpty) {
        player.reloadingUntilMs = now + player.stats.reloadMs;
        this.broadcast(room, { type: 'reload_started', player_id: playerId, reload_ms: player.stats.reloadMs });
      }

      const targetId = cmd.target_player_id ? String(cmd.target_player_id) : null;
      const rgb = cmd.target_clothing_rgb as RgbColor | undefined;
      const dist = Number(cmd.distance_meters || 0);
      const poseConf = Number(cmd.detected_pose_confidence || 0);
      if (!targetId || targetId === playerId || !rgb || dist < 0 || dist > player.stats.rangeMeters * 1.15) {
        return;
      }
      const target = room.players.find((p) => p.id === targetId);
      if (!target || !target.alive) return;
      if (room.mode === 'teams' && player.team !== 'none' && player.team === target.team) return;
      const sim = rgbSimilarity(rgb, target.jerseyRgb);
      if (poseConf < rawSpec.rules.safety.personGuardMinConfidence * 0.6) return;
      if (sim < rawSpec.rules.safety.clothingSimilarityThreshold) return;

      const falloff = dist > player.stats.rangeMeters * 0.75 ? 0.75 : 1.0;
      const pellets = Math.max(1, Math.min(player.stats.burst, Number(cmd.pellets_hit ?? player.stats.burst)));
      const dmg = Math.max(1, Math.round(player.stats.damage * pellets * falloff));
      target.health = Math.max(0, target.health - dmg);
      target.recentDamagers[playerId] = now;
      this.broadcast(room, {
        type: 'player_hit',
        attacker_id: playerId,
        target_id: targetId,
        damage: dmg,
        target_health: target.health,
        clothing_similarity: sim,
        weapon_id: player.stats.weaponId,
      });

      if (target.health === 0) {
        for (const [aid, at] of Object.entries(target.recentDamagers)) {
          if (aid !== playerId && now - at <= 10000) {
            const assister = room.players.find((p) => p.id === aid);
            if (assister) {
              assister.assists += 1;
              assister.score += 25;
            }
          }
        }
        target.alive = false;
        target.deaths += 1;
        target.deadSinceMs = now;
        target.reloadingUntilMs = null;
        target.recentDamagers = {};
        player.kills += 1;
        player.score += 100;
        this.broadcast(room, {
          type: 'player_tagged',
          attacker_id: playerId,
          attacker_name: player.name,
          target_id: targetId,
          target_name: target.name,
          weapon_id: player.stats.weaponId,
          tag_card_id: player.tagCardId,
          respawn_delay_ms: rawSpec.rules.respawnDelayMs,
        });
      }
    }
  }
}
