import React, { useState } from 'react';
import { Crown, Play, RefreshCw, Shield, Trophy, Users, Wifi } from 'lucide-react';
import type {
  MatchMode,
  PlayerProfile,
  PodiumEntry,
  PublicRoomSummary,
  RoomSnapshot,
} from '../types/game';
import { SquadSocketClient } from '../services/network';

interface SquadLobbyViewProps {
  profile: PlayerProfile;
  wsState: 'connecting' | 'open' | 'closed';
  room: RoomSnapshot | null;
  playerId: string | null;
  podium: PodiumEntry[] | null;
  publicRooms: PublicRoomSummary[];
  socket: SquadSocketClient;
  onRefreshRooms: () => void;
  onConnectWs: () => void;
  onLeaveRoom: () => void;
  onClearPodium: () => void;
}

export const SquadLobbyView: React.FC<SquadLobbyViewProps> = ({
  profile,
  wsState,
  room,
  playerId,
  podium,
  publicRooms,
  socket,
  onRefreshRooms,
  onConnectWs,
  onLeaveRoom,
  onClearPodium,
}) => {
  const [joinCode, setJoinCode] = useState('');
  const [hostMode, setHostMode] = useState<MatchMode>('ffa');
  const [evenFooting, setEvenFooting] = useState(true);

  const attachmentIds = Object.values(profile.selectedAttachments).filter((x): x is string =>
    Boolean(x)
  );

  const handleCreate = () => {
    socket.send({
      type: 'create_room',
      player_name: profile.playerName,
      mode: hostMode,
      even_footing: evenFooting,
      weapon_id: profile.selectedWeaponId,
      attachments: attachmentIds,
      skin_id: profile.selectedSkinId,
      tag_card_id: profile.selectedTagCardId,
      jersey_rgb: profile.jerseyRgb,
    });
  };

  const handleJoin = (code: string) => {
    if (!code.trim()) return;
    socket.send({
      type: 'join_room',
      code: code.trim().toUpperCase(),
      player_name: profile.playerName,
      weapon_id: profile.selectedWeaponId,
      attachments: attachmentIds,
      skin_id: profile.selectedSkinId,
      tag_card_id: profile.selectedTagCardId,
      jersey_rgb: profile.jerseyRgb,
    });
  };

  const me = room?.players.find((p) => p.id === playerId);

  if (podium && room) {
    return (
      <div className="panel podium-panel">
        <div className="podium-head">
          <Trophy size={32} color="#FACC15" />
          <h2>MATCH COMPLETE — VICTORY PODIUM</h2>
          <p className="muted">Squad {room.code} • {room.mode.toUpperCase()}</p>
        </div>
        <div className="podium-cards">
          {podium.map((entry) => (
            <div key={entry.playerId} className={`podium-card rank-${entry.rank}`}>
              <span className="rank-num">#{entry.rank}</span>
              <strong>{entry.name}</strong>
              <span className="muted">{entry.score} PTS • {entry.kills}K / {entry.deaths}D</span>
            </div>
          ))}
        </div>
        <div className="row-actions">
          <button className="btn-primary" onClick={onClearPodium}>
            Return to Squad Lobby
          </button>
        </div>
      </div>
    );
  }

  if (room) {
    return (
      <div className="panel lobby-room-panel">
        <div className="panel-head">
          <div>
            <span className="badge">SQUAD CODE</span>
            <h2 className="room-code-big">{room.code}</h2>
            <p className="muted">
              {room.mode === 'ffa' ? 'Free-For-All (Up to 4)' : 'Teams 3v3 (Up to 6)'} •{' '}
              {room.evenFooting ? 'Even Footing ON' : 'Custom Gunsmith ON'}
            </p>
          </div>
          <div className="row-actions">
            {me?.isHost && (
              <button
                className="btn-primary"
                onClick={() => {
                  document.documentElement.requestFullscreen?.().catch(() => {});
                  const orient = screen.orientation as unknown as { lock?: (m: string) => Promise<void> };
                  orient?.lock?.('landscape').catch(() => {});
                  socket.send({ type: 'start_match' });
                }}
              >
                <Play size={16} /> Start Match
              </button>
            )}
            <button
              className="btn-secondary"
              onClick={onLeaveRoom}
            >
              Leave Squad
            </button>
          </div>
        </div>

        <div className="player-roster">
          {room.players.map((p) => (
            <div key={p.id} className="roster-row">
              <div className="roster-left">
                <span
                  className="swatch"
                  style={{
                    background: `rgb(${p.jerseyRgb.r}, ${p.jerseyRgb.g}, ${p.jerseyRgb.b})`,
                  }}
                />
                <strong>{p.name}</strong>
                {p.isHost && <Crown size={14} color="#FACC15" />}
                {p.team !== 'none' && (
                  <span className={`team-pill team-${p.team}`}>{p.team.toUpperCase()}</span>
                )}
              </div>
              <span className="muted">{p.weaponId}</span>
            </div>
          ))}
        </div>

        {!me?.isHost && (
          <p className="hint-text">Waiting for squad host to start the match...</p>
        )}
      </div>
    );
  }

  return (
    <div className="squad-grid">
      <div className="panel">
        <div className="panel-head">
          <h2><Users size={18} /> Host Squad Match</h2>
          <span className={`ws-pill ws-${wsState}`}>
            <Wifi size={13} /> {wsState.toUpperCase()}
          </span>
        </div>

        {wsState !== 'open' && (
          <div className="wake-box">
            <p className="muted">
              Not connected to multiplayer server ({profile.serverBaseUrl}). Check Settings or start your local/Cloudflare Workers server.
            </p>
            <button className="btn-secondary" onClick={onConnectWs}>
              Connect / Wake Server
            </button>
          </div>
        )}

        <div className="form-group">
          <label>Match Mode</label>
          <div className="cat-tabs">
            <button
              className={`chip ${hostMode === 'ffa' ? 'chip-active' : ''}`}
              onClick={() => setHostMode('ffa')}
            >
              Free-For-All (4P)
            </button>
            <button
              className={`chip ${hostMode === 'teams' ? 'chip-active' : ''}`}
              onClick={() => setHostMode('teams')}
            >
              Teams 3v3 (6P)
            </button>
          </div>
        </div>

        <div className="form-group">
          <label className="toggle-line">
            <input
              type="checkbox"
              checked={evenFooting}
              onChange={(e) => setEvenFooting(e.target.checked)}
            />
            <span>
              <Shield size={14} /> <strong>Even Footing</strong> (Equal base weapon stats for fair play)
            </span>
          </label>
        </div>

        <button
          className="btn-primary full-w"
          disabled={wsState !== 'open'}
          onClick={handleCreate}
        >
          Create 4-Letter Squad Room
        </button>
      </div>

      <div className="panel">
        <div className="panel-head">
          <h2>Join Squad</h2>
          <button className="chip" onClick={onRefreshRooms}>
            <RefreshCw size={13} /> Refresh
          </button>
        </div>

        <div className="join-row">
          <input
            type="text"
            maxLength={4}
            placeholder="4-letter code (e.g. K7QX)"
            value={joinCode}
            onChange={(e) => setJoinCode(e.target.value.toUpperCase())}
          />
          <button
            className="btn-primary"
            disabled={wsState !== 'open' || joinCode.trim().length < 4}
            onClick={() => handleJoin(joinCode)}
          >
            Join
          </button>
        </div>

        <div className="public-rooms">
          <h3>Active Lobbies</h3>
          {publicRooms.length === 0 ? (
            <p className="muted">No active public rooms right now. Host one or enter a code!</p>
          ) : (
            publicRooms.map((r) => (
              <button
                key={r.code}
                className="room-item"
                disabled={wsState !== 'open' || r.status !== 'lobby'}
                onClick={() => handleJoin(r.code)}
              >
                <strong>{r.code}</strong>
                <span>{r.mode.toUpperCase()} • {r.playerCount}/{r.maxPlayers}</span>
                <span className="tier-pill">{r.status.toUpperCase()}</span>
              </button>
            ))
          )}
        </div>
      </div>
    </div>
  );
};
