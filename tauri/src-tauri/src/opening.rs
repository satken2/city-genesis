use crate::{ipc, monitor_frame, settings, state::SharedState, window};
use tauri::{AppHandle, Emitter, LogicalPosition, LogicalSize, Manager, Monitor};

/// Startup title screen stage ("Press Enter To Start") presented by Unity after its splash screen.
pub const STAGE_TITLE: i64 = -2;

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Phase {
    Setup,
    Splash { first_launch: bool },
    Title { first_launch: bool },
    Scene(u8),
    Ending,
    Menu,
}

impl Phase {
    fn stage(self) -> Option<i64> {
        match self {
            Self::Title { .. } => Some(STAGE_TITLE),
            Self::Scene(stage) => Some(i64::from(stage)),
            Self::Ending => Some(-1),
            _ => None,
        }
    }

    /// Accept skip even while waiting for the next scene to finish rendering.
    fn advance(self, from: u8, skip: bool) -> Option<Self> {
        match self {
            Self::Scene(_) if skip => Some(Self::Ending),
            Self::Scene(current) if current == from => Some(if from == 1 { Self::Ending } else { Self::Scene(from + 1) }),
            _ => None,
        }
    }
}

pub fn placement(monitor: Option<&Monitor>) -> window::Placement {
    let (pos, size) = monitor_frame(monitor);
    let width = (size.width * 0.88).min(1080.0);
    let height = (size.height * 0.32).clamp(155.0, 230.0).min(size.height);
    window::Placement::on_monitor(monitor, LogicalSize::new(width, height),
        LogicalPosition::new(pos.x + (size.width - width) / 2.0, pos.y + size.height - height - 24.0))
}

pub fn is_menu_active(state: &SharedState) -> bool {
    let guard = state.lock();
    guard.opening == Phase::Menu && !guard.is_loading && guard.last_session_id.is_none()
}

pub fn show_menu(app: &AppHandle, state: &SharedState) {
    if !is_menu_active(state) { return; }
    if let Some(menu) = app.get_webview_window("topmenu") { let _ = window::show_window(&menu); }
    let _ = app.emit("topmenu:visibility", true);
}

fn send_stage(state: &SharedState, phase: Phase) -> Result<(), String> {
    if let Some(stage) = phase.stage() {
        ipc::send_ui_action(state, "opening".into(), None, "opening:stage".into(), serde_json::json!({ "stage": stage }))?;
    }
    Ok(())
}

/// 外部の Unity Editor はウィンドウ生成より先に接続できる。その場合も初回の通知を回収する。
pub fn windows_ready(app: &AppHandle, state: &SharedState, first_launch: bool, ui_only: bool) -> Result<(), String> {
    let connected = {
        let mut guard = state.lock();
        guard.opening = if ui_only { Phase::Menu } else { Phase::Splash { first_launch } };
        guard.graphic_connected
    };
    if ui_only { show_menu(app, state); }
    else if connected { graphic_ready(app, state)?; }
    Ok(())
}

/// Start the post-splash title screen once Unity connects, or restore the active stage on Unity restart.
pub fn graphic_ready(app: &AppHandle, state: &SharedState) -> Result<(), String> {
    let (phase, notify_clear) = {
        let mut guard = state.lock();
        if let Phase::Splash { first_launch } = guard.opening {
            guard.opening = if guard.is_loading || guard.last_session_id.is_some() {
                Phase::Menu
            } else {
                Phase::Title { first_launch }
            };
        }
        if matches!(guard.opening, Phase::Title { .. }) {
            // Expose the title stage immediately so TopMenu builds and renders the 3D mayor's office behind it.
            guard.opening_presented_stage = Some(STAGE_TITLE);
            let _ = app.emit("opening-stage", Some(STAGE_TITLE));
        }
        let notify_clear = guard.opening == Phase::Menu;
        (guard.opening, notify_clear)
    };
    if phase == Phase::Menu { show_menu(app, state); }
    if notify_clear {
        // Tell restarted or late-attached Unity to clear its startup title hold immediately.
        ipc::send_ui_action(state, "opening".into(), None, "opening:stage".into(), serde_json::json!({ "stage": -1 }))
    } else {
        send_stage(state, phase)
    }
}

/// Advance captions or menu only after Unity finishes presenting/transitioning the requested stage.
pub fn shown(app: &AppHandle, state: &SharedState, stage: i64) {
    let next_stage = {
        let mut guard = state.lock();
        if guard.opening.stage() != Some(stage) { return; }
        if let Phase::Title { first_launch } = guard.opening {
            let next = if first_launch { Phase::Scene(0) } else { Phase::Ending };
            guard.opening = next;
            next.stage()
        } else {
            if guard.opening == Phase::Ending { guard.opening = Phase::Menu; }
            // Distinguish requested and presented stages so captions update only after Unity finishes rendering.
            guard.opening_presented_stage = (stage >= 0).then_some(stage);
            let _ = app.emit("opening-stage", guard.opening_presented_stage);
            None
        }
    };
    if let Some(next) = next_stage {
        let _ = ipc::send_ui_action(state, "opening".into(), None, "opening:stage".into(), serde_json::json!({ "stage": next }));
        return;
    }
    if stage == -1 {
        if let Some(caption) = app.get_webview_window("opening-caption") {
            let _ = caption.hide();
        }
        show_menu(app, state);
    } else {
        if stage == 0 {
            let mut saved = settings::load_settings(app);
            if !saved.first_launch_presented {
                saved.first_launch_presented = true;
                if let Err(error) = settings::save_settings(app, &saved) { log::error!("Failed to save first-launch notice state: {error}"); }
            }
        }
        if let Some(caption) = app.get_webview_window("opening-caption") {
            let _ = window::show_window(&caption);
        }
    }
}

#[tauri::command]
pub fn get_opening_stage(state: tauri::State<'_, SharedState>) -> Option<i64> {
    state.lock().opening_presented_stage
}

#[tauri::command]
pub fn advance_opening(state: tauri::State<'_, SharedState>, stage: u8, skip: bool) -> Result<(), String> {
    let (previous, next) = {
        let mut guard = state.lock();
        let previous = guard.opening;
        let Some(next) = previous.advance(stage, skip) else { return Ok(()) };
        guard.opening = next;
        (previous, next)
    };
    if let Err(error) = send_stage(state.inner(), next) {
        let mut guard = state.lock();
        if guard.opening == next { guard.opening = previous; }
        return Err(error);
    }
    Ok(())
}

pub fn hide_for_city(app: &AppHandle, state: &SharedState) {
    let mut guard = state.lock();
    if !matches!(guard.opening, Phase::Setup | Phase::Menu) { guard.opening = Phase::Menu; }
    if guard.opening_presented_stage.take().is_some() {
        let _ = app.emit("opening-stage", Option::<i64>::None);
    }
    drop(guard);
    for label in ["topmenu", "opening-caption"] {
        if let Some(window) = app.get_webview_window(label) { let _ = window.hide(); }
    }
    let _ = app.emit("topmenu:visibility", false);
}


#[cfg(test)]
mod tests {
    use super::{Phase, STAGE_TITLE};

    #[test]
    fn pages_advance_once_and_wait_for_the_last_graphic_acknowledgement() {
        assert_eq!(Phase::Splash { first_launch: true }.advance(0, false), None);
        assert_eq!(Phase::Title { first_launch: true }.advance(0, false), None);
        assert_eq!(Phase::Title { first_launch: true }.stage(), Some(STAGE_TITLE));
        assert_eq!(Phase::Title { first_launch: false }.stage(), Some(STAGE_TITLE));
        assert_eq!(Phase::Scene(0).advance(0, false), Some(Phase::Scene(1)));
        assert_eq!(Phase::Scene(1).advance(0, false), None);
        assert_eq!(Phase::Scene(1).advance(1, false), Some(Phase::Ending));
        assert_eq!(Phase::Scene(0).advance(0, true), Some(Phase::Ending));
        assert_eq!(Phase::Scene(1).advance(0, true), Some(Phase::Ending));
        assert_eq!(Phase::Ending.advance(1, true), None);
        assert_eq!(Phase::Ending.stage(), Some(-1));
        assert_eq!(Phase::Menu.stage(), None);
    }
}
