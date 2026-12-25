// Open Fight — free multiplayer room-code server (Cloudflare Worker + Durable Object)
// Protocol compatible with sector5 design (DESIGN-BN.md). No secrets, no paid services.
// Solo mode never touches this server.
const VERSION = "1.2.0";
const CODE_CHARS = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no I/O/0/1
const MAX_PLAYERS = { ffa: 4, teams: 6 };
const MAX_HP = 500;
const MATCH_SEC = 180;
const RESPAWN_MS = 3000;
const WEAPON_DAMAGE = { rifle: 34, smg: 22, shotgun: 90, sniper: 160, pistol: 26, heavy: 40 };
const WEAPON_FIRE_MS = { rifle: 120, smg: 80, shotgun: 800, sniper: 1200, pistol: 250, heavy: 150 };

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/" || url.pathname === "/api/health") {
      return Response.json({ ok: true, service: "open-fight-server", version: VERSION, ws: "/ws" });
    }
    if (url.pathname === "/ws") {
      if (request.headers.get("Upgrade") !== "websocket")
        return new Response("Expected WebSocket", { status: 426 });
      const hub = env.ROOM_HUB.get(env.ROOM_HUB.idFromName("global-v2"));
      return hub.fetch(request);
    }
    return new Response("Not found", { status: 404 });
  },
};

export class RoomHub {
  constructor(state) {
    this.rooms = new Map(); // code -> room
    this.sessions = new Map(); // ws -> {playerId, code}
  }

  async fetch(request) {
    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    server.accept();
    server.addEventListener("message", (ev) => this.onMessage(server, ev.data));
    server.addEventListener("close", () => this.onClose(server));
    server.addEventListener("error", () => this.onClose(server));
    return new Response(null, { status: 101, webSocket: client });
  }

  send(ws, obj) { try { ws.send(JSON.stringify(obj)); } catch {} }
  err(ws, code, message) { this.send(ws, { type: "error", code, message }); }

  snapshot(room) {
    return {
      code: room.code, mode: room.mode, status: room.status, public: !!room.public,
      remainingSec: room.status === "active"
        ? Math.max(0, Math.round((room.endsAt - Date.now()) / 1000)) : MATCH_SEC,
      players: [...room.players.values()].map((p) => ({
        id: p.id, name: p.name, team: p.team, health: p.health, maxHealth: MAX_HP,
        kills: p.kills, deaths: p.deaths, score: p.score, alive: p.alive,
        ready: p.ready, isHost: p.id === room.hostId, weaponId: p.weaponId,
      })),
    };
  }
  broadcast(room, obj, exceptId) {
    for (const p of room.players.values())
      if (p.id !== exceptId) this.send(p.ws, obj);
  }
  broadcastState(room) { this.broadcast(room, { type: "room_state", room: this.snapshot(room) }); }

  newCode() {
    for (let i = 0; i < 50; i++) {
      let c = "";
      for (let j = 0; j < 4; j++) c += CODE_CHARS[Math.floor(Math.random() * CODE_CHARS.length)];
      if (!this.rooms.has(c)) return c;
    }
    return null;
  }

  makePlayer(ws, msg, team) {
    return {
      id: crypto.randomUUID().slice(0, 8),
      name: String(msg.player_name || "PLAYER").slice(0, 20),
      weaponId: String(msg.weapon_id || "rifle").slice(0, 20),
      team, health: MAX_HP, kills: 0, deaths: 0, score: 0,
      alive: true, ready: false, lastFireAt: 0, ws,
    };
  }

  onMessage(ws, data) {
    let msg;
    try { msg = JSON.parse(data); } catch { return this.err(ws, "bad_json", "Invalid JSON"); }
    const sess = this.sessions.get(ws);
    const room = sess ? this.rooms.get(sess.code) : null;
    const me = room && sess ? room.players.get(sess.playerId) : null;

    switch (msg.type) {
      case "ping":
        return this.send(ws, { type: "pong", client_time_ms: msg.client_time_ms, server_time_ms: Date.now() });

      case "create_room": {
        if (sess) return this.err(ws, "already_in_room", "Leave current room first");
        const mode = msg.mode === "teams" ? "teams" : "ffa";
        const code = this.newCode();
        if (!code) return this.err(ws, "server_busy", "Could not allocate room code");
        const player = this.makePlayer(ws, msg, mode === "teams" ? "cyan" : null);
        const r = { code, mode, status: "lobby", hostId: player.id, endsAt: 0,
                    players: new Map([[player.id, player]]) };
        this.rooms.set(code, r);
        this.sessions.set(ws, { playerId: player.id, code });
        return this.send(ws, { type: "welcome", player_id: player.id, room: this.snapshot(r) });
      }

      case "join_room": {
        if (sess) return this.err(ws, "already_in_room", "Leave current room first");
        const code = String(msg.code || "").toUpperCase().trim();
        const r = this.rooms.get(code);
        if (!r) return this.err(ws, "room_not_found", "Room code not found");
        if (r.status !== "lobby") return this.err(ws, "match_in_progress", "Match already started");
        if (r.players.size >= MAX_PLAYERS[r.mode]) return this.err(ws, "room_full", "Room is full");
        let team = null;
        if (r.mode === "teams") {
          const cyan = [...r.players.values()].filter((p) => p.team === "cyan").length;
          team = cyan <= r.players.size - cyan ? "cyan" : "gold";
          if (msg.team === "cyan" || msg.team === "gold") {
            const n = [...r.players.values()].filter((p) => p.team === msg.team).length;
            if (n < 3) team = msg.team;
          }
        }
        const player = this.makePlayer(ws, msg, team);
        r.players.set(player.id, player);
        this.sessions.set(ws, { playerId: player.id, code });
        this.send(ws, { type: "welcome", player_id: player.id, room: this.snapshot(r) });
        return this.broadcastState(r);
      }

      case "quick_play": {
        if (sess) return this.err(ws, "already_in_room", "Leave current room first");
        // fill existing waiting public FFA room first
        let r = [...this.rooms.values()].find((x) => x.public && x.status === "lobby" && x.players.size < 4);
        if (!r) {
          const code = this.newCode();
          if (!code) return this.err(ws, "server_busy", "Could not allocate room");
          r = { code, mode: "ffa", status: "lobby", public: true, hostId: null,
                endsAt: 0, players: new Map(), countdownTimer: null, countdownEndsAt: 0 };
          this.rooms.set(code, r);
        }
        const player = this.makePlayer(ws, msg, null);
        player.ready = true;
        if (!r.hostId) r.hostId = player.id;
        r.players.set(player.id, player);
        this.sessions.set(ws, { playerId: player.id, code: r.code });
        this.send(ws, { type: "welcome", player_id: player.id, room: this.snapshot(r) });
        this.broadcastState(r);
        this.updatePublicQueue(r);
        return;
      }

      case "cancel_quick":
        return this.removePlayer(ws);

      case "leave_room":
        return this.removePlayer(ws);

      case "ready": {
        if (!me) return this.err(ws, "not_in_room", "Join a room first");
        me.ready = !!msg.ready;
        return this.broadcastState(room);
      }

      case "start_match": {
        if (!me) return this.err(ws, "not_in_room", "Join a room first");
        if (room.hostId !== me.id) return this.err(ws, "not_host", "Only host can start");
        if (room.players.size < 2) return this.err(ws, "need_players", "Need at least 2 players");
        this.beginMatch(room);
        return;
      }

      case "state": { // position/rotation relay (throttled by client, ~10/s)
        if (!me || room.status !== "active") return;
        return this.broadcast(room, {
          type: "player_state", player_id: me.id,
          pos: msg.pos || null, rot: msg.rot || null, ts: Date.now(),
        }, me.id);
      }

      case "fire": {
        if (!me || room.status !== "active" || !me.alive) return;
        const now = Date.now();
        const minGap = WEAPON_FIRE_MS[me.weaponId] || 150;
        if (now - me.lastFireAt < minGap) return this.err(ws, "rate_limited", "Firing too fast");
        me.lastFireAt = now;
        this.broadcast(room, { type: "shot_fired", shooter_id: me.id, weapon_id: me.weaponId, seq: msg.seq || 0 });
        const target = msg.target_player_id ? room.players.get(msg.target_player_id) : null;
        if (!target || !target.alive || target.id === me.id) return;
        if (room.mode === "teams" && target.team === me.team) return; // no friendly fire
        const dmg = WEAPON_DAMAGE[me.weaponId] || 30;
        target.health = Math.max(0, target.health - dmg);
        this.broadcast(room, {
          type: "player_hit", attacker_id: me.id, target_id: target.id,
          damage: dmg, target_health: target.health, weapon_id: me.weaponId,
        });
        if (target.health <= 0) {
          target.alive = false; target.deaths++; me.kills++; me.score += 100;
          this.broadcast(room, {
            type: "player_down", attacker_id: me.id, target_id: target.id,
            respawn_delay_ms: RESPAWN_MS, room: this.snapshot(room),
          });
          setTimeout(() => {
            const r = this.rooms.get(room.code);
            const t = r && r.players.get(target.id);
            if (t && r.status === "active") {
              t.health = MAX_HP; t.alive = true;
              this.broadcast(r, { type: "player_respawned", player_id: t.id, room: this.snapshot(r) });
            }
          }, RESPAWN_MS);
        }
        return;
      }

      case "voice": { // v20 push-to-talk relay (base64 PCM16 8k, room only)
        if (!me || typeof msg.data !== "string" || msg.data.length > 65536) return;
        return this.broadcast(room,
          { type: "voice", player_id: me.id, data: msg.data }, me.id);
      }

      case "reload":
        if (me) this.broadcast(room, { type: "player_reloaded", player_id: me.id }, me.id);
        return;

      default:
        return this.err(ws, "unknown_type", "Unknown message type");
    }
  }

  updatePublicQueue(room) {
    if (!room.public || room.status !== "lobby") return;
    const n = room.players.size;
    if (n >= 2) {
      const waitMs = n >= 4 ? 2000 : 5000;
      if (!room.countdownTimer || n >= 4) {
        if (room.countdownTimer) clearTimeout(room.countdownTimer);
        room.countdownEndsAt = Date.now() + waitMs;
        room.countdownTimer = setTimeout(() => {
          room.countdownTimer = null;
          const r = this.rooms.get(room.code);
          if (r && r.status === "lobby" && r.players.size >= 2) this.beginMatch(r);
          else if (r) this.updatePublicQueue(r);
        }, waitMs);
      }
    } else if (room.countdownTimer) {
      clearTimeout(room.countdownTimer); room.countdownTimer = null; room.countdownEndsAt = 0;
    }
    this.broadcast(room, { type: "queue_state", players_found: n,
      countdown_sec: room.countdownTimer ? Math.max(0, Math.round((room.countdownEndsAt - Date.now())/1000)) : 0,
      room: this.snapshot(room) });
  }

  beginMatch(room) {
    room.status = "active";
    room.endsAt = Date.now() + MATCH_SEC * 1000;
    for (const p of room.players.values()) {
      p.health = MAX_HP; p.alive = true; p.kills = 0; p.deaths = 0; p.score = 0;
    }
    this.broadcast(room, { type: "match_started", room: this.snapshot(room) });
    setTimeout(() => this.endMatch(room.code), MATCH_SEC * 1000);
  }

  endMatch(code) {
    const room = this.rooms.get(code);
    if (!room || room.status !== "active") return;
    room.status = "ended";
    const podium = [...room.players.values()]
      .sort((a, b) => b.score - a.score || b.kills - a.kills)
      .map((p) => ({ id: p.id, name: p.name, team: p.team, kills: p.kills, deaths: p.deaths, score: p.score }));
    this.broadcast(room, { type: "match_ended", room: this.snapshot(room), podium });
    room.status = "lobby"; // room reusable for next match
    for (const p of room.players.values()) { p.ready = false; p.health = MAX_HP; p.alive = true; }
  }

  removePlayer(ws) {
    const sess = this.sessions.get(ws);
    if (!sess) return;
    this.sessions.delete(ws);
    const room = this.rooms.get(sess.code);
    if (!room) return;
    room.players.delete(sess.playerId);
    if (room.players.size === 0) {
      if (room.countdownTimer) clearTimeout(room.countdownTimer);
      this.rooms.delete(sess.code); return;
    }
    if (room.hostId === sess.playerId)
      room.hostId = [...room.players.keys()][0]; // host transfer
    this.broadcast(room, { type: "player_left", player_id: sess.playerId, room: this.snapshot(room) });
    this.updatePublicQueue(room);
  }

  onClose(ws) { this.removePlayer(ws); }
}
