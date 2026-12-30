/**
 * URL resolution for the official City Genesis reference site (https://city-genesis.com/).
 *
 * The site publishes localized guide pages under `/<lang>/<slug>/` and catalog anchors that
 * match core IDs (such as `/buildings/#item-<variantId>`). Resolve the current UI language
 * to the site's published language set using the same language+script rule as the site's root
 * redirector, falling back to English for languages not published on the site yet.
 */

import type { AgentMasterEntry } from "../types";
import { resolveSupportedLanguage } from "./locale";

export const GUIDE_SITE_ORIGIN = "https://city-genesis.com";

/** Languages published on city-genesis.com. */
export const GUIDE_SITE_LANGUAGES = [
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
  "id",
] as const;

export type GuideSiteLanguage = (typeof GUIDE_SITE_LANGUAGES)[number];

/** Guide page slugs linked from the UI. */
export type GuidePageSlug =
  | "buildings"
  | "traffic"
  | "zoning"
  | "transit"
  | "regulations";

/** WindowHelp window types that have a matching guide page on city-genesis.com. */
const WINDOW_HELP_GUIDE_PAGES: Readonly<Record<string, GuidePageSlug>> = {
  building_construction: "buildings",
  construction_projects: "buildings",
  parcel_creation: "buildings",
  path_build: "traffic",
  zone_edit: "zoning",
  transit_management: "transit",
  city_regulation: "regulations",
};

/**
 * Map a UI language code to one published on city-genesis.com.
 * Regional variants sharing language and script use the published locale (es-ES → es-419);
 * languages without a published translation fall back to English.
 */
export function resolveGuideLanguage(language: string | undefined): GuideSiteLanguage {
  const uiLang = resolveSupportedLanguage(language);
  if ((GUIDE_SITE_LANGUAGES as readonly string[]).includes(uiLang)) {
    return uiLang as GuideSiteLanguage;
  }
  const primary = uiLang.split("-")[0];
  if (primary === "es") return "es-419";
  return "en";
}

/** Build a URL on city-genesis.com for the given UI language, optional page slug, and optional fragment. */
export function buildGuideUrl(
  language: string | undefined,
  page?: GuidePageSlug,
  hash?: string,
): string {
  const lang = resolveGuideLanguage(language);
  const path = page ? `/${lang}/${page}/` : `/${lang}/`;
  const fragment = hash ? `#${hash}` : "";
  return `${GUIDE_SITE_ORIGIN}${path}${fragment}`;
}

/** URL of the official reference site's top page in the current UI language. */
export function guideTopUrl(language: string | undefined): string {
  return buildGuideUrl(language);
}

/** Guide URL for a WindowHelp window type, or null when no dedicated page exists. */
export function windowHelpGuideUrl(windowType: string, language: string | undefined): string | null {
  const page = WINDOW_HELP_GUIDE_PAGES[windowType];
  return page ? buildGuideUrl(language, page) : null;
}

/**
 * Whether an agent master entry is listed in the site's building catalog (`/buildings/#item-<id>`).
 * Mirrors the site generator rule (`a.building && a.bd_category`).
 */
export function isCatalogBuilding(
  entry: Pick<AgentMasterEntry, "building" | "bd_category"> | null | undefined,
): boolean {
  return Boolean(entry?.building && entry.bd_category);
}

/** Deep-link URL to a building's entry in the official building catalog, or null if not listed. */
export function buildingGuideUrl(
  variantId: number | null | undefined,
  entry: Pick<AgentMasterEntry, "building" | "bd_category"> | null | undefined,
  language: string | undefined,
): string | null {
  if (variantId == null || !isCatalogBuilding(entry)) return null;
  return buildGuideUrl(language, "buildings", `item-${variantId}`);
}
