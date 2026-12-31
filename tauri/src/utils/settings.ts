import { invoke } from "@tauri-apps/api/core";
import { emit } from "@tauri-apps/api/event";

export const GRAPHICS_QUALITIES = ["low", "standard", "high"] as const;
export type GraphicsQuality = (typeof GRAPHICS_QUALITIES)[number];

/** 3D 描画設定。Unity の GraphicsConfig と項目・既定値を揃え、IPC (`graphics:set`) で同期する。 */
export type GraphicsSettings = {
  quality: GraphicsQuality;
  red_blue_indicators: boolean;
  sun_shadows: boolean;
  soft_shadows: boolean;
  prop_shadows: boolean;
  grass: boolean;
  ambient_occlusion: boolean;
  smaa: boolean;
  msaa: boolean;
  motion_blur: boolean;
  close_models: boolean;
  detail_models: boolean;
  building_animations: boolean;
  building_fade: boolean;
  vehicles: boolean;
  car_yielding: boolean;
  pedestrians: boolean;
  sign_text: boolean;
  prop_distance_scale: number;
  far_distance_scale: number;
};

export const DEFAULT_GRAPHICS_SETTINGS: GraphicsSettings = {
  quality: "standard",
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
  prop_distance_scale: 1,
  far_distance_scale: 1,
};

/**
 * Application settings types, matching Rust settings::AppSettings. Includes language, font size, volume,
 * HUD/popup monitors, hint bar/citizen voice visibility, etc. Rust commands (switch_monitor / set_multi_display /
 * switch_popup_monitor) save the three monitor settings; do not overwrite them from the UI.
 */
export type AppSettings = {
  language: string;
  /** 未指定なら UI の表示言語に対応する通貨単位を使う。 */
  currency_unit: string | null;
  font_size: number;
  /** UI テーマ(UI_THEMES)。ルート要素の data-ui-theme に入り、App.css の役割トークンの値の組を選ぶ。 */
  ui_theme: string;
  /** UI の明暗(UI_COLOR_MODES)。ルート要素の data-ui-mode に入り、テーマと組み合わせて色の値の組を選ぶ。 */
  ui_color_mode: string;
  volumes: Record<string, number>;
  monitor_index: number;
  /** Whether to show the top hint bar. */
  hintbar_visible: boolean;
  /** Whether to show the top-right citizen voice card. */
  citizen_voice_visible: boolean;
  /** Multi-display mode (popups on a monitor separate from the HUD). */
  multi_display: boolean;
  /** Popup monitor in multi-display mode. */
  popup_monitor_index: number;
  /** 提示済みの初回字幕の版。0 は未提示。 */
  opening_presented_edition: number;
  /** Whether the player has read the first-time guide to the cockpit and icon panel to the end. */
  hud_guide_presented: boolean;
  /** ヘルプを一度自動で開いたウィンドウ種別(`components/help/WindowHelp.tsx`)。 */
  window_help_seen: string[];
  /** ターンが終わるたびに都市の自動保存へ上書きするか。コアの終了時の自動保存はこの設定によらない。 */
  autosave: boolean;
  /** ターンの残り時間が進む間と計算中の空(TURN_SKIES)。 */
  turn_sky: TurnSky;
  /** 3D 描画設定。 */
  graphics?: GraphicsSettings;
};

/** UI テーマ。先頭が既定で、Rust の AppSettings の既定値と揃える。名前は i18n の settings.uiTheme.<名前>。 */
export const UI_THEMES = ["signage", "capsule", "console"] as const;

/** UI の明暗。先頭が既定で、Rust の AppSettings の既定値と揃える。名前は i18n の settings.uiColorMode.<名前>。 */
export const UI_COLOR_MODES = ["dark", "light"] as const;

/** ターンの残り時間が進む間と計算中の空。Unity の WeatherClock.TurnSky と同じ名前で送る。名前は i18n の settings.turnSky.<名前>。 */
export const TURN_SKIES = ["noon", "evening", "night"] as const;
export type TurnSky = (typeof TURN_SKIES)[number];

/**
 * Load application settings from file. Call Rust load_app_settings to restore persisted JSON settings.
 */
export async function loadAppSettings(): Promise<AppSettings> {
  return invoke<AppSettings>("load_app_settings");
}

/**
 * Save application settings to file through Rust save_app_settings for restoration on the next launch. Also emit
 * settings-updated to apply changes such as volume immediately.
 */
export async function saveAppSettings(settings: AppSettings): Promise<void> {
  await invoke("save_app_settings", { settings });
  await emit("settings-updated", settings);
}

/**
 * ウィンドウ種別のヘルプを見た記録を付け、初めてなら true を返す。記録の変化を表示に使う窓は無いので settings-updated は送らない。
 */
export async function markWindowHelpSeen(windowType: string): Promise<boolean> {
  const settings = await loadAppSettings();
  if (settings.window_help_seen.includes(windowType)) return false;
  await invoke("save_app_settings", { settings: { ...settings, window_help_seen: [...settings.window_help_seen, windowType] } });
  return true;
}
