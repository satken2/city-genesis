import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { DEFAULT_LANGUAGE, isSupportedLanguage } from "../utils/locale";
import { setCurrencyUnit } from "../utils/money";
import { applyIndicatorPalette } from "../utils/indicatorScale";
import { UI_THEMES, loadAppSettings, type AppSettings } from "../utils/settings";
import i18n, { initializeTranslations } from "./index";

/**
 * Window labels that stay in dark mode regardless of the color-mode setting. Their own surfaces
 * (cards, top menu, hint bar, tutorial) do not follow light mode, so shared widgets inside them
 * must not switch to light colors either.
 */
const DARK_ONLY_WINDOW_LABELS = new Set([
  "epoch-result-card", "topmenu", "hintbar", "tutorial",
]);

/** Window labels locked to the signage dark look regardless of the player's UI theme setting. */
const FIXED_SIGNAGE_WINDOW_LABELS = new Set(["topmenu"]);

function resolveUiTheme(theme: string | undefined): string {
  return theme && (UI_THEMES as readonly string[]).includes(theme) ? theme : UI_THEMES[0];
}

function applyUiTheme(settings?: AppSettings) {
  applyIndicatorPalette(settings?.graphics?.red_blue_indicators === true);
  const label = getCurrentWindow().label;
  if (FIXED_SIGNAGE_WINDOW_LABELS.has(label)) {
    document.documentElement.dataset.uiTheme = "signage";
    document.documentElement.dataset.uiMode = "dark";
    return;
  }
  document.documentElement.dataset.uiTheme = resolveUiTheme(settings?.ui_theme);
  document.documentElement.dataset.uiMode = DARK_ONLY_WINDOW_LABELS.has(label) ? "dark" : (settings?.ui_color_mode ?? "dark");
}

/** 初回描画の前に言語・通貨単位・UI テーマと明暗を復元し、WebView の存続中は設定の更新を受け取る。 */
export async function initializeDisplaySettings(): Promise<void> {
  let latestSettings: AppSettings | undefined;
  let initialized = false;
  let requestedLanguage = DEFAULT_LANGUAGE;

  async function apply(settings: AppSettings) {
    setCurrencyUnit(settings.currency_unit);
    applyUiTheme(settings);
    if (isSupportedLanguage(settings.language) && settings.language !== requestedLanguage) {
      requestedLanguage = settings.language;
      await i18n.changeLanguage(requestedLanguage);
    }
  }

  await listen<AppSettings>("settings-updated", ({ payload }) => {
    latestSettings = payload;
    if (initialized) void apply(payload).catch(console.error);
  }).catch(console.error);

  const savedSettings = await loadAppSettings().catch(console.error);
  let settings = latestSettings ?? savedSettings;
  setCurrencyUnit(settings?.currency_unit);
  applyUiTheme(settings || undefined);
  const language = settings?.language;
  if (isSupportedLanguage(language)) requestedLanguage = language;
  await initializeTranslations(requestedLanguage);

  // 設定の取得や翻訳の読み込み中に届いた変更も、初回描画に反映する。
  while (latestSettings && latestSettings !== settings) {
    settings = latestSettings;
    await apply(settings);
  }
  initialized = true;
}
