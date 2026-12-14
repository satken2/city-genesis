//! Aerial photos that Unity writes to `<user folder>/aerial/<save id>/`: `manifest.json` describes the tile pyramid and each
//! tile is `<level>/<column>_<row>.jpg` (format in Unity's `AerialPhotoCapture`). The UI reads them only through these commands.

use base64::Engine;
use serde_json::Value;
use std::path::PathBuf;

use crate::version;

/// Save IDs and scenario IDs use only these characters, so an ID is a single folder name inside the aerial folder.
fn is_save_id(save_id: &str) -> bool {
    !save_id.is_empty()
        && save_id.len() <= 300
        && save_id.chars().all(|c| c.is_ascii_alphanumeric() || matches!(c, '_' | '-' | '~'))
}

fn aerial_dir(save_id: &str) -> Result<PathBuf, String> {
    if !is_save_id(save_id) {
        return Err(format!("Invalid save id: {save_id}"));
    }
    let base = version::user_data_dir().ok_or_else(|| "Failed to resolve user data directory".to_string())?;
    Ok(base.join("aerial").join(save_id))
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

#[cfg(test)]
mod tests {
    use super::*;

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
}
