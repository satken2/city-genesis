//! First-time guide to the cockpit and icon panel: a dark overlay with a circular hole around the explained buttons.
//!
//! Shown once per installation, in any play mode, after the HUD appears and the startup windows (development notice
//! and start settings) have closed; without startup windows it appears with the HUD. The overlay takes every click, so
//! the HUD and the 3D view cannot be operated until the last page. Tutorials open their introduction after it.

use serde::{Deserialize, Serialize};
use tauri::{AppHandle, Emitter, LogicalPosition, LogicalSize, Manager, WebviewUrl, WebviewWindowBuilder};

use crate::state::SharedState;
use crate::{settings, window};

pub const LABEL: &str = "hud-guide";
/// Whether the overlay is showing (bool). Sent before `tutorial:show` so the tutorial waits for the guide.
const EVENT_ACTIVE: &str = "hud-guide:active";
/// A HUD window's answer to `hud-guide:locate`, converted to the overlay's CSS pixels.
const EVENT_TARGET: &str = "hud-guide:target";
const STARTUP_WINDOW_TYPES: [&str; 3] = ["development_notice", "scenario_start", "mayor_office_letter"];

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Phase {
    #[default]
    Idle,
    /// Not presented yet; waiting for the startup windows to close.
    Waiting,
    Showing,
}

#[derive(Debug, Clone, Copy, Serialize, Deserialize)]
pub struct GuideRect {
    x: f64,
    y: f64,
    width: f64,
    height: f64,
}

/// Cover the whole HUD monitor.
fn placement(app: &AppHandle, state: &SharedState) -> window::Placement {
    let index = state.lock().current_monitor_index;
    let monitor = app.available_monitors().ok().and_then(|m| m.into_iter().nth(index));
    match monitor.as_ref() {
        Some(m) => {
            let scale = m.scale_factor();
            window::Placement::on_monitor(Some(m), m.size().to_logical(scale), m.position().to_logical(scale))
        }
        None => window::Placement::on_monitor(None, LogicalSize::new(1920.0, 1080.0), LogicalPosition::new(0.0, 0.0)),
    }
}

pub fn create(app: &AppHandle, state: &SharedState) -> Result<(), String> {
    let builder = WebviewWindowBuilder::new(app, LABEL, WebviewUrl::App("index.html".into()))
        .title("Guide")
        .decorations(false)
        .transparent(true)
        .shadow(false)
        .always_on_top(true)
        .skip_taskbar(true)
        .resizable(false);
    window::build_placed(builder, placement(app, state), false).map(|_| ())
}

/// Called when the HUD appears. Until the guide has been presented, wait for the startup windows to close.
pub fn arm(app: &AppHandle, state: &SharedState) {
    if !settings::load_settings(app).hud_guide_presented {
        state.lock().hud_guide = Phase::Waiting;
    }
}

/// Reposition the overlay onto the current HUD monitor.
pub fn reposition(app: &AppHandle, state: &SharedState) {
    if let Some(overlay) = app.get_webview_window(LABEL) {
        placement(app, state).apply(&overlay);
    }
}

/// Show the waiting guide once no startup window is open. Also called whenever a popup closes.
pub fn start_if_due(app: &AppHandle, state: &SharedState) {
    {
        let mut guard = state.lock();
        if guard.hud_guide != Phase::Waiting {
            return;
        }
        let startup_open = guard
            .open_windows
            .values()
            .any(|w| !w.hidden && STARTUP_WINDOW_TYPES.contains(&w.window_type.as_str()));
        if startup_open {
            return;
        }
        guard.hud_guide = Phase::Showing;
    }
    let _ = app.emit(EVENT_ACTIVE, true);
    if let Some(overlay) = app.get_webview_window(LABEL) {
        placement(app, state).apply(&overlay);
        let _ = window::show_window(&overlay);
        window::reassert_topmost(app);
        window::focus_window(&overlay);
    }
}

/// Withdraw the guide when the city closes or another one starts loading; an unfinished guide waits again next time.
pub fn close(app: &AppHandle, state: &SharedState) {
    let was_showing = std::mem::take(&mut state.lock().hud_guide) == Phase::Showing;
    if let Some(overlay) = app.get_webview_window(LABEL) {
        let _ = overlay.hide();
    }
    if was_showing {
        let _ = app.emit(EVENT_ACTIVE, false);
    }
}

#[tauri::command]
pub fn hud_guide_active(state: tauri::State<'_, SharedState>) -> bool {
    state.lock().hud_guide == Phase::Showing
}

/// OK on the last page or Skip. Record the guide as presented, then close it.
#[tauri::command]
pub fn finish_hud_guide(app: AppHandle, state: tauri::State<'_, SharedState>) -> Result<(), String> {
    if state.lock().hud_guide != Phase::Showing {
        return Ok(());
    }
    let mut saved = settings::load_settings(&app);
    saved.hud_guide_presented = true;
    settings::save_settings(&app, &saved)?;
    close(&app, state.inner());
    Ok(())
}

/// A HUD window reports the area of the explained buttons in its own CSS pixels, or None when it does not show them.
#[tauri::command]
pub fn report_hud_guide_target(caller: tauri::Window, app: AppHandle, page: u32, rect: Option<GuideRect>) -> Result<(), String> {
    let converted = match (rect, app.get_webview_window(LABEL)) {
        (Some(rect), Some(overlay)) => {
            let from = caller.inner_position().map_err(|e| e.to_string())?;
            let from_scale = caller.scale_factor().map_err(|e| e.to_string())?;
            let to = overlay.inner_position().map_err(|e| e.to_string())?;
            let to_scale = overlay.scale_factor().map_err(|e| e.to_string())?;
            Some(GuideRect {
                x: (from.x as f64 + rect.x * from_scale - to.x as f64) / to_scale,
                y: (from.y as f64 + rect.y * from_scale - to.y as f64) / to_scale,
                width: rect.width * from_scale / to_scale,
                height: rect.height * from_scale / to_scale,
            })
        }
        _ => None,
    };
    app.emit_to(LABEL, EVENT_TARGET, serde_json::json!({ "page": page, "rect": converted })).map_err(|e| e.to_string())
}
