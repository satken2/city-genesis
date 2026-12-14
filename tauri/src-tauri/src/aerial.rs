//! Aerial photos that Unity writes to `<user folder>/aerial/<save id>/`: `manifest.json` describes the tile pyramid and each
//! tile is `<level>/<column>_<row>.jpg` (format in Unity's `AerialPhotoCapture`). The UI reads them only through these commands
//! and prunes folders no longer referenced by any save, autosave target, scenario, or open session without involving the core.

use base64::Engine;
use serde_json::Value;
use std::collections::HashSet;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use crate::state::SharedState;
use crate::version;

static PRUNE_RUNNING: AtomicBool = AtomicBool::new(false);

struct PruneGuard;

impl Drop for PruneGuard {
    fn drop(&mut self) {
        PRUNE_RUNNING.store(false, Ordering::Release);
    }
}

/// Save IDs and scenario IDs use only these characters, so an ID is a single folder name inside the aerial folder.
fn is_save_id(save_id: &str) -> bool {
    !save_id.is_empty()
        && save_id.len() <= 300
        && save_id.chars().all(|c| c.is_ascii_alphanumeric() || matches!(c, '_' | '-' | '~'))
}

fn aerial_root() -> Option<PathBuf> {
    version::user_data_dir().map(|base| base.join("aerial"))
}

fn aerial_dir(save_id: &str) -> Result<PathBuf, String> {
    if !is_save_id(save_id) {
        return Err(format!("Invalid save id: {save_id}"));
    }
    let root = aerial_root().ok_or_else(|| "Failed to resolve user data directory".to_string())?;
    Ok(root.join(save_id))
}

/// The save's aerial photo manifest, or null when the save has no photo yet.
#[tauri::command]
pub fn read_aerial_manifest(save_id: String) -> Result<Option<Value>, String> {
    let path = aerial_dir(&save_id)?.join("manifest.json");
    match std::fs::read_to_string(&path) {
        Ok(text) => serde_json::from_str(&text).map(Some).map_err(|e| format!("Invalid aerial manifest: {e}")),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Ok(None),
        Err(e) => Err(format!("Failed to read aerial manifest: {e}")),
    }
}

/// One aerial photo tile (JPEG) as base64.
#[tauri::command]
pub fn read_aerial_tile(save_id: String, level: u32, column: u32, row: u32) -> Result<String, String> {
    let path = aerial_dir(&save_id)?.join(level.to_string()).join(format!("{column}_{row}.jpg"));
    let bytes = std::fs::read(path).map_err(|e| format!("Failed to read aerial tile: {e}"))?;
    Ok(base64::engine::general_purpose::STANDARD.encode(bytes))
}

/// Prune aerial folders that no save, autosave target, scenario, or open session references anymore.
#[tauri::command]
pub fn prune_orphan_aerials(state: tauri::State<'_, SharedState>) {
    let api_base_url = state.lock().api_base_url.clone();
    spawn_prune_orphans(api_base_url);
}

/// Run orphan pruning on the async runtime without blocking startup or UI commands.
pub fn spawn_prune_orphans(api_base_url: String) {
    if api_base_url.trim().is_empty() {
        return;
    }
    tauri::async_runtime::spawn(async move {
        prune_orphans(&api_base_url).await;
    });
}

async fn prune_orphans(api_base_url: &str) {
    if PRUNE_RUNNING
        .compare_exchange(false, true, Ordering::Acquire, Ordering::Relaxed)
        .is_err()
    {
        return;
    }
    let _guard = PruneGuard;

    let Some(root) = aerial_root() else { return; };
    if !has_any_entries(&root) {
        return;
    }

    let base = api_base_url.trim_end_matches('/');
    let client = match reqwest::Client::builder().timeout(Duration::from_secs(15)).build() {
        Ok(client) => client,
        Err(_) => return,
    };

    // Abort without deleting anything if any lookup fails, so transient errors never drop live photos.
    let (Ok(saves), Ok(scenarios), Ok(session)) = (
        fetch_json(&client, &format!("{base}/api/v1/saves")).await,
        fetch_json(&client, &format!("{base}/api/v1/saves?scenario=true")).await,
        fetch_json(&client, &format!("{base}/api/v1/sessions")).await,
    ) else {
        log::warn!("[aerial] Skipped orphan cleanup because core save/session lists could not be read");
        return;
    };

    let Some((live, active)) = collect_live_ids(&saves, &scenarios, &session) else {
        log::warn!("[aerial] Skipped orphan cleanup due to unexpected save/session response format");
        return;
    };

    let removed = prune_dir(&root, &live, active.as_deref());
    if removed > 0 {
        log::info!("[aerial] Removed {removed} orphaned aerial photo folder(s)");
    }
}

fn has_any_entries(root: &Path) -> bool {
    std::fs::read_dir(root)
        .ok()
        .and_then(|mut entries| entries.next())
        .is_some()
}

async fn fetch_json(client: &reqwest::Client, url: &str) -> Result<Value, String> {
    let response = client.get(url).send().await.map_err(|e| e.to_string())?;
    let status = response.status();
    let bytes = response.bytes().await.map_err(|e| e.to_string())?;
    if !status.is_success() {
        return Err(format!("HTTP {status}"));
    }
    serde_json::from_slice(&bytes).map_err(|e| e.to_string())
}

fn collect_live_ids(saves: &Value, scenarios: &Value, session: &Value) -> Option<(HashSet<String>, Option<String>)> {
    let save_map = saves.get("saves")?.as_object()?;
    let scenario_map = scenarios.get("saves")?.as_object()?;
    let session_obj = session.as_object()?;
    let mut live = HashSet::new();
    for (id, entry) in save_map {
        live.insert(id.clone());
        // Resuming an autosave restores current_save_id to autosave_target, so keep its photo too.
        if let Some(target) = entry.get("autosave_target").and_then(Value::as_str) {
            if !target.is_empty() {
                live.insert(target.to_string());
            }
        }
    }
    for id in scenario_map.keys() {
        live.insert(id.clone());
    }
    let active = session_obj
        .get("current_save_id")
        .and_then(Value::as_str)
        .filter(|id| !id.is_empty())
        .map(str::to_string);
    if let Some(id) = &active {
        live.insert(id.clone());
    }
    Some((live, active))
}

fn should_keep(name: &str, live: &HashSet<String>, active: Option<&str>) -> bool {
    if live.contains(name) {
        return true;
    }
    if let Some(id) = active {
        // Keep in-progress capture scratch folders belonging to the active session.
        if name.strip_suffix(".partial") == Some(id) || name.strip_suffix(".old") == Some(id) {
            return true;
        }
    }
    false
}

fn prune_dir(root: &Path, live: &HashSet<String>, active: Option<&str>) -> usize {
    let Ok(entries) = std::fs::read_dir(root) else { return 0; };
    let mut removed = 0;
    for entry in entries.flatten() {
        let file_name = entry.file_name();
        let Some(name) = file_name.to_str() else { continue; };
        if should_keep(name, live, active) {
            continue;
        }
        let path = entry.path();
        let Ok(file_type) = entry.file_type() else { continue; };
        let result = if file_type.is_dir() {
            std::fs::remove_dir_all(&path)
        } else {
            std::fs::remove_file(&path)
        };
        match result {
            Ok(()) => removed += 1,
            Err(error) => log::warn!("[aerial] Failed to remove orphaned entry '{}': {error}", path.display()),
        }
    }
    removed
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn save_ids_stay_inside_the_aerial_folder() {
        assert!(is_save_id("3f2a-save_01"));
        assert!(is_save_id("workshop~123~city"));
        assert!(!is_save_id(""));
        assert!(!is_save_id(".."));
        assert!(!is_save_id("a/b"));
        assert!(!is_save_id("a\\b"));
        assert!(!is_save_id("都市"));
    }

    #[test]
    fn collect_live_ids_includes_saves_autosave_targets_scenarios_and_active_session() {
        let saves = json!({
            "saves": {
                "save-1": { "id": "save-1" },
                "autosave-city1": { "id": "autosave-city1", "autosave": true, "autosave_target": "unsaved-target" }
            }
        });
        let scenarios = json!({
            "saves": {
                "local~my_map": { "id": "local~my_map" },
                "workshop~123~island": { "id": "workshop~123~island" }
            }
        });
        let session = json!({ "current_save_id": "open-session" });

        let (live, active) = collect_live_ids(&saves, &scenarios, &session).expect("valid responses");
        assert_eq!(active.as_deref(), Some("open-session"));
        for id in ["save-1", "autosave-city1", "unsaved-target", "local~my_map", "workshop~123~island", "open-session"] {
            assert!(live.contains(id), "expected {id} to be kept");
        }
        assert!(collect_live_ids(&json!({}), &scenarios, &session).is_none());
    }

    #[test]
    fn prune_dir_removes_only_unreferenced_and_stale_scratch_folders() {
        let unique = format!(
            "city_genesis_aerial_test_{}_{}",
            std::process::id(),
            std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_nanos()
        );
        let root = std::env::temp_dir().join(unique);
        std::fs::create_dir_all(root.join("kept-save")).unwrap();
        std::fs::create_dir_all(root.join("autosave-target")).unwrap();
        std::fs::create_dir_all(root.join("active-session")).unwrap();
        std::fs::create_dir_all(root.join("active-session.partial")).unwrap();
        std::fs::create_dir_all(root.join("active-session.old")).unwrap();
        std::fs::create_dir_all(root.join("orphan-unsaved")).unwrap();
        std::fs::create_dir_all(root.join("crashed.partial")).unwrap();
        std::fs::create_dir_all(root.join("stale.old")).unwrap();

        let live: HashSet<String> = ["kept-save", "autosave-target", "active-session"]
            .into_iter()
            .map(str::to_string)
            .collect();
        let removed = prune_dir(&root, &live, Some("active-session"));
        assert_eq!(removed, 3);
        assert!(root.join("kept-save").exists());
        assert!(root.join("autosave-target").exists());
        assert!(root.join("active-session").exists());
        assert!(root.join("active-session.partial").exists());
        assert!(root.join("active-session.old").exists());
        assert!(!root.join("orphan-unsaved").exists());
        assert!(!root.join("crashed.partial").exists());
        assert!(!root.join("stale.old").exists());

        let _ = std::fs::remove_dir_all(&root);
    }
}
