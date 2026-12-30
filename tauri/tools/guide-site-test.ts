/** Verify official reference site language fallback, page URLs, and building catalog filtering. */
import assert from "node:assert/strict";
import {
  buildingGuideUrl,
  guideTopUrl,
  isCatalogBuilding,
  resolveGuideLanguage,
  windowHelpGuideUrl,
} from "../src/utils/guideSite";

// Direct published languages
assert.equal(resolveGuideLanguage("ja"), "ja");
assert.equal(resolveGuideLanguage("ja-JP"), "ja");
assert.equal(resolveGuideLanguage("en"), "en");
assert.equal(resolveGuideLanguage("en-US"), "en");
assert.equal(resolveGuideLanguage("es-419"), "es-419");
assert.equal(resolveGuideLanguage("zh-Hans"), "zh-Hans");
assert.equal(resolveGuideLanguage("zh-Hant"), "zh-Hant");
assert.equal(resolveGuideLanguage("zh-TW"), "zh-Hant");
assert.equal(resolveGuideLanguage("id"), "id");

// Regional variants sharing language+script map to the published locale
assert.equal(resolveGuideLanguage("es-ES"), "es-419");

// Unpublished languages fall back to English
for (const lang of ["pt-BR", "pt-PT", "it", "tr", "ar", "uk", "th", "vi", "nl", "sv", "cs", "el"]) {
  assert.equal(resolveGuideLanguage(lang), "en", `expected ${lang} to fall back to en`);
}

// Top page URLs
assert.equal(guideTopUrl("ja"), "https://city-genesis.com/ja/");
assert.equal(guideTopUrl("pt-BR"), "https://city-genesis.com/en/");

// WindowHelp URLs: mapped windows resolve to their page, unmapped ones return null
assert.equal(windowHelpGuideUrl("building_construction", "ja"), "https://city-genesis.com/ja/buildings/");
assert.equal(windowHelpGuideUrl("construction_projects", "en"), "https://city-genesis.com/en/buildings/");
assert.equal(windowHelpGuideUrl("parcel_creation", "ko"), "https://city-genesis.com/ko/buildings/");
assert.equal(windowHelpGuideUrl("path_build", "ja"), "https://city-genesis.com/ja/traffic/");
assert.equal(windowHelpGuideUrl("zone_edit", "fr"), "https://city-genesis.com/fr/zoning/");
assert.equal(windowHelpGuideUrl("transit_management", "de"), "https://city-genesis.com/de/transit/");
assert.equal(windowHelpGuideUrl("city_regulation", "es-ES"), "https://city-genesis.com/es-419/regulations/");
for (const unmapped of ["grading", "prop_placement", "city_development", "city_statistics", "unknown"]) {
  assert.equal(windowHelpGuideUrl(unmapped, "ja"), null, `expected ${unmapped} to have no guide URL`);
}

// Building catalog eligibility and deep-link URLs
assert.equal(isCatalogBuilding({ building: true, bd_category: 9 }), true);
assert.equal(isCatalogBuilding({ building: true, bd_category: 0 }), false);
assert.equal(isCatalogBuilding({ building: false, bd_category: 9 }), false);
assert.equal(isCatalogBuilding(undefined), false);

assert.equal(
  buildingGuideUrl(1052, { building: true, bd_category: 9 }, "ja"),
  "https://city-genesis.com/ja/buildings/#item-1052",
);
assert.equal(
  buildingGuideUrl(2008, { building: true, bd_category: 2 }, "pt-BR"),
  "https://city-genesis.com/en/buildings/#item-2008",
);
assert.equal(buildingGuideUrl(999, { building: false, bd_category: 1 }, "ja"), null);
assert.equal(buildingGuideUrl(null, { building: true, bd_category: 1 }, "ja"), null);

console.log("guideSite: all assertions passed");
