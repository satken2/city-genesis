//! Automatic recovery when a WebView2 renderer process crashes while Tauri itself stays alive.
//!
//! Register a single `ProcessFailed` handler per WebView through `on_webview_ready` so every
//! window (persistent HUD, top menu, overlays, and popups) follows one rule:
//! - Renderer crashes (`RENDER_PROCESS_EXITED`, `FRAME_RENDER_PROCESS_EXITED`): discard hidden
//!   reuse-cache popups so closed panels do not remount, and reload active windows up to a per-window
//!   crash-loop limit.
//! - Browser process exit (`BROWSER_PROCESS_EXITED`): `Reload` cannot recover a dead environment,
//!   so log an error without looping.
//! - Unresponsive renderers and auxiliary processes (GPU, utility, etc.): log a warning and let
//!   WebView2 handle its own recovery.

use std::collections::VecDeque;
use std::time::{Duration, Instant};

/// Rolling window for per-window renderer crash-loop detection.
#[cfg_attr(not(target_os = "windows"), allow(dead_code))]
const CRASH_WINDOW: Duration = Duration::from_secs(60);
/// Maximum automatic reloads allowed per window within `CRASH_WINDOW`.
#[cfg_attr(not(target_os = "windows"), allow(dead_code))]
const MAX_RELOADS_IN_WINDOW: usize = 2;

/// Platform-independent classification of WebView2 `COREWEBVIEW2_PROCESS_FAILED_KIND` values.
#[cfg_attr(not(target_os = "windows"), allow(dead_code))]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum FailureAction {
    ReloadRenderer,
    FatalBrowserProcess,
    Ignore,
}

#[cfg_attr(not(target_os = "windows"), allow(dead_code))]
fn classify_failure_kind(kind: i32) -> FailureAction {
    match kind {
        0 => FailureAction::FatalBrowserProcess, // BROWSER_PROCESS_EXITED
        1 | 3 => FailureAction::ReloadRenderer,  // RENDER_PROCESS_EXITED | FRAME_RENDER_PROCESS_EXITED
        _ => FailureAction::Ignore,
    }
}

/// Per-window crash-loop limiter. Track crashes per WebView rather than app-wide because multiple
/// windows sharing a single renderer process receive simultaneous crash notifications on one failure.
#[cfg_attr(not(target_os = "windows"), allow(dead_code))]
#[derive(Default)]
struct CrashLimiter {
    reloads: VecDeque<Instant>,
}

#[cfg_attr(not(target_os = "windows"), allow(dead_code))]
impl CrashLimiter {
    /// Record a recovery attempt at `now` and return whether another reload is permitted.
    fn allow_reload(&mut self, now: Instant) -> bool {
        while self.reloads.front().is_some_and(|&t| now.duration_since(t) >= CRASH_WINDOW) {
            self.reloads.pop_front();
        }
        if self.reloads.len() >= MAX_RELOADS_IN_WINDOW {
            return false;
        }
        self.reloads.push_back(now);
        true
    }
}

#[cfg(target_os = "windows")]
mod windows_impl {
    use super::{classify_failure_kind, CrashLimiter, FailureAction, CRASH_WINDOW, MAX_RELOADS_IN_WINDOW};
    use crate::state::SharedState;
    use crate::window;
    use std::sync::{Arc, Mutex};
    use std::time::Instant;
    use tauri::plugin::TauriPlugin;
    use tauri::{AppHandle, Manager, Wry};
    use webview2_com::Microsoft::Web::WebView2::Win32::{
        ICoreWebView2ProcessFailedEventArgs, ICoreWebView2ProcessFailedEventArgs2,
        COREWEBVIEW2_PROCESS_FAILED_KIND, COREWEBVIEW2_PROCESS_FAILED_REASON,
    };
    use webview2_com::ProcessFailedEventHandler;
    use windows_core::Interface;

    fn kind_name(kind: COREWEBVIEW2_PROCESS_FAILED_KIND) -> &'static str {
        match kind.0 {
            0 => "BROWSER_PROCESS_EXITED",
            1 => "RENDER_PROCESS_EXITED",
            2 => "RENDER_PROCESS_UNRESPONSIVE",
            3 => "FRAME_RENDER_PROCESS_EXITED",
            4 => "UTILITY_PROCESS_EXITED",
            5 => "SANDBOX_HELPER_PROCESS_EXITED",
            6 => "GPU_PROCESS_EXITED",
            7 => "PPAPI_PLUGIN_PROCESS_EXITED",
            8 => "PPAPI_BROKER_PROCESS_EXITED",
            9 => "UNKNOWN_PROCESS_EXITED",
            _ => "OTHER",
        }
    }

    fn reason_name(reason: COREWEBVIEW2_PROCESS_FAILED_REASON) -> &'static str {
        match reason.0 {
            0 => "UNEXPECTED",
            1 => "UNRESPONSIVE",
            2 => "TERMINATED",
            3 => "CRASHED",
            4 => "LAUNCH_FAILED",
            5 => "OUT_OF_MEMORY",
            6 => "PROFILE_DELETED",
            _ => "OTHER",
        }
    }

    fn failure_details(args: &ICoreWebView2ProcessFailedEventArgs) -> (COREWEBVIEW2_PROCESS_FAILED_KIND, Option<(COREWEBVIEW2_PROCESS_FAILED_REASON, i32)>) {
        let mut kind = COREWEBVIEW2_PROCESS_FAILED_KIND::default();
        unsafe {
            let _ = args.ProcessFailedKind(&mut kind);
        }
        let extra = args.cast::<ICoreWebView2ProcessFailedEventArgs2>().ok().map(|args2| {
            let mut reason = COREWEBVIEW2_PROCESS_FAILED_REASON::default();
            let mut exit_code = 0i32;
            unsafe {
                let _ = args2.Reason(&mut reason);
                let _ = args2.ExitCode(&mut exit_code);
            }
            (reason, exit_code)
        });
        (kind, extra)
    }

    fn format_details(kind: COREWEBVIEW2_PROCESS_FAILED_KIND, extra: Option<(COREWEBVIEW2_PROCESS_FAILED_REASON, i32)>) -> String {
        match extra {
            Some((reason, exit_code)) => format!(
                "kind={}({}) reason={}({}) exit_code=0x{:08x}",
                kind_name(kind),
                kind.0,
                reason_name(reason),
                reason.0,
                exit_code as u32,
            ),
            None => format!("kind={}({})", kind_name(kind), kind.0),
        }
    }

    fn recover_on_main_thread(app: &AppHandle<Wry>, label: &str, limiter: &Mutex<CrashLimiter>) {
        if let Some(state) = app.try_state::<SharedState>() {
            if state.lock().processes.is_exiting() {
                return;
            }
            if window::discard_hidden_popup(app, &state, label) {
                log::info!("[webview-recovery] discarded crashed hidden popup: {label}");
                return;
            }
        }
        let Some(target) = app.get_webview_window(label) else {
            return;
        };
        let allowed = limiter
            .lock()
            .map(|mut guard| guard.allow_reload(Instant::now()))
            .unwrap_or(false);
        if !allowed {
            log::error!(
                "[webview-recovery] reload limit reached for {label} ({} reloads within {}s); giving up",
                MAX_RELOADS_IN_WINDOW,
                CRASH_WINDOW.as_secs(),
            );
            return;
        }
        match target.reload() {
            Ok(()) => log::warn!("[webview-recovery] reloaded crashed webview: {label}"),
            Err(error) => log::error!("[webview-recovery] failed to reload {label}: {error}"),
        }
    }

    /// Attach a `ProcessFailed` recovery handler to every WebView2 instance created in this app.
    pub fn plugin() -> TauriPlugin<Wry> {
        tauri::plugin::Builder::new("genesis-webview-recovery")
            .on_webview_ready(|webview| {
                // Capture only AppHandle and label (not Webview/WebviewWindow) so the COM callback
                // cannot form a reference cycle with ICoreWebView2.
                let app = webview.app_handle().clone();
                let label = webview.label().to_string();
                let log_label = label.clone();
                if let Err(error) = webview.with_webview(move |platform_webview| {
                    let controller = platform_webview.controller();
                    let core_webview = match unsafe { controller.CoreWebView2() } {
                        Ok(wv) => wv,
                        Err(error) => {
                            log::error!("[webview-recovery] failed to get CoreWebView2 for {label}: {error}");
                            return;
                        }
                    };
                    let reg_label = label.clone();
                    let limiter = Arc::new(Mutex::new(CrashLimiter::default()));
                    let handler = ProcessFailedEventHandler::create(Box::new(move |_, args| {
                        let Some(args) = args else {
                            return Ok(());
                        };
                        let (kind, extra) = failure_details(&args);
                        let summary = format_details(kind, extra);
                        match classify_failure_kind(kind.0) {
                            FailureAction::ReloadRenderer => {
                                log::warn!("[webview-recovery] renderer failed on {label}: {summary}");
                                // Defer reload out of the COM callback to avoid re-entering WebView2
                                // while it finishes dispatching the failure event.
                                let app_for_reload = app.clone();
                                let label_for_reload = label.clone();
                                let limiter_for_reload = limiter.clone();
                                let _ = app.run_on_main_thread(move || {
                                    recover_on_main_thread(&app_for_reload, &label_for_reload, &limiter_for_reload);
                                });
                            }
                            FailureAction::FatalBrowserProcess => {
                                log::error!("[webview-recovery] browser process exited on {label}: {summary}");
                            }
                            FailureAction::Ignore => {
                                log::warn!("[webview-recovery] non-fatal process event on {label}: {summary}");
                            }
                        }
                        Ok(())
                    }));
                    let mut token = 0i64;
                    if let Err(error) = unsafe { core_webview.add_ProcessFailed(&handler, &mut token) } {
                        log::error!("[webview-recovery] add_ProcessFailed failed for {reg_label}: {error}");
                    }
                }) {
                    log::error!("[webview-recovery] with_webview failed for {log_label}: {error}");
                }
            })
            .build()
    }
}

#[cfg(target_os = "windows")]
pub use windows_impl::plugin;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn classifies_only_renderer_exits_for_reload() {
        assert_eq!(classify_failure_kind(0), FailureAction::FatalBrowserProcess);
        assert_eq!(classify_failure_kind(1), FailureAction::ReloadRenderer);
        assert_eq!(classify_failure_kind(2), FailureAction::Ignore);
        assert_eq!(classify_failure_kind(3), FailureAction::ReloadRenderer);
        assert_eq!(classify_failure_kind(4), FailureAction::Ignore);
        assert_eq!(classify_failure_kind(6), FailureAction::Ignore);
        assert_eq!(classify_failure_kind(9), FailureAction::Ignore);
    }

    #[test]
    fn stops_reloading_after_limit_within_window() {
        let start = Instant::now();
        let mut limiter = CrashLimiter::default();
        assert!(limiter.allow_reload(start));
        assert!(limiter.allow_reload(start + Duration::from_secs(10)));
        assert!(!limiter.allow_reload(start + Duration::from_secs(20)));
    }

    #[test]
    fn permits_reload_again_after_window_expires() {
        let start = Instant::now();
        let mut limiter = CrashLimiter::default();
        assert!(limiter.allow_reload(start));
        assert!(limiter.allow_reload(start + Duration::from_secs(10)));
        assert!(!limiter.allow_reload(start + CRASH_WINDOW - Duration::from_secs(1)));
        assert!(limiter.allow_reload(start + CRASH_WINDOW));
        assert!(!limiter.allow_reload(start + CRASH_WINDOW + Duration::from_secs(5)));
        assert!(limiter.allow_reload(start + CRASH_WINDOW + Duration::from_secs(10)));
    }
}
