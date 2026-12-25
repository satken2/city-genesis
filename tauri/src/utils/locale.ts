/**
 * Shared display language definitions. Manage UI language codes (i18next) and BCP47 number/date formatting
 * locales together. Add languages only through SUPPORTED_LANGUAGES and INTL_LOCALES here. Codes must match
 * src/i18n/<code>/ directories. Chinese uses script rather than region because Simplified/Traditional vocabulary
 * differs. Spanish (es-419 / es-ES) and Portuguese (pt-BR / pt-PT) have separate regional resources. The first-launch
 * language detection in src-tauri/src/settings.rs and steam.rs also lists these codes.
 */

/** Supported UI language codes. Settings/new-game choices follow this order. */
export const SUPPORTED_LANGUAGES = [
  "ja",
  "en",
  "es-419",
  "zh-Hans",
  "zh-Hant",
  "fr",
  "ko",
  "de",
  "pl",
  "ru",
  "pt-BR",
  "es-ES",
  "tr",
  "it",
  "id",
  "ar",
  "pt-PT",
  "uk",
  "th",
  "vi",
  "ms",
  "nl",
  "sv",
  "nb",
  "da",
  "fi",
  "cs",
  "hu",
  "ro",
  "bg",
  "el",
] as const;

export type SupportedLanguage = (typeof SUPPORTED_LANGUAGES)[number];

/**
 * Language code → locale for Intl APIs. Intl accepts bare language codes, but explicit representative regions
 * make currency and compact number notation (万/億, K/M/B) more predictable. Arabic pins Western digits, since
 * Arabic locales may default to Arabic-Indic digits.
 */
const INTL_LOCALES: Record<SupportedLanguage, string> = {
  ja: "ja-JP",
  en: "en-US",
  "es-419": "es-419",
  "zh-Hans": "zh-Hans-CN",
  "zh-Hant": "zh-Hant-TW",
  fr: "fr-FR",
  ko: "ko-KR",
  de: "de-DE",
  pl: "pl-PL",
  ru: "ru-RU",
  "pt-BR": "pt-BR",
  "es-ES": "es-ES",
  tr: "tr-TR",
  it: "it-IT",
  id: "id-ID",
  ar: "ar-EG-u-nu-latn",
  "pt-PT": "pt-PT",
  uk: "uk-UA",
  th: "th-TH",
  vi: "vi-VN",
  ms: "ms-MY",
  nl: "nl-NL",
  sv: "sv-SE",
  nb: "nb-NO",
  da: "da-DK",
  fi: "fi-FI",
  cs: "cs-CZ",
  hu: "hu-HU",
  ro: "ro-RO",
  bg: "bg-BG",
  el: "el-GR",
};

/** Languages written right to left. Every WebView follows this for the document direction when the language changes. */
const RTL_LANGUAGES: ReadonlySet<SupportedLanguage> = new Set(["ar"]);

/** Text direction of a UI language, for the dir attribute. */
export function textDirection(language: string | undefined): "rtl" | "ltr" {
  return RTL_LANGUAGES.has(resolveSupportedLanguage(language)) ? "rtl" : "ltr";
}

/** Text arrow along the reading direction: forward for "from → to" sequences, back for back buttons. */
export function readingArrow(language: string | undefined, back = false): string {
  return (textDirection(language) === "rtl") !== back ? "←" : "→";
}

/** Fallback for unknown language codes. Match i18n fallbackLng. */
export const DEFAULT_LANGUAGE: SupportedLanguage = "ja";

/** Check whether a string is a supported language code (for validating settings values). */
export function isSupportedLanguage(value: unknown): value is SupportedLanguage {
  return (
    typeof value === "string" &&
    (SUPPORTED_LANGUAGES as readonly string[]).includes(value)
  );
}

/** Regions that write Chinese in Traditional script, for tags without a script subtag (zh-TW, zh-HK, zh-MO). */
const TRADITIONAL_CHINESE_REGIONS = ["tw", "hk", "mo"];

/**
 * Map a BCP 47 tag (ja-JP, zh-Hant-HK, ...) to a supported language by its primary subtag. A language with regional
 * resources picks the code whose region appears in the tag, else the first code of that language in
 * SUPPORTED_LANGUAGES (es-MX → es-419, pt-AO → pt-BR). Chinese is split by script, so infer the script from the region
 * when the tag has no script subtag. Same rule as language_from_locale_tag in src-tauri/src/settings.rs.
 */
export function languageFromLocaleTag(tag: string): SupportedLanguage | undefined {
  const subtags = tag.toLowerCase().split(/[-_]/);
  const primary = subtags[0];
  if (primary === "zh") {
    const traditional =
      subtags.includes("hant") ||
      (!subtags.includes("hans") && subtags.some((subtag) => TRADITIONAL_CHINESE_REGIONS.includes(subtag)));
    return traditional ? "zh-Hant" : "zh-Hans";
  }
  const candidates = SUPPORTED_LANGUAGES.filter((code) => code.split("-")[0] === primary);
  return candidates.find((code) => subtags.slice(1).includes(code.split("-")[1]?.toLowerCase())) ?? candidates[0];
}

/**
 * Normalize an arbitrary code to a supported language, or the default. i18next may return regional codes such
 * as ja-JP. Used to resolve dropdown values that must always select one option.
 */
export function resolveSupportedLanguage(language: string | undefined): SupportedLanguage {
  return languageFromLocaleTag(language ?? "") ?? DEFAULT_LANGUAGE;
}

/**
 * Convert i18n.language to an Intl locale.
 */
export function resolveIntlLocale(language: string | undefined): string {
  return INTL_LOCALES[resolveSupportedLanguage(language)];
}

/**
 * Author-written multilingual text ({language code: text}) for scenario descriptions, initial city names, and
 * goal titles/completion texts. English is mandatory as the fallback when display-language text is absent, matching
 * core localized_text rules.
 */
export type LocalizedText = Partial<Record<SupportedLanguage, string>>;

/** Fallback language when display-language text is absent. */
export const LOCALIZED_TEXT_FALLBACK: SupportedLanguage = "en";

/** Select the first available text in order: requested language → English → supported languages. Return an empty string if none. */
export function resolveLocalizedText(texts: LocalizedText | null | undefined, language: string | undefined): string {
  if (!texts) return "";
  for (const code of [resolveSupportedLanguage(language), LOCALIZED_TEXT_FALLBACK, ...SUPPORTED_LANGUAGES]) {
    const text = texts[code];
    if (text && text.trim()) return text;
  }
  return "";
}

/** Remove whitespace-only language entries before sending. */
export function compactLocalizedText(texts: LocalizedText | null | undefined): LocalizedText {
  const result: LocalizedText = {};
  for (const code of SUPPORTED_LANGUAGES) {
    const text = texts?.[code];
    if (text && text.trim()) result[code] = text;
  }
  return result;
}

/** Whether English text is missing. Even optional fields require English if any language has text. */
export function missingEnglish(texts: LocalizedText | null | undefined, required: boolean): boolean {
  const compact = compactLocalizedText(texts);
  if (compact[LOCALIZED_TEXT_FALLBACK]) return false;
  return required || Object.keys(compact).length > 0;
}
