import i18n, { type BackendModule } from "i18next";
import { initReactI18next } from "react-i18next";
import { DEFAULT_LANGUAGE, SUPPORTED_LANGUAGES, textDirection, type SupportedLanguage } from "../utils/locale";

// 分野別 JSON を従来のキーで参照できるよう、要求された言語だけを単一の translation 名前空間にまとめる。
const translationModules = import.meta.glob<Record<string, unknown>>("./*/*.json", { import: "default" });

async function loadTranslations(language: string): Promise<Record<string, unknown>> {
  const prefix = `./${language}/`;
  const domains = await Promise.all(
    Object.entries(translationModules)
      .filter(([path]) => path.startsWith(prefix))
      .map(([, load]) => load()),
  );
  return Object.assign({}, ...domains);
}

// i18next にフォールバックの読み込み、取得済みデータの再利用、非同期の言語切り替えを任せる。
const translationBackend: BackendModule = {
  type: "backend",
  init() {},
  read(language, _namespace, callback) {
    void loadTranslations(language).then(
      (resources) => callback(null, resources),
      (error) => callback(error, false),
    );
  },
};

export async function initializeTranslations(language: SupportedLanguage): Promise<void> {
  i18n.on("languageChanged", (language) => {
    document.documentElement.dir = textDirection(language);
  });
  i18n.on("failedLoading", (language, namespace, error) => {
    console.error(`Failed to load translations: ${language}/${namespace}`, error);
  });

  await i18n.use(initReactI18next).use(translationBackend).init({
    lng: language,
    fallbackLng: DEFAULT_LANGUAGE,
    // zh-Hans などの対応言語コードをそのまま読み込み、基底言語のリソースを要求しない。
    load: "currentOnly",
    nonExplicitSupportedLngs: false,
    supportedLngs: [...SUPPORTED_LANGUAGES],
    interpolation: {
      escapeValue: false,
    },
  });
}

export default i18n;
