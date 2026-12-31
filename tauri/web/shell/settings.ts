import { languageFromLocaleTag } from "../../src/utils/locale";
import { DEFAULT_GRAPHICS_SETTINGS, GRAPHICS_QUALITIES, type GraphicsQuality, type GraphicsSettings } from "../../src/utils/settings";

/**
 * アプリの設定。`src-tauri/src/settings.rs` の移植で、項目と既定値は Rust の AppSettings と同じ。
 * exe は設定ファイルに、ブラウザ版は localStorage に保存する。
 * 言語の既定値だけは、Steam の代わりにブラウザの優先言語を順に見て、対応言語が無ければ英語にする。
 */
export interface AppSettings {
  language: string;
  currency_unit: string | null;
  font_size: number;
  ui_theme: string;
  ui_color_mode: string;
  volumes: Record<string, number>;
  monitor_index: number;
  hintbar_visible: boolean;
  citizen_voice_visible: boolean;
  multi_display: boolean;
  popup_monitor_index: number;
  first_launch_presented: boolean;
  hud_guide_presented: boolean;
  window_help_seen: string[];
  autosave: boolean;
  turn_sky: string;
  graphics: GraphicsSettings;
}

const STORAGE_KEY = "city-genesis.settings";

function defaults(): AppSettings {
  return {
    language: navigator.languages.map(languageFromLocaleTag).find((language) => language !== undefined) ?? "en",
    currency_unit: null,
    font_size: 13,
    ui_theme: "signage",
    ui_color_mode: "dark",
    volumes: { master: 80, bgm: 60, sfx: 70 },
    monitor_index: 0,
    hintbar_visible: true,
    citizen_voice_visible: true,
    multi_display: false,
    popup_monitor_index: 0,
    first_launch_presented: false,
    hud_guide_presented: false,
    window_help_seen: [],
    autosave: true,
    turn_sky: "noon",
    graphics: { ...DEFAULT_GRAPHICS_SETTINGS },
  };
}

function normalizeGraphics(raw: unknown): GraphicsSettings {
  const base = DEFAULT_GRAPHICS_SETTINGS;
  if (raw === null || typeof raw !== "object") return { ...base };
  const value = raw as Record<string, unknown>;
  const flag = (key: keyof GraphicsSettings): boolean =>
    typeof value[key] === "boolean" ? (value[key] as boolean) : (base[key] as boolean);
  const scale = (key: "prop_distance_scale" | "far_distance_scale"): number =>
    typeof value[key] === "number" && Number.isFinite(value[key])
      ? Math.max(0.25, Math.min(2, value[key] as number))
      : base[key];
  const quality = typeof value.quality === "string" && (GRAPHICS_QUALITIES as readonly string[]).includes(value.quality)
    ? (value.quality as GraphicsQuality)
    : base.quality;
  return {
    quality,
    red_blue_indicators: flag("red_blue_indicators"),
    sun_shadows: flag("sun_shadows"),
    soft_shadows: flag("soft_shadows"),
    prop_shadows: flag("prop_shadows"),
    grass: flag("grass"),
    ambient_occlusion: flag("ambient_occlusion"),
    smaa: flag("smaa"),
    msaa: flag("msaa"),
    motion_blur: flag("motion_blur"),
    close_models: flag("close_models"),
    detail_models: flag("detail_models"),
    building_animations: flag("building_animations"),
    building_fade: flag("building_fade"),
    vehicles: flag("vehicles"),
    car_yielding: flag("car_yielding"),
    pedestrians: flag("pedestrians"),
    sign_text: flag("sign_text"),
    prop_distance_scale: scale("prop_distance_scale"),
    far_distance_scale: scale("far_distance_scale"),
  };
}

/** serde の `#[serde(default)]` と同じく、無い項目と型の合わない項目は既定値にする。 */
function normalize(raw: unknown): AppSettings {
  const base = defaults();
  if (raw === null || typeof raw !== "object") return base;
  const value = raw as Record<string, unknown>;
  const pick = <K extends keyof AppSettings>(key: K, valid: (v: unknown) => boolean): AppSettings[K] =>
    (valid(value[key]) ? value[key] : base[key]) as AppSettings[K];
  const isNumber = (v: unknown) => typeof v === "number" && Number.isFinite(v);
  return {
    language: pick("language", (v) => typeof v === "string"),
    currency_unit: pick("currency_unit", (v) => v === null || typeof v === "string"),
    font_size: pick("font_size", isNumber),
    ui_theme: pick("ui_theme", (v) => typeof v === "string"),
    ui_color_mode: pick("ui_color_mode", (v) => typeof v === "string"),
    volumes: pick("volumes", (v) => v !== null && typeof v === "object" && Object.values(v as object).every(isNumber)),
    monitor_index: pick("monitor_index", isNumber),
    hintbar_visible: pick("hintbar_visible", (v) => typeof v === "boolean"),
    citizen_voice_visible: pick("citizen_voice_visible", (v) => typeof v === "boolean"),
    multi_display: pick("multi_display", (v) => typeof v === "boolean"),
    popup_monitor_index: pick("popup_monitor_index", isNumber),
    first_launch_presented: value.first_launch_presented === true || value.first_launch_tutorial_prompted === true,
    hud_guide_presented: pick("hud_guide_presented", (v) => typeof v === "boolean"),
    window_help_seen: pick("window_help_seen", (v) => Array.isArray(v) && v.every((item) => typeof item === "string")),
    autosave: pick("autosave", (v) => typeof v === "boolean"),
    turn_sky: pick("turn_sky", (v) => typeof v === "string"),
    graphics: normalizeGraphics(value.graphics),
  };
}

export function loadSettings(): AppSettings {
  try {
    const text = localStorage.getItem(STORAGE_KEY);
    return text === null ? defaults() : normalize(JSON.parse(text));
  } catch (error) {
    console.error("Failed to load settings", error);
    return defaults();
  }
}

export function saveSettings(settings: unknown): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(normalize(settings)));
  } catch (error) {
    throw String(error);
  }
}
