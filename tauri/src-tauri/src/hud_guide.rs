//! Full-screen dark overlay on the HUD monitor. It takes every click, so the HUD, popups, and the 3D view cannot be
//! operated while it shows the first-time guide or a window's help.
//!
//! The first-time guide to the cockpit and icon panel opens a circular hole around the explained buttons. It is shown
//! once per installation, in any play mode, after the HUD appears and the startup windows (development notice and start
//! settings) have closed; without startup windows it appears with the HUD. Tutorials open their introduction after it.
//!
//! A window's help is opened by its title-bar help button or the first time that window type opens. While the guide is
//! running, the help waits behind it.

use serde::{Deserialize, Serialize};
use tauri::{AppHandle, Emitter, LogicalPosition, LogicalSize, Manager, WebviewUrl, WebviewWindowBuilder};

use crate::messages::WindowLayout;
use crate::state::SharedState;
use crate::{settings, window};

pub const LABEL: &str = "hud-guide";
/// Whether the overlay is showing (bool). Sent before `tutorial:show` so the tutorial waits for the guide.
const EVENT_ACTIVE: &str = "hud-guide:active";
/// A HUD window's answer to `hud-guide:locate`, converted to the overlay's CSS pixels.
const EVENT_TARGET: &str = "hud-guide:target";
/// The help the overlay shows (`WindowHelp`, or null when closed).
const EVENT_WINDOW_HELP: &str = "window-help:target";
const STARTUP_WINDOW_TYPES: [&str; 3] = ["development_notice", "scenario_start", "mayor_office_letter"];

pub(crate) fn is_startup_window_type(window_type: &str) -> bool {
    STARTUP_WINDOW_TYPES.contains(&window_type)
}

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

/// The overlay's window help. The overlay opens its hole from the explained window's area and docking side.
#[derive(Debug, Clone, Serialize)]
pub struct WindowHelp {
    target: String,
    /// The explained window's area in the overlay's CSS pixels.
    rect: Option<GuideRect>,
    /// Whether the window's layout anchors it to the left edge beside the icon panel.
    left_docked: bool,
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

/// Show the overlay in front while the guide or a window's help is up, and hide it otherwise.
fn refresh(app: &AppHandle, state: &SharedState) {
    let active = {
        let guard = state.lock();
        guard.hud_guide == Phase::Showing || guard.window_help.is_some()
    };
    let Some(overlay) = app.get_webview_window(LABEL) else {
        return;
    };
    if active {
        placement(app, state).apply(&overlay);
        let _ = window::show_window(&overlay);
        window::reassert_topmost(app);
        window::focus_window(&overlay);
    } else {
        let _ = overlay.hide();
    }
}

/// Show the waiting guide once no startup window is open and UI cloaking has ended.
pub fn start_if_due(app: &AppHandle, state: &SharedState) {
    {
        let mut guard = state.lock();
        if guard.hud_guide != Phase::Waiting || crate::is_intro_blocking(&guard) {
            return;
        }
        guard.hud_guide = Phase::Showing;
    }
    let _ = app.emit(EVENT_ACTIVE, true);
    refresh(app, state);
}

fn end_guide(app: &AppHandle, state: &SharedState) {
    if std::mem::take(&mut state.lock().hud_guide) == Phase::Showing {
        let _ = app.emit(EVENT_ACTIVE, false);
    }
}

fn set_window_help(app: &AppHandle, state: &SharedState, help: Option<WindowHelp>) {
    state.lock().window_help = help.clone();
    let _ = app.emit_to(LABEL, EVENT_WINDOW_HELP, help);
    refresh(app, state);
}

/// Convert a rectangle in `caller`'s CSS pixels to the overlay's.
fn to_overlay_rect(caller: &tauri::Window, overlay: &tauri::WebviewWindow, rect: GuideRect) -> Result<GuideRect, String> {
    let from = caller.inner_position().map_err(|e| e.to_string())?;
    let from_scale = caller.scale_factor().map_err(|e| e.to_string())?;
    let to = overlay.inner_position().map_err(|e| e.to_string())?;
    let to_scale = overlay.scale_factor().map_err(|e| e.to_string())?;
    Ok(GuideRect {
        x: (from.x as f64 + rect.x * from_scale - to.x as f64) / to_scale,
        y: (from.y as f64 + rect.y * from_scale - to.y as f64) / to_scale,
        width: rect.width * from_scale / to_scale,
        height: rect.height * from_scale / to_scale,
    })
}

/// Withdraw the guide and the help when the city closes or another one starts loading; an unfinished guide waits again
/// next time.
pub fn close(app: &AppHandle, state: &SharedState) {
    end_guide(app, state);
    set_window_help(app, state, None);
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
    end_guide(&app, state.inner());
    refresh(&app, state.inner());
    Ok(())
}

#[tauri::command]
pub fn window_help_target(state: tauri::State<'_, SharedState>) -> Option<WindowHelp> {
    state.lock().window_help.clone()
}

/// Called by the explained popup itself, so the caller's area is the window to show through the hole.
#[tauri::command]
pub fn open_window_help(caller: tauri::Window, app: AppHandle, state: tauri::State<'_, SharedState>, target: String) -> Result<(), String> {
    let rect = match app.get_webview_window(LABEL) {
        Some(overlay) => {
            let scale = caller.scale_factor().map_err(|e| e.to_string())?;
            let size = caller.inner_size().map_err(|e| e.to_string())?.to_logical::<f64>(scale);
            Some(to_overlay_rect(&caller, &overlay, GuideRect { x: 0.0, y: 0.0, width: size.width, height: size.height })?)
        }
        None => None,
    };
    let left_docked = matches!(
        state.lock().registry.get(&target).map(|definition| &definition.layout),
        Some(WindowLayout::LeftPanel | WindowLayout::LeftPanelNarrow | WindowLayout::LeftTop)
    );
    set_window_help(&app, state.inner(), Some(WindowHelp { target, rect, left_docked }));
    Ok(())
}

/// OK on the help card.
#[tauri::command]
pub fn close_window_help(app: AppHandle, state: tauri::State<'_, SharedState>) {
    set_window_help(&app, state.inner(), None);
}

/// A HUD window reports the area of the explained buttons in its own CSS pixels, or None when it does not show them.
#[tauri::command]
pub fn report_hud_guide_target(caller: tauri::Window, app: AppHandle, page: u32, rect: Option<GuideRect>) -> Result<(), String> {
    let converted = match (rect, app.get_webview_window(LABEL)) {
        (Some(rect), Some(overlay)) => Some(to_overlay_rect(&caller, &overlay, rect)?),
        _ => None,
    };
    app.emit_to(LABEL, EVENT_TARGET, serde_json::json!({ "page": page, "rect": converted })).map_err(|e| e.to_string())
}
