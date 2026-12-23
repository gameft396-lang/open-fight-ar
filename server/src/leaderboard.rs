use crate::rooms::now_unix_ms;
use serde::{Deserialize, Serialize};
use std::path::PathBuf;
use std::sync::Arc;
use tokio::sync::RwLock;

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct LeaderboardEntry {
    pub player_name: String,
    pub mode: String,
    pub score: i32,
    pub wave_reached: u32,
    pub kills: u32,
    pub weapon_id: String,
    pub recorded_at_ms: u64,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SubmitScoreRequest {
    pub player_name: String,
    pub mode: String,
    pub score: i32,
    pub wave_reached: u32,
    pub kills: u32,
    pub weapon_id: String,
}

#[derive(Clone)]
pub struct LeaderboardStore {
    entries: Arc<RwLock<Vec<LeaderboardEntry>>>,
    persist_path: Option<PathBuf>,
}

impl LeaderboardStore {
    pub fn from_env_or_seeded() -> Self {
        let persist_path = std::env::var("LEADERBOARD_FILE").ok().map(PathBuf::from);
        if let Some(ref path) = persist_path {
            if let Ok(raw) = std::fs::read_to_string(path) {
                if let Ok(parsed) = serde_json::from_str::<Vec<LeaderboardEntry>>(&raw) {
                    return Self {
                        entries: Arc::new(RwLock::new(parsed)),
                        persist_path,
                    };
                }
            }
        }
        let mut store = Self::seeded();
        store.persist_path = persist_path;
        store
    }

    pub fn seeded() -> Self {
        Self {
            entries: Arc::new(RwLock::new(Vec::new())),
            persist_path: None,
        }
    }

    pub async fn top(&self, limit: usize) -> Vec<LeaderboardEntry> {
        let guard = self.entries.read().await;
        guard.iter().take(limit).cloned().collect()
    }

    pub async fn submit(&self, req: SubmitScoreRequest) -> LeaderboardEntry {
        let entry = LeaderboardEntry {
            player_name: req.player_name.trim().chars().take(24).collect(),
            mode: req.mode,
            score: req.score.max(0),
            wave_reached: req.wave_reached,
            kills: req.kills,
            weapon_id: req.weapon_id,
            recorded_at_ms: now_unix_ms(),
        };

        let snapshot = {
            let mut guard = self.entries.write().await;
            guard.push(entry.clone());
            guard.sort_by(|a, b| b.score.cmp(&a.score).then_with(|| b.kills.cmp(&a.kills)));
            guard.truncate(100);
            guard.clone()
        };

        if let Some(ref path) = self.persist_path {
            if let Some(parent) = path.parent() {
                let _ = std::fs::create_dir_all(parent);
            }
            if let Ok(json) = serde_json::to_string_pretty(&snapshot) {
                let _ = std::fs::write(path, json);
            }
        }

        entry
    }
}
