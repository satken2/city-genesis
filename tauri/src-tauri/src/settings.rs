use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::path::PathBuf;
use tauri::AppHandle;
use tauri::Manager;

const SETTINGS_FILE_NAME: &str = "settings.json";

/// Supported UI languages. Keep in sync with SUPPORTED_LANGUAGES in src/utils/locale.ts and the table in steam::game_language.
const SUPPORTED_LANGUAGES: [&str; 31] = [
    "ja", "en", "es-419", "zh-Hans", "zh-Hant", "fr", "ko", "de", "pl", "ru", "pt-BR", "es-ES", "tr", "it", "id", "ar",
    "pt-PT", "uk", "th", "vi", "ms", "nl", "sv", "nb", "da", "fi", "cs", "hu", "ro", "bg", "el",
];
/// Initial language when neither Steam nor the OS gives a supported language.
const FALLBACK_LANGUAGE: &str = "en";
/// Regions that write Chinese in Traditional script, for tags without a script subtag (zh-TW, zh-HK, zh-MO).
const TRADITIONAL_CHINESE_REGIONS: [&str; 3] = ["tw", "hk", "mo"];

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct GraphicsSettings {
    /// Quality preset ("low" | "standard" | "high").
    pub quality: String,
    pub red_blue_indicators: bool,
    pub sun_shadows: bool,
    pub soft_shadows: bool,
    pub prop_shadows: bool,
    pub grass: bool,
    pub ambient_occlusion: bool,
    pub smaa: bool,
    pub msaa: bool,
    pub motion_blur: bool,
    pub close_models: bool,
    pub detail_models: bool,
    pub building_animations: bool,
    pub building_fade: bool,
    pub vehicles: bool,
    pub car_yielding: bool,
    pub pedestrians: bool,
    pub sign_text: bool,
    pub prop_distance_scale: f64,
    pub far_distance_scale: f64,
}

impl Default for GraphicsSettings {
    fn default() -> Self {
        Self {
            quality: "standard".to_string(),
            red_blue_indicators: false,
            sun_shadows: true,
            soft_shadows: true,
            prop_shadows: true,
            grass: true,
            ambient_occlusion: true,
            smaa: true,
            msaa: true,
            motion_blur: true,
            close_models: true,
            detail_models: true,
            building_animations: true,
            building_fade: true,
            vehicles: true,
            car_yielding: true,
            pedestrians: true,
            sign_text: true,
            prop_distance_scale: 1.0,
            far_distance_scale: 1.0,
        }
    }
}

/**
 * Application settings structure. Centralizes user settings such as language, font size, volume, HUD/popup
 * monitors, and hint bar/citizen voice visibility. serde's default attributes allow safe deserialization when settings are
 * missing from the file.
 */
#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct AppSettings {
    pub language: String,
    /// 未指定なら、Steam・OS・保存済みの言語設定から決まった UI 言語に通貨単位を合わせる。
    pub currency_unit: Option<String>,
    pub font_size: f64,
    /// UI テーマ(UI の utils/settings.ts の UI_THEMES)。知らない値は UI が既定の見た目で描く。
    pub ui_theme: String,
    /// UI の明暗(UI の utils/settings.ts の UI_COLOR_MODES)。テーマと組み合わせて色の値の組を選ぶ。
    pub ui_color_mode: String,
    pub volumes: HashMap<String, u8>,
    pub monitor_index: usize,
    pub hintbar_visible: bool,
    /// Whether to show the top-right citizen voice card.
    pub citizen_voice_visible: bool,
    /// Multi-display mode (show popups on a monitor separate from the HUD).
    pub multi_display: bool,
    /// Popup monitor in multi-display mode.
    pub popup_monitor_index: usize,
    /// 提示済みの初回字幕の版(`opening::OPENING_EDITION`)。0 は未提示。
    pub opening_presented_edition: u32,
    /// Whether the player has read the first-time guide to the cockpit and icon panel to the end.
    pub hud_guide_presented: bool,
    /// ヘルプを一度自動で開いたウィンドウ種別(UI の components/help/WindowHelp.tsx)。
    pub window_help_seen: Vec<String>,
    /// ターンが終わるたびに都市の自動保存へ上書きするか。コアの終了時の自動保存はこの設定によらない。
    pub autosave: bool,
    /// ターンの残り時間が進む間と計算中の空(UI の utils/settings.ts の TURN_SKIES)。
    pub turn_sky: String,
    /// 3D 描画設定。UI の設定画面から変更し、IPC (`graphics:set`) で Unity へ同期する。
    pub graphics: GraphicsSettings,
}

impl Default for AppSettings {
    fn default() -> Self {
        let mut volumes = HashMap::new();
        volumes.insert("master".to_string(), 80);
        volumes.insert("bgm".to_string(), 60);
        volumes.insert("sfx".to_string(), 70);
        Self {
            language: initial_language(),
            currency_unit: None,
            font_size: 13.0, // Body text size in px. Match the UI's FONT_SIZE_PRESETS.medium.
            ui_theme: "signage".to_string(),
            ui_color_mode: "dark".to_string(),
            volumes,
            monitor_index: 0,
            hintbar_visible: true,
            citizen_voice_visible: true,
            multi_display: false,
            popup_monitor_index: 0,
            opening_presented_edition: 0,
            hud_guide_presented: false,
            window_help_seen: Vec::new(),
            autosave: true,
            turn_sky: "noon".to_string(),
            graphics: GraphicsSettings::default(),
        }
    }
}

/**
 * Language before the player chooses one: the game language set in Steam, then the OS display languages in the
 * user's preference order, then English. Once settings are saved, the saved language takes precedence.
 */
fn initial_language() -> String {
    #[cfg(feature = "steam")]
    if let Some(language) = crate::steam::game_language() {
        return language.to_string();
    }
    os_languages()
        .iter()
        .find_map(|tag| language_from_locale_tag(tag))
        .unwrap_or(FALLBACK_LANGUAGE)
        .to_string()
}

/// Map a BCP 47 tag (ja-JP, zh-Hant-HK, ...) to a supported language by its primary subtag. A language with regional
/// resources picks the code whose region appears in the tag, else its first code in SUPPORTED_LANGUAGES (es-MX → es-419,
/// pt-AO → pt-BR). Chinese resources are split by script.
fn language_from_locale_tag(tag: &str) -> Option<&'static str> {
    let subtags: Vec<String> = tag.split(['-', '_']).map(str::to_ascii_lowercase).collect();
    let has = |subtag: &str| subtags.iter().any(|s| s == subtag);
    let primary = subtags.first()?.as_str();
    if primary == "zh" {
        let traditional = has("hant") || (!has("hans") && TRADITIONAL_CHINESE_REGIONS.iter().any(|r| has(r)));
        return Some(if traditional { "zh-Hant" } else { "zh-Hans" });
    }
    let candidates: Vec<&'static str> =
        SUPPORTED_LANGUAGES.iter().copied().filter(|code| code.split('-').next() == Some(primary)).collect();
    let in_tag = |region: &str| subtags[1..].iter().any(|s| s.eq_ignore_ascii_case(region));
    candidates.iter().copied().find(|code| code.split('-').nth(1).is_some_and(in_tag)).or(candidates.first().copied())
}

/// Windows display languages in the user's preference order, as MUI names (ja-JP, zh-TW, ...).
#[cfg(target_os = "windows")]
fn os_languages() -> Vec<String> {
    use windows_sys::Win32::Globalization::{GetUserPreferredUILanguages, MUI_LANGUAGE_NAME};
    let mut count = 0u32;
    let mut len = 0u32;
    unsafe {
        if GetUserPreferredUILanguages(MUI_LANGUAGE_NAME, &mut count, std::ptr::null_mut(), &mut len) == 0 {
            return Vec::new();
        }
        let mut buffer = vec![0u16; len as usize];
        if GetUserPreferredUILanguages(MUI_LANGUAGE_NAME, &mut count, buffer.as_mut_ptr(), &mut len) == 0 {
            return Vec::new();
        }
        buffer
            .split(|&c| c == 0)
            .filter(|name| !name.is_empty())
            .map(String::from_utf16_lossy)
            .collect()
    }
}

/// OS language detection is implemented only for Windows.
#[cfg(not(target_os = "windows"))]
fn os_languages() -> Vec<String> {
    Vec::new()
}

/**
 * Get the full settings file path. Use Tauri's app_config_dir to place settings.json under the OS standard
 * configuration directory. Create the directory automatically if missing.
 */
fn settings_path(app: &AppHandle) -> Result<PathBuf, String> {
    let dir = app.path().app_config_dir().map_err(|e| e.to_string())?;
    std::fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    Ok(dir.join(SETTINGS_FILE_NAME))
}

/**
 * Load the settings file. Return defaults if the file is missing or cannot be parsed so the application keeps
 * working on first launch or with corrupted settings.
 */
pub fn load_settings(app: &AppHandle) -> AppSettings {
    match settings_path(app) {
        Ok(path) => {
            if path.exists() {
                if let Ok(data) = std::fs::read_to_string(&path) {
                    match serde_json::from_str::<AppSettings>(&data) {
                        Ok(settings) => return settings,
                        Err(err) => {
                            eprintln!("Failed to parse settings file: {}", err);
                        }
                    }
                }
            }
        }
        Err(err) => {
            eprintln!("Failed to resolve settings file path: {}", err);
        }
    }
    AppSettings::default()
}

/**
 * Write the settings file. Called by the frontend when settings change so persisted settings can be restored on
 * the next launch.
 */
pub fn save_settings(app: &AppHandle, settings: &AppSettings) -> Result<(), String> {
    let path = settings_path(app)?;
    let data = serde_json::to_string_pretty(settings).map_err(|e| e.to_string())?;
    std::fs::write(&path, data).map_err(|e| e.to_string())?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn old_settings_leave_currency_unit_language_dependent() {
        let settings: AppSettings = serde_json::from_str(r#"{"language":"ja"}"#).unwrap();
        assert_eq!(settings.language, "ja");
        assert_eq!(settings.currency_unit, None);
        assert_eq!(settings.ui_theme, "signage");
        assert_eq!(settings.opening_presented_edition, 0);
        assert_eq!(settings.turn_sky, "noon");
        assert_eq!(settings.graphics, GraphicsSettings::default());
    }

    #[test]
    fn indicator_palette_defaults_to_green_and_preserves_blue() {
        let mut settings: AppSettings = serde_json::from_str(r#"{"graphics":{"quality":"low"}}"#).unwrap();
        assert!(!settings.graphics.red_blue_indicators);
        settings.graphics.red_blue_indicators = true;
        let saved = serde_json::to_string(&settings).unwrap();
        let restored: AppSettings = serde_json::from_str(&saved).unwrap();
        assert!(restored.graphics.red_blue_indicators);
        assert_eq!(restored.graphics.quality, "low");
    }

    #[test]
    fn custom_currency_unit_survives_serialization() {
        let settings: AppSettings = serde_json::from_str(r#"{"language":"en","currency_unit":"コイン"}"#).unwrap();
        let saved = serde_json::to_string(&settings).unwrap();
        let restored: AppSettings = serde_json::from_str(&saved).unwrap();
        assert_eq!(restored.currency_unit.as_deref(), Some("コイン"));
    }

    #[test]
    fn locale_tags_map_to_supported_languages() {
        let cases = [
            ("ja-JP", Some("ja")),
            ("en-GB", Some("en")),
            ("es-ES", Some("es-ES")),
            ("es-419", Some("es-419")),
            ("es-MX", Some("es-419")),
            ("es", Some("es-419")),
            ("zh-CN", Some("zh-Hans")),
            ("zh-SG", Some("zh-Hans")),
            ("zh-TW", Some("zh-Hant")),
            ("zh-HK", Some("zh-Hant")),
            ("zh-Hans-HK", Some("zh-Hans")),
            ("zh-Hant", Some("zh-Hant")),
            ("fr-CA", Some("fr")),
            ("ko-KR", Some("ko")),
            ("de-DE", Some("de")),
            ("pl-PL", Some("pl")),
            ("ru-RU", Some("ru")),
            ("pt_BR", Some("pt-BR")),
            ("tr-TR", Some("tr")),
            ("it-IT", Some("it")),
            ("id-ID", Some("id")),
            ("ar-SA", Some("ar")),
            ("pt-PT", Some("pt-PT")),
            ("pt-AO", Some("pt-BR")),
            ("uk-UA", Some("uk")),
            ("th-TH", Some("th")),
            ("vi-VN", Some("vi")),
            ("ms-MY", Some("ms")),
            ("nl-NL", Some("nl")),
            ("sv-SE", Some("sv")),
            ("nb-NO", Some("nb")),
            ("da-DK", Some("da")),
            ("fi-FI", Some("fi")),
            ("cs-CZ", Some("cs")),
            ("hu-HU", Some("hu")),
            ("ro-RO", Some("ro")),
            ("bg-BG", Some("bg")),
            ("el-GR", Some("el")),
            ("he-IL", None),
            ("", None),
        ];
        for (tag, expected) in cases {
            assert_eq!(language_from_locale_tag(tag), expected, "{tag}");
        }
    }
}
