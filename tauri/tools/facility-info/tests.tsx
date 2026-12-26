import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createElement } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { createInstance } from "i18next";
import { I18nextProvider } from "react-i18next";
import {
  BuildingFacilityInfoCard,
  formatApproxPeople,
} from "../../src/components/building/BuildingFacilityInfoCard";
import { TYPE_STANDARD } from "../../src/constants";
import type { AgentMasterEntry, MasterData } from "../../src/types";
import { SUPPORTED_LANGUAGES } from "../../src/utils/locale";
import { master } from "../path-rebuild/mock-master";

master.data = {
  agents: {},
  products: {},
  paths: {},
  bd_types: {},
  parcel_types: {},
  agent_types: {},
  path_types: {},
  skills: {},
  landmarks: {},
} as unknown as MasterData;

assert.equal(formatApproxPeople(0, "ja-JP"), "0");
assert.equal(formatApproxPeople(-10, "ja-JP"), "0");
assert.equal(formatApproxPeople(Number.NaN, "ja-JP"), "0");
assert.equal(formatApproxPeople(431.2, "ja-JP"), "431");
assert.equal(formatApproxPeople(999.6, "ja-JP"), "1,000");
assert.equal(formatApproxPeople(1296, "ja-JP"), "1,300");
assert.equal(formatApproxPeople(79787, "ja-JP"), "79,800");
assert.equal(formatApproxPeople(312500, "ja-JP"), "313,000");

const i18n = createInstance();
const resources = Object.fromEntries(
  SUPPORTED_LANGUAGES.map((language) => [
    language,
    {
      translation: {
        ...JSON.parse(readFileSync(`src/i18n/${language}/common.json`, "utf8")),
        ...JSON.parse(readFileSync(`src/i18n/${language}/construction.json`, "utf8")),
        ...JSON.parse(readFileSync(`src/i18n/${language}/budget.json`, "utf8")),
      },
    },
  ]),
);
await i18n.init({ resources, lng: "ja", fallbackLng: "ja", interpolation: { escapeValue: false } });

const standardVariant = { type: TYPE_STANDARD } as AgentMasterEntry;

function renderCard(estimatedServedPopulation: number | null, isCostLoading = false) {
  return renderToStaticMarkup(
    createElement(
      I18nextProvider,
      { i18n },
      createElement(BuildingFacilityInfoCard, {
        variantData: standardVariant,
        estimatedMaxProduction: 56250000,
        estimatedServedPopulation,
        estimatedEmployment: 0,
        highSkillLabor: null,
        estimatedOperatingCost: 0,
        operatingWageCost: 0,
        operatingMaterialCost: 0,
        operatingCostCategory: null,
        isCostLoading,
      }),
    ),
  );
}

const infraHtml = renderCard(312500);
assert.match(infraHtml, /賄える住民の目安/);
assert.match(infraHtml, /約313,000人分/);
assert.match(infraHtml, /住民の生活需要のみを目安にした人数です/);

assert.doesNotMatch(renderCard(null), /賄える住民の目安/);
assert.doesNotMatch(renderCard(312500, true), /賄える住民の目安/);

for (const language of SUPPORTED_LANGUAGES) {
  await i18n.changeLanguage(language);
  const html = renderCard(12345);
  assert.doesNotMatch(
    html,
    /building_construction\.|\{\{|NaN|Infinity/,
    `${language}: resolve served population estimate translations`,
  );
}

console.log("PASS: facility-info served population estimate");
