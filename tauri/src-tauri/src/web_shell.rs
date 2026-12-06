//! Single-window fullscreen Tauri entry point (`--features web-shell`).
//! Hosts `tauri/web/` (Unity Web canvas + iframe UI windows) inside one fullscreen window so the
//! application no longer relies on OS-specific transparent overlay windows or Windows MMF IPC.
//! Rust keeps core process management, Steam integration, settings persistence, local filesystem
//! commands, and serving the Unity Web build over the `genesis-graphic` protocol.

use crate::state::SharedState;
use crate::{client_stats, process, settings, version, web_graphic};
#[cfg(feature = "steam")]
use crate::steam;
use serde_json::{json, Value};
use std::collections::HashMap;
use tauri::{Manager, WebviewUrl, WebviewWindowBuilder, WindowEvent};
use tokio::sync::watch;

struct WebShellState {
    core_ready: watch::Receiver<bool>,
    graphic_base_url: String,
}

/// Wait until the bundled core (if any) is ready, then return connection URLs and persisted settings.
#[tauri::command]
async fn wait_web_shell_bootstrap(
    app: tauri::AppHandle,
    state: tauri::State<'_, SharedState>,
    web_state: tauri::State<'_, WebShellState>,
) -> Result<Value, String> {
    let mut rx = web_state.core_ready.clone();
    let _ = rx.wait_for(|&ready| ready).await;
    let api_base_url = state.lock().api_base_url.clone();
    let app_settings = settings::load_settings(&app);
    Ok(json!({
        "apiBaseUrl": api_base_url,
        "graphicBaseUrl": web_state.graphic_base_url,
        "settings": app_settings,
    }))
}

/// Move the fullscreen game window to the next/previous monitor and persist `monitor_index`.
#[tauri::command]
fn switch_monitor(app: tauri::AppHandle, state: tauri::State<'_, SharedState>, direction: i32) -> Result<Value, String> {
    let monitors: Vec<_> = app.available_monitors().map_err(|err| err.to_string())?;
    if monitors.len() <= 1 {
        return Ok(json!({ "monitorIndex": 0 }));
    }

    let count = monitors.len();
    let new_index = {
        let mut guard = state.lock();
        guard.current_monitor_index = if direction > 0 {
            (guard.current_monitor_index + 1) % count
        } else {
            (guard.current_monitor_index + count - 1) % count
        };
        guard.current_monitor_index
    };

    if let (Some(win), Some(monitor)) = (app.get_webview_window("main"), monitors.get(new_index)) {
        // Exit fullscreen briefly before repositioning so the window re-enters fullscreen on the target monitor.
        let _ = win.set_fullscreen(false);
        let _ = win.set_position(*monitor.position());
        let _ = win.set_fullscreen(true);
        let _ = win.set_focus();
    }

    let mut saved = settings::load_settings(&app);
    saved.monitor_index = new_index;
    let _ = settings::save_settings(&app, &saved);

    Ok(json!({ "monitorIndex": new_index }))
}

#[tauri::command]
fn load_app_settings(app: tauri::AppHandle) -> Result<settings::AppSettings, String> {
    Ok(settings::load_settings(&app))
}

#[tauri::command]
fn save_app_settings(app: tauri::AppHandle, settings: settings::AppSettings) -> Result<(), String> {
    settings::save_settings(&app, &settings)
}

#[tauri::command]
async fn open_save_directory() -> Result<(), String> {
    crate::open_save_dir()
}

#[tauri::command]
fn log_frontend_error(message: String) {
    log::error!("[frontend] {}", message);
}

#[tauri::command]
fn log_frontend_info(message: String) {
    log::info!("[frontend] {}", message);
}

#[tauri::command]
fn sync_steam_achievements(state: tauri::State<'_, SharedState>) {
    #[cfg(feature = "steam")]
    steam::sync_achievements(state.lock().api_base_url.clone());
    #[cfg(not(feature = "steam"))]
    let _ = state;
}

/// Exit the application from the Web shell after Unity has finished shutting down.
/// `player_confirmed == true` skips the core's exit autosave (matching the desktop Exit confirmation).
#[tauri::command]
fn exit_web_shell(app: tauri::AppHandle, state: tauri::State<'_, SharedState>, player_confirmed: bool) -> Result<(), String> {
    let state = state.inner().clone();
    std::thread::spawn(move || {
        if player_confirmed {
            process::request_player_quit(&app, &state);
        } else {
            process::request_app_exit(&app, &state);
        }
    });
    Ok(())
}

pub fn run() {
    crate::setup_logging().unwrap_or_else(|e| eprintln!("ログ初期化に失敗しました: {}", e));

    #[allow(unused_mut)]
    let mut launch = process::Launch::resolve();
    #[cfg(feature = "steam")]
    launch.core_env.extend(steam::init());

    let shared_state = SharedState::new(HashMap::new(), HashMap::new(), launch);
    let setup_state = shared_state.clone();
    let event_state = shared_state.clone();
    let (ready_tx, ready_rx) = watch::channel(false);
    let graphic_root = web_graphic::resolve_root();
    if let Some(root) = &graphic_root {
        log::info!("[web-shell] Unity Web ビルドを配信します: {}", root.display());
    } else {
        log::warn!("[web-shell] Unity Web ビルドが見つかりません。描画なしで起動します");
    }

    let web_state = WebShellState {
        core_ready: ready_rx,
        graphic_base_url: web_graphic::base_url().to_string(),
    };

    tauri::Builder::default()
        .plugin(tauri_plugin_opener::init())
        .plugin(tauri_plugin_dialog::init())
        .register_asynchronous_uri_scheme_protocol(web_graphic::SCHEME, move |_ctx, request, responder| {
            web_graphic::handle_request(graphic_root.clone(), request, responder);
        })
        .manage(shared_state)
        .manage(web_state)
        .setup(move |app| {
            version::init_user_data_dir(app.handle());

            let loaded_settings = settings::load_settings(app.handle());
            let monitors = app.available_monitors().unwrap_or_default();
            let monitor_index = if loaded_settings.monitor_index < monitors.len() {
                loaded_settings.monitor_index
            } else {
                let primary = app.primary_monitor().ok().flatten();
                monitors
                    .iter()
                    .position(|m| primary.as_ref().is_some_and(|p| p.position() == m.position()))
                    .unwrap_or(0)
            };
            setup_state.lock().current_monitor_index = monitor_index;
            let target_monitor = monitors.get(monitor_index).cloned().or_else(|| app.primary_monitor().ok().flatten());

            let mut builder = WebviewWindowBuilder::new(app, "main", WebviewUrl::App("index.html".into()))
                .title("City Genesis")
                .decorations(false)
                .visible(false)
                .background_color(tauri::window::Color(0, 0, 0, 255));
            // Allow opening BGM and UI sounds before the first pointer interaction, matching the desktop build.
            #[cfg(target_os = "windows")]
            {
                builder = builder.additional_browser_args("--autoplay-policy=no-user-gesture-required");
            }
            let main_window = builder.build().expect("failed to create main web-shell window");

            if let Some(monitor) = target_monitor {
                let _ = main_window.set_position(*monitor.position());
            }
            let _ = main_window.set_fullscreen(true);
            let _ = main_window.show();
            let _ = main_window.set_focus();

            let app_handle = app.handle().clone();
            let state = setup_state.clone();
            std::thread::spawn(move || {
                let started = process::start_children(&app_handle, &state);
                let _ = ready_tx.send(true);
                if !started {
                    return;
                }
                #[cfg(feature = "steam")]
                {
                    steam::start_verification(state.lock().api_base_url.clone());
                    steam::sync_achievements(state.lock().api_base_url.clone());
                }
                process::watch_children(&app_handle, &state);
            });
            Ok(())
        })
        .on_window_event(move |window, event| {
            if let WindowEvent::CloseRequested { api, .. } = event {
                if window.label() == "main" {
                    api.prevent_close();
                    let app = window.app_handle().clone();
                    let state = event_state.clone();
                    std::thread::spawn(move || {
                        process::request_app_exit(&app, &state);
                    });
                }
            }
        })
        .invoke_handler(tauri::generate_handler![
            wait_web_shell_bootstrap,
            switch_monitor,
            exit_web_shell,
            load_app_settings,
            save_app_settings,
            open_save_directory,
            log_frontend_error,
            log_frontend_info,
            sync_steam_achievements,
            client_stats::get_client_system_stats,
        ])
        .run(tauri::generate_context!())
        .expect("error while running tauri web-shell application");
}
