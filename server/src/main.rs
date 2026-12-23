mod leaderboard;
mod protocol;
mod rooms;
mod spec;

use axum::{
    extract::{
        ws::{Message, WebSocket, WebSocketUpgrade},
        State,
    },
    http::{header, HeaderValue, StatusCode},
    response::IntoResponse,
    routing::get,
    Json, Router,
};
use leaderboard::{LeaderboardStore, SubmitScoreRequest};
use protocol::{ClientMessage, RoomStatus, ServerMessage};
use rooms::{now_unix_ms, PlayerState, Room, RoomRegistry};
use serde_json::json;
use spec::{compute_effective_stats, get_spec, raw_spec_json};
use std::collections::HashMap;
use std::net::SocketAddr;
use std::sync::Arc;
use std::time::{Duration, Instant};
use tokio::sync::{mpsc, Mutex};
use tower_http::cors::CorsLayer;
use tracing::info;

#[derive(Clone)]
struct AppState {
    rooms: RoomRegistry,
    leaderboard: LeaderboardStore,
}

#[tokio::main]
async fn main() {
    tracing_subscriber::fmt()
        .with_env_filter(
            tracing_subscriber::EnvFilter::try_from_default_env()
                .unwrap_or_else(|_| "open_light_wars_server=info".into()),
        )
        .init();

    let state = AppState {
        rooms: RoomRegistry::new(),
        leaderboard: LeaderboardStore::from_env_or_seeded(),
    };

    let tick_rooms = state.rooms.clone();
    tokio::spawn(async move {
        let mut interval = tokio::time::interval(Duration::from_millis(250));
        loop {
            interval.tick().await;
            tick_rooms.tick_all_rooms().await;
        }
    });

    let app = Router::new()
        .route("/api/health", get(health_handler))
        .route("/api/spec", get(spec_handler))
        .route("/api/rooms", get(rooms_handler))
        .route("/api/leaderboard", get(get_leaderboard).post(post_leaderboard))
        .route("/ws", get(ws_handler))
        .layer(CorsLayer::permissive())
        .with_state(state);

    let bind_str = std::env::var("PORT")
        .map(|p| format!("0.0.0.0:{p}"))
        .or_else(|_| std::env::var("BIND_ADDR"))
        .unwrap_or_else(|_| "0.0.0.0:8080".into());
    let addr: SocketAddr = bind_str.parse().expect("valid PORT or BIND_ADDR");

    info!("Open Fight server listening on http://{addr}");
    let listener = tokio::net::TcpListener::bind(addr).await.unwrap();
    axum::serve(listener, app).await.unwrap();
}

async fn health_handler() -> impl IntoResponse {
    let spec = get_spec();
    Json(json!({
        "status": "ok",
        "specVersion": spec.version,
        "weapons": spec.weapons.len(),
        "serverTimeMs": now_unix_ms()
    }))
}

async fn spec_handler() -> impl IntoResponse {
    (
        StatusCode::OK,
        [(
            header::CONTENT_TYPE,
            HeaderValue::from_static("application/json"),
        )],
        raw_spec_json(),
    )
}

async fn rooms_handler(State(state): State<AppState>) -> impl IntoResponse {
    Json(state.rooms.list_public_rooms().await)
}

async fn get_leaderboard(State(state): State<AppState>) -> impl IntoResponse {
    Json(state.leaderboard.top(25).await)
}

async fn post_leaderboard(
    State(state): State<AppState>,
    Json(req): Json<SubmitScoreRequest>,
) -> impl IntoResponse {
    if req.player_name.trim().is_empty() {
        return (
            StatusCode::BAD_REQUEST,
            Json(json!({ "error": "playerName required" })),
        )
            .into_response();
    }
    let entry = state.leaderboard.submit(req).await;
    (StatusCode::CREATED, Json(entry)).into_response()
}

async fn ws_handler(ws: WebSocketUpgrade, State(state): State<AppState>) -> impl IntoResponse {
    ws.on_upgrade(move |socket| handle_socket(socket, state))
}

async fn handle_socket(mut socket: WebSocket, state: AppState) {
    let (tx, mut rx) = mpsc::unbounded_channel::<ServerMessage>();
    let player_id = format!("p_{:x}", rand::random::<u64>());
    let mut current_room: Option<(String, Arc<Mutex<Room>>)> = None;

    loop {
        tokio::select! {
            Some(outbound) = rx.recv() => {
                if let Ok(text) = serde_json::to_string(&outbound) {
                    if socket.send(Message::Text(text.into())).await.is_err() {
                        break;
                    }
                }
            }
            incoming = socket.recv() => {
                let Some(Ok(msg)) = incoming else { break };
                match msg {
                    Message::Text(text) => {
                        match serde_json::from_str::<ClientMessage>(&text) {
                            Ok(cmd) => {
                                process_client_message(
                                    &state,
                                    &player_id,
                                    &tx,
                                    &mut current_room,
                                    cmd,
                                ).await;
                            }
                            Err(e) => {
                                let _ = tx.send(ServerMessage::Error {
                                    code: "bad_payload".into(),
                                    message: format!("Invalid message: {e}"),
                                });
                            }
                        }
                    }
                    Message::Close(_) => break,
                    _ => {}
                }
            }
        }
    }

    if let Some((code, room_arc)) = current_room.take() {
        leave_room(&state.rooms, &code, &room_arc, &player_id).await;
    }
}

async fn leave_room(
    registry: &RoomRegistry,
    code: &str,
    room_arc: &Arc<Mutex<Room>>,
    player_id: &str,
) {
    let empty = {
        let mut room = room_arc.lock().await;
        room.players.retain(|p| p.id != player_id);
        if !room.players.is_empty() && !room.players.iter().any(|p| p.is_host) {
            room.players[0].is_host = true;
        }
        let snap = room.snapshot();
        room.broadcast(&ServerMessage::RoomState { room: snap });
        room.players.is_empty()
    };
    registry.remove_if_empty(code, empty);
}

async fn process_client_message(
    state: &AppState,
    player_id: &str,
    tx: &mpsc::UnboundedSender<ServerMessage>,
    current_room: &mut Option<(String, Arc<Mutex<Room>>)>,
    cmd: ClientMessage,
) {
    match cmd {
        ClientMessage::Ping { client_time_ms } => {
            let _ = tx.send(ServerMessage::Pong {
                client_time_ms,
                server_time_ms: now_unix_ms(),
            });
        }
        ClientMessage::CreateRoom {
            player_name,
            mode,
            even_footing,
            weapon_id,
            attachments,
            skin_id,
            tag_card_id,
            jersey_rgb,
        } => {
            if let Some((old_code, old_arc)) = current_room.take() {
                leave_room(&state.rooms, &old_code, &old_arc, player_id).await;
            }
            match state
                .rooms
                .create_room(
                    player_id.to_string(),
                    player_name,
                    mode,
                    even_footing,
                    weapon_id,
                    attachments,
                    skin_id,
                    tag_card_id,
                    jersey_rgb,
                    Some(tx.clone()),
                )
                .await
            {
                Ok((arc, snap)) => {
                    let code = snap.code.clone();
                    *current_room = Some((code, arc));
                    let _ = tx.send(ServerMessage::Welcome {
                        player_id: player_id.to_string(),
                        room: snap,
                    });
                }
                Err(msg) => {
                    let _ = tx.send(ServerMessage::Error {
                        code: "create_failed".into(),
                        message: msg,
                    });
                }
            }
        }
        ClientMessage::JoinRoom {
            code,
            player_name,
            team,
            weapon_id,
            attachments,
            skin_id,
            tag_card_id,
            jersey_rgb,
        } => {
            if let Some((old_code, old_arc)) = current_room.take() {
                leave_room(&state.rooms, &old_code, &old_arc, player_id).await;
            }
            let Some(room_arc) = state.rooms.get_room(&code) else {
                let _ = tx.send(ServerMessage::Error {
                    code: "room_not_found".into(),
                    message: format!("No squad found with code {code}"),
                });
                return;
            };

            let join_result = {
                let mut room = room_arc.lock().await;
                if room.status != RoomStatus::Lobby {
                    Err((
                        "match_in_progress".into(),
                        "Cannot join a match already in progress".into(),
                    ))
                } else if room.players.len() >= room.max_players() {
                    Err(("room_full".into(), "Squad room is full".into()))
                } else {
                    match compute_effective_stats(&weapon_id, &attachments, room.even_footing) {
                        None => Err(("invalid_weapon".into(), format!("Unknown weapon {weapon_id}"))),
                        Some(stats) => {
                            let assigned_team = room.assign_team(team);
                            let base_hp = get_spec().rules.base_health;
                            room.players.push(PlayerState {
                                id: player_id.to_string(),
                                name: player_name,
                                team: assigned_team,
                                health: base_hp,
                                max_health: base_hp,
                                ammo: stats.mag_size,
                                stats,
                                attachments,
                                kills: 0,
                                deaths: 0,
                                assists: 0,
                                score: 0,
                                alive: true,
                                skin_id,
                                tag_card_id,
                                jersey_rgb,
                                is_host: false,
                                last_shot_at: None,
                                reloading_until: None,
                                last_gadget_at: HashMap::new(),
                                recent_damagers: HashMap::new(),
                                dead_since: None,
                                tx: Some(tx.clone()),
                            });
                            let snap = room.snapshot();
                            room.broadcast(&ServerMessage::RoomState { room: snap.clone() });
                            Ok(snap)
                        }
                    }
                }
            };

            match join_result {
                Ok(snap) => {
                    *current_room = Some((snap.code.clone(), room_arc));
                    let _ = tx.send(ServerMessage::Welcome {
                        player_id: player_id.to_string(),
                        room: snap,
                    });
                }
                Err((code, message)) => {
                    let _ = tx.send(ServerMessage::Error { code, message });
                }
            }
        }
        ClientMessage::UpdateLoadout {
            weapon_id,
            attachments,
            skin_id,
            tag_card_id,
            jersey_rgb,
        } => {
            let Some((_, room_arc)) = current_room.as_ref() else {
                return;
            };
            let mut room = room_arc.lock().await;
            if room.status != RoomStatus::Lobby {
                let _ = tx.send(ServerMessage::Error {
                    code: "match_in_progress".into(),
                    message: "Cannot change loadout during an active match".into(),
                });
                return;
            }
            let even = room.even_footing;
            if let Some(stats) = compute_effective_stats(&weapon_id, &attachments, even) {
                if let Some(p) = room.players.iter_mut().find(|p| p.id == player_id) {
                    p.ammo = stats.mag_size;
                    p.reloading_until = None;
                    p.stats = stats;
                    p.attachments = attachments;
                    p.skin_id = skin_id;
                    p.tag_card_id = tag_card_id;
                    p.jersey_rgb = jersey_rgb;
                }
                let snap = room.snapshot();
                room.broadcast(&ServerMessage::RoomState { room: snap });
            }
        }
        ClientMessage::StartMatch => {
            let Some((_, room_arc)) = current_room.as_ref() else {
                return;
            };
            let mut room = room_arc.lock().await;
            let is_host = room
                .players
                .iter()
                .find(|p| p.id == player_id)
                .map(|p| p.is_host)
                .unwrap_or(false);
            if !is_host {
                let _ = tx.send(ServerMessage::Error {
                    code: "not_host".into(),
                    message: "Only squad host can start match".into(),
                });
                return;
            }
            if room.status == RoomStatus::Active {
                let _ = tx.send(ServerMessage::Error {
                    code: "match_already_active".into(),
                    message: "Match is already in progress".into(),
                });
                return;
            }
            let base_hp = get_spec().rules.base_health;
            for p in &mut room.players {
                p.health = base_hp;
                p.max_health = base_hp;
                p.ammo = p.stats.mag_size;
                p.kills = 0;
                p.deaths = 0;
                p.assists = 0;
                p.score = 0;
                p.alive = true;
                p.last_shot_at = None;
                p.reloading_until = None;
                p.last_gadget_at.clear();
                p.recent_damagers.clear();
                p.dead_since = None;
            }
            room.status = RoomStatus::Active;
            room.started_at = Some(Instant::now());
            let snap = room.snapshot();
            room.broadcast(&ServerMessage::MatchStarted { room: snap });
        }
        ClientMessage::Fire {
            seq,
            target_player_id,
            detected_pose_confidence,
            target_clothing_rgb,
            distance_meters,
            pellets_hit,
        } => {
            let Some((_, room_arc)) = current_room.as_ref() else {
                return;
            };
            let mut room = room_arc.lock().await;
            if let Err((code, message)) = room.handle_fire(
                player_id,
                seq,
                target_player_id.as_deref(),
                detected_pose_confidence,
                target_clothing_rgb,
                distance_meters,
                pellets_hit,
            ) {
                let _ = tx.send(ServerMessage::Error { code, message });
            }
        }
        ClientMessage::ThrowGadget {
            gadget_id,
            target_player_ids,
        } => {
            let Some((_, room_arc)) = current_room.as_ref() else {
                return;
            };
            let mut room = room_arc.lock().await;
            if let Err((code, message)) =
                room.handle_gadget(player_id, &gadget_id, &target_player_ids)
            {
                let _ = tx.send(ServerMessage::Error { code, message });
            }
        }
        ClientMessage::Reload => {
            let Some((_, room_arc)) = current_room.as_ref() else {
                return;
            };
            let mut room = room_arc.lock().await;
            if let Err((code, message)) = room.handle_reload(player_id) {
                let _ = tx.send(ServerMessage::Error { code, message });
            }
        }
        ClientMessage::Respawn => {
            let Some((_, room_arc)) = current_room.as_ref() else {
                return;
            };
            let mut room = room_arc.lock().await;
            let respawn_ms = get_spec().rules.respawn_delay_ms as u128;
            let mut respawned = None;
            if let Some(p) = room.players.iter_mut().find(|p| p.id == player_id) {
                if !p.alive
                    && p.dead_since
                        .map(|d| d.elapsed().as_millis() >= respawn_ms)
                        .unwrap_or(true)
                {
                    p.alive = true;
                    p.health = p.max_health;
                    p.ammo = p.stats.mag_size;
                    p.dead_since = None;
                    respawned = Some((p.id.clone(), p.health, p.ammo));
                }
            }
            if let Some((pid, health, ammo)) = respawned {
                room.broadcast(&ServerMessage::PlayerRespawned {
                    player_id: pid,
                    health,
                    ammo,
                });
            }
        }
        ClientMessage::LeaveRoom => {
            if let Some((code, room_arc)) = current_room.take() {
                leave_room(&state.rooms, &code, &room_arc, player_id).await;
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::protocol::{MatchMode, RgbColor, Team};

    #[test]
    fn spec_has_23_weapons_and_even_footing_ignores_attachments() {
        let spec = get_spec();
        assert_eq!(spec.weapons.len(), 23);
        assert_eq!(spec.rules.base_health, 500);

        let modded = compute_effective_stats(
            "rifle_caracal",
            &[
                "barrel_heavy".into(),
                "mag_ext".into(),
                "perk_overclock".into(),
            ],
            false,
        )
        .unwrap();
        let even = compute_effective_stats(
            "rifle_caracal",
            &[
                "barrel_heavy".into(),
                "mag_ext".into(),
                "perk_overclock".into(),
            ],
            true,
        )
        .unwrap();

        assert!(modded.damage > even.damage);
        assert!(modded.mag_size > even.mag_size);
        assert_eq!(even.damage, 68);
        assert_eq!(even.mag_size, 30);
    }

    #[test]
    fn clothing_similarity_rejects_mismatched_jersey() {
        let red = RgbColor { r: 220, g: 30, b: 30 };
        let near_red = RgbColor { r: 205, g: 45, b: 40 };
        let blue = RgbColor { r: 20, g: 50, b: 230 };

        assert!(red.similarity(&near_red) > 0.90);
        assert!(red.similarity(&blue) < 0.45);
    }

    #[tokio::test]
    async fn squad_combat_tags_player_and_generates_podium() {
        let registry = RoomRegistry::new();
        let (tx1, mut rx1) = mpsc::unbounded_channel();
        let (tx2, _rx2) = mpsc::unbounded_channel();

        let (arc, snap) = registry
            .create_room(
                "p1".into(),
                "Alpha".into(),
                MatchMode::Ffa,
                true,
                "rifle_sniper_longbow".into(),
                vec![],
                "skin_tactical".into(),
                "card_shaka".into(),
                RgbColor { r: 56, g: 189, b: 248 },
                Some(tx1),
            )
            .await
            .unwrap();
        assert_eq!(snap.code.len(), 4);

        {
            let mut room = arc.lock().await;
            let stats = compute_effective_stats("pistol_spark", &[], true).unwrap();
            room.players.push(PlayerState {
                id: "p2".into(),
                name: "Bravo".into(),
                team: Team::None,
                health: 500,
                max_health: 500,
                ammo: stats.mag_size,
                stats,
                attachments: vec![],
                kills: 0,
                deaths: 0,
                assists: 0,
                score: 0,
                alive: true,
                skin_id: "skin_gold".into(),
                tag_card_id: "card_neon".into(),
                jersey_rgb: RgbColor { r: 250, g: 204, b: 21 },
                is_host: false,
                last_shot_at: None,
                reloading_until: None,
                last_gadget_at: HashMap::new(),
                recent_damagers: HashMap::new(),
                dead_since: None,
                tx: Some(tx2),
            });
            room.status = RoomStatus::Active;
            room.started_at = Some(Instant::now());

            // Missing clothing RGB should be rejected (no damage)
            room.handle_fire("p1", 0, Some("p2"), 0.92, None, 8.0, None)
                .unwrap();
            assert_eq!(room.players[1].health, 500);

            // First sniper shot: 310 dmg -> 190 HP
            room.players[0].last_shot_at = None;
            room.handle_fire(
                "p1",
                1,
                Some("p2"),
                0.92,
                Some(RgbColor { r: 245, g: 200, b: 25 }),
                8.0,
                None,
            )
            .unwrap();
            assert_eq!(room.players[1].health, 190);
            assert!(room.players[1].alive);

            // Second sniper shot after waiting cooldown (simulate elapsed)
            room.players[0].last_shot_at = None;
            room.handle_fire(
                "p1",
                2,
                Some("p2"),
                0.95,
                Some(RgbColor { r: 250, g: 204, b: 21 }),
                8.0,
                None,
            )
            .unwrap();
            assert_eq!(room.players[1].health, 0);
            assert!(!room.players[1].alive);
            assert_eq!(room.players[0].kills, 1);

            let podium = room.podium();
            assert_eq!(podium[0].player_id, "p1");
            assert_eq!(podium[0].rank, 1);
        }

        // Verify PlayerTagged event was emitted
        let mut saw_tagged = false;
        while let Ok(msg) = rx1.try_recv() {
            if matches!(msg, ServerMessage::PlayerTagged { .. }) {
                saw_tagged = true;
            }
        }
        assert!(saw_tagged);
    }

    #[tokio::test]
    async fn reload_timer_and_cooldown_device_work() {
        let registry = RoomRegistry::new();
        let (tx1, _rx1) = mpsc::unbounded_channel();
        let (arc, _) = registry
            .create_room(
                "p1".into(),
                "Alpha".into(),
                MatchMode::Ffa,
                true,
                "heavy_havoc".into(), // magSize: 2
                vec![],
                "skin_tactical".into(),
                "card_shaka".into(),
                RgbColor { r: 56, g: 189, b: 248 },
                Some(tx1),
            )
            .await
            .unwrap();

        let mut room = arc.lock().await;
        room.status = RoomStatus::Active;
        room.started_at = Some(Instant::now());

        // Fire 2 shots to empty mag -> enters reload state
        room.handle_fire("p1", 1, None, 0.0, None, 0.0, None).unwrap();
        room.players[0].last_shot_at = None;
        room.handle_fire("p1", 2, None, 0.0, None, 0.0, None).unwrap();
        assert_eq!(room.players[0].ammo, 0);
        assert!(room.players[0].reloading_until.is_some());

        // Firing while reloading fails
        room.players[0].last_shot_at = None;
        let err = room.handle_fire("p1", 3, None, 0.0, None, 0.0, None).unwrap_err();
        assert_eq!(err.0, "reloading");

        // Cooldown Device clears reload & refills mag immediately
        room.handle_gadget("p1", "cooldown_device", &[]).unwrap();
        assert_eq!(room.players[0].ammo, 2);
        assert!(room.players[0].reloading_until.is_none());
    }

    #[tokio::test]
    async fn shotgun_burst_scales_by_pellets_hit() {
        let registry = RoomRegistry::new();
        let (arc, _) = registry
            .create_room(
                "p1".into(),
                "Alpha".into(),
                MatchMode::Ffa,
                true,
                "shotgun_breacher".into(), // damage: 36, burst: 8
                vec![],
                "skin_tactical".into(),
                "card_shaka".into(),
                RgbColor { r: 56, g: 189, b: 248 },
                None,
            )
            .await
            .unwrap();

        let mut room = arc.lock().await;
        let stats = compute_effective_stats("pistol_spark", &[], true).unwrap();
        room.players.push(PlayerState {
            id: "p2".into(),
            name: "Bravo".into(),
            team: Team::None,
            health: 500,
            max_health: 500,
            ammo: stats.mag_size,
            stats,
            attachments: vec![],
            kills: 0,
            deaths: 0,
            assists: 0,
            score: 0,
            alive: true,
            skin_id: "skin_tactical".into(),
            tag_card_id: "card_neon".into(),
            jersey_rgb: RgbColor { r: 250, g: 204, b: 21 },
            is_host: false,
            last_shot_at: None,
            reloading_until: None,
            last_gadget_at: HashMap::new(),
            recent_damagers: HashMap::new(),
            dead_since: None,
            tx: None,
        });
        room.status = RoomStatus::Active;
        room.started_at = Some(Instant::now());

        // 5 pellets hit at close range: 36 * 5 = 180 dmg -> 320 HP
        room.handle_fire(
            "p1",
            1,
            Some("p2"),
            0.9,
            Some(RgbColor { r: 250, g: 204, b: 21 }),
            4.0,
            Some(5),
        )
        .unwrap();
        assert_eq!(room.players[1].health, 320);
    }

    #[tokio::test]
    async fn leaderboard_sorts_highest_score_first() {
        let store = LeaderboardStore::seeded();
        store
            .submit(SubmitScoreRequest {
                player_name: "Ace".into(),
                mode: "solo".into(),
                score: 12000,
                wave_reached: 21,
                kills: 95,
                weapon_id: "heavy_mammoth".into(),
            })
            .await;

        let top = store.top(5).await;
        assert_eq!(top[0].player_name, "Ace");
        assert_eq!(top[0].score, 12000);
    }
}
