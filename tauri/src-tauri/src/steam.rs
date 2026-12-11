//! Steam store integration (Cargo feature `steam`): initialize Steam, pass through the launched
//! App ID and Steam-managed folders (DLC/Workshop), send authentication tickets to the core for
//! verification, and copy the achievements the core records in the player profile to Steam.
//!
//! Continue without integration when launched outside Steam (no Steam client or unknown
//! App ID). Without `GENESIS_APP_ID`, the core skips the offline authentication cache and stays
//! unverified, subject to the unverified population limit. Do not call RestartAppIfNecessary,
//! since playing unverified outside Steam is supported.
//! Graphics (Unity) also initializes SteamAPI for the overlay but does not handle verification.

use std::ffi::OsString;
use std::path::{Path, PathBuf};
use std::sync::mpsc::Receiver;
use std::sync::OnceLock;
use std::time::{Duration, Instant};
use steamworks::{AuthTicket, Client, TicketForWebApiResponse};

/// チケット識別子。コアと共有する定数を build.rs が `src/constants.ts` から埋め込む。
const TICKET_IDENTITY: &str = env!("CG_STEAM_TICKET_IDENTITY");

/// Core response retry interval and timeout (actually wait only when the core was started externally).
const CORE_WAIT_INTERVAL: Duration = Duration::from_secs(3);
const CORE_WAIT_TIMEOUT: Duration = Duration::from_secs(60);
/// Maximum wait for a ticket callback.
const TICKET_TIMEOUT: Duration = Duration::from_secs(10);
/// Retry count and initial/maximum intervals for temporary failures (no ticket, or unreachable core/verification server).
const MAX_ATTEMPTS: u32 = 10;
const BACKOFF_INITIAL: Duration = Duration::from_secs(5);
const BACKOFF_MAX: Duration = Duration::from_secs(60);

static CLIENT: OnceLock<Client> = OnceLock::new();

/// SteamAPI を初期化し、コアへ渡す環境変数(起動 App ID と DLC/Workshop フォルダ)を返す。
/// 失敗時は空を返し、Steam 連携なしで続行する(コアは認証キャッシュを使わず未認証で起動する)。
pub fn init() -> Vec<(&'static str, OsString)> {
    let client = match Client::init() {
        Ok(client) => client,
        Err(error) => {
            log::warn!("[steam] Failed to initialize Steam; continuing without Steam integration: {error}");
            return Vec::new();
        }
    };
    let pump = client.clone();
    std::thread::spawn(move || loop {
        pump.run_callbacks();
        std::thread::sleep(Duration::from_millis(100));
    });
    let env = core_env(&client);
    let _ = CLIENT.set(client);
    env
}

/// 起動した App ID と Steam 管理フォルダをコア用の環境変数にまとめる。
/// DLC はインストール先直下の `dlc/`、Workshop は同じライブラリの `steamapps/workshop/content/<App ID>`
/// (`steamapps` は `steamapps/common/<game>` の2階層上)。
fn core_env(client: &Client) -> Vec<(&'static str, OsString)> {
    let app_id = client.utils().app_id();
    let app_id_str = app_id.0.to_string();
    let install_dir = PathBuf::from(client.apps().app_install_dir(app_id));
    let mut env = vec![
        ("GENESIS_APP_ID", OsString::from(&app_id_str)),
        ("GENESIS_DLC_DIR", install_dir.join("dlc").into_os_string()),
    ];
    if let Some(steamapps) = install_dir.parent().and_then(Path::parent) {
        env.push((
            "GENESIS_WORKSHOP_DIR",
            steamapps.join("workshop").join("content").join(&app_id_str).into_os_string(),
        ));
    }
    env
}

/// UI language code for the game language set in Steam. Steam always answers with a language registered for the app
/// in Steamworks (the player's choice, else the Steam UI language or its regional variant, else English); return
/// None for registered languages the UI does not support and when Steam initialization failed.
pub fn game_language() -> Option<&'static str> {
    match CLIENT.get()?.apps().current_game_language().as_str() {
        "japanese" => Some("ja"),
        "english" => Some("en"),
        "latam" => Some("es-419"),
        "schinese" => Some("zh-Hans"),
        "tchinese" => Some("zh-Hant"),
        "french" => Some("fr"),
        "koreana" => Some("ko"),
        "german" => Some("de"),
        "polish" => Some("pl"),
        "russian" => Some("ru"),
        "brazilian" => Some("pt-BR"),
        "spanish" => Some("es-ES"),
        "turkish" => Some("tr"),
        "italian" => Some("it"),
        "indonesian" => Some("id"),
        "arabic" => Some("ar"),
        "portuguese" => Some("pt-PT"),
        "ukrainian" => Some("uk"),
        "thai" => Some("th"),
        "vietnamese" => Some("vi"),
        "malay" => Some("ms"),
        "dutch" => Some("nl"),
        "swedish" => Some("sv"),
        "norwegian" => Some("nb"),
        "danish" => Some("da"),
        "finnish" => Some("fi"),
        "czech" => Some("cs"),
        "hungarian" => Some("hu"),
        "romanian" => Some("ro"),
        "bulgarian" => Some("bg"),
        "greek" => Some("el"),
        _ => None,
    }
}

/// Current Steam user's display name (persona name), or None when Steam is unavailable.
pub fn persona_name() -> Option<String> {
    let name = CLIENT.get()?.friends().name();
    let trimmed = name.trim();
    if trimmed.is_empty() {
        None
    } else {
        Some(trimmed.to_string())
    }
}

/// Start core ticket verification on a separate thread. Do nothing if Steam initialization failed.
pub fn start_verification(api_base_url: String) {
    let Some(client) = CLIENT.get().cloned() else { return };
    std::thread::spawn(move || verify(&client, api_base_url.trim_end_matches('/')));
}

/// Obtain a ticket and send it to the core's `POST /api/v1/system/verify`. The core queries the verification server and retains the
/// result. Send on every launch even if cached verification succeeds, refreshing owned-pack keys to enable DLC purchased since the last
/// launch. Do not retry 401/403, which definitively reject the ticket. For other failures, obtain a new ticket and retry after a delay.
fn verify(client: &Client, base: &str) {
    let http = reqwest::blocking::Client::builder().timeout(Duration::from_secs(30)).build().unwrap_or_default();
    if !wait_for_core(&http, base) {
        log::warn!("[steam] Could not connect to core; aborting ticket verification");
        return;
    }

    let app_id = client.utils().app_id().0.to_string();
    let (sender, receiver) = std::sync::mpsc::channel();
    let _callback = client.register_callback(move |response: TicketForWebApiResponse| {
        let _ = sender.send(response);
    });
    let user = client.user();
    let mut backoff = BACKOFF_INITIAL;
    for attempt in 1..=MAX_ATTEMPTS {
        // Tickets are single-use; obtain a new one each time.
        let ticket = user.authentication_session_ticket_for_webapi(TICKET_IDENTITY);
        let result = match receive_ticket(&receiver, ticket) {
            Some(bytes) => {
                let body = serde_json::json!({ "app_id": app_id, "ticket": to_hex(&bytes) });
                http.post(format!("{base}/api/v1/system/verify")).json(&body).send().map_err(|e| e.to_string())
            }
            None => Err("Failed to obtain ticket".to_string()),
        };
        user.cancel_authentication_ticket(ticket);
        match result {
            Ok(response) => {
                let status = response.status();
                // Drain the response body before dropping so Windows/asyncio does not log ConnectionResetError (WinError 10054).
                let _ = response.bytes();
                if status.is_success() {
                    log::info!("[steam] Ticket verified");
                    return;
                }
                if matches!(status.as_u16(), 401 | 403) {
                    log::warn!("[steam] Ticket rejected; continuing unverified");
                    return;
                }
                log::warn!("[steam] Verification failed (HTTP {status}) ({attempt}/{MAX_ATTEMPTS})");
            }
            Err(error) => log::warn!("[steam] Verification failed: {error} ({attempt}/{MAX_ATTEMPTS})"),
        }
        std::thread::sleep(backoff);
        backoff = (backoff * 2).min(BACKOFF_MAX);
    }
    log::warn!("[steam] Verification failed after {MAX_ATTEMPTS} attempts; continuing unverified");
}

/// Wait for the core to respond. Return false on timeout.
fn wait_for_core(http: &reqwest::blocking::Client, base: &str) -> bool {
    let deadline = Instant::now() + CORE_WAIT_TIMEOUT;
    loop {
        let responded = http
            .get(format!("{base}/api/v1/sessions"))
            .send()
            .ok()
            .is_some_and(|response| {
                let ok = response.status().is_success();
                let drained = response.bytes().is_ok();
                ok && drained
            });
        if responded {
            return true;
        }
        if Instant::now() >= deadline {
            return false;
        }
        std::thread::sleep(CORE_WAIT_INTERVAL);
    }
}

/// Wait for the specified ticket's callback and return its contents. Discard responses to earlier requests.
fn receive_ticket(receiver: &Receiver<TicketForWebApiResponse>, ticket: AuthTicket) -> Option<Vec<u8>> {
    let deadline = Instant::now() + TICKET_TIMEOUT;
    while let Some(remaining) = deadline.checked_duration_since(Instant::now()) {
        let response = receiver.recv_timeout(remaining).ok()?;
        if response.ticket_handle != ticket {
            continue;
        }
        return match response.result {
            Ok(()) => {
                let length = usize::try_from(response.ticket_len).unwrap_or(0).min(response.ticket.len());
                Some(response.ticket[..length].to_vec())
            }
            Err(error) => {
                log::warn!("[steam] Failed to obtain ticket: {error}");
                None
            }
        };
    }
    None
}

/// Bring Steam achievements in line with the player profile (`achievements` of GET /api/v1/profile) on a separate thread.
/// The core judges and records unlocks; Steam holds a copy. Sending the whole profile each time also delivers
/// achievements earned while Steam was not running, and leaves already unlocked ones untouched.
pub fn sync_achievements(api_base_url: String) {
    let Some(client) = CLIENT.get().cloned() else { return };
    std::thread::spawn(move || {
        let http = reqwest::blocking::Client::builder().timeout(Duration::from_secs(30)).build().unwrap_or_default();
        let base = api_base_url.trim_end_matches('/');
        if wait_for_core(&http, base) {
            send_profile_achievements(&client, &http, base);
        }
    });
}

fn send_profile_achievements(client: &Client, http: &reqwest::blocking::Client, base: &str) {
    let profile: Result<serde_json::Value, String> = http
        .get(format!("{base}/api/v1/profile"))
        .send()
        .map_err(|e| e.to_string())
        .and_then(|response| {
            let status = response.status();
            let bytes = response.bytes().map_err(|e| e.to_string())?;
            if !status.is_success() {
                return Err(format!("HTTP {status}"));
            }
            serde_json::from_slice(&bytes).map_err(|e| e.to_string())
        });
    let names: Vec<String> = match profile {
        Ok(profile) => profile["achievements"]
            .as_array()
            .map(|items| items.iter().filter_map(|item| item.as_str().map(str::to_string)).collect())
            .unwrap_or_default(),
        Err(error) => {
            log::warn!("[steam] Failed to fetch profile; skipping achievement sync: {error}");
            return;
        }
    };
    let stats = client.user_stats();
    let mut unlocked = 0;
    for name in &names {
        let achievement = stats.achievement(name);
        if achievement.get() == Ok(true) {
            continue;
        }
        // Fails for API names not registered in Steamworks, or before Steam has delivered the user's stats.
        match achievement.set() {
            Ok(()) => unlocked += 1,
            Err(()) => log::warn!("[steam] Failed to unlock achievement {name}"),
        }
    }
    if unlocked > 0 {
        match stats.store_stats() {
            Ok(()) => log::info!("[steam] Unlocked {unlocked} achievements"),
            Err(()) => log::warn!("[steam] Failed to store achievements to Steam"),
        }
    }
}

fn to_hex(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}
