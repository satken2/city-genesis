import { listen } from "@tauri-apps/api/event";
import { DEFAULT_LANGUAGE, isSupportedLanguage } from "../utils/locale";
import { setCurrencyUnit } from "../utils/money";
import { loadAppSettings, type AppSettings } from "../utils/settings";
import i18n, { initializeTranslations } from "./index";

/** 初回描画の前に言語・通貨単位・UI テーマを復元し、WebView の存続中は設定の更新を受け取る。 */
export async function initializeDisplaySettings(): Promise<void> {
  let latestSettings: AppSettings | undefined;
  let initialized = false;
  let requestedLanguage = DEFAULT_LANGUAGE;

  async function apply(settings: AppSettings) {
    setCurrencyUnit(settings.currency_unit);
    document.documentElement.dataset.uiTheme = settings.ui_theme;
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
  if (settings) document.documentElement.dataset.uiTheme = settings.ui_theme;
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
