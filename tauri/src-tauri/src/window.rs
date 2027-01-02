use crate::ipc;
use crate::messages::{EntityRef, NotificationPayload, OpenWindowPayload, WindowContextDto, WindowDefinition, WindowLayout};
use crate::state::{AppState, OpenWindowState, SharedState, WindowGeometry, MAX_HIDDEN_WINDOWS};
use serde_json::{json, Value};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Mutex;
use std::time::Duration;
use tauri::{
    AppHandle, Emitter, LogicalPosition, LogicalSize, Manager, Monitor, PhysicalPosition, PhysicalSize, Runtime, WebviewUrl,
    WebviewWindow, WebviewWindowBuilder,
};

/// Window labels for the HUD (persistent in-game control
/// panels). Split into multiple windows because transparent
/// windows over Unity's 3D view intercept clicks even in visually
/// transparent areas; each window must cover only its panel's actual area.
pub const LABEL_ICON_PANEL: &str = "icon-panel";
pub const LABEL_COCKPIT: &str = "cockpit";
pub const LABEL_SYSTEM_TRAY: &str = "system-tray";
pub const LABEL_DISPLAY_TRAY: &str = "display-tray";
pub const LABEL_CITIZEN_VOICE: &str = "citizen-voice";
pub const LABEL_EPOCH_RESULT_CARD: &str = "epoch-result-card";
pub const HUD_WINDOW_LABELS: [&str; 6] = [
    LABEL_ICON_PANEL,
    LABEL_COCKPIT,
    LABEL_SYSTEM_TRAY,
    LABEL_DISPLAY_TRAY,
    LABEL_CITIZEN_VOICE,
    LABEL_EPOCH_RESULT_CARD,
];

/// On macOS every window over Unity is a non-activating panel (NSPanel). Clicking an ordinary window
/// activates Tauri and brings back the menu bar and Dock that Unity hides; a non-activating panel still
/// takes keyboard input while Unity stays the active app.
#[cfg(target_os = "macos")]
mod panel {
    use tauri::plugin::TauriPlugin;
    use tauri::{AppHandle, Manager, Runtime, WebviewWindow, Wry};
    use tauri_nspanel::{
        tauri_panel, CollectionBehavior, ManagerExt, PanelHandle, PanelLevel, StyleMask, WebviewWindowExt,
    };

    tauri_panel! {
        panel!(UiPanel {
            config: {
                can_become_key_window: true,
                can_become_main_window: false,
                is_floating_panel: true,
                hides_on_deactivate: false
            }
        })
    }

    /// フルスクリーン表示の Unity より上に重ねるためのレベルと Space 設定を適用する。
    /// `Floating` (3) や `set_always_on_top(true)` ではフルスクリーン Unity の下に潜るため、
    /// `NSMainMenuWindowLevel` (24) より上の `Status` (25) と `full_screen_auxiliary` を使う。
    fn apply_overlay<R: Runtime>(panel: &PanelHandle<R>) {
        panel.set_level(PanelLevel::Status.value());
        panel.set_collection_behavior(
            CollectionBehavior::new()
                .can_join_all_spaces()
                .full_screen_auxiliary()
                .ignores_cycle()
                .into(),
        );
    }

    /// The webview-ready hook runs on the main thread before the show() that follows window creation,
    /// so windows are panels from their first appearance.
    pub fn plugin() -> TauriPlugin<Wry> {
        tauri::plugin::Builder::new("genesis-panel")
            .on_webview_ready(|webview| {
                let Some(window) = webview.app_handle().get_webview_window(webview.label()) else { return };
                let result = window.to_panel::<UiPanel>().map_err(|e| e.to_string()).and_then(|panel| {
                    // Tauri/Tao が NSWindow を所有しているため、AppKit 側で閉じるときに独立解放させない。
                    panel.set_released_when_closed(false);
                    panel
                        .add_style_mask(StyleMask::empty().nonactivating_panel().into())
                        .map_err(|e| format!("{e:?}"))?;
                    apply_overlay(&panel);
                    Ok(())
                });
                if let Err(error) = result {
                    log::error!("[window] failed to convert {} to a panel: {error}", webview.label());
                }
            })
            .build()
    }

    /// 非アクティブなアプリ (LSUIElement) からパネルを Unity より手前に表示する。
    /// `make_key` が true なら Tauri 自体はアクティブにせずキーボード入力だけをパネルへ渡す。
    pub fn show<R: Runtime>(window: &WebviewWindow<R>, make_key: bool) -> Result<(), String> {
        let target = window.clone();
        window
            .app_handle()
            .run_on_main_thread(move || {
                if let Ok(panel) = target.app_handle().get_webview_panel(target.label()) {
                    apply_overlay(&panel);
                    if make_key {
                        panel.show_and_make_key();
                    } else {
                        panel.order_front_regardless();
                    }
                } else {
                    let _ = target.show();
                }
            })
            .map_err(|e| e.to_string())
    }

    /// 表示中の全パネルをフルスクリーン Unity より手前に戻す。HUD を先、ポップアップを後にして重なりを保つ。
    /// `set_always_on_top(true)` はレベルを Floating に下げてしまうため使わない。
    pub fn reassert_topmost(app: &AppHandle) {
        let handle = app.clone();
        let _ = app.run_on_main_thread(move || {
            let mut labels: Vec<String> = handle.webview_windows().keys().cloned().collect();
            labels.sort_by_key(|label| match label.as_str() {
                l if super::HUD_WINDOW_LABELS.contains(&l) => 0u8,
                crate::hud_guide::LABEL => 2u8,
                _ => 1u8,
            });
            for label in labels {
                if let Ok(panel) = handle.get_webview_panel(&label) {
                    if panel.is_visible() {
                        apply_overlay(&panel);
                        panel.order_front_regardless();
                    }
                }
            }
        });
    }

    /// パネルを Tauri の通常ウィンドウへ戻す（メインスレッド専用）。
    /// `NSPanel` のまま閉じると AppKit と Tauri/Tao の所有権やクラスが食い違って落ちるため、
    /// クローズ／破棄の直前に非表示化して元の `NSWindow` クラスと `released_when_closed = false` を復元する。
    pub fn restore_window<R: Runtime>(app: &AppHandle<R>, label: &str) {
        if let Ok(panel) = app.get_webview_panel(label) {
            panel.hide();
            let _ = panel.to_window();
        }
    }

    /// メインスレッドでパネルを通常ウィンドウへ戻してから閉じる／破棄する。
    pub fn dispose<R: Runtime>(window: &WebviewWindow<R>, destroy: bool) {
        let handle = window.app_handle().clone();
        let label = window.label().to_string();
        let _ = window.app_handle().run_on_main_thread(move || {
            restore_window(&handle, &label);
            if let Some(window) = handle.get_webview_window(&label) {
                let _ = if destroy { window.destroy() } else { window.close() };
            }
        });
    }
}

#[cfg(target_os = "macos")]
pub use panel::plugin as panel_plugin;

/// OS のクローズ要求を通す直前に、macOS パネルを通常ウィンドウへ戻す（メインスレッド専用）。
pub fn prepare_window_close<R: Runtime>(app: &AppHandle<R>, label: &str) {
    #[cfg(target_os = "macos")]
    panel::restore_window(app, label);
    #[cfg(not(target_os = "macos"))]
    let _ = (app, label);
}

/// ウィンドウを閉じる／破棄する。macOS ではパネルを通常ウィンドウへ戻してから破棄する。
fn dispose_window<R: Runtime>(window: &WebviewWindow<R>, destroy: bool) {
    #[cfg(target_os = "macos")]
    panel::dispose(window, destroy);
    #[cfg(not(target_os = "macos"))]
    {
        let _ = if destroy { window.destroy() } else { window.close() };
    }
}

/// Show a window. On macOS (LSUIElement), `window.show()` does not order a non-activating panel above
/// fullscreen Unity, so route through the panel overlay helper.
pub fn show_window<R: Runtime>(window: &WebviewWindow<R>) -> Result<(), String> {
    #[cfg(target_os = "macos")]
    {
        panel::show(window, false)
    }
    #[cfg(not(target_os = "macos"))]
    {
        window.show().map_err(|e| e.to_string())
    }
}

/// Bring a window forward and give it keyboard input. On macOS set_focus() also activates Tauri and sends
/// Unity behind; `show_and_make_key()` makes the non-activating panel key without activating the app.
pub fn focus_window<R: Runtime>(window: &WebviewWindow<R>) {
    #[cfg(target_os = "macos")]
    let _ = panel::show(window, true);
    #[cfg(not(target_os = "macos"))]
    let _ = window.set_focus();
}

/// Spacing between HUD panels, screen edges, and other windows.
pub const HUD_MARGIN: f64 = 8.0;

/// Icon panel width (vertical menu icons at the left edge). Must match button
/// size (46px) plus horizontal padding (6px×2) in `IconPanel.css`. Too narrow
/// clips buttons; too wide creates transparent areas that intercept Unity input.
pub const ICON_PANEL_WIDTH: f64 = 58.0;
/// Initial icon panel height. Actual height varies with icon
/// count; React reports and overrides it using `resize_icon_panel`.
pub const ICON_PANEL_DEFAULT_HEIGHT: f64 = 660.0;

/// Cockpit size (bottom center: tracking list, frequent tools, public service fulfillment, city name/date, budget meter,
/// alerts, and epoch execution). Initial size only; React's `resize_cockpit` fits the measured width for the language and
/// date, and the measured height while the unstarted-work band extends the panel upward.
pub const COCKPIT_WIDTH: f64 = 908.0;
pub const COCKPIT_HEIGHT: f64 = 76.0;

/// Initial system tray size (bottom right: system statistics/settings/save). Mode buttons change the width and the
/// unverified label adds height; React reports the measured size and overrides it with `resize_system_tray`.
/// The three buttons alone match `SystemTray.css`: button 30px, gap 6px, horizontal padding 9px (30×3 + 6×2 + 9×2 = 120).
pub const SYSTEM_TRAY_WIDTH: f64 = 120.0;
pub const SYSTEM_TRAY_HEIGHT: f64 = 40.0;

/// Initial display tray size (bottom left: layer visibility toggle icons). Missing-facility cards stacked above the
/// buttons add height, and a long card line adds width; React reports the measured size and overrides it with
/// `resize_display_tray`. The buttons alone match `DisplayTray.css`: button 30px, divider 1px, gap 6px,
/// horizontal padding 9px (30×8 + 1 + 6×8 + 9×2 = 307).
pub const DISPLAY_TRAY_WIDTH: f64 = 307.0;
pub const DISPLAY_TRAY_HEIGHT: f64 = 40.0;

/// Card window size (citizen voice, epoch result) before React reports it. The window starts at 1×1 and stays there
/// while there is no card, so an empty window never intercepts Unity clicks.
pub const HUD_CARD_EMPTY_SIZE: f64 = 1.0;

/// Height occupied by the bottom-center cockpit (from the screen bottom to its
/// top). Shift centered popups and bottom-center panels upward by this amount.
/// The cockpit's unstarted-work band is not reserved: it may overlap those windows while shown.
pub const HUD_BOTTOM_RESERVED: f64 = COCKPIT_HEIGHT + HUD_MARGIN;

/// Width occupied by the left icon panel (from the screen left to
/// the panel right). Shift left-docked windows right by this amount.
pub const HUD_LEFT_RESERVED: f64 = ICON_PANEL_WIDTH + HUD_MARGIN;

static NEXT_WINDOW_ID: AtomicU64 = AtomicU64::new(1);

/// Window placement: size in logical pixels, position in physical pixels (virtual screen coordinates).
/// Both describe the client area, the part the user sees.
///
/// For logical positions, tao converts using the current monitor's scale when moving, or the first
/// monitor containing the coordinates when creating. Mixed scale factors can place windows
/// incorrectly, even on another monitor. Route all monitor placement through this type using physical coordinates.
#[derive(Debug, Clone, Copy)]
pub struct Placement {
    pub size: LogicalSize<f64>,
    pub position: PhysicalPosition<i32>,
}

impl Placement {
    /// Build placement from logical coordinates computed with `monitor`'s scale (origin:
    /// `monitor.position().to_logical(scale)`). Use scale 1 when no monitor is available.
    pub fn on_monitor(monitor: Option<&Monitor>, size: LogicalSize<f64>, position: LogicalPosition<f64>) -> Self {
        let scale = monitor.map_or(1.0, |m| m.scale_factor());
        Self {
            size,
            position: position.to_physical(scale),
        }
    }

    fn fit_to_monitor(self, monitor: Option<&Monitor>) -> Self {
        self.fit_to_monitor_with_top(monitor, 0.0)
    }

    fn fit_to_monitor_with_top(self, monitor: Option<&Monitor>, top_reserved: f64) -> Self {
        let Some(monitor) = monitor else { return self };
        let area = monitor.work_area();
        let scale = monitor.scale_factor();
        let (position, size) = trim_area_top(area.position, area.size, monitor.position().y, top_reserved, scale);
        self.fit_to_area(position, size, scale)
    }

    fn fit_to_area(mut self, origin: PhysicalPosition<i32>, area: PhysicalSize<u32>, scale: f64) -> Self {
        let available = area.to_logical::<f64>(scale);
        self.size.width = self.size.width.clamp(1.0, available.width.max(1.0));
        self.size.height = self.size.height.clamp(1.0, available.height.max(1.0));
        let size = self.size.to_physical::<u32>(scale);
        self.position.x = self.position.x.clamp(origin.x, origin.x + area.width.saturating_sub(size.width) as i32);
        self.position.y = self.position.y.clamp(origin.y, origin.y + area.height.saturating_sub(size.height) as i32);
        self
    }

    /// Move and resize a window. Set size after moving so conversion uses the
    /// destination scale. Moving across scale factors may shift the position via
    /// Windows' suggested rectangle (WM_DPICHANGED), so reapply the position last.
    ///
    /// `set_position` moves the outer frame. Undecorated windows with a shadow keep invisible resize borders outside
    /// the client area (left, right, bottom), so offset the frame by the measured client inset. Measure it on the
    /// destination, since the border scales with its DPI.
    pub fn apply<R: Runtime>(&self, window: &WebviewWindow<R>) {
        let _ = window.set_position(self.position);
        let _ = window.set_size(self.size);
        let inset = match (window.outer_position(), window.inner_position()) {
            (Ok(outer), Ok(inner)) => (inner.x - outer.x, inner.y - outer.y),
            _ => (0, 0),
        };
        let _ = window.set_position(PhysicalPosition::new(self.position.x - inset.0, self.position.y - inset.1));
    }
}

/// Create a hidden window, apply `placement`, then show it if `visible`. Do not specify
/// position during creation: tao interprets it using a guessed monitor's scale (see `Placement`).
pub fn build_placed<R: Runtime, M: Manager<R>>(
    builder: WebviewWindowBuilder<'_, R, M>,
    placement: Placement,
    visible: bool,
) -> Result<WebviewWindow<R>, String> {
    let window = builder
        .visible(false)
        .inner_size(placement.size.width, placement.size.height)
        .build()
        .map_err(|e| e.to_string())?;
    placement.apply(&window);
    if visible {
        show_window(&window)?;
    }
    Ok(window)
}

/// Determine the monitor index for popups.
///
/// Normally use the HUD monitor. In multi-display mode, use a separate monitor;
/// if the specified monitor matches the HUD or is disconnected, use the next
/// monitor after the HUD (keep popups separate when moving the HUD to that monitor
/// or disconnecting a monitor). With only one monitor, always use the HUD monitor.
pub fn resolve_popup_monitor(multi_display: bool, hud: usize, preferred: usize, count: usize) -> usize {
    if !multi_display || count < 2 {
        return hud;
    }
    if preferred < count && preferred != hud {
        preferred
    } else {
        (hud + 1) % count
    }
}

/// Move the popup destination from `current` in `direction` (positive: next, negative: previous), skipping the HUD monitor.
pub fn next_popup_monitor(hud: usize, current: usize, count: usize, direction: i32) -> usize {
    if count < 2 {
        return current;
    }
    let mut next = current % count;
    loop {
        next = if direction > 0 {
            (next + 1) % count
        } else {
            (next + count - 1) % count
        };
        if next != hud {
            return next;
        }
    }
}

/// Popup destination monitor index and whether it contains the HUD.
fn popup_monitor_of(state: &AppState, monitor_count: usize) -> (usize, bool) {
    let index = resolve_popup_monitor(
        state.multi_display,
        state.current_monitor_index,
        state.popup_monitor_index,
        monitor_count,
    );
    (index, index == state.current_monitor_index)
}

/// Exclude the top tutorial subtitle bar from a monitor work area so popups never overlap it.
fn trim_area_top(
    area_pos: PhysicalPosition<i32>,
    area_size: PhysicalSize<u32>,
    monitor_top: i32,
    top_reserved: f64,
    scale: f64,
) -> (PhysicalPosition<i32>, PhysicalSize<u32>) {
    if top_reserved <= 0.0 {
        return (area_pos, area_size);
    }
    let min_y = area_pos.y.max(monitor_top + (top_reserved * scale).round() as i32);
    let bottom = area_pos.y + area_size.height as i32;
    let height = (bottom - min_y).max(1) as u32;
    (PhysicalPosition::new(area_pos.x, min_y), PhysicalSize::new(area_size.width, height))
}

/// Whether the top tutorial subtitle window is currently visible.
pub fn is_tutorial_visible(app: &AppHandle) -> bool {
    app.get_webview_window("tutorial")
        .and_then(|win| win.is_visible().ok())
        .unwrap_or(false)
}

/// Height reserved at the top edge while the tutorial subtitle bar is shown; docked panels and top HUD cards sit below it.
pub fn tutorial_top_reserved(monitor: Option<&Monitor>, tutorial_visible: bool) -> f64 {
    if !tutorial_visible {
        return 0.0;
    }
    let (_, size) = crate::monitor_frame(monitor);
    size.height * crate::opening::CINEMA_BAR_RATIO
}

/// Destination for popups (windows driven by `window-registry.json`).
struct PopupTarget {
    monitor: Option<Monitor>,
    /// Whether the destination monitor contains the HUD. If so, avoid HUD-occupied areas.
    has_hud: bool,
    top_reserved: f64,
    right_bottom_reserved: f64,
}

fn popup_target(app: &AppHandle, state: &SharedState) -> PopupTarget {
    let monitors = app.available_monitors().unwrap_or_default();
    let (index, has_hud) = popup_monitor_of(&state.lock(), monitors.len());
    let monitor = monitors.into_iter().nth(index);
    let top_reserved = if has_hud {
        tutorial_top_reserved(monitor.as_ref(), is_tutorial_visible(app))
    } else {
        0.0
    };
    PopupTarget {
        monitor,
        has_hud,
        top_reserved,
        right_bottom_reserved: hud_right_bottom_reserved(app),
    }
}

/// Change HUD/popup destination settings with `update`. If the popup destination
/// changes, use `reset_window_geometries` to move open popups there. Saved
/// positions/sizes belong to the old monitor and would move reopened windows back if retained.
pub fn update_display_target(
    app: &AppHandle,
    state: &SharedState,
    update: impl FnOnce(&mut AppState),
) -> Result<(), String> {
    let count = app.available_monitors().map(|m| m.len()).unwrap_or(0);
    let moved = {
        let mut guard = state.lock();
        let before = popup_monitor_of(&guard, count);
        update(&mut *guard);
        before != popup_monitor_of(&guard, count)
    };
    if moved {
        reset_window_geometries(app, state)?;
    }
    Ok(())
}

/// HUD window title and initial size. Return defaults for
/// content-dependent dimensions; React's measured values override them.
fn hud_window_spec(label: &str) -> (&'static str, f64, f64) {
    match label {
        LABEL_ICON_PANEL => ("Genesis Icon Panel", ICON_PANEL_WIDTH, ICON_PANEL_DEFAULT_HEIGHT),
        LABEL_COCKPIT => ("Genesis Cockpit", COCKPIT_WIDTH, COCKPIT_HEIGHT),
        LABEL_DISPLAY_TRAY => ("Genesis Display Tray", DISPLAY_TRAY_WIDTH, DISPLAY_TRAY_HEIGHT),
        LABEL_CITIZEN_VOICE => ("Genesis Citizen Voice", HUD_CARD_EMPTY_SIZE, HUD_CARD_EMPTY_SIZE),
        LABEL_EPOCH_RESULT_CARD => ("Genesis Epoch Result Card", HUD_CARD_EMPTY_SIZE, HUD_CARD_EMPTY_SIZE),
        _ => ("Genesis System Tray", SYSTEM_TRAY_WIDTH, SYSTEM_TRAY_HEIGHT),
    }
}

/// Create an initially hidden HUD window. Show it
/// with `set_hud_visible` when the session starts.
pub fn create_hud_windows(
    app: &AppHandle,
    monitors: &[Monitor],
    monitor_index: usize,
) -> Result<(), String> {
    for label in HUD_WINDOW_LABELS {
        let (title, width, height) = hud_window_spec(label);
        WebviewWindowBuilder::new(app, label, WebviewUrl::App("index.html".into()))
            .title(title)
            .decorations(false)
            .transparent(true)
            .shadow(false)
            .always_on_top(true)
            .skip_taskbar(true)
            .resizable(false)
            .visible(false)
            .inner_size(width, height)
            .build()
            .map_err(|e| format!("failed to create {label} window: {e}"))?;
    }
    layout_hud_windows(app, monitors, monitor_index, None, None, None, None, None, None);
    Ok(())
}

/// Place HUD windows at fixed positions on the target monitor (left center, bottom center, bottom right, bottom left,
/// top right, top left).
///
/// `icon_panel_height` explicitly sets icon panel height, `system_tray_size` the system tray size,
/// `cockpit_size` the cockpit size, `citizen_voice_size` the citizen voice card size, `epoch_result_card_size`
/// the epoch result card size, and `display_tray_size` the display tray size. None preserves current dimensions
/// (already measured and reported by React) and only recalculates position.
pub fn layout_hud_windows(
    app: &AppHandle,
    monitors: &[Monitor],
    monitor_index: usize,
    icon_panel_height: Option<f64>,
    system_tray_size: Option<LogicalSize<f64>>,
    cockpit_size: Option<LogicalSize<f64>>,
    citizen_voice_size: Option<LogicalSize<f64>>,
    epoch_result_card_size: Option<LogicalSize<f64>>,
    display_tray_size: Option<LogicalSize<f64>>,
) {
    layout_hud_windows_inner(
        app,
        monitors,
        monitor_index,
        icon_panel_height,
        system_tray_size,
        cockpit_size,
        citizen_voice_size,
        epoch_result_card_size,
        display_tray_size,
        is_tutorial_visible(app),
    );
}

/// Reposition HUD windows on the current monitor, optionally overriding tutorial visibility to avoid
/// main-thread show/hide latency on macOS panels.
pub fn relayout_hud_windows(app: &AppHandle, state: &SharedState, tutorial_visible_override: Option<bool>) {
    let (monitor_index, icon_panel_height) = {
        let guard = state.lock();
        (guard.current_monitor_index, guard.icon_panel_height)
    };
    let monitors = app.available_monitors().unwrap_or_default();
    let tutorial_visible = tutorial_visible_override.unwrap_or_else(|| is_tutorial_visible(app));
    layout_hud_windows_inner(app, &monitors, monitor_index, icon_panel_height, None, None, None, None, None, tutorial_visible);
}

fn layout_hud_windows_inner(
    app: &AppHandle,
    monitors: &[Monitor],
    monitor_index: usize,
    icon_panel_height: Option<f64>,
    system_tray_size: Option<LogicalSize<f64>>,
    cockpit_size: Option<LogicalSize<f64>>,
    citizen_voice_size: Option<LogicalSize<f64>>,
    epoch_result_card_size: Option<LogicalSize<f64>>,
    display_tray_size: Option<LogicalSize<f64>>,
    tutorial_visible: bool,
) {
    let Some(monitor) = monitors.get(monitor_index) else {
        return;
    };
    let scale = monitor.scale_factor();
    let m_size = monitor.size().to_logical::<f64>(scale);
    let m_pos = monitor.position().to_logical::<f64>(scale);
    let top_reserved = tutorial_top_reserved(Some(monitor), tutorial_visible);
    let place = |win: &WebviewWindow, width: f64, height: f64, x: f64, y: f64| {
        Placement::on_monitor(Some(monitor), LogicalSize::new(width, height), LogicalPosition::new(x, y)).apply(win);
    };
    // Convert current dimensions to logical units using the window's current monitor scale (using the destination scale would be wrong when moving from another monitor).
    let current_size = |win: &WebviewWindow| {
        let win_scale = win.scale_factor().unwrap_or(scale);
        win.inner_size().ok().map(|s| s.to_logical::<f64>(win_scale))
    };

    // Icon panel: vertical at the left edge, centered in the area below any active tutorial bar.
    if let Some(win) = app.get_webview_window(LABEL_ICON_PANEL) {
        let current = current_size(&win)
            .map(|s| s.height)
            .filter(|h| *h > 1.0)
            .unwrap_or(ICON_PANEL_DEFAULT_HEIGHT);
        let usable_h = (m_size.height - top_reserved).max(1.0);
        let height = icon_panel_height
            .unwrap_or(current)
            .clamp(1.0, (usable_h - HUD_MARGIN * 2.0).max(1.0));
        place(
            &win,
            ICON_PANEL_WIDTH,
            height,
            m_pos.x + HUD_MARGIN,
            m_pos.y + top_reserved + (usable_h - height) / 2.0,
        );
    }

    // Cockpit: bottom center. Resize from the bottom edge so the unstarted-work band grows upward.
    if let Some(win) = app.get_webview_window(LABEL_COCKPIT) {
        let current = current_size(&win)
            .filter(|s| s.width > 1.0 && s.height > 1.0)
            .unwrap_or(LogicalSize::new(COCKPIT_WIDTH, COCKPIT_HEIGHT));
        let size = cockpit_size.unwrap_or(current);
        let width = size.width.clamp(1.0, m_size.width - HUD_MARGIN * 2.0);
        let height = size.height.clamp(1.0, m_size.height - HUD_MARGIN * 2.0);
        place(
            &win,
            width,
            height,
            m_pos.x + (m_size.width - width) / 2.0,
            m_pos.y + m_size.height - height - HUD_MARGIN,
        );
    }

    // System tray: bottom right. Resize from the bottom-right corner to fit the buttons and the label.
    if let Some(win) = app.get_webview_window(LABEL_SYSTEM_TRAY) {
        let current = current_size(&win)
            .filter(|s| s.width > 1.0 && s.height > 1.0)
            .unwrap_or(LogicalSize::new(SYSTEM_TRAY_WIDTH, SYSTEM_TRAY_HEIGHT));
        let size = system_tray_size.unwrap_or(current);
        let width = size.width.clamp(1.0, m_size.width - HUD_MARGIN * 2.0);
        let height = size.height.clamp(1.0, m_size.height - HUD_MARGIN * 2.0);
        place(
            &win,
            width,
            height,
            m_pos.x + m_size.width - width - HUD_MARGIN,
            m_pos.y + m_size.height - height - HUD_MARGIN,
        );
    }

    // Display tray: bottom left, with the same left-edge margin as the icon panel. Resize from the bottom-left corner
    // so the missing-facility cards grow upward; left-docked popups do not avoid the cards and cover them.
    if let Some(win) = app.get_webview_window(LABEL_DISPLAY_TRAY) {
        let current = current_size(&win)
            .filter(|s| s.width > 1.0 && s.height > 1.0)
            .unwrap_or(LogicalSize::new(DISPLAY_TRAY_WIDTH, DISPLAY_TRAY_HEIGHT));
        let size = display_tray_size.unwrap_or(current);
        let width = size.width.clamp(1.0, m_size.width - HUD_MARGIN * 2.0);
        let height = size.height.clamp(1.0, m_size.height - HUD_MARGIN * 2.0);
        place(
            &win,
            width,
            height,
            m_pos.x + HUD_MARGIN,
            m_pos.y + m_size.height - height - HUD_MARGIN,
        );
    }

    // Cards: citizen voice at the top right, epoch result at the top left. Unlike the other panels, keep a 1×1
    // current size, since that is the empty state.
    let card_size = |win: &WebviewWindow, reported: Option<LogicalSize<f64>>| {
        let size = reported
            .or_else(|| current_size(win))
            .unwrap_or(LogicalSize::new(HUD_CARD_EMPTY_SIZE, HUD_CARD_EMPTY_SIZE));
        LogicalSize::new(
            size.width.clamp(HUD_CARD_EMPTY_SIZE, m_size.width - HUD_MARGIN * 2.0),
            size.height.clamp(HUD_CARD_EMPTY_SIZE, m_size.height - HUD_MARGIN * 2.0),
        )
    };
    if let Some(win) = app.get_webview_window(LABEL_CITIZEN_VOICE) {
        let size = card_size(&win, citizen_voice_size);
        place(&win, size.width, size.height, m_pos.x + m_size.width - size.width - HUD_MARGIN, m_pos.y + top_reserved + HUD_MARGIN);
    }
    if let Some(win) = app.get_webview_window(LABEL_EPOCH_RESULT_CARD) {
        let size = card_size(&win, epoch_result_card_size);
        place(&win, size.width, size.height, m_pos.x + HUD_MARGIN, m_pos.y + top_reserved + HUD_MARGIN);
    }
}

/// Show or hide all HUD windows together, following
/// whether a session (a city being played) exists.
pub fn set_hud_visible(app: &AppHandle, visible: bool) {
    for label in HUD_WINDOW_LABELS {
        if let Some(win) = app.get_webview_window(label) {
            let _ = if visible { show_window(&win) } else { win.hide().map_err(|e| e.to_string()) };
        }
    }
    // WebView2 can lose the creation-time always_on_top
    // flag across hide()→show(); reapply it whenever shown.
    if visible {
        reassert_topmost(app);
    }
}

/// Reassert topmost for all visible Tauri windows (HUD panels, hint bar, popups, etc.).
///
/// Setting topmost once at creation is insufficient: when
/// Unity enters the foreground as fullscreen (borderless
///   covering the monitor), the shell can raise it above
/// topmost UI; WebView2 can also lose topmost across hide()→show().
///
/// Do not use `set_always_on_top(true)`. tao skips `SetWindowPos` if the flag is
/// unchanged, so windows already marked topmost cannot recover from being sent
/// behind Unity. Call `SetWindowPos(HWND_TOPMOST)` directly on each HWND instead.
///
/// Preserve relative window stacking. `HWND_TOPMOST` inserts at the
/// front of the topmost band, so apply in current Z-order from back to
/// front (preserving popup ordering and popups above HUD). This is
/// idempotent and cheap; call on each focus change or Unity recovery notification.
pub fn reassert_topmost(app: &AppHandle) {
    #[cfg(target_os = "windows")]
    {
        use std::collections::HashSet;
        use windows_sys::Win32::UI::WindowsAndMessaging::{
            GetTopWindow, GetWindow, IsWindowVisible, SetWindowPos, GW_HWNDNEXT, HWND_TOPMOST,
            SWP_NOACTIVATE, SWP_NOMOVE, SWP_NOSIZE,
        };

        // HWND set for our visible windows (exclude hidden windows).
        let mut targets: HashSet<isize> = HashSet::new();
        for win in app.webview_windows().values() {
            if let Ok(hwnd) = win.hwnd() {
                let hwnd = hwnd.0 as *mut core::ffi::c_void;
                if unsafe { IsWindowVisible(hwnd) } != 0 {
                    targets.insert(hwnd as isize);
                }
            }
        }
        if targets.is_empty() {
            return;
        }

        // Walk desktop top-level windows from front to back, collecting only our windows.
        let mut ordered: Vec<isize> = Vec::with_capacity(targets.len());
        let mut cursor = unsafe { GetTopWindow(std::ptr::null_mut()) };
        while !cursor.is_null() {
            if targets.contains(&(cursor as isize)) {
                ordered.push(cursor as isize);
            }
            cursor = unsafe { GetWindow(cursor, GW_HWNDNEXT) };
        }

        // Collected front to back; applying in reverse order preserves relative stacking.
        // Keep the HUD guide overlay above every other window while it is shown.
        let guide_hwnd = app
            .get_webview_window(crate::hud_guide::LABEL)
            .and_then(|win| win.hwnd().ok())
            .map(|hwnd| hwnd.0 as isize);
        let mut stack: Vec<isize> = ordered.into_iter().rev().collect();
        if let Some(pos) = guide_hwnd.and_then(|g| stack.iter().position(|&h| h == g)) {
            let guide = stack.remove(pos);
            stack.push(guide);
        }
        for hwnd in stack {
            unsafe {
                SetWindowPos(
                    hwnd as *mut core::ffi::c_void,
                    HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
                );
            }
        }
    }
    #[cfg(target_os = "macos")]
    {
        panel::reassert_topmost(app);
    }
    #[cfg(not(any(target_os = "windows", target_os = "macos")))]
    {
        for win in app.webview_windows().values() {
            let _ = win.set_always_on_top(true);
        }
    }
}

/// Hide/restore Tauri windows with DWM cloaking without changing show/hide state.
///
/// Use while the player hides the UI from Unity's toolbar and during interior presentations. Without changing visibility state, normal
/// opening/closing continues while cloaked; restoring reveals only windows currently open.
/// `keep_window_types` lists popup window types that stay visible while HUD and unrelated popups
/// remain cloaked (e.g. mayor's office letter, name input, and insignia editor).
/// macOS has no cloaking; setting the alpha to 0 hides a window and also lets clicks pass through it.
pub fn set_ui_cloaked(app: &AppHandle, state: &SharedState, cloaked: bool, keep_window_types: Vec<String>) {
    {
        let mut guard = state.lock();
        guard.ui_cloaked = cloaked;
        guard.ui_cloak_keep_types = if cloaked { keep_window_types } else { Vec::new() };
    }
    reapply_ui_cloak(app, state);
    if !cloaked {
        crate::start_post_intro_guides_if_due(app, state);
    }
}

/// Reapply the active UI cloak state to all existing windows. Called whenever a popup opens or is
/// repurposed so allowed windows are immediately uncloaked while others follow the active cloak.
pub fn reapply_ui_cloak(app: &AppHandle, state: &SharedState) {
    let (cloaked, kept_labels): (bool, std::collections::HashSet<String>) = {
        let guard = state.lock();
        if !guard.ui_cloaked {
            (false, std::collections::HashSet::new())
        } else {
            let mut labels: std::collections::HashSet<String> = guard
                .open_windows
                .values()
                .filter(|w| !w.hidden && guard.ui_cloak_keep_types.iter().any(|k| k == &w.window_type))
                .map(|w| w.label.clone())
                .collect();
            // 常駐ウィンドウはポップアップの管理表に載らない。
            for label in ["tips", "tutorial"] {
                if guard.ui_cloak_keep_types.iter().any(|k| k == label) {
                    labels.insert(label.to_string());
                }
            }
            (true, labels)
        }
    };

    #[cfg(target_os = "windows")]
    {
        use windows_sys::Win32::Graphics::Dwm::{DwmSetWindowAttribute, DWMWA_CLOAK};

        for (label, win) in app.webview_windows() {
            let hide = cloaked && !kept_labels.contains(&label);
            let value: i32 = hide.into();
            if let Ok(hwnd) = win.hwnd() {
                unsafe {
                    DwmSetWindowAttribute(
                        hwnd.0 as *mut core::ffi::c_void,
                        DWMWA_CLOAK as u32,
                        &value as *const i32 as *const core::ffi::c_void,
                        std::mem::size_of::<i32>() as u32,
                    );
                }
            }
        }
    }
    #[cfg(target_os = "macos")]
    {
        use tauri_nspanel::ManagerExt;

        let handle = app.clone();
        let kept_for_mac = kept_labels.clone();
        let _ = app.run_on_main_thread(move || {
            for label in handle.webview_windows().keys() {
                let hide = cloaked && !kept_for_mac.contains(label);
                if let Ok(panel) = handle.get_webview_panel(label) {
                    panel.set_alpha_value(if hide { 0.0 } else { 1.0 });
                }
            }
        });
    }
    if !cloaked || !kept_labels.is_empty() {
        reassert_topmost(app);
    }
}

/// Match icon panel height to React's measurement. Rust
/// cannot know how scenario mode changes icon count; React
/// reports each content height change to prevent transparent margins.
pub fn resize_icon_panel(app: &AppHandle, state: &SharedState, height: f64) {
    let monitor_index = {
        let mut guard = state.lock();
        guard.icon_panel_height = Some(height);
        guard.current_monitor_index
    };
    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();
    layout_hud_windows(app, &monitors, monitor_index, Some(height), None, None, None, None, None);
}

/// Height occupied by the bottom-right system tray; right side panels and notifications avoid this area.
/// Use the tray's current height, which grows with the unverified label. The centered cockpit does not overlap the right panel.
pub fn hud_right_bottom_reserved(app: &AppHandle) -> f64 {
    let height = app
        .get_webview_window(LABEL_SYSTEM_TRAY)
        .and_then(|win| {
            let scale = win.scale_factor().ok()?;
            Some(win.inner_size().ok()?.to_logical::<f64>(scale).height)
        })
        .filter(|h| *h > 1.0)
        .unwrap_or(SYSTEM_TRAY_HEIGHT);
    height + HUD_MARGIN
}

/// Update system tray size to React's measurement and realign at the bottom right.
pub fn resize_system_tray(app: &AppHandle, state: &SharedState, width: f64, height: f64) {
    let (monitor_index, icon_panel_height) = {
        let guard = state.lock();
        (guard.current_monitor_index, guard.icon_panel_height)
    };
    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();
    layout_hud_windows(app, &monitors, monitor_index, icon_panel_height, Some(LogicalSize::new(width, height)), None, None, None, None);
}

/// Fit the cockpit to its measured content and realign at the bottom center.
pub fn resize_cockpit(app: &AppHandle, state: &SharedState, width: f64, height: f64) {
    let (monitor_index, icon_panel_height) = {
        let guard = state.lock();
        (guard.current_monitor_index, guard.icon_panel_height)
    };
    let monitors = app.available_monitors().unwrap_or_default();
    layout_hud_windows(app, &monitors, monitor_index, icon_panel_height, None, Some(LogicalSize::new(width, height)), None, None, None);
}

/// Fit the citizen voice window to the measured card (0 while there is no card) and realign at the top right.
pub fn resize_citizen_voice(app: &AppHandle, state: &SharedState, width: f64, height: f64) {
    let (monitor_index, icon_panel_height) = {
        let guard = state.lock();
        (guard.current_monitor_index, guard.icon_panel_height)
    };
    let monitors = app.available_monitors().unwrap_or_default();
    layout_hud_windows(app, &monitors, monitor_index, icon_panel_height, None, None, Some(LogicalSize::new(width, height)), None, None);
}

/// Fit the epoch result card window to the measured card (0 while there is no card) and realign at the top left.
pub fn resize_epoch_result_card(app: &AppHandle, state: &SharedState, width: f64, height: f64) {
    let (monitor_index, icon_panel_height) = {
        let guard = state.lock();
        (guard.current_monitor_index, guard.icon_panel_height)
    };
    let monitors = app.available_monitors().unwrap_or_default();
    layout_hud_windows(app, &monitors, monitor_index, icon_panel_height, None, None, None, Some(LogicalSize::new(width, height)), None);
}

/// Fit the display tray to its measured buttons and missing-facility cards and realign at the bottom left.
pub fn resize_display_tray(app: &AppHandle, state: &SharedState, width: f64, height: f64) {
    let (monitor_index, icon_panel_height) = {
        let guard = state.lock();
        (guard.current_monitor_index, guard.icon_panel_height)
    };
    let monitors = app.available_monitors().unwrap_or_default();
    layout_hud_windows(app, &monitors, monitor_index, icon_panel_height, None, None, None, None, Some(LogicalSize::new(width, height)));
}

/// Whether the layout is docked to a screen edge. Docked windows
/// do not remember positions; layout calculation repositions them.
fn is_docked_layout(layout: &WindowLayout) -> bool {
    !matches!(layout, WindowLayout::Default)
}

/// Update the saved geometry entry for `window_type`.
///
/// Skip recording while the top tutorial subtitle bar is visible so heights narrowed to fit below the
/// bar never carry over into normal play or overwrite previously remembered sizes. For freely placed
/// windows, initialize position when creating a new entry even on resize-only events so reopening
/// never jumps to (0, 0).
fn update_saved_geometry(
    saved_geometries: &mut std::collections::HashMap<String, WindowGeometry>,
    window_type: String,
    size: LogicalSize<f64>,
    pos: Option<PhysicalPosition<i32>>,
    is_docked: bool,
    record_position: bool,
    tutorial_visible: bool,
) {
    if tutorial_visible {
        return;
    }
    let is_new = !saved_geometries.contains_key(&window_type);
    let entry = saved_geometries.entry(window_type).or_default();
    entry.width = size.width;
    entry.height = size.height;
    if !is_docked && (record_position || is_new) {
        if let Some(p) = pos {
            entry.x = p.x;
            entry.y = p.y;
        }
    }
}

/// Remember the window's current size (and position when needed) in state.
///
/// Retained only for the current process, never persisted.
/// Update position only when `record_position == true` and
/// not docked. Always update size. Exclude maximized windows
/// because their geometry is not meaningful for restoration, and
/// skip recording while the top tutorial subtitle bar is visible.
pub fn record_window_geometry(app: &AppHandle, state: &SharedState, label: &str, record_position: bool) {
    let tutorial_visible = is_tutorial_visible(app);
    if tutorial_visible {
        return;
    }

    let (window_type, is_docked) = {
        let guard = state.lock();
        let Some(window) = guard.open_windows.get(label) else {
            return;
        };
        let wt = window.window_type.clone();
        let def = guard.registry.get(&wt);
        if def.is_some_and(|d| d.headless) {
            return;
        }
        let docked = def.map(|d| is_docked_layout(&d.layout)).unwrap_or(false);
        (wt, docked)
    };

    let Some(win) = app.get_webview_window(label) else {
        return;
    };

    // Do not remember maximized geometry.
    if win.is_maximized().unwrap_or(false) {
        return;
    }

    let scale = win.scale_factor().unwrap_or(1.0);
    // Remember size using the inner client area. Restoration uses inner_size /
    // set_size, so remembering outer size would add frame thickness on every reopening
    // (even undecorated resizable windows have invisible resize borders). Remember the
    // client position for the same reason, since `Placement` places the client area.
    let Some(size) = win.inner_size().map(|s| s.to_logical::<f64>(scale)).ok() else {
        return;
    };

    // For docked layouts, update size only. Remember positions in physical coordinates (`WindowGeometry`).
    let pos = if !is_docked {
        win.inner_position().ok()
    } else {
        None
    };

    let mut guard = state.lock();
    update_saved_geometry(
        &mut guard.saved_geometries,
        window_type,
        size,
        pos,
        is_docked,
        record_position,
        tutorial_visible,
    );
}

/// Calculate popup placement (size and position) by layout type.
///
/// Shared logic for new window creation, hidden-window reuse, and destination
/// changes. Centralized layout calculation applies identical positions/sizes on every path.
///
/// When the destination monitor contains the HUD, docked layouts avoid persistent HUD areas (left icon
/// panel, bottom-center cockpit, bottom-right system tray, and the top tutorial subtitle bar while visible).
/// Shift left docks by `HUD_LEFT_RESERVED`, top edges by `top_reserved`, and subtract reserved bottom height.
/// The top-right citizen voice and the display tray's missing-facility cards are not avoided: they need not stay
/// visible, so docked panels cover them. In multi-display mode on a monitor without HUD, use the full screen edges.
///
/// Docked layouts (LeftPanel/RightPanel/BottomCenter/LeftTop/RightTop)
///   derive position from monitor data; saved_geometry overrides size only.
/// Free layout (Default) restores saved_geometry position and size within the work area.
///   Otherwise, use width_ratio/height_ratio or definition.width/height for size
///   and place at payload.params.preferred_position or the destination monitor center.
///
/// If no monitor is available, fall back to the definition's size at (0,0).
fn compute_window_geometry(
    definition: &WindowDefinition,
    payload: &OpenWindowPayload,
    saved_geometry: Option<WindowGeometry>,
    target: &PopupTarget,
) -> Placement {
    let top_reserved = if target.has_hud { target.top_reserved } else { 0.0 };
    requested_window_geometry(definition, payload, saved_geometry, target)
        .fit_to_monitor_with_top(target.monitor.as_ref(), top_reserved)
}

fn requested_window_geometry(
    definition: &WindowDefinition,
    payload: &OpenWindowPayload,
    saved_geometry: Option<WindowGeometry>,
    target: &PopupTarget,
) -> Placement {
    let monitor = target.monitor.as_ref();
    let (top_reserved, left_reserved, bottom_reserved, right_bottom_reserved) = if target.has_hud {
        (target.top_reserved, HUD_LEFT_RESERVED, HUD_BOTTOM_RESERVED, target.right_bottom_reserved)
    } else {
        (0.0, 0.0, 0.0, 0.0)
    };

    if definition.layout == WindowLayout::LeftPanel
        || definition.layout == WindowLayout::LeftPanelNarrow
    {
        // Left side panel: fill the height beside the icon panel (and below any active tutorial bar).
        if let Some(monitor) = monitor {
            let scale = monitor.scale_factor();
            let m_size = monitor.size().to_logical::<f64>(scale);
            let m_pos = monitor.position().to_logical::<f64>(scale);

            let margin = HUD_MARGIN;
            // Use the layout's default width ratio unless the definition supplies
            // width_ratio; content density can require different widths even within left-docked layouts.
            let default_ratio = if definition.layout == WindowLayout::LeftPanelNarrow {
                0.2
            } else {
                0.4
            };
            let width_ratio = definition
                .width_ratio
                .filter(|r| *r > 0.0)
                .unwrap_or(default_ratio);
            let computed_width = (m_size.width * width_ratio).round();
            let computed_height = (m_size.height - top_reserved - bottom_reserved - margin * 2.0).max(100.0);

            // Prefer remembered size when available (position follows the layout), clamped to available height.
            let panel_width = saved_geometry.map(|g| g.width).unwrap_or(computed_width);
            let panel_height = saved_geometry.map(|g| g.height.min(computed_height)).unwrap_or(computed_height);

            return Placement::on_monitor(
                Some(monitor),
                LogicalSize::new(panel_width, panel_height),
                LogicalPosition::new(m_pos.x + left_reserved + margin, m_pos.y + top_reserved + margin),
            );
        }
    } else if definition.layout == WindowLayout::RightPanel {
        // Right side panel: fill the height at the monitor's right edge (and below any active tutorial bar).
        if let Some(monitor) = monitor {
            let scale = monitor.scale_factor();
            let m_size = monitor.size().to_logical::<f64>(scale);
            let m_pos = monitor.position().to_logical::<f64>(scale);

            let margin = HUD_MARGIN;
            let computed_width = (m_size.width * 0.20).round();
            let computed_height = (m_size.height - top_reserved - right_bottom_reserved - margin * 2.0).max(100.0);

            // Prefer remembered size when available. Right-edge placement depends on width.
            let panel_width = saved_geometry.map(|g| g.width).unwrap_or(computed_width);
            let panel_height = saved_geometry.map(|g| g.height.min(computed_height)).unwrap_or(computed_height);

            return Placement::on_monitor(
                Some(monitor),
                LogicalSize::new(panel_width, panel_height),
                LogicalPosition::new(
                    m_pos.x + m_size.width - panel_width - margin,
                    m_pos.y + top_reserved + margin,
                ),
            );
        }
    } else if definition.layout == WindowLayout::BottomCenter {
        // Bottom-center panel: use the specified monitor width ratio (55%
        // when unset) and registry height. Place directly above the cockpit.
        if let Some(monitor) = monitor {
            let scale = monitor.scale_factor();
            let m_size = monitor.size().to_logical::<f64>(scale);
            let m_pos = monitor.position().to_logical::<f64>(scale);

            let margin = HUD_MARGIN;
            let width_ratio = definition.width_ratio.unwrap_or(0.55);
            let computed_width = (m_size.width * width_ratio).round();
            let computed_height = definition.height as f64;

            // Prefer remembered size when available (position follows bottom-center layout).
            let panel_width = saved_geometry.map(|g| g.width).unwrap_or(computed_width);
            let panel_height = saved_geometry.map(|g| g.height).unwrap_or(computed_height);

            let x = m_pos.x + (m_size.width - panel_width) / 2.0;
            let y = m_pos.y + m_size.height - bottom_reserved - panel_height - margin;

            return Placement::on_monitor(
                Some(monitor),
                LogicalSize::new(panel_width, panel_height),
                LogicalPosition::new(x, y),
            );
        }
    } else if definition.layout == WindowLayout::LeftTop {
        // Top-left placement: beside the icon panel at the screen top (below any active tutorial bar), using registry size.
        if let Some(monitor) = monitor {
            let scale = monitor.scale_factor();
            let m_pos = monitor.position().to_logical::<f64>(scale);
            let m_size = monitor.size().to_logical::<f64>(scale);

            let margin = HUD_MARGIN;
            let max_h = (m_size.height - top_reserved - bottom_reserved - margin * 2.0).max(100.0);
            // Prefer remembered size when available (position follows top-left layout).
            let w = saved_geometry.map(|g| g.width).unwrap_or(definition.width as f64);
            let h = saved_geometry.map(|g| g.height).unwrap_or(definition.height as f64).min(max_h);

            return Placement::on_monitor(
                Some(monitor),
                LogicalSize::new(w, h),
                LogicalPosition::new(m_pos.x + left_reserved + margin, m_pos.y + top_reserved + margin),
            );
        }
    } else if definition.layout == WindowLayout::RightTop {
        // Top-right placement: use registry size with margins from the
        // top/right edges (below any active tutorial bar). Intended for windows such as the 2D path shape editor
        // used alongside the left placement panel, keeping the 3D view center clear.
        if let Some(monitor) = monitor {
            let scale = monitor.scale_factor();
            let m_pos = monitor.position().to_logical::<f64>(scale);
            let m_size = monitor.size().to_logical::<f64>(scale);

            let margin = HUD_MARGIN;
            // Default size: use width_ratio of monitor width if specified; without height_ratio, make a
            // square (clamped to work area height excluding the cockpit and tutorial bar). Without ratios, use registry dimensions.
            let work_h = (m_size.height - top_reserved - bottom_reserved - margin * 2.0).max(200.0);
            let (default_w, default_h) = match definition.width_ratio {
                Some(rw) if rw > 0.0 => {
                    let w = (m_size.width * rw).round();
                    let h = match definition.height_ratio {
                        Some(rh) if rh > 0.0 => (work_h * rh).round(),
                        _ => w.min(work_h),
                    };
                    (w, h)
                }
                _ => (definition.width as f64, definition.height as f64),
            };
            let w = saved_geometry.map(|g| g.width).unwrap_or(default_w);
            let h = saved_geometry.map(|g| g.height.min(work_h)).unwrap_or(default_h);

            return Placement::on_monitor(
                Some(monitor),
                LogicalSize::new(w, h),
                LogicalPosition::new(m_pos.x + m_size.width - w - margin, m_pos.y + top_reserved + margin),
            );
        }
    } else {
        // Free placement starts from the remembered client rectangle when available.
        if let Some(geo) = saved_geometry {
            return Placement {
                size: LogicalSize::new(geo.width, geo.height),
                position: PhysicalPosition::new(geo.x, geo.y),
            };
        }

        let (win_w, win_h) = match (
            definition.width_ratio,
            definition.height_ratio,
            monitor,
        ) {
            (Some(rw), Some(rh), Some(monitor)) if rw > 0.0 && rh > 0.0 => {
                let scale = monitor.scale_factor();
                let m_size = monitor.size().to_logical::<f64>(scale);
                let work_h = (m_size.height - top_reserved - bottom_reserved).max(100.0);
                ((m_size.width * rw).round(), (work_h * rh).round())
            }
            _ => (definition.width as f64, definition.height as f64),
        };

        // Use an explicit parent-specified position if supplied; otherwise center on the destination monitor below any tutorial bar.
        let centered = || match monitor {
            Some(monitor) => {
                let scale = monitor.scale_factor();
                let area = monitor.work_area();
                let m_size = area.size.to_logical::<f64>(scale);
                let m_pos = area.position.to_logical::<f64>(scale);
                let monitor_pos = monitor.position().to_logical::<f64>(scale);
                let top_y = m_pos.y.max(monitor_pos.y + top_reserved);
                let avail_h = (m_pos.y + m_size.height - bottom_reserved - top_y).max(100.0);
                LogicalPosition::new(
                    m_pos.x + (m_size.width - win_w) / 2.0,
                    top_y + (avail_h - win_h) / 2.0,
                )
            }
            None => LogicalPosition::new(0.0, 0.0),
        };
        let pos = match payload.params.as_ref().and_then(|p| p.preferred_position.as_ref()) {
            Some(position) => match (position.x, position.y) {
                (Some(x), Some(y)) => LogicalPosition::new(x, y),
                _ => centered(),
            },
            None => centered(),
        };

        return Placement::on_monitor(monitor, LogicalSize::new(win_w, win_h), pos);
    }

    // Fallback when no monitor is available.
    Placement::on_monitor(
        None,
        LogicalSize::new(definition.width as f64, definition.height as f64),
        LogicalPosition::new(0.0, 0.0),
    )
}

fn next_popup_label() -> String {
    format!("popup-{}", NEXT_WINDOW_ID.fetch_add(1, Ordering::Relaxed))
}

fn popup_builder<'a>(app: &'a AppHandle, label: &str) -> WebviewWindowBuilder<'a, tauri::Wry, AppHandle> {
    WebviewWindowBuilder::new(app, label, WebviewUrl::App("index.html".into()))
        .decorations(false)
        .always_on_top(true)
        .focused(false)
        .visible(false)
}

/// 起動や子プロセスの準備を待たせず、先に生成したものから使えるようにする。
pub fn prewarm_popups(app: AppHandle, state: SharedState) {
    std::thread::spawn(move || {
        if !state.lock().shutdown.load(Ordering::Relaxed) {
            if let Err(error) = ensure_tips_window(&app, &state) {
                log::warn!("[tips] Prewarm failed: {error}");
            }
        }
        for _ in 0..3 {
            if state.lock().shutdown.load(Ordering::Relaxed) { break; }
            let label = next_popup_label();
            let window = match popup_builder(&app, &label).build() {
                Ok(window) => window,
                Err(error) => {
                    log::warn!("Popup prewarm failed: {error}");
                    break;
                }
            };
            let mut guard = state.lock();
            if guard.hidden_lru.len() >= MAX_HIDDEN_WINDOWS {
                drop(guard);
                dispose_window(&window, true);
                break;
            }
            guard.hidden_lru.push_front(label);
        }
    });
}

/// 非表示の枠を確保する操作と用途の登録を同じロック内で行い、同時に開く別の画面への二重割り当てを防ぐ。
fn assign_popup(guard: &mut AppState, payload: &OpenWindowPayload, definition: &WindowDefinition) -> String {
    let label = guard.hidden_lru.pop_back().unwrap_or_else(next_popup_label);
    let open_seq = guard.open_windows.get(&label).map_or(0, |w| w.open_seq + 1);
    guard.open_windows.insert(label.clone(), OpenWindowState {
        label: label.clone(),
        instance_key: make_instance_key(&payload.window_type, payload.entity.as_ref()),
        window_type: payload.window_type.clone(),
        title: definition.title.clone(),
        entity: payload.entity.clone(),
        params: serde_json::to_value(&payload.params).unwrap_or(Value::Null),
        hidden: false,
        awaiting_render: !definition.headless,
        open_seq,
    });
    label
}

pub async fn open_window(app: AppHandle, state: SharedState, payload: OpenWindowPayload) -> Result<(), String> {
    let instance_key = make_instance_key(&payload.window_type, payload.entity.as_ref());
    let (definition, existing) = {
        let mut guard = state.lock();
        let definition = guard.registry.get(&payload.window_type).cloned()
            .ok_or_else(|| format!("unknown window_type: {}", payload.window_type))?;
        let existing = guard.open_windows.values()
            .find(|w| w.instance_key == instance_key)
            .map(|w| (w.label.clone(), w.hidden));
        // 排他処理で別の画面を閉じても、再表示する枠が上限超過で破棄されないよう先に確保する。
        if let Some((label, true)) = &existing {
            guard.hidden_lru.retain(|l| l != label);
        }
        (definition, existing)
    };

    if let Some((label, was_hidden)) = existing {
        let has_extra = payload.params.as_ref().and_then(|p| p.extra.as_ref()).is_some_and(|v| !v.is_null());
        if was_hidden {
            apply_mutex_rules(&app, &state, &payload.window_type)?;
        } else if has_extra {
            cleanup_edit_window(&app, &state, &payload.window_type);
        }
        let focus = {
            let mut guard = state.lock();
            let Some(w) = guard.open_windows.get_mut(&label) else { return Ok(()) };
            // 表示中の画面への単純なフォーカス要求では編集中の内容を保持する。
            if was_hidden || has_extra {
                w.open_seq += 1;
            }
            if was_hidden {
                w.hidden = false;
                w.awaiting_render = !definition.headless;
            }
            w.entity = payload.entity.clone();
            w.params = serde_json::to_value(&payload.params).unwrap_or(Value::Null);
            !w.awaiting_render && !definition.headless
        };
        if let Some(window) = app.get_webview_window(&label) {
            // Recompute placement when reopening a hidden window so geometry reflects current
            // constraints (such as the top tutorial subtitle bar appearing or disappearing).
            if was_hidden && !definition.headless {
                let saved = state.lock().saved_geometries.get(&payload.window_type).copied();
                let placement = compute_window_geometry(&definition, &payload, saved, &popup_target(&app, &state));
                // Restoring a maximized window shows it while still hidden; wait until popup_rendered.
                if !window.is_maximized().unwrap_or(false) {
                    placement.apply(&window);
                }
            }
            if focus {
                show_popup(&window, &state)?;
            }
            send_popup_context(&window, &state)?;
        }
    } else {
        apply_mutex_rules(&app, &state, &payload.window_type)?;
        let label = assign_popup(&mut state.lock(), &payload, &definition);
        let saved = state.lock().saved_geometries.get(&payload.window_type).copied();
        let placement = compute_window_geometry(&definition, &payload, saved, &popup_target(&app, &state));
        if let Some(window) = app.get_webview_window(&label) {
            let _ = window.set_title(&definition.title);
            if !definition.headless {
                let _ = window.set_resizable(definition.resizable);
                // 最大化の解除は非表示の窓を表示してしまうため、描画完了まで待つ。
                if !window.is_maximized().unwrap_or(false) {
                    placement.apply(&window);
                }
            }
            send_popup_context(&window, &state)?;
        } else {
            let builder = popup_builder(&app, &label).title(&definition.title).resizable(definition.resizable);
            if let Err(error) = build_placed(builder, placement, false) {
                state.lock().open_windows.remove(&label);
                return Err(error);
            }
        }
    }
    sync_system_menu_state(&state, false);
    Ok(())
}

fn send_popup_context(window: &WebviewWindow, state: &SharedState) -> Result<(), String> {
    let context = state.lock().to_context(window.label());
    if let Some(context) = context {
        window.emit_to(window.label(), "window-context-updated", context).map_err(|e| e.to_string())?;
    }
    Ok(())
}

fn show_popup(window: &WebviewWindow, state: &SharedState) -> Result<(), String> {
    show_window(window)?;
    if state.lock().ui_cloaked {
        reapply_ui_cloak(window.app_handle(), state);
    } else {
        reassert_topmost(window.app_handle());
    }
    focus_window(window);
    Ok(())
}

fn take_rendered_popup(guard: &mut AppState, label: &str, open_seq: u64) -> Option<WindowContextDto> {
    let w = guard.open_windows.get_mut(label)?;
    if w.hidden || !w.awaiting_render || w.open_seq != open_seq { return None; }
    w.awaiting_render = false;
    guard.to_context(label)
}

/// 非表示中に閉じたり転用したりした画面の遅延ロードが終わっても、前の世代を表示しない。
pub fn popup_rendered(window: &WebviewWindow, state: &SharedState, open_seq: u64) -> Result<(), String> {
    let Some(context) = take_rendered_popup(&mut state.lock(), window.label(), open_seq) else { return Ok(()) };
    if window.is_maximized().unwrap_or(false) {
        let target = popup_target(window.app_handle(), state);
        if !context.definition.maximized || !is_on_monitor(window, target.monitor.as_ref()) {
            let saved = state.lock().saved_geometries.get(&context.window_type).copied();
            let payload = OpenWindowPayload {
                window_type: context.window_type,
                entity: context.entity,
                params: serde_json::from_value(context.params).ok(),
            };
            place_popup(window, compute_window_geometry(&context.definition, &payload, saved, &target), context.definition.maximized);
        }
    } else if context.definition.maximized {
        let _ = window.maximize();
    }
    show_popup(window, state)
}

/// Place a popup. Move maximized windows to their destination before maximizing
/// (maximization uses the current monitor). Restoring a maximized window shows it
/// even if hidden, so do not use this for maximized windows that must remain hidden.
fn place_popup<R: Runtime>(window: &WebviewWindow<R>, placement: Placement, maximized: bool) {
    let _ = window.unmaximize();
    placement.apply(window);
    if maximized {
        let _ = window.maximize();
    }
}

/// Whether the window is on `monitor`. Return true if either is unavailable to avoid repositioning.
fn is_on_monitor<R: Runtime>(window: &WebviewWindow<R>, monitor: Option<&Monitor>) -> bool {
    match (window.current_monitor().ok().flatten(), monitor) {
        (Some(current), Some(target)) => current.position() == target.position(),
        _ => true,
    }
}

/// Windows that restore Unity's normal mode when closed (editing
/// windows). Include both Unity editing states (`STATE_*`) and
/// temporary 3D display replacements (public transport
/// list/creation). Restoring the display requires Unity's
/// `STATE_NORMAL`; omission leaves the replacement visible after closing.
/// Hiding a window does not unmount React, so cleanup cannot be left to the panel.
///
/// Unity has only one editing state, so these types must not coexist. Add mutual exclusions
/// against every listed type in `window-mutex-groups.json` when adding a type here.
/// Otherwise an earlier panel remains open with its state overwritten; the tests below check this.
///
/// Exclude district editing (STATE_EDIT_ZONE) and bulldozer (STATE_REMOVE_OBJECTS): they are HUD toggles without windows,
/// and the HUD sends STATE_NORMAL when toggled off. Also exclude zone_detail, which only displays data without changing state.
const EDIT_MODE_WINDOW_TYPES: &[&str] = &[
    "parcel_creation",
    "path_build",
    "building_construction",
    "resource_edit",
    "prop_placement",
    "transit_management",
    "transit_creation",
    // Building selection overrides the input preset (MODE_PICK_BUILDING). Restore it even when closed while awaiting a selection.
    "agent_creation",
    "grading",
    "suburb_edit",
];

/// 都市を切り替えたら同期・花火・描き直しの待機を解放する。UIは実行IDの失効を確認し、古い計算や結果表示へ進まない。
pub fn cancel_epoch_presentation(app: &AppHandle, state: &SharedState) {
    let id = state.lock().epoch_presentation_id.clone();
    if let Some(id) = id {
        finish_epoch_presentation(app, state, &id);
        let _ = app.emit("epoch:ready", json!({"id": id}));
        let _ = app.emit("epoch:fireworks_done", json!({"id": id}));
        let _ = app.emit("epoch:redrawn", json!({"id": null}));
    }
}

/// Return the controls once the epoch's result is on screen. The presentation (achievements, then the sunrise) goes on.
pub fn unlock_epoch(app: &AppHandle, state: &SharedState, id: &str) {
    {
        let mut guard = state.lock();
        if guard.epoch_presentation_id.as_deref() != Some(id) || guard.epoch_unlocked { return; }
        guard.epoch_unlocked = true;
    }
    if state.lock().graphic_connected {
        if let Err(error) = ipc::send_ui_action(state, "".into(), None, "epoch:unlocked".into(), json!({"id": id})) {
            log::error!("epoch unlock: {error}");
        }
    }
    let _ = app.emit("epoch:executing", json!({"executing": false}));
}

pub fn finish_epoch_presentation(app: &AppHandle, state: &SharedState, id: &str) {
    let (connected, unlocked) = {
        let mut guard = state.lock();
        if guard.epoch_presentation_id.as_deref() != Some(id) { return; }
        guard.epoch_presentation_id = None;
        (guard.graphic_connected, std::mem::take(&mut guard.epoch_unlocked))
    };
    if connected {
        if let Err(error) = ipc::send_ui_action(state, "".into(), None, "epoch:executing".into(), json!({"executing": false})) {
            log::error!("epoch presentation finish: {error}");
        }
    }
    if !unlocked {
        let _ = app.emit("epoch:executing", json!({"executing": false}));
    }
}

/// Synchronize whether the system menu (`save_load`) is visible to Unity.
/// Sends `system:menu_state` only on changes unless `force` is true (used when Unity connects).
pub fn sync_system_menu_state(state: &SharedState, force: bool) {
    let open = {
        let mut guard = state.lock();
        let open = is_system_menu_open(&guard.open_windows);
        if !force && guard.system_menu_open == open {
            return;
        }
        guard.system_menu_open = open;
        open
    };
    let _ = ipc::send_ui_action(
        state,
        "save_load".to_string(),
        None,
        "system:menu_state".to_string(),
        json!({ "open": open }),
    );
}

fn is_system_menu_open(open_windows: &std::collections::HashMap<String, OpenWindowState>) -> bool {
    open_windows
        .values()
        .any(|w| !w.hidden && w.window_type == "save_load")
}

/// 編集系ウィンドウを閉じる・または別オプションで開き直す前に Unity の編集状態と従属ウィンドウを片付ける。
fn cleanup_edit_window(app: &AppHandle, state: &SharedState, wt: &str) {
    if !EDIT_MODE_WINDOW_TYPES.contains(&wt) {
        return;
    }
    let _ = ipc::send_ui_action(
        state,
        wt.to_string(),
        None,
        "world:change_state".to_string(),
        json!({ "state": "STATE_NORMAL" }),
    );
    if wt == "path_build" {
        let _ = ipc::send_ui_action(
            state,
            wt.to_string(),
            None,
            "view:set_grid".to_string(),
            json!({ "mode": "off" }),
        );
        let _ = ipc::send_ui_action(
            state,
            wt.to_string(),
            None,
            "world:clear_highlights".to_string(),
            json!({ "source": "path_build" }),
        );
        close_windows_by_type(app, state, "path_shape_editor");
    }
    if wt == "building_construction" {
        let _ = ipc::send_ui_action(
            state,
            wt.to_string(),
            None,
            "world:clear_highlights".to_string(),
            json!({ "source": "building_construction" }),
        );
        close_windows_by_type(app, state, "building_footprint_editor");
    }
}

pub fn close_window_by_label(app: &AppHandle, state: &SharedState, label: &str) -> Result<(), String> {
    // Fetch the window type first to make the intent explicit (it remains accessible after marking hidden).
    let window_type = {
        let guard = state.lock();
        guard.open_windows.get(label).map(|w| w.window_type.clone())
    };
    let entity_id: Option<i64> = {
        let guard = state.lock();
        guard
            .open_windows
            .get(label)
            .and_then(|w| w.entity.as_ref())
            .and_then(|e| e.id.as_ref())
            .and_then(|id| id.parse::<i64>().ok())
    };

    // For idempotency, do nothing if the entry is missing or
    // already hidden awaiting reuse. Subsequent calls return early here.
    let should_close = {
        let guard = state.lock();
        guard
            .open_windows
            .get(label)
            .map(|w| !w.hidden)
            .unwrap_or(false)
    };
    if !should_close {
        return Ok(());
    }

    // Return to STATE_NORMAL when an editing window closes. Exclusive closing
    // caused by opening another editing window sends this before the new
    // window appears, so it does not overwrite the new panel's editing state on
    // mount. Each UI panel switches to planned view when its construction
    // confirmation button is pressed; do not send view:change_view unconditionally here.
    if let Some(ref wt) = window_type {
        if EDIT_MODE_WINDOW_TYPES.contains(&wt.as_str()) {
            cleanup_edit_window(app, state, wt);
        } else if wt == "display_options" {
            // 非表示で再利用する場合も、道路・建物の一時的な色分けを終了する。
            if let Err(error) = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "view:restore_preset".to_string(),
                json!({ "preset": "display_colors" }),
            ) {
                eprintln!("表示オプションの色分けの解除に失敗しました: {error}");
            }
        } else if wt == "agent_detail" {
            // When the agent detail panel closes, clear terminal highlights. Unity
            // returns to normal only in connector editing mode (STATE_EDIT_CONNECTOR).
            // Detail panels can coexist with editing windows; sending STATE_NORMAL would
            // also terminate a later building construction or other state, as with path_detail.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "edit_connector:hide".to_string(),
                json!({}),
            );
        } else if wt == "parcel_detail" {
            // When the parcel detail panel closes, clear road access display and
            // expansion previews, and release the parcel outline display preset.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "parcel:hide_front_path".to_string(),
                json!({}),
            );
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "edit_parcel:update_preview".to_string(),
                json!({ "mode": "merge", "preview_polygons": [], "original_polygon": null }),
            );
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "view:restore_preset".to_string(),
                json!({ "preset": "parcel_detail" }),
            );
        } else if wt == "road_detail" {
            // When a road detail panel closes, clear its 3D highlight band and end
            // section editing for this road. The window only hides awaiting reuse and
            // React does not unmount, so send explicitly here, as with path_detail.
            // Multiple road detail windows may coexist; include the closed road's
            // road_id. Unity ignores edit_road:cancel when not editing sections or when
            // editing a different road, avoiding cancellation of edits in another detail panel.
            let params = match entity_id {
                Some(id) => json!({ "road_id": id }),
                None => json!({}),
            };
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "world:clear_road_focus".to_string(),
                params.clone(),
            );
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "edit_road:cancel".to_string(),
                params,
            );
            // Also notify the closing panel to clear its section editing display and hint bar
            // guidance (it remains mounted while hidden and has no other way to detect closing).
            let _ = app.emit_to(label, "road:panel_closing", json!({}));
        } else if wt == "path_rebuild" {
            // When the rebuild panel closes, put the previewed road back and clear its interference
            // highlights. The window only hides awaiting reuse, so React unmount cleanup does not run.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "path_rebuild:clear_preview".to_string(),
                json!({}),
            );
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "world:clear_highlights".to_string(),
                json!({ "source": "path_rebuild" }),
            );
        } else if wt == "path_detail" {
            // When the path detail panel closes, clear interference highlights for
            // paths awaiting construction. The window only hides awaiting reuse and
            // React unmount cleanup does not run, so the close handler sends explicitly.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "world:clear_highlights".to_string(),
                json!({ "source": "path_detail" }),
            );
            // End path merge/split target selection and return to normal if active. Leaving
            // this to the panel would keep selection mode active and block 3D input because
            // unmount cleanup does not run. Unity does nothing if selection mode is inactive.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "edit_path:cancel_topology_edit".to_string(),
                json!({}),
            );
        } else if wt == "asset_manager" {
            // Release any cached 3D preview building in Unity when the asset manager closes (hidden for reuse).
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "asset_manager:preview_close".to_string(),
                json!({}),
            );
        } else if wt == "aerial_capture" {
            // Closing the progress window (cancel button, close button, or Escape) cancels the capture. Unity ignores it after the end.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "aerial:cancel".to_string(),
                json!({}),
            );
        } else if wt == "vehicle_detail" {
            // Closing the vehicle panel ends the ride and lets the clicked car return to normal traffic.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "vehicle:close".to_string(),
                json!({}),
            );
        } else if wt == "station_signs" {
            // Lets Unity take the keys back for walking.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "station:close".to_string(),
                json!({}),
            );
        } else if wt == "mayor_office_letter" {
            // Exit Unity's interior mode and close companion dialogs even when hidden by Escape (no React unmount).
            // Scope the exit to mayor_office so closing after switching directly to a household visit never closes that visit.
            let _ = ipc::send_ui_action(
                state,
                wt.clone(),
                None,
                "interior:exit".to_string(),
                json!({ "kind": "mayor_office" }),
            );
            let _ = app.emit("mayor-office:closing", json!({}));
        }
    }

    // Hide the window and mark it for reuse. Users often reopen the
    // same window type immediately after closing, so retain it to
    // avoid WebView2 startup cost (about 0.4 seconds). If hidden_lru
    // exceeds MAX_HIDDEN_WINDOWS, actually destroy the oldest windows first.
    let (labels_to_destroy, cancelled) = {
        let mut guard = state.lock();
        let mut to_destroy = Vec::new();
        // While over the limit, select the oldest window (LRU front) for destruction.
        while guard.hidden_lru.len() >= MAX_HIDDEN_WINDOWS {
            if let Some(old) = guard.hidden_lru.pop_front() {
                to_destroy.push(old);
            }
        }
        guard.hidden_lru.push_back(label.to_string());
        let cancelled = guard.open_windows.get_mut(label).and_then(|w| {
            w.hidden = true;
            std::mem::take(&mut w.awaiting_render).then_some(w.open_seq)
        });
        (to_destroy, cancelled)
    };

    // Actually close windows evicted by the LRU limit.
    // Their side effects (such as sending STATE_NORMAL)
    // already ran when first hidden; simply destroy them here.
    for old_label in labels_to_destroy {
        {
            let mut guard = state.lock();
            guard.open_windows.remove(&old_label);
        }
        if let Some(old_window) = app.get_webview_window(&old_label) {
            dispose_window(&old_window, false);
        }
    }

    // 読み込み中に閉じた編集画面が、非表示のままマウントされて編集を開始しないようにする。
    if let Some(open_seq) = cancelled {
        let _ = app.emit_to(label, "window-context-updated", json!({ "cancelled": true, "open_seq": open_seq }));
    }
    let focus_graphic = window_type.as_deref() == Some("confirm_dialog");
    if focus_graphic {
        // 確認モーダルを隠す前(まだフォアグラウンドの間)に Unity への前面化を許可する。
        ipc::allow_foreground_handoff();
    }
    if let Some(window) = app.get_webview_window(label) {
        let _ = window.hide();
    }
    if focus_graphic {
        // 確認モーダルははい・いいえ・閉じるのいずれで閉じても Unity へフォーカスを戻す。
        ipc::focus_graphic(state);
    }
    sync_system_menu_state(state, false);
    // Explicitly invalidate guide display conditions because reused WebViews do not unmount.
    let _ = app.emit_to("tutorial", "tutorial:window_visibility", serde_json::json!({
        "label": label, "window": window_type, "entity": entity_id, "visible": false
    }));
    // 閉じるのを待つ呼び出し元へ。閉じるボタンだけでなく、一括で閉じた場合も届く。
    let _ = app.emit("popup-closed", json!({ "window_type": window_type }));
    let _ = app.emit_to("hintbar", "hintbar:set-text", serde_json::json!({ "owner": label, "text": "" }));
    let _ = app.emit_to(LABEL_COCKPIT, "window:editing", serde_json::json!({ "owner": label, "editing": false }));
    crate::start_post_intro_guides_if_due(app, state);

    Ok(())
}

/// Close all visible windows of the specified type (hide for reuse). Do nothing if none are
/// open. Used to close dependent windows from another window's action, such as a confirmation button.
pub fn close_windows_by_type(app: &AppHandle, state: &SharedState, window_type: &str) {
    let labels: Vec<String> = {
        let guard = state.lock();
        guard
            .open_windows
            .values()
            .filter(|w| !w.hidden && w.window_type == window_type)
            .map(|w| w.label.clone())
            .collect()
    };
    for label in labels {
        let _ = close_window_by_label(app, state, &label);
    }
}

fn apply_mutex_rules(app: &AppHandle, state: &SharedState, window_type: &str) -> Result<(), String> {
    // Editing windows overwrite Unity's state, so also exclude persistent HUD modes (bulldozer/district editing).
    // Send here to clear them regardless of the opening entry point (HUD icons, detail panel Edit buttons,
    // etc.). The source of truth is `hud:mode_changed`, subscribed to by all HUD windows (`hud/hudMode.ts` in the UI).
    if EDIT_MODE_WINDOW_TYPES.contains(&window_type) {
        let _ = app.emit("hud:mode_changed", json!({ "mode": null }));
    }

    let blocked_types = {
        let guard = state.lock();
        guard.mutex_groups.get(window_type).cloned().unwrap_or_default()
    };

    if blocked_types.is_empty() {
        return Ok(());
    }

    let labels_to_close: Vec<String> = {
        let guard = state.lock();
        guard
            .open_windows
            .values()
            .filter(|window| blocked_types.iter().any(|blocked| blocked == &window.window_type))
            .map(|window| window.label.clone())
            .collect()
    };

    for label in labels_to_close {
        close_window_by_label(app, state, &label)?;
    }

    Ok(())
}

fn make_instance_key(window_type: &str, entity: Option<&EntityRef>) -> String {
    if let Some(entity) = entity {
        if let Some(id) = entity.id.as_ref() {
            return format!("{window_type}:{id}");
        }
    }
    window_type.to_string()
}

pub fn on_window_destroyed(app: &AppHandle, state: &SharedState, label: &str) {
    #[cfg(target_os = "macos")]
    {
        use tauri_nspanel::ManagerExt;
        app.remove_webview_panel(label);
    }
    // Skip unmanaged windows: main, HUD panels, topmenu, notification, hintbar, tutorial,
    // parameter-setup, and tips. notification/hintbar/tutorial are dedicated windows
    // outside open_windows; removing them would emit an incorrect popup-count-changed event.
    if label == "main"
        || HUD_WINDOW_LABELS.contains(&label)
        || label == "topmenu"
        || label == "opening-caption"
        || label == "notification"
        || label == "hintbar"
        || label == "tutorial"
        || label == "parameter-setup"
        || label == "tips"
        || label == crate::hud_guide::LABEL
    {
        return;
    }

    {
        let mut guard = state.lock();
        guard.open_windows.remove(label);
        // Also remove from LRU if present (for example, during destruction due to the LRU limit).
        guard.hidden_lru.retain(|l| l != label);
    }
    sync_system_menu_state(state, false);

    let _ = app.emit("popup-count-changed", json!({}));
}

pub fn get_window_context(state: &SharedState, label: &str) -> Option<WindowContextDto> {
    let guard = state.lock();
    if guard.open_windows.get(label)?.hidden { return None; }
    guard.to_context(label)
}

pub fn close_from_frontend(app: &AppHandle, state: &SharedState, label: &str) -> Result<(), String> {
    close_window_by_label(app, state, label)
}

/// Discard a closed popup waiting for reuse (for example, after its WebView renderer crashes).
/// Remove it from `open_windows` and `hidden_lru` before destroying so it cannot be repurposed
/// mid-teardown and reloading a hidden popup never remounts its previous panel.
pub fn discard_hidden_popup(app: &AppHandle, state: &SharedState, label: &str) -> bool {
    let was_hidden = {
        let mut guard = state.lock();
        if !guard.hidden_lru.iter().any(|l| l == label) {
            return false;
        }
        guard.open_windows.remove(label);
        guard.hidden_lru.retain(|l| l != label);
        true
    };
    if was_hidden {
        if let Some(window) = app.get_webview_window(label) {
            dispose_window(&window, true);
        }
    }
    was_hidden
}

/// Close all currently open popup windows.
///
/// Clear remaining modals/panels when switching the
/// taskbar and top menu at game end. Call
/// close_window_by_label for each open_windows entry so editing
/// cleanup, such as returning to STATE_NORMAL, runs correctly.
pub fn close_all_popup_windows(app: &AppHandle, state: &SharedState) {
    close_all_popup_windows_ordered(app, state, None);
}

/// Close all currently open popup windows, closing `prefer_last` last so it stays at the newest
/// end of `hidden_lru` and can be restored via `reopen_hidden_popup` if session start fails.
pub fn close_all_popup_windows_ordered(app: &AppHandle, state: &SharedState, prefer_last: Option<&str>) {
    let mut labels: Vec<String> = {
        let guard = state.lock();
        guard.open_windows.keys().cloned().collect()
    };
    if let Some(last) = prefer_last {
        if let Some(pos) = labels.iter().position(|l| l == last) {
            let item = labels.remove(pos);
            labels.push(item);
        }
    }
    for label in labels {
        let _ = close_window_by_label(app, state, &label);
    }
}

/// Restore a hidden popup window (e.g., the caller of a failed session start) so inline errors
/// rendered by that window remain visible to the player. Does nothing for non-popup or visible labels.
pub fn reopen_hidden_popup(app: &AppHandle, state: &SharedState, label: &str) {
    let meta = {
        let mut guard = state.lock();
        let Some(window) = guard.open_windows.get_mut(label) else {
            return;
        };
        if !window.hidden {
            return;
        }
        window.hidden = false;
        let window_type = window.window_type.clone();
        let entity_id = window
            .entity
            .as_ref()
            .and_then(|e| e.id.as_ref())
            .and_then(|id| id.parse::<i64>().ok());
        guard.hidden_lru.retain(|l| l != label);
        (window_type, entity_id)
    };
    reapply_ui_cloak(app, state);
    if let Some(win) = app.get_webview_window(label) {
        let _ = show_window(&win);
        focus_window(&win);
        reassert_topmost(app);
    }
    sync_system_menu_state(state, false);
    let _ = app.emit_to("tutorial", "tutorial:window_visibility", serde_json::json!({
        "label": label, "window": meta.0, "entity": meta.1, "visible": true
    }));
}

/// Close visible non-headless popups when entering a gameplay interior visit so leftover outdoor windows
/// (such as the originating agent detail panel) do not cover the room while keeping headless controllers alive.
pub fn close_non_headless_popup_windows(app: &AppHandle, state: &SharedState) {
    let labels: Vec<String> = {
        let guard = state.lock();
        guard
            .open_windows
            .values()
            .filter(|w| !w.hidden && !guard.registry.get(&w.window_type).is_some_and(|d| d.headless))
            .map(|w| w.label.clone())
            .collect()
    };
    for label in labels {
        let _ = close_window_by_label(app, state, &label);
    }
}

/// Connection information for requests sent directly from WebViews to the backend.
pub fn get_connection_status(state: &SharedState) -> Value {
    let guard = state.lock();
    json!({
        "api_base_url": guard.api_base_url,
        "backend_connected": guard.backend_health.connected,
        // Exclude hidden windows awaiting reuse from the visible popup count.
        "open_window_count": guard.open_windows.values().filter(|w| !w.hidden).count(),
        "epoch_executing": guard.epoch_presentation_id.is_some() && !guard.epoch_unlocked,
    })
}

/// Open parameter setup. edit_mode=false: initial setup
/// for a new free-mode game. edit_mode=true: re-edit during
/// scenario authoring (do not send game:start on
/// completion). Store the mode in state for React's startup
/// query. If already open, only update the mode and bring it forward.
///
/// Never call from the main thread (`builder.build()` deadlocks waiting for the
/// event loop). Use `async fn` for Tauri commands, or call from another thread.
pub fn open_parameter_setup_window(
    app: &AppHandle,
    state: &SharedState,
    edit_mode: bool,
) -> Result<(), String> {
    {
        let mut guard = state.lock();
        guard.parameter_setup_edit_mode = edit_mode;
    }

    if let Some(window) = app.get_webview_window("parameter-setup") {
        focus_window(&window);
        return Ok(());
    }

    let monitor_index = {
        let guard = state.lock();
        guard.current_monitor_index
    };

    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();

    let width = 800.0_f64;
    let height = 680.0_f64;

    let builder = WebviewWindowBuilder::new(
        app,
        "parameter-setup",
        WebviewUrl::App("index.html".into()),
    )
    .title("ゲームパラメータ設定")
    .decorations(false)
    .transparent(true)
    .always_on_top(true)
    .skip_taskbar(true)
    .resizable(false);

    build_placed(builder, centered_on_monitor(monitors.get(monitor_index), width, height), true)?;
    Ok(())
}

/// Placement centered on the monitor. If no monitor is available, use the virtual screen origin.
pub fn centered_on_monitor(monitor: Option<&Monitor>, width: f64, height: f64) -> Placement {
    let position = match monitor {
        Some(monitor) => {
            let scale = monitor.scale_factor();
            let area = monitor.work_area();
            let m_size = area.size.to_logical::<f64>(scale);
            let m_pos = area.position.to_logical::<f64>(scale);
            LogicalPosition::new(
                m_pos.x + (m_size.width - width) / 2.0,
                m_pos.y + (m_size.height - height) / 2.0,
            )
        }
        None => LogicalPosition::new(0.0, 0.0),
    };
    Placement::on_monitor(monitor, LogicalSize::new(width, height), position).fit_to_monitor(monitor)
}

/// Close parameter setup. Do nothing if absent.
pub fn close_parameter_setup_window(app: &AppHandle) {
    if let Some(window) = app.get_webview_window("parameter-setup") {
        dispose_window(&window, false);
    }
}

const TIPS_WIDTH: f64 = 680.0;
const TIPS_HEIGHT: f64 = 560.0;

/// Serialize lazy/prewarm creation of the persistent `tips` WebView window.
static TIPS_INIT: Mutex<()> = Mutex::new(());

pub fn tips_placement(monitor: Option<&Monitor>) -> Placement {
    centered_on_monitor(monitor, TIPS_WIDTH, TIPS_HEIGHT)
}

/// Create the persistent hidden `tips` window once so session start can show it without WebView2 startup lag.
fn ensure_tips_window(app: &AppHandle, state: &SharedState) -> Result<WebviewWindow, String> {
    let _init_guard = TIPS_INIT.lock().unwrap_or_else(|e| e.into_inner());
    if let Some(window) = app.get_webview_window("tips") {
        return Ok(window);
    }

    let monitor_index = state.lock().current_monitor_index;
    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();

    let builder = WebviewWindowBuilder::new(
        app,
        "tips",
        WebviewUrl::App("index.html".into()),
    )
    .title("Tips")
    .decorations(false)
    .transparent(true)
    .always_on_top(true)
    .skip_taskbar(true)
    .resizable(false);

    let window = build_placed(builder, tips_placement(monitors.get(monitor_index)), false)?;
    log::info!("[tips] Window created: label={}", window.label());
    Ok(window)
}

/// Show the persistent Tips of the Day window during initial loading; it waits for the Start button.
/// Display a 680x380 window at screen center. Create on demand from an async command or worker thread
/// if startup prewarm has not finished yet.
pub fn open_tips_window(app: &AppHandle, state: &SharedState) -> Result<(), String> {
    let (monitor_index, show_seq, ready) = {
        let mut guard = state.lock();
        guard.tips_visible = true;
        guard.tips_show_seq += 1;
        (guard.current_monitor_index, guard.tips_show_seq, guard.graphic_load_ready)
    };
    let window = ensure_tips_window(app, state)?;
    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();
    tips_placement(monitors.get(monitor_index)).apply(&window);
    let _ = app.emit_to("tips", "tips:state", json!({
        "visible": true,
        "showSeq": show_seq,
        "ready": ready,
    }));
    reapply_ui_cloak(app, state);
    show_window(&window)?;
    reassert_topmost(app);
    log::info!("[tips] Window shown: label={} show_seq={}", window.label(), show_seq);
    Ok(())
}

/// Hide Tips of the Day for reuse across sessions. Do nothing if absent.
pub fn close_tips_window(app: &AppHandle, state: &SharedState) {
    let show_seq = {
        let mut guard = state.lock();
        guard.tips_visible = false;
        guard.tips_show_seq
    };
    if let Some(window) = app.get_webview_window("tips") {
        let _ = app.emit_to("tips", "tips:state", json!({
            "visible": false,
            "showSeq": show_seq,
            "ready": false,
        }));
        let _ = window.hide();
    }
}

/// Notification popup width in logical pixels. Leave a
/// fixed right-edge margin to avoid overlapping the system tray.
const NOTIFICATION_WIDTH: f64 = 320.0;

/// Minimum notification popup height in logical
/// pixels. Ensure enough height for the icon and body.
const NOTIFICATION_MIN_HEIGHT: f64 = 56.0;

/// Maximum notification popup height in logical pixels. The
/// frontend scrolls or wraps long text to stay within this height.
pub const NOTIFICATION_MAX_HEIGHT: f64 = 200.0;

/// Notification popup placement: bottom right of the HUD monitor, above the system tray.
pub fn notification_placement(monitor: Option<&Monitor>, height: f64, right_bottom_reserved: f64) -> Placement {
    let size = LogicalSize::new(NOTIFICATION_WIDTH, height);
    let Some(monitor) = monitor else {
        return Placement::on_monitor(None, size, LogicalPosition::new(0.0, 0.0));
    };
    let scale = monitor.scale_factor();
    let m_size = monitor.size().to_logical::<f64>(scale);
    let m_pos = monitor.position().to_logical::<f64>(scale);
    let margin = 16.0;
    Placement::on_monitor(
        Some(monitor),
        size,
        LogicalPosition::new(
            m_pos.x + m_size.width - NOTIFICATION_WIDTH - margin,
            m_pos.y + m_size.height - right_bottom_reserved - height - margin,
        ),
    )
}

/// Enqueue a notification popup and show it immediately if possible.
///
/// If a notification is already visible, only enqueue; show the next automatically after the current one ends.
pub fn enqueue_notification(app: &AppHandle, state: &SharedState, payload: NotificationPayload) {
    let should_start = {
        let mut guard = state.lock();
        guard.notification_queue.push_back(payload);
        !guard.notification_showing
    };

    if should_start {
        let app = app.clone();
        let state = state.clone();
        std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(50));
            let _ = process_notification_queue(&app, &state);
        });
    }
}

/// Show the first queued notification.
///
/// Create the window if missing; otherwise send `notification-show` to
/// replace its content. Close after five seconds unless a duration is specified.
fn process_notification_queue(app: &AppHandle, state: &SharedState) -> Result<(), String> {
    let (payload, generation) = {
        let mut guard = state.lock();
        if guard.notification_showing {
            return Ok(());
        }
        let payload = guard.notification_queue.pop_front();
        if payload.is_some() {
            guard.notification_showing = true;
            guard.notification_generation += 1;
        }
        (payload, guard.notification_generation)
    };

    let Some(payload) = payload else {
        return Ok(());
    };

    let win = match app.get_webview_window("notification") {
        Some(win) => win,
        None => create_notification_window(app, state)?,
    };

    // Show only after resizing to measured body height to avoid displaying a transparent maximum-height region.
    win.emit("notification-show", &payload)
        .map_err(|e| e.to_string())?;

    let duration_ms = payload.duration_ms.unwrap_or(5000);
    let app = app.clone();
    let state = state.clone();
    std::thread::spawn(move || {
        std::thread::sleep(Duration::from_millis(duration_ms));
        let _ = dismiss_notification_generation(&app, &state, Some(generation));
    });

    Ok(())
}

/// Create a new notification window.
///
/// Place at the monitor's bottom right, above the taskbar. Create
/// initially hidden at maximum height, then adjust to frontend resize requests.
fn create_notification_window(app: &AppHandle, state: &SharedState) -> Result<tauri::WebviewWindow, String> {
    let monitor_index = state.lock().current_monitor_index;
    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();

    let builder = WebviewWindowBuilder::new(
        app,
        "notification",
        WebviewUrl::App("index.html".into()),
    )
    .title("Notification")
    .decorations(false)
    .transparent(true)
    .shadow(false)
    .always_on_top(true)
    .skip_taskbar(true)
    .resizable(false);

    build_placed(
        builder,
        notification_placement(monitors.get(monitor_index), NOTIFICATION_MAX_HEIGHT, hud_right_bottom_reserved(app)),
        false,
    )
}

/// Hide the notification window and show the next queued notification if any.
///
/// Called when the user presses the close button or by Rust after a timeout.
pub fn dismiss_notification(app: &AppHandle, state: &SharedState) -> Result<(), String> {
    dismiss_notification_generation(app, state, None)
}

fn dismiss_notification_generation(app: &AppHandle, state: &SharedState, generation: Option<u64>) -> Result<(), String> {
    {
        let mut guard = state.lock();
        if generation.is_some_and(|generation| generation != guard.notification_generation)
            || !guard.notification_showing
        {
            return Ok(());
        }
        guard.notification_showing = false;
        guard.notification_generation += 1;
    }

    if let Some(win) = app.get_webview_window("notification") {
        let _ = win.hide();
    }

    let has_next = state.lock().notification_queue.len() > 0;
    if has_next {
        let app = app.clone();
        let state = state.clone();
        std::thread::spawn(move || {
            // Allow a short delay for the slide-out animation.
            std::thread::sleep(Duration::from_millis(300));
            let _ = process_notification_queue(&app, &state);
        });
    }

    Ok(())
}

/// Receive notification content height from the frontend and adjust window size and position.
///
/// After measuring actual rendered height, the frontend calls this
/// command to fit the window to the notification's variable text length.
pub fn resize_notification_window(app: &AppHandle, state: &SharedState, height: f64) -> Result<(), String> {
    let monitor_index = {
        let guard = state.lock();
        if !guard.notification_showing {
            return Ok(());
        }
        guard.current_monitor_index
    };
    let win = app
        .get_webview_window("notification")
        .ok_or("notification window not found")?;

    let monitors: Vec<_> = app
        .available_monitors()
        .unwrap_or_default()
        .into_iter()
        .collect();

    let clamped_height = height.clamp(NOTIFICATION_MIN_HEIGHT, NOTIFICATION_MAX_HEIGHT);

    if let Some(monitor) = monitors.get(monitor_index) {
        notification_placement(Some(monitor), clamped_height, hud_right_bottom_reserved(app)).apply(&win);
    } else {
        win.set_size(LogicalSize::new(NOTIFICATION_WIDTH, clamped_height))
            .map_err(|e| e.to_string())?;
    }

    show_window(&win)
}

/// Discard remembered popup positions/sizes and restore open popups (including
/// hidden windows awaiting reuse) to initial placement on their destination monitor.
pub fn reset_window_geometries(app: &AppHandle, state: &SharedState) -> Result<(), String> {
    let (open_windows, registry) = {
        let mut guard = state.lock();
        guard.saved_geometries.clear();
        let open_windows: Vec<(String, String, bool)> = guard
            .open_windows
            .iter()
            .map(|(label, w_state)| (label.clone(), w_state.window_type.clone(), w_state.hidden || w_state.awaiting_render))
            .collect();
        let registry = guard.registry.clone();
        (open_windows, registry)
    };
    let target = popup_target(app, state);

    for (label, window_type, hidden) in open_windows {
        let Some(window) = app.get_webview_window(&label) else {
            continue;
        };
        let Some(definition) = registry.get(&window_type) else {
            continue;
        };
        // Skip headless windows and hidden maximized windows (unmaximize would show them).
        if definition.headless || (hidden && (definition.maximized || window.is_maximized().unwrap_or(false))) {
            continue;
        }

        // After clearing memory, placement is equivalent to first
        // opening; reuse the same new-window calculation without saved_geometry.
        let payload = OpenWindowPayload {
            window_type: window_type.clone(),
            entity: None,
            params: None,
        };
        let placement = compute_window_geometry(definition, &payload, None, &target);
        place_popup(&window, placement, definition.maximized);
    }

    Ok(())
}

#[cfg(test)]
mod tests {
    use super::{next_popup_monitor, resolve_popup_monitor, Placement, EDIT_MODE_WINDOW_TYPES, HUD_WINDOW_LABELS};
    use crate::messages::MutexGroups;
    use serde_json::Value;
    use tauri::{LogicalSize, PhysicalPosition, PhysicalSize};

    #[test]
    fn tall_popup_fits_scaled_work_area() {
        let placement = Placement {
            size: LogicalSize::new(640.0, 900.0),
            position: PhysicalPosition::new(-1000, -20),
        };
        let fitted = placement.fit_to_area(PhysicalPosition::new(-1024, 30), PhysicalSize::new(1024, 720), 1.5);
        assert_eq!(fitted.position, PhysicalPosition::new(-1000, 30));
        assert_eq!(fitted.size, LogicalSize::new(640.0, 480.0));
    }

    #[test]
    fn tutorial_top_reserve_trims_work_area_top() {
        use super::trim_area_top;
        let (pos, size) = trim_area_top(PhysicalPosition::new(0, 0), PhysicalSize::new(1920, 1040), 0, 135.0, 1.0);
        assert_eq!(pos, PhysicalPosition::new(0, 135));
        assert_eq!(size, PhysicalSize::new(1920, 905));

        let (pos_scaled, size_scaled) = trim_area_top(PhysicalPosition::new(0, 20), PhysicalSize::new(2560, 1420), 0, 120.0, 1.5);
        assert_eq!(pos_scaled, PhysicalPosition::new(0, 180));
        assert_eq!(size_scaled, PhysicalSize::new(2560, 1260));

        let (pos_zero, size_zero) = trim_area_top(PhysicalPosition::new(0, 20), PhysicalSize::new(1920, 1060), 0, 0.0, 1.0);
        assert_eq!(pos_zero, PhysicalPosition::new(0, 20));
        assert_eq!(size_zero, PhysicalSize::new(1920, 1060));
    }

    #[test]
    fn tutorial_subtitle_bar_skips_geometry_recording() {
        use super::update_saved_geometry;
        use crate::state::WindowGeometry;
        use std::collections::HashMap;

        let mut saved: HashMap<String, WindowGeometry> = HashMap::new();

        // While the top tutorial subtitle bar is visible, narrowed dimensions must not be recorded.
        update_saved_geometry(
            &mut saved,
            "building_construction".into(),
            LogicalSize::new(384.0, 845.0),
            Some(PhysicalPosition::new(74, 143)),
            true,
            true,
            true,
        );
        assert!(saved.is_empty());

        // In normal play, a resize-only event on a new free window initializes position so it never jumps to (0, 0).
        update_saved_geometry(
            &mut saved,
            "city_budget".into(),
            LogicalSize::new(1200.0, 820.0),
            Some(PhysicalPosition::new(300, 120)),
            false,
            false,
            false,
        );
        let budget = saved["city_budget"];
        assert_eq!((budget.x, budget.y, budget.width, budget.height), (300, 120, 1200.0, 820.0));

        // Subsequent resize-only events keep the stored position and update size only.
        update_saved_geometry(
            &mut saved,
            "city_budget".into(),
            LogicalSize::new(1100.0, 780.0),
            Some(PhysicalPosition::new(999, 999)),
            false,
            false,
            false,
        );
        let budget = saved["city_budget"];
        assert_eq!((budget.x, budget.y, budget.width, budget.height), (300, 120, 1100.0, 780.0));

        // Re-entering the tutorial must not overwrite previously remembered normal-play sizes.
        update_saved_geometry(
            &mut saved,
            "city_budget".into(),
            LogicalSize::new(1100.0, 640.0),
            Some(PhysicalPosition::new(300, 200)),
            false,
            true,
            true,
        );
        let budget = saved["city_budget"];
        assert_eq!((budget.x, budget.y, budget.width, budget.height), (300, 120, 1100.0, 780.0));

        // Docked windows store size only and leave position at 0.
        update_saved_geometry(
            &mut saved,
            "building_construction".into(),
            LogicalSize::new(420.0, 980.0),
            Some(PhysicalPosition::new(74, 8)),
            true,
            true,
            false,
        );
        let panel = saved["building_construction"];
        assert_eq!((panel.x, panel.y, panel.width, panel.height), (0, 0, 420.0, 980.0));
    }

    #[test]
    fn popup_monitor_follows_hud_unless_multi_display() {
        assert_eq!(resolve_popup_monitor(false, 1, 0, 3), 1);
        assert_eq!(resolve_popup_monitor(true, 0, 0, 1), 0, "モニター1台ならHUDと同じ");
    }

    #[test]
    fn multi_display_never_shares_the_hud_monitor() {
        assert_eq!(resolve_popup_monitor(true, 0, 2, 3), 2);
        assert_eq!(resolve_popup_monitor(true, 1, 1, 2), 0, "指定がHUDと同じなら次のモニター");
        assert_eq!(resolve_popup_monitor(true, 1, 5, 3), 2, "未接続の指定は次のモニター");
    }

    #[test]
    fn popup_monitor_switch_skips_the_hud_monitor() {
        assert_eq!(next_popup_monitor(0, 1, 3, 1), 2);
        assert_eq!(next_popup_monitor(0, 2, 3, 1), 1);
        assert_eq!(next_popup_monitor(0, 1, 3, -1), 2);
        assert_eq!(next_popup_monitor(0, 1, 2, 1), 1, "2台なら切り替え先が無い");
        assert_eq!(next_popup_monitor(0, 0, 1, 1), 0);
    }

    #[test]
    fn edit_mode_windows_are_mutually_exclusive() {
        let groups: MutexGroups = serde_json::from_str(include_str!(concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/config/window-mutex-groups.json"
        )))
        .unwrap();
        for opening in EDIT_MODE_WINDOW_TYPES {
            let closes = groups.get(*opening).map(Vec::as_slice).unwrap_or_default();
            for other in EDIT_MODE_WINDOW_TYPES {
                assert!(
                    closes.iter().any(|t| t == other),
                    "window-mutex-groups.json: {opening} を開いても {other} が閉じない"
                );
            }
        }
    }

    #[test]
    fn hud_windows_are_in_default_capability() {
        let capability: Value = serde_json::from_str(include_str!(concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/capabilities/default.json"
        )))
        .unwrap();
        let windows = capability["windows"].as_array().unwrap();
        for label in HUD_WINDOW_LABELS.into_iter().chain([crate::hud_guide::LABEL]) {
            assert!(
                windows.iter().any(|w| w.as_str() == Some(label)),
                "capabilities/default.json: HUD ウィンドウ {label} が windows に含まれていない"
            );
        }
    }

    #[test]
    fn popup_slots_only_show_the_current_opening_once() {
        use super::{assign_popup, take_rendered_popup};
        use crate::{messages::OpenWindowPayload, process::Launch, state::SharedState};
        let state = SharedState::new(crate::load_registry(), crate::load_mutex_groups(), Launch::connect_only(String::new()));
        let mut guard = state.lock();
        guard.hidden_lru.push_back("popup-test".into());
        assert!(guard.to_context("popup-test").is_none());

        let open = |guard: &mut crate::state::AppState, kind: &str| {
            let definition = guard.registry[kind].clone();
            let payload = OpenWindowPayload { window_type: kind.into(), ..Default::default() };
            assign_popup(guard, &payload, &definition)
        };
        let label = open(&mut guard, "settings");
        assert_eq!(label, "popup-test");
        assert!(guard.hidden_lru.is_empty());
        assert_eq!(guard.to_context(&label).unwrap().window_type, "settings");
        let cold = open(&mut guard, "save_list");
        assert_ne!(label, cold);
        assert!(take_rendered_popup(&mut guard, &cold, 0).is_some());

        guard.open_windows.get_mut(&label).unwrap().hidden = true;
        assert!(take_rendered_popup(&mut guard, &label, 0).is_none());
        guard.hidden_lru.push_back(label.clone());
        assert_eq!(open(&mut guard, "credits"), label);
        assert!(take_rendered_popup(&mut guard, &label, 0).is_none());
        assert!(take_rendered_popup(&mut guard, &label, 1).is_some());
        assert!(take_rendered_popup(&mut guard, &label, 1).is_none());

        let controller = open(&mut guard, "mayor_office_letter");
        assert!(take_rendered_popup(&mut guard, &controller, 0).is_none());
    }

    #[test]
    fn system_menu_open_tracks_visible_save_load_only() {
        use super::is_system_menu_open;
        use crate::state::OpenWindowState;
        use std::collections::HashMap;

        let mut windows = HashMap::new();
        assert!(!is_system_menu_open(&windows));

        windows.insert(
            "popup-1".to_string(),
            OpenWindowState {
                label: "popup-1".to_string(),
                instance_key: "save_list".to_string(),
                window_type: "save_list".to_string(),
                title: "Save List".to_string(),
                entity: None,
                params: Value::Null,
                hidden: false,
                awaiting_render: false,
                open_seq: 0,
            },
        );
        assert!(!is_system_menu_open(&windows));

        windows.insert(
            "popup-2".to_string(),
            OpenWindowState {
                label: "popup-2".to_string(),
                instance_key: "save_load".to_string(),
                window_type: "save_load".to_string(),
                title: "Save / Load".to_string(),
                entity: None,
                params: Value::Null,
                hidden: true,
                awaiting_render: false,
                open_seq: 0,
            },
        );
        assert!(!is_system_menu_open(&windows), "hidden save_load awaiting reuse must count as closed");

        windows.get_mut("popup-2").unwrap().hidden = false;
        assert!(is_system_menu_open(&windows));
    }

    #[test]
    fn mayor_office_controller_is_registered_headless() {
        let registry: crate::messages::WindowRegistry = serde_json::from_str(include_str!(concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/config/window-registry.json"
        )))
        .unwrap();
        assert!(registry["mayor_office_letter"].headless);
        assert!(!registry["mayor_office_name"].headless);
    }
}
