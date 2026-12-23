import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Crosshair,
  Package,
  Play,
  Server,
  Settings,
  ShieldCheck,
  SlidersHorizontal,
  Trophy,
  Users,
  Wrench,
} from 'lucide-react';
import type {
  GameSpec,
  LeaderboardEntry,
  PodiumEntry,
  PublicRoomSummary,
  RoomSnapshot,
  ServerMessage,
} from './types/game';
import { BUNDLED_SPEC } from './services/spec';
import { loadProfile, saveProfile, xpToTier } from './services/profile';
import { soundEngine } from './services/audio';
import {
  checkServerHealth,
  fetchLeaderboard,
  fetchPublicRooms,
  fetchRemoteSpec,
  SquadSocketClient,
  submitLeaderboardScore,
} from './services/network';
import { GunsmithView } from './components/GunsmithView';
import { SupplyDropsView } from './components/SupplyDropsView';
import { SquadLobbyView } from './components/SquadLobbyView';
import { ArArena } from './components/ArArena';
import { HudLayoutEditor } from './components/HudLayoutEditor';
import { cloneDefaultHudLayout } from './services/profile';

type Tab = 'play' | 'gunsmith' | 'drops' | 'leaderboard' | 'settings';

export const App: React.FC = () => {
  const [spec, setSpec] = useState<GameSpec>(BUNDLED_SPEC);
  const [profile, setProfile] = useState(loadProfile);
  const [tab, setTab] = useState<Tab>('play');

  const [serverOnline, setServerOnline] = useState<'checking' | 'online' | 'offline'>('checking');
  const [wsState, setWsState] = useState<'connecting' | 'open' | 'closed'>('closed');
  const [room, setRoom] = useState<RoomSnapshot | null>(null);
  const [playerId, setPlayerId] = useState<string | null>(null);
  const [podium, setPodium] = useState<PodiumEntry[] | null>(null);
  const [lastMsg, setLastMsg] = useState<ServerMessage | null>(null);
  const [publicRooms, setPublicRooms] = useState<PublicRoomSummary[]>([]);
  const [leaderboard, setLeaderboard] = useState<LeaderboardEntry[]>([]);
  const [arenaMode, setArenaMode] = useState<'solo' | 'squad' | null>(null);
  const [showHudEditor, setShowHudEditor] = useState(false);

  const socketRef = useRef<SquadSocketClient | null>(null);
  const playerIdRef = useRef<string | null>(null);
  playerIdRef.current = playerId;

  const updateProfile = useCallback(
    (next: typeof profile) => {
      setProfile(next);
      saveProfile(next);
      if (room?.status === 'lobby' && wsState === 'open' && socketRef.current) {
        const attachments = Object.values(next.selectedAttachments).filter((x): x is string =>
          Boolean(x)
        );
        socketRef.current.send({
          type: 'update_loadout',
          weapon_id: next.selectedWeaponId,
          attachments,
          skin_id: next.selectedSkinId,
          tag_card_id: next.selectedTagCardId,
          jersey_rgb: next.jerseyRgb,
        });
      }
    },
    [room?.status, wsState]
  );

  if (!socketRef.current) {
    socketRef.current = new SquadSocketClient(
      (msg) => {
        setLastMsg(msg);
        if (msg.type === 'welcome') {
          playerIdRef.current = msg.player_id;
          setPlayerId(msg.player_id);
          setRoom(msg.room);
          setPodium(null);
        } else if (msg.type === 'left_room') {
          setRoom(null);
          setPodium(null);
          setArenaMode(null);
        } else if (msg.type === 'room_state') {
          setRoom(msg.room);
        } else if (msg.type === 'match_started') {
          setRoom(msg.room);
          setPodium(null);
          setArenaMode('squad');
        } else if (msg.type === 'shot_fired') {
          setRoom((prev) =>
            prev
              ? {
                  ...prev,
                  players: prev.players.map((p) =>
                    p.id === msg.shooter_id ? { ...p, ammo: msg.ammo_remaining } : p
                  ),
                }
              : prev
          );
        } else if (msg.type === 'reload_started') {
          setRoom((prev) =>
            prev
              ? {
                  ...prev,
                  players: prev.players.map((p) =>
                    p.id === msg.player_id ? { ...p, reloading: true } : p
                  ),
                }
              : prev
          );
        } else if (msg.type === 'player_reloaded') {
          setRoom((prev) =>
            prev
              ? {
                  ...prev,
                  players: prev.players.map((p) =>
                    p.id === msg.player_id ? { ...p, reloading: false, ammo: msg.ammo } : p
                  ),
                }
              : prev
          );
        } else if (msg.type === 'player_hit') {
          setRoom((prev) =>
            prev
              ? {
                  ...prev,
                  players: prev.players.map((p) =>
                    p.id === msg.target_id
                      ? { ...p, health: msg.target_health, alive: msg.target_health > 0 }
                      : p
                  ),
                }
              : prev
          );
        } else if (msg.type === 'player_tagged') {
          setRoom((prev) =>
            prev
              ? {
                  ...prev,
                  players: prev.players.map((p) => {
                    if (p.id === msg.target_id) {
                      return { ...p, health: 0, alive: false, deaths: p.deaths + 1 };
                    }
                    if (p.id === msg.attacker_id) {
                      return { ...p, kills: p.kills + 1, score: p.score + 100 };
                    }
                    return p;
                  }),
                }
              : prev
          );
        } else if (msg.type === 'player_respawned') {
          setRoom((prev) =>
            prev
              ? {
                  ...prev,
                  players: prev.players.map((p) =>
                    p.id === msg.player_id
                      ? { ...p, alive: true, health: msg.health, ammo: msg.ammo, reloading: false }
                      : p
                  ),
                }
              : prev
          );
        } else if (msg.type === 'match_ended') {
          setRoom(msg.room);
          setPodium(msg.podium);
          setArenaMode(null);
          const me = msg.room.players.find((p) => p.id === playerIdRef.current);
          if (me && (me.kills > 0 || me.score > 0)) {
            const earnedCoins = Math.max(15, Math.round((me.score + me.kills * 40) / 8));
            const earnedXp = Math.max(25, Math.round(me.score / 5 + me.kills * 30));
            setProfile((prev) => {
              const next = {
                ...prev,
                xp: prev.xp + earnedXp,
                coins: prev.coins + earnedCoins,
              };
              saveProfile(next);
              return next;
            });
          }
        }
      },
      (state) => setWsState(state)
    );
  }

  const refreshServerState = useCallback(async () => {
    setServerOnline('checking');
    const health = await checkServerHealth(profile.serverBaseUrl);
    if (health?.status === 'ok') {
      setServerOnline('online');
      const [remoteSpec, rooms, lb] = await Promise.all([
        fetchRemoteSpec(profile.serverBaseUrl),
        fetchPublicRooms(profile.serverBaseUrl),
        fetchLeaderboard(profile.serverBaseUrl),
      ]);
      if (remoteSpec) setSpec(remoteSpec);
      setPublicRooms(rooms);
      setLeaderboard(lb);
    } else {
      setServerOnline('offline');
    }
  }, [profile.serverBaseUrl]);

  useEffect(() => {
    void refreshServerState();
  }, [refreshServerState]);

  useEffect(() => {
    soundEngine.prefetchAll();
    const unlock = () => soundEngine.unlock();
    window.addEventListener('pointerdown', unlock, { passive: true });
    return () => window.removeEventListener('pointerdown', unlock);
  }, []);

  const connectSocket = useCallback(() => {
    socketRef.current?.connect(profile.serverBaseUrl);
    void refreshServerState();
  }, [profile.serverBaseUrl, refreshServerState]);

  useEffect(() => {
    if (tab === 'play' && wsState === 'closed' && serverOnline === 'online') {
      socketRef.current?.connect(profile.serverBaseUrl);
    }
  }, [tab, wsState, serverOnline, profile.serverBaseUrl]);

  const tier = useMemo(() => xpToTier(profile.xp), [profile.xp]);

  const handleExitArena = async (summary?: {
    score: number;
    kills: number;
    waveReached: number;
  }) => {
    setArenaMode(null);
    if (summary && (summary.score > 0 || summary.kills > 0)) {
      const earnedCoins = Math.max(10, Math.round(summary.score / 15));
      const earnedXp = Math.max(20, Math.round(summary.score / 10));
      updateProfile({
        ...profile,
        xp: profile.xp + earnedXp,
        coins: profile.coins + earnedCoins,
      });
      await submitLeaderboardScore(profile.serverBaseUrl, {
        playerName: profile.playerName,
        mode: 'solo',
        score: summary.score,
        waveReached: summary.waveReached,
        kills: summary.kills,
        weaponId: profile.selectedWeaponId,
      });
      const lb = await fetchLeaderboard(profile.serverBaseUrl);
      setLeaderboard(lb);
    }
  };

  if (arenaMode) {
    return (
      <ArArena
        mode={arenaMode}
        spec={spec}
        profile={profile}
        room={room}
        playerId={playerId}
        socket={socketRef.current}
        lastServerMessage={lastMsg}
        onUpdateProfile={updateProfile}
        onExit={handleExitArena}
      />
    );
  }

  return (
    <div className="app-shell">
      <header className="topbar">
        <div className="brand">
          <Crosshair size={22} color="#38BDF8" />
          <div>
            <strong>OPEN FIGHT</strong>
            <small>Your phone is the blaster. Your room is the arena.</small>
          </div>
        </div>

        <div className="top-status">
          <span className="tier-chip">TIER {tier} • {profile.xp} XP</span>
          <span className="credits-chip">{profile.coins} COINS</span>
          <button className={`status-dot ${serverOnline}`} onClick={refreshServerState}>
            <Server size={13} />
            {serverOnline === 'online'
              ? 'SERVER ONLINE'
              : serverOnline === 'checking'
                ? 'WAKING...'
                : 'OFFLINE (SOLO OK)'}
          </button>
        </div>
      </header>

      <nav className="nav-tabs">
        <button className={tab === 'play' ? 'active' : ''} onClick={() => setTab('play')}>
          <Play size={15} /> Play
        </button>
        <button className={tab === 'gunsmith' ? 'active' : ''} onClick={() => setTab('gunsmith')}>
          <Wrench size={15} /> Gunsmith
        </button>
        <button className={tab === 'drops' ? 'active' : ''} onClick={() => setTab('drops')}>
          <Package size={15} /> Supply Drops
        </button>
        <button
          className={tab === 'leaderboard' ? 'active' : ''}
          onClick={() => {
            setTab('leaderboard');
            void refreshServerState();
          }}
        >
          <Trophy size={15} /> Leaderboard
        </button>
        <button className={tab === 'settings' ? 'active' : ''} onClick={() => setTab('settings')}>
          <Settings size={15} /> Settings
        </button>
      </nav>

      <main className="main-content">
        {tab === 'play' && (
          <div className="play-stack">
            <section className="hero-solo panel">
              <div>
                <span className="badge">SINGLE-PLAYER AR</span>
                <h1>Solo vs. Drone & Boss Waves</h1>
                <p className="muted">
                  Battle 5 AI drone archetypes and 11 boss waves (Warden through Overlord) in your room—works 100% offline or online.
                </p>
              </div>
              <button
                className="btn-primary btn-lg"
                onClick={() => {
                  const el = document.documentElement;
                  el.requestFullscreen?.().catch(() => {});
                  const orient = screen.orientation as unknown as { lock?: (m: string) => Promise<void> };
                  orient?.lock?.('landscape').catch(() => {});
                  setArenaMode('solo');
                }}
              >
                <Play size={18} /> Launch Solo AR
              </button>
            </section>

            <SquadLobbyView
              profile={profile}
              wsState={wsState}
              room={room}
              playerId={playerId}
              podium={podium}
              publicRooms={publicRooms}
              socket={socketRef.current}
              onRefreshRooms={refreshServerState}
              onConnectWs={connectSocket}
              onLeaveRoom={() => {
                socketRef.current?.send({ type: 'leave_room' });
                setRoom(null);
                setPodium(null);
                setArenaMode(null);
                void refreshServerState();
              }}
              onClearPodium={() => {
                setPodium(null);
                setRoom(null);
              }}
            />
          </div>
        )}

        {tab === 'gunsmith' && (
          <GunsmithView spec={spec} profile={profile} onUpdateProfile={updateProfile} />
        )}

        {tab === 'drops' && (
          <SupplyDropsView spec={spec} profile={profile} onUpdateProfile={updateProfile} />
        )}

        {tab === 'leaderboard' && (
          <div className="panel">
            <div className="panel-head">
              <h2><Trophy size={18} /> Global Leaderboard</h2>
              <button className="chip" onClick={refreshServerState}>Refresh</button>
            </div>
            {leaderboard.length === 0 ? (
              <p className="muted">No scores recorded yet. Play Solo or Squad matches to set the first record!</p>
            ) : (
              <div className="lb-table">
                {leaderboard.map((entry, idx) => (
                  <div key={`${entry.playerName}_${idx}`} className="lb-row">
                    <div className="lb-left">
                      <span className="lb-rank">#{idx + 1}</span>
                      <strong>{entry.playerName}</strong>
                      <span className="badge">{entry.mode.toUpperCase()}</span>
                    </div>
                    <div className="lb-right">
                      <span>{entry.kills} Kills</span>
                      {entry.waveReached > 0 && <span>Wave {entry.waveReached}</span>}
                      <strong className="score-txt">{entry.score} PTS</strong>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        )}

        {tab === 'settings' && (
          <div className="settings-grid">
            <div className="panel">
              <h2><Users size={18} /> Operator Profile & Server</h2>
              <div className="form-group">
                <label>Callsign</label>
                <input
                  type="text"
                  maxLength={24}
                  value={profile.playerName}
                  onChange={(e) => updateProfile({ ...profile, playerName: e.target.value })}
                />
              </div>

              <div className="form-group">
                <label>Multiplayer Server URL (Render / Localhost)</label>
                <input
                  type="url"
                  value={profile.serverBaseUrl}
                  onChange={(e) => updateProfile({ ...profile, serverBaseUrl: e.target.value })}
                />
              </div>

              <div className="form-group">
                <label>Your Shirt / Jersey Color (for AR PvP Tag Verification)</label>
                <div className="jersey-presets">
                  {[
                    { name: 'Cyan', rgb: { r: 56, g: 189, b: 248 } },
                    { name: 'Gold', rgb: { r: 250, g: 204, b: 21 } },
                    { name: 'Crimson', rgb: { r: 239, g: 68, b: 68 } },
                    { name: 'Emerald', rgb: { r: 52, g: 211, b: 153 } },
                    { name: 'Black', rgb: { r: 24, g: 24, b: 27 } },
                    { name: 'White', rgb: { r: 241, g: 245, b: 249 } },
                  ].map((preset) => (
                    <button
                      key={preset.name}
                      className="chip"
                      onClick={() => updateProfile({ ...profile, jerseyRgb: preset.rgb })}
                    >
                      <span
                        className="swatch"
                        style={{
                          background: `rgb(${preset.rgb.r}, ${preset.rgb.g}, ${preset.rgb.b})`,
                        }}
                      />
                      {preset.name}
                    </button>
                  ))}
                </div>
              </div>
            </div>

            <div className="panel">
              <h2><ShieldCheck size={18} /> AR Safety & Accessibility</h2>
              <label className="toggle-line">
                <input
                  type="checkbox"
                  checked={profile.hideFlashes}
                  onChange={(e) => updateProfile({ ...profile, hideFlashes: e.target.checked })}
                />
                <span>Hide Flashbang & Damage Flashes</span>
              </label>
              <label className="toggle-line">
                <input
                  type="checkbox"
                  checked={profile.hapticsEnabled}
                  onChange={(e) =>
                    updateProfile({ ...profile, hapticsEnabled: e.target.checked })
                  }
                />
                <span>Vibration Haptics on Fire</span>
              </label>
              <div className="safety-box">
                <p><strong>Speed Lock:</strong> {spec.rules.safety.speedLockMetersPerSec} m/s movement lock</p>
                <p><strong>Low-Light Guard:</strong> Luma threshold {spec.rules.safety.lowLightLumaThreshold}</p>
                <p><strong>Privacy:</strong> No camera video leaves your device — only RGB color samples & confidence scores are transmitted.</p>
              </div>
            </div>

            <div className="panel" style={{ gridColumn: '1 / -1' }}>
              <div className="panel-head">
                <div>
                  <h2><SlidersHorizontal size={18} /> Custom AR HUD Buttons</h2>
                  <p className="muted">
                    Drag & resize FIRE, RELOAD, AIM, TECH, and Health/Ammo anywhere on screen to match your grip.
                  </p>
                </div>
                <div className="row-actions">
                  {profile.hudCustomized && (
                    <span className="tier-pill">CUSTOM LAYOUT ACTIVE</span>
                  )}
                  <button
                    className="btn-primary"
                    onClick={() => setShowHudEditor((v) => !v)}
                  >
                    <SlidersHorizontal size={15} /> {showHudEditor ? 'Close Editor' : 'Customize HUD Buttons'}
                  </button>
                </div>
              </div>

              {showHudEditor && (
                <HudLayoutEditor
                  initialLayout={profile.hudLayout || cloneDefaultHudLayout()}
                  onSave={(hudLayout, hudCustomized) => {
                    updateProfile({ ...profile, hudLayout, hudCustomized });
                    setShowHudEditor(false);
                  }}
                  onClose={() => setShowHudEditor(false)}
                />
              )}
            </div>
          </div>
        )}
      </main>
    </div>
  );
};
