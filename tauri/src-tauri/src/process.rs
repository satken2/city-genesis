//! Child processes for the core and graphics (Unity). Centralizes startup, monitoring, and application-wide shutdown.
//!
//! Tauri is the store's launch target and parent of all processes. Launch executables found at fixed
//! locations under the installation directory (this executable's folder) as children. Otherwise, only connect,
//! assuming they were started externally (a manually started development core or Unity Editor; future remote
//! servers use the same approach). Stop the core only if this process launched it; never stop an external core.

use crate::state::SharedState;
use std::collections::VecDeque;
use std::ffi::OsString;
use std::io::Write;
use std::path::{Path, PathBuf};
use std::process::{Child, Command, ExitStatus, Stdio};
use std::time::{Duration, Instant};
use tauri::{AppHandle, Manager};

/// インストール先から見た、配布版コアとグラフィックの実行ファイルの相対パス。macOS のグラフィックはこの名前の `.app`。
const CORE_EXE: &str = "Core/genesis";
const GRAPHIC_EXE: &str = "Graphics/Realcity";
/// コアを起動しない構成の接続先。手動で起動したコアの開発用接続先と揃える。
const EXTERNAL_CORE_URL: &str = "http://127.0.0.1:5000";

/// コア応答の最大待ち時間。配布版の起動時にはマスターデータなどの読み込みを待つ。
const CORE_READY_TIMEOUT: Duration = Duration::from_secs(120);
/// Maximum wait for the core to finish the exit autosave and any save still being written, then exit. Force
/// termination after this timeout.
const CORE_EXIT_TIMEOUT: Duration = Duration::from_secs(60);
/// Written to the core's stdin just before closing it when the player confirmed the quit. Same value as
/// `PLAYER_QUIT` in the core's `app/services/lifecycle.py`; the core then skips the exit autosave.
const PLAYER_QUIT: &[u8] = b"player_quit\n";
/// Maximum wait for graphics to exit after receiving the shutdown notification.
const GRAPHIC_EXIT_TIMEOUT: Duration = Duration::from_secs(8);
/// If graphics crashes twice within this interval, stop restarting and exit the app.
const GRAPHIC_CRASH_WINDOW: Duration = Duration::from_secs(60);

#[cfg(target_os = "windows")]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

/// Connection endpoint and child executables determined at startup.
pub struct Launch {
    pub api_base_url: String,
    pub ui_only: bool,
    core: Option<(PathBuf, u16)>,
    graphic: Option<PathBuf>,
    /// Environment variables for the core supplied by store integration (launched App ID, DLC, and Workshop folders).
    pub core_env: Vec<(&'static str, OsString)>,
    /// Loopback port for the Unity IPC socket. A free port passed to graphics launched here; the default port
    /// that a Unity Editor started separately connects to otherwise.
    #[cfg(not(target_os = "windows"))]
    ipc_port: u16,
}

/// Return `.../Contents` when the executable lives inside a macOS `.app/Contents/MacOS` directory.
fn macos_bundle_contents_dir(exe_dir: &Path) -> Option<&Path> {
    if exe_dir.file_name().and_then(|n| n.to_str()) != Some("MacOS") {
        return None;
    }
    let contents = exe_dir.parent()?;
    (contents.file_name().and_then(|n| n.to_str()) == Some("Contents")).then_some(contents)
}

/// Directories searched for the bundled children. Inside a macOS `.app` bundle, Apple's bundle structure rules
/// disallow non-code data files under `Contents/Helpers/`, so mixed executable+data trees like Core live under
/// `Contents/Resources/` (with `Contents/Helpers/` kept as a fallback); otherwise they sit next to this executable.
fn child_dirs(install_dir: &Path) -> Vec<PathBuf> {
    let mut dirs: Vec<PathBuf> = macos_bundle_contents_dir(install_dir)
        .map(|c| [c.join("Resources"), c.join("Helpers")])
        .into_iter()
        .flatten()
        .collect();
    dirs.push(install_dir.to_path_buf());
    dirs
}

fn resolve_core_exe(install_dir: &Path) -> Option<PathBuf> {
    child_dirs(install_dir)
        .into_iter()
        .map(|dir| dir.join(format!("{CORE_EXE}{}", std::env::consts::EXE_SUFFIX)))
        .find(|path| path.is_file())
}

fn resolve_graphic_exe(install_dir: &Path) -> Option<PathBuf> {
    child_dirs(install_dir).into_iter().find_map(|dir| graphic_exe_in(&dir))
}

/// The Unity player inside `Realcity.app/Contents/MacOS/`. Unity names that executable, so take the file there.
#[cfg(target_os = "macos")]
fn graphic_exe_in(dir: &Path) -> Option<PathBuf> {
    std::fs::read_dir(dir.join(format!("{GRAPHIC_EXE}.app/Contents/MacOS")))
        .ok()?
        .filter_map(Result::ok)
        .map(|entry| entry.path())
        .find(|path| path.is_file())
}

#[cfg(not(target_os = "macos"))]
fn graphic_exe_in(dir: &Path) -> Option<PathBuf> {
    Some(dir.join(format!("{GRAPHIC_EXE}{}", std::env::consts::EXE_SUFFIX))).filter(|path| path.is_file())
}

impl Launch {
    pub fn resolve() -> Self {
        let install_dir = std::env::current_exe()
            .ok()
            .and_then(|exe| exe.parent().map(Path::to_path_buf))
            .unwrap_or_default();
        let core = resolve_core_exe(&install_dir).map(|exe| (exe, free_port()));
        let api_base_url = match &core {
            Some((_, port)) => format!("http://127.0.0.1:{port}"),
            None => std::env::var("GENESIS_UI_API_BASE_URL").unwrap_or_else(|_| EXTERNAL_CORE_URL.into()),
        };
        let ui_only = cfg!(all(debug_assertions, dev)) && std::env::args().any(|arg| arg == "--ui-only");
        let graphic = if ui_only {
            None
        } else {
            resolve_graphic_exe(&install_dir)
        };
        Self {
            api_base_url,
            ui_only,
            core,
            #[cfg(not(target_os = "windows"))]
            ipc_port: if graphic.is_some() { free_port() } else { crate::ipc::DEFAULT_PORT },
            graphic,
            core_env: Vec::new(),
        }
    }
}

#[cfg(test)]
impl Launch {
    /// Launch configuration that only connects to the specified endpoint without starting children (for tests).
    pub fn connect_only(api_base_url: String) -> Self {
        Self {
            api_base_url,
            ui_only: true,
            core: None,
            graphic: None,
            core_env: Vec::new(),
            #[cfg(not(target_os = "windows"))]
            ipc_port: crate::ipc::DEFAULT_PORT,
        }
    }
}

/// Let the OS choose an available port. If another process takes it before the core binds, the core exits before readiness and startup fails.
fn free_port() -> u16 {
    std::net::TcpListener::bind(("127.0.0.1", 0))
        .and_then(|listener| listener.local_addr())
        .map(|address| address.port())
        .unwrap_or(5000)
}

/// Launched child processes and shutdown state. Keep a single instance in shared state.
pub struct Processes {
    launch: Launch,
    core: Option<Child>,
    graphic: Option<Child>,
    graphic_crashes: VecDeque<Instant>,
    exiting: bool,
    #[cfg(target_os = "windows")]
    job: Option<job::Job>,
}

impl Processes {
    pub fn new(launch: Launch) -> Self {
        Self {
            launch,
            core: None,
            graphic: None,
            graphic_crashes: VecDeque::new(),
            exiting: false,
            #[cfg(target_os = "windows")]
            job: job::Job::create(),
        }
    }

    /// Running graphics process ID. None for external Unity (Editor) or an exited process.
    pub fn graphic_pid(&mut self) -> Option<u32> {
        let child = self.graphic.as_mut()?;
        matches!(child.try_wait(), Ok(None)).then(|| child.id())
    }

    pub fn is_exiting(&self) -> bool {
        self.exiting
    }

    #[cfg(not(target_os = "windows"))]
    pub fn ipc_port(&self) -> u16 {
        self.launch.ipc_port
    }

    fn spawn_graphic(&mut self, api_base_url: &str) -> Result<(), String> {
        let Some(exe) = self.launch.graphic.clone() else { return Ok(()) };
        log::info!("[process] Launching graphics: {}", exe.display());
        let mut command = Command::new(&exe);
        command.args(["--api-base-url", &format!("{}/api/v1", api_base_url.trim_end_matches('/'))]);
        #[cfg(not(target_os = "windows"))]
        command.args(["--ipc-port", &self.launch.ipc_port.to_string()]);
        let child = command
            .current_dir(exe.parent().unwrap_or(Path::new(".")))
            .stdin(Stdio::null())
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()
            .map_err(|e| format!("Failed to launch graphics: {e}"))?;
        // Graphics holds no state, so it can be terminated along with Tauri if Tauri is forcibly stopped. Outside
        // Windows there is no Job Object; Unity quits by itself when its IPC socket to Tauri closes.
        #[cfg(target_os = "windows")]
        if let Some(job) = &self.job {
            job.assign(&child);
        }
        self.graphic = Some(child);
        Ok(())
    }
}

/// Launch the core. Tauri keeps its stdin pipe open and closes it to signal shutdown (even if
/// Tauri crashes, the OS closes the pipe, allowing the core to write the exit autosave and
/// exit). Therefore, do not put the core in a Job Object that would terminate it immediately with Tauri.
/// Only a quit the player confirmed writes `PLAYER_QUIT` before closing, so the core exits without saving.
/// Clear `GENESIS_APP_ID` before applying store-supplied values so launches without store integration
/// do not inherit it from the parent environment and reuse the offline authentication cache.
fn spawn_core(exe: &Path, port: u16, env: &[(&'static str, OsString)]) -> std::io::Result<Child> {
    log::info!("[process] Launching core: {} (port {port})", exe.display());
    let mut command = Command::new(exe);
    command
        .arg("--attached")
        .current_dir(exe.parent().unwrap_or(Path::new(".")))
        .env("GENESIS_API_PORT", port.to_string())
        .env_remove("GENESIS_APP_ID")
        .envs(env.iter().map(|(key, value)| (*key, value.as_os_str())))
        .stdin(Stdio::piped())
        .stdout(Stdio::null())
        .stderr(Stdio::null());
    #[cfg(target_os = "windows")]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(CREATE_NO_WINDOW);
    }
    command.spawn()
}

/// Start child processes. If launching the core, wait for a response before starting graphics, which
/// queries the core immediately on startup. If startup cannot continue, exit the app and return false.
pub fn start_children(app: &AppHandle, state: &SharedState) -> bool {
    let (core, api_base_url, env) = {
        let guard = state.lock();
        let launch = &guard.processes.launch;
        (launch.core.clone(), guard.api_base_url.clone(), launch.core_env.clone())
    };
    if let Some((exe, port)) = core {
        match spawn_core(&exe, port, &env) {
            Ok(child) => state.lock().processes.core = Some(child),
            Err(error) => {
                log::error!("[process] Failed to launch core: {error}");
                request_app_exit(app, state);
                return false;
            }
        }
        if !wait_core_ready(state) {
            request_app_exit(app, state);
            return false;
        }
    }
    let spawned = state.lock().processes.spawn_graphic(&api_base_url);
    if let Err(error) = spawned {
        log::error!("[process] {error}");
        request_app_exit(app, state);
        return false;
    }
    true
}

/// Wait for the launched core to respond with version information. Return false if it exits first or times out.
fn wait_core_ready(state: &SharedState) -> bool {
    let deadline = Instant::now() + CORE_READY_TIMEOUT;
    loop {
        if tauri::async_runtime::block_on(crate::version::core_info(state)).is_ok() {
            log::info!("[process] Core is ready");
            return true;
        }
        let exited = {
            let mut guard = state.lock();
            guard.processes.core.as_mut().map_or(true, |child| !matches!(child.try_wait(), Ok(None)))
        };
        if exited {
            log::error!("[process] Core exited before becoming ready");
            return false;
        }
        if Instant::now() >= deadline {
            log::error!("[process] Core did not respond within {} seconds", CORE_READY_TIMEOUT.as_secs());
            return false;
        }
        std::thread::sleep(Duration::from_millis(200));
    }
}

enum ChildEvent {
    CoreExited(ExitStatus),
    GraphicExited(ExitStatus),
}

/// Monitor children until the app exits, occupying the calling thread. Core exit:
/// city state is lost, so exit the app. Normal graphics exit (exit 0): the user
/// closed the 3D window, so exit the app. Graphics crash: restart, since state
/// remains in the core and the new Unity instance can restore the city itself. If
///   crashes recur within a short interval, consider recovery impossible and exit the app.
pub fn watch_children(app: &AppHandle, state: &SharedState) {
    loop {
        std::thread::sleep(Duration::from_millis(500));
        let event = {
            let mut guard = state.lock();
            if guard.processes.exiting {
                return;
            }
            poll_children(&mut guard.processes)
        };
        match event {
            None => {}
            Some(ChildEvent::CoreExited(status)) => {
                log::error!("[process] Core exited ({status}); exiting app");
                request_app_exit(app, state);
            }
            Some(ChildEvent::GraphicExited(status)) if status.success() => {
                log::info!("[process] Graphics exited; exiting app");
                request_app_exit(app, state);
            }
            Some(ChildEvent::GraphicExited(status)) => {
                let respawned = {
                    let mut guard = state.lock();
                    let api_base_url = guard.api_base_url.clone();
                    let processes = &mut guard.processes;
                    if is_crash_loop(&mut processes.graphic_crashes, Instant::now()) {
                        Err(format!("Graphics exited abnormally twice within {} seconds ({status})", GRAPHIC_CRASH_WINDOW.as_secs()))
                    } else {
                        log::warn!("[process] Graphics exited abnormally ({status}); restarting");
                        processes.spawn_graphic(&api_base_url)
                    }
                };
                if let Err(error) = respawned {
                    log::error!("[process] {error}; exiting app");
                    request_app_exit(app, state);
                }
            }
        }
    }
}

fn poll_children(processes: &mut Processes) -> Option<ChildEvent> {
    if let Some(Ok(Some(status))) = processes.core.as_mut().map(Child::try_wait) {
        processes.core = None;
        return Some(ChildEvent::CoreExited(status));
    }
    if let Some(Ok(Some(status))) = processes.graphic.as_mut().map(Child::try_wait) {
        processes.graphic = None;
        return Some(ChildEvent::GraphicExited(status));
    }
    None
}

/// Record the crash time and return whether the latest two crashes fall within GRAPHIC_CRASH_WINDOW.
fn is_crash_loop(crashes: &mut VecDeque<Instant>, now: Instant) -> bool {
    crashes.push_back(now);
    while crashes.len() > 2 {
        crashes.pop_front();
    }
    crashes.len() == 2 && now.duration_since(crashes[0]) < GRAPHIC_CRASH_WINDOW
}

/// Quit the player confirmed with the Exit button. The confirmation says progress is not autosaved, so tell
/// the core to skip the exit autosave, then join the common shutdown.
pub fn request_player_quit(app: &AppHandle, state: &SharedState) {
    if let Some(stdin) = state.lock().processes.core.as_mut().and_then(|core| core.stdin.as_mut()) {
        let _ = stdin.write_all(PLAYER_QUIT);
    }
    request_app_exit(app, state);
}

/// Application-wide shutdown. Route every source here (Exit button, window
/// close, graphics/core exit, or connection failure). Subsequent calls do nothing.
///
/// 1. Hide windows to block interaction while saving. 2. Send
/// system:shutdown to graphics (ignore disconnected or failed sends). 3.
/// Close stdin of the core we launched, then wait for it to finish saving and
/// exit. 4. Terminate remaining children and exit the UI itself.
pub fn request_app_exit(app: &AppHandle, state: &SharedState) {
    let (core, graphic) = {
        let mut guard = state.lock();
        if guard.processes.exiting {
            return;
        }
        guard.processes.exiting = true;
        (guard.processes.core.take(), guard.processes.graphic.take())
    };
    for window in app.webview_windows().values() {
        let _ = window.hide();
    }
    let _ = crate::ipc::send_ui_action(
        state,
        String::new(),
        None,
        "system:shutdown".to_string(),
        serde_json::json!({}),
    );
    if let Some(mut core) = core {
        drop(core.stdin.take());
        wait_or_kill(&mut core, CORE_EXIT_TIMEOUT);
    }
    if let Some(mut graphic) = graphic {
        wait_or_kill(&mut graphic, GRAPHIC_EXIT_TIMEOUT);
    }
    app.exit(0);
}

fn wait_or_kill(child: &mut Child, timeout: Duration) {
    let deadline = Instant::now() + timeout;
    while Instant::now() < deadline {
        match child.try_wait() {
            Ok(None) => std::thread::sleep(Duration::from_millis(100)),
            _ => return,
        }
    }
    let _ = child.kill();
    let _ = child.wait();
}

#[cfg(target_os = "windows")]
mod job {
    use windows_sys::Win32::Foundation::{CloseHandle, HANDLE};
    use windows_sys::Win32::System::JobObjects::{
        AssignProcessToJobObject, CreateJobObjectW, JobObjectExtendedLimitInformation, SetInformationJobObject,
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
    };

    /// Job that terminates contained processes when its handle closes (on Tauri exit,
    /// including forced termination). Retain the handle and let the OS close it when the process exits.
    pub struct Job(HANDLE);

    // The handle may be used from any thread.
    unsafe impl Send for Job {}

    impl Job {
        pub fn create() -> Option<Self> {
            unsafe {
                let handle = CreateJobObjectW(std::ptr::null(), std::ptr::null());
                if handle.is_null() {
                    return None;
                }
                let mut info: JOBOBJECT_EXTENDED_LIMIT_INFORMATION = std::mem::zeroed();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                let applied = SetInformationJobObject(
                    handle,
                    JobObjectExtendedLimitInformation,
                    &info as *const JOBOBJECT_EXTENDED_LIMIT_INFORMATION as *const core::ffi::c_void,
                    std::mem::size_of::<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>() as u32,
                );
                if applied == 0 {
                    CloseHandle(handle);
                    return None;
                }
                Some(Self(handle))
            }
        }

        pub fn assign(&self, child: &std::process::Child) {
            use std::os::windows::io::AsRawHandle;
            if unsafe { AssignProcessToJobObject(self.0, child.as_raw_handle() as HANDLE) } == 0 {
                log::warn!("[process] Failed to assign graphics to Job Object");
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn crash_loop_needs_two_crashes_within_the_window() {
        let start = Instant::now();
        let mut crashes = VecDeque::new();
        assert!(!is_crash_loop(&mut crashes, start));
        assert!(is_crash_loop(&mut crashes, start + GRAPHIC_CRASH_WINDOW - Duration::from_secs(1)));
    }

    #[test]
    fn crashes_far_apart_are_restarted_each_time() {
        let start = Instant::now();
        let mut crashes = VecDeque::new();
        for i in 0..4 {
            assert!(!is_crash_loop(&mut crashes, start + (GRAPHIC_CRASH_WINDOW + Duration::from_secs(1)) * i));
        }
        assert_eq!(crashes.len(), 2);
    }

    #[test]
    fn resolve_core_exe_prefers_macos_bundle_resources_helpers_then_adjacent() {
        let base = std::env::temp_dir().join(format!("genesis-proc-test-{}", uuid::Uuid::new_v4()));
        let macos_dir = base.join("City Genesis.app/Contents/MacOS");
        let resources_core = base.join("City Genesis.app/Contents/Resources/Core");
        let helper_core = base.join("City Genesis.app/Contents/Helpers/Core");
        let adjacent_core = macos_dir.join("Core");
        std::fs::create_dir_all(&resources_core).unwrap();
        std::fs::create_dir_all(&helper_core).unwrap();
        std::fs::create_dir_all(&adjacent_core).unwrap();

        let file_name = format!("genesis{}", std::env::consts::EXE_SUFFIX);
        let adjacent_exe = adjacent_core.join(&file_name);
        std::fs::write(&adjacent_exe, b"").unwrap();
        assert_eq!(resolve_core_exe(&macos_dir), Some(adjacent_exe));

        let helper_exe = helper_core.join(&file_name);
        std::fs::write(&helper_exe, b"").unwrap();
        assert_eq!(resolve_core_exe(&macos_dir), Some(helper_exe));

        let resources_exe = resources_core.join(&file_name);
        std::fs::write(&resources_exe, b"").unwrap();
        assert_eq!(resolve_core_exe(&macos_dir), Some(resources_exe));

        let _ = std::fs::remove_dir_all(&base);
    }
}
