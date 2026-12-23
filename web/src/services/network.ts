import type {
  GameSpec,
  LeaderboardEntry,
  PublicRoomSummary,
  ServerMessage,
} from '../types/game';

// HTTPS/WSS only (localhost kept for local development).
export function secureBaseUrl(baseUrl: string): string {
  const clean = baseUrl.trim().replace(/\/$/, '');
  if (/^https?:\/\/(localhost|127\.0\.0\.1)(:\d+)?$/.test(clean)) return clean;
  if (clean.startsWith('https://')) return clean;
  if (clean.startsWith('http://')) return `https://${clean.slice('http://'.length)}`;
  if (clean.startsWith('wss://')) return `https://${clean.slice('wss://'.length).replace(/\/ws$/, '')}`;
  if (clean.startsWith('ws://')) return `https://${clean.slice('ws://'.length).replace(/\/ws$/, '')}`;
  return `https://${clean}`;
}

export function toWsUrl(baseUrl: string): string {
  const secure = secureBaseUrl(baseUrl);
  if (secure.startsWith('http://')) return `${secure.replace('http://', 'ws://')}/ws`;
  return `${secure.replace('https://', 'wss://')}/ws`;
}

export async function checkServerHealth(
  baseUrl: string,
  timeoutMs = 8000
): Promise<{ status: string; specVersion: string; weapons: number } | null> {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetch(`${secureBaseUrl(baseUrl)}/api/health`, {
      signal: controller.signal,
    });
    if (!res.ok) return null;
    return (await res.json()) as { status: string; specVersion: string; weapons: number };
  } catch {
    return null;
  } finally {
    clearTimeout(timer);
  }
}

export async function fetchRemoteSpec(baseUrl: string): Promise<GameSpec | null> {
  try {
    const res = await fetch(`${secureBaseUrl(baseUrl)}/api/spec`);
    if (!res.ok) return null;
    return (await res.json()) as GameSpec;
  } catch {
    return null;
  }
}

export async function fetchPublicRooms(baseUrl: string): Promise<PublicRoomSummary[]> {
  try {
    const res = await fetch(`${secureBaseUrl(baseUrl)}/api/rooms`);
    if (!res.ok) return [];
    return (await res.json()) as PublicRoomSummary[];
  } catch {
    return [];
  }
}

export async function fetchLeaderboard(baseUrl: string): Promise<LeaderboardEntry[]> {
  try {
    const res = await fetch(`${secureBaseUrl(baseUrl)}/api/leaderboard`);
    if (!res.ok) return [];
    return (await res.json()) as LeaderboardEntry[];
  } catch {
    return [];
  }
}

export async function submitLeaderboardScore(
  baseUrl: string,
  payload: {
    playerName: string;
    mode: string;
    score: number;
    waveReached: number;
    kills: number;
    weaponId: string;
  }
): Promise<boolean> {
  try {
    const res = await fetch(`${secureBaseUrl(baseUrl)}/api/leaderboard`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    });
    return res.ok;
  } catch {
    return false;
  }
}

export class SquadSocketClient {
  private ws: WebSocket | null = null;
  private onMessageCb: (msg: ServerMessage) => void;
  private onStateCb: (state: 'connecting' | 'open' | 'closed') => void;

  constructor(
    onMessage: (msg: ServerMessage) => void,
    onState: (state: 'connecting' | 'open' | 'closed') => void
  ) {
    this.onMessageCb = onMessage;
    this.onStateCb = onState;
  }

  connect(baseUrl: string) {
    this.disconnect();
    this.onStateCb('connecting');
    const ws = new WebSocket(toWsUrl(baseUrl));
    this.ws = ws;

    ws.onopen = () => {
      this.onStateCb('open');
    };
    ws.onmessage = (ev) => {
      try {
        const msg = JSON.parse(String(ev.data)) as ServerMessage;
        this.onMessageCb(msg);
      } catch {
        // Ignore malformed packet
      }
    };
    ws.onclose = () => {
      if (this.ws === ws) {
        this.onStateCb('closed');
      }
    };
    ws.onerror = () => {
      // onclose handles state transition
    };
  }

  send(payload: Record<string, unknown>) {
    if (this.ws && this.ws.readyState === WebSocket.OPEN) {
      this.ws.send(JSON.stringify(payload));
    }
  }

  disconnect() {
    if (this.ws) {
      const old = this.ws;
      this.ws = null;
      old.close();
    }
    this.onStateCb('closed');
  }
}
