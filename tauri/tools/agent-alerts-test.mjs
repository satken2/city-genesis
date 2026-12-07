import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import { build } from "esbuild";
import { createElement } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import i18n from "i18next";
import { initReactI18next } from "react-i18next";
import { Window } from "happy-dom";

const directory = new URL("../node_modules/.cache/agent-alerts-tests/", import.meta.url);
await build({
  entryPoints: [
    "src/utils/agentAlerts.ts",
    "src/components/agent/AgentAlertsPanel.tsx",
    "src/constants.ts",
  ].map(path => fileURLToPath(new URL(`../${path}`, import.meta.url))),
  outdir: fileURLToPath(directory),
  entryNames: "[name]",
  outExtension: { ".js": ".mjs" },
  bundle: true, platform: "node", format: "esm", packages: "external",
  loader: { ".css": "empty", ".png": "dataurl", ".svg": "dataurl" },
});
const load = name => import(new URL(`${name}.mjs`, directory).href);
const {
  buildingWarningMask,
  evaluateRoadAccessWarning,
  fetchSpatialWarnings,
  getAgentInfraProducts,
  resolveAgentAlertAction,
  resolveInfraConnectionTarget,
  resolvePathAlertAction,
  ROAD_ACCESS_WARNING_DISTANCE_M,
} = await load("agentAlerts");
const { AgentAlertsPanel, AlertCardList } = await load("AgentAlertsPanel");
const constants = await load("constants");
const facility = constants.ALERT_DISPLAY_FACILITY_WARNING;
const sanitation = constants.ALERT_DISPLAY_SANITATION_WARNING;
const infra = constants.ALERT_DISPLAY_INFRA_WARNING;
const building = { agent_id: 69, parcel_id: 193, is_bd: true };
const warnings = [
  { entity_type: "agent", id: 69, warning: facility },
  { entity_type: "parcel", id: 193, warning: sanitation },
  { entity_type: "parcel", id: 193, warning: sanitation },
  { entity_type: "agent", id: 193, warning: infra },
  { entity_type: "parcel", id: 69, warning: infra },
  { entity_type: "resource", id: 69, warning: constants.ALERT_DISPLAY_RESOURCE_WARNING },
];
assert.equal(buildingWarningMask(building, warnings), facility | sanitation,
  "建物自身と所属区画だけを選び、別の種別で同じIDを持つ対象を混ぜない");
assert.equal(buildingWarningMask({ ...building, agent_id: 70, parcel_id: 194 }, warnings), 0,
  "別の建物へ移ったときに元の警告を残さない");
assert.equal(buildingWarningMask({ ...building, is_bd: false }, warnings), 0,
  "建物を持たない経済主体には建物の空間警告を表示しない");
assert.equal(buildingWarningMask({ ...building, parcel_id: undefined }, warnings), facility);
assert.equal(buildingWarningMask({ ...building, parcel_id: 0 }, [
  { entity_type: "parcel", id: 0, warning: sanitation },
]), 0);
assert.equal(buildingWarningMask(building, []), 0, "警告が解消した応答ではカードを消す");

const nativeFetch = globalThis.fetch;
const controller = new AbortController();
try {
  globalThis.fetch = async (url, options) => {
    assert.equal(url, "http://localhost:5000/api/v1/alerts/");
    assert.equal(options.signal, controller.signal);
    return new Response(JSON.stringify({ warnings }), { headers: { "Content-Type": "application/json" } });
  };
  const received = await fetchSpatialWarnings("http://localhost:5000/", controller.signal);
  assert.equal(buildingWarningMask(building, received), facility | sanitation);
  globalThis.fetch = async () => new Response("{}", { headers: { "Content-Type": "application/json" } });
  assert.deepEqual(await fetchSpatialWarnings("http://localhost:5000"), []);
  globalThis.fetch = async () => new Response("{}", { status: 503 });
  await assert.rejects(fetchSpatialWarnings("http://localhost:5000"), error => error.status === 503,
    "警告APIの失敗を警告なしとして扱わない");
} finally {
  globalThis.fetch = nativeFetch;
}

const translations = {
  ...JSON.parse(await readFile(new URL("../src/i18n/ja/agent.json", import.meta.url), "utf8")),
  ...JSON.parse(await readFile(new URL("../src/i18n/ja/path.json", import.meta.url), "utf8")),
};
await i18n.use(initReactI18next).init({
  lng: "ja", resources: { ja: { translation: translations } }, interpolation: { escapeValue: false },
});
const window = new Window();
const render = props => {
  const element = window.document.createElement("div");
  element.innerHTML = renderToStaticMarkup(createElement(AgentAlertsPanel, props));
  return element;
};
const sanitationOnly = render({ alert: 0, warning: buildingWarningMask(building, [warnings[1]]) });
assert.equal(sanitationOnly.querySelectorAll(".agent-detail-alert-card").length, 1,
  "建物自身のalertが0でも敷地の衛生警告を表示する");
assert.equal(sanitationOnly.querySelector(".agent-detail-alert-title").textContent,
  translations.agent.alerts.sanitationWarning.title);
assert.ok(sanitationOnly.textContent.includes("居住世帯"));
assert.ok(sanitationOnly.textContent.includes("下水・廃棄物処理"));
const combined = render({ alert: constants.ALERT_AGENT_ON_FIRE, warning: facility | sanitation | infra });
assert.equal(combined.querySelectorAll(".agent-detail-alert-card").length, 4,
  "既存の建物アラートと空間警告を併記する");
for (const cause of [
  constants.ALERT_AGENT_INFRA_DISCONNECTED,
  constants.ALERT_AGENT_LABOR_SHORTAGE,
  constants.ALERT_AGENT_MATERIAL_SHORTAGE,
  constants.ALERT_AGENT_HIGH_SKILL_SHORTAGE,
  constants.ALERT_AGENT_BUDGET_CAPPED,
]) {
  const explained = render({ alert: cause, warning: facility | sanitation | infra });
  assert.equal(explained.querySelectorAll(".agent-detail-alert-card").length, 3,
    "運営不能の原因と、衛生・インフラの独立した警告を残す");
  assert.ok(!explained.textContent.includes(translations.agent.alerts.facilityWarning.title),
    "原因を表示するときは運営不能の総括を重複表示しない");
}
const unexplained = render({ alert: undefined, warning: facility });
assert.equal(unexplained.querySelectorAll(".agent-detail-alert-card").length, 1,
  "原因ビットがない運営不能の警告は残す");
assert.ok(unexplained.textContent.includes(translations.agent.alerts.facilityWarning.title));
const multipleCauses = render({
  alert: constants.ALERT_AGENT_MATERIAL_SHORTAGE | constants.ALERT_AGENT_LABOR_SHORTAGE,
  warning: facility,
});
assert.equal(multipleCauses.querySelectorAll(".agent-detail-alert-card").length, 2,
  "複数の原因はどちらも残す");
const icon = props => render(props).querySelector(".agent-detail-alert-icon").getAttribute("src");
assert.equal(new Set([
  icon({ alert: constants.ALERT_AGENT_MATERIAL_SHORTAGE }),
  icon({ alert: 0, warning: facility }),
  icon({ alert: constants.ALERT_AGENT_BUDGET_CAPPED }),
]).size, 3, "原材料不足・運営不能・予算不足を異なるアイコンで区別する");
assert.equal(render({ alert: 0, warning: 0 }).innerHTML, "");
assert.equal(render({ alert: sanitation, warning: 0 }).innerHTML, "",
  "alertとwarningのビット領域を混同しない");

// 道路アクセス警告(接道距離しきい値・接道なし・除外対象)の判定と描画
assert.equal(
  ROAD_ACCESS_WARNING_DISTANCE_M,
  constants.ALERT_ROAD_ACCESS_WARNING_DISTANCE_M,
  "詳細パネルと3Dアラートの接道距離しきい値が共有定数で一致する",
);
assert.ok(
  constants.ALERT_AGENT_ICON_BITS.includes(constants.ALERT_AGENT_ROAD_FAR),
  "道路アクセスアラートが3D表示対象ビットに含まれる",
);
const landBuilding = {
  is_bd: true,
  variant: 1001,
  parcel_id: 193,
  parcel_type: constants.PARCEL_LAND,
  front_path_id: 12,
  front_path_distance: 0,
};
assert.equal(evaluateRoadAccessWarning(landBuilding), null, "道路沿いの建物には警告しない");
assert.equal(
  evaluateRoadAccessWarning({ ...landBuilding, front_path_distance: ROAD_ACCESS_WARNING_DISTANCE_M - 0.1 }),
  null,
  "しきい値未満の接道距離では警告しない",
);
assert.deepEqual(
  evaluateRoadAccessWarning({ ...landBuilding, front_path_distance: ROAD_ACCESS_WARNING_DISTANCE_M }),
  { kind: "farFromRoad", distanceM: ROAD_ACCESS_WARNING_DISTANCE_M },
  "しきい値以上の接道距離で距離付き警告を返す",
);
assert.deepEqual(
  evaluateRoadAccessWarning({ ...landBuilding, front_path_distance: 24.6 }),
  { kind: "farFromRoad", distanceM: 25 },
  "接道距離は表示用に四捨五入したメートル値にする",
);
assert.deepEqual(
  evaluateRoadAccessWarning({ ...landBuilding, front_path_id: -1, front_path_distance: 0 }),
  { kind: "noRoad" },
  "接道IDが無い区画は距離0でも接道なし警告を返す",
);
assert.equal(
  evaluateRoadAccessWarning({ ...landBuilding, parcel_type: constants.PARCEL_WATER, front_path_id: -1, front_path_distance: 0 }),
  null,
  "海上区画は接道を持たないため対象外",
);
assert.equal(
  evaluateRoadAccessWarning({ ...landBuilding, variant: constants.GRADING_VARIANTS[0], front_path_distance: 50 }),
  null,
  "造成工事は対象外",
);
assert.equal(
  evaluateRoadAccessWarning({ ...landBuilding, is_bd: false, front_path_distance: 50 }),
  null,
  "建物以外の経済主体は対象外",
);
assert.equal(
  evaluateRoadAccessWarning({ is_bd: true, variant: 1001, parcel_id: 193 }),
  null,
  "接道フィールド未提供時は誤警告しない",
);

const farCard = render({
  alert: 0,
  warning: 0,
  roadAccessWarning: evaluateRoadAccessWarning({ ...landBuilding, front_path_distance: 25 }),
});
assert.equal(farCard.querySelectorAll(".agent-detail-alert-card").length, 1);
assert.equal(farCard.querySelector(".agent-detail-alert-title").textContent, translations.agent.alerts.farFromRoad.title);
assert.ok(farCard.textContent.includes("25m"));

const noRoadCard = render({
  alert: 0,
  warning: 0,
  roadAccessWarning: evaluateRoadAccessWarning({ ...landBuilding, front_path_id: -1, front_path_distance: 0 }),
});
assert.equal(noRoadCard.querySelectorAll(".agent-detail-alert-card").length, 1);
assert.equal(noRoadCard.querySelector(".agent-detail-alert-title").textContent, translations.agent.alerts.noRoadAccess.title);

// インフラ未接続の施設別文言とクリックアクション解決
const mockMaster = {
  products: {
    [constants.PRODUCT_HIGH_ELECTRICITY]: { type: constants.GOODS_INFRASTRUCTURE },
    [constants.PRODUCT_HIGH_WATER]: { type: constants.GOODS_INFRASTRUCTURE },
    403: { type: constants.GOODS_INFRASTRUCTURE },
    404: { type: constants.GOODS_INFRASTRUCTURE },
    [constants.PRODUCT_ELECTRICITY]: { type: constants.GOODS_SERVICE },
    [constants.PRODUCT_WATER_SUPPLY]: { type: constants.GOODS_SERVICE },
    [constants.PRODUCT_METRO_VEHICLE]: { type: constants.GOODS_TRANSIT },
    [constants.PRODUCT_MONORAIL_VEHICLE]: { type: constants.GOODS_TRANSIT },
  },
  paths: {
    411: { type: constants.PATH_TRACK, infra_products: [constants.PRODUCT_HIGH_ELECTRICITY] },
    501: { type: constants.PATH_MONORAIL, infra_products: [constants.PRODUCT_HIGH_ELECTRICITY] },
    1006: { type: constants.PATH_TRANSPORT, infra_products: [404] },
    1008: { type: constants.PATH_TRANSPORT, infra_products: [403] },
    1101: { type: constants.PATH_ELECTRICITY, infra_products: [constants.PRODUCT_HIGH_ELECTRICITY] },
    1201: { type: constants.PATH_WATER, infra_products: [constants.PRODUCT_HIGH_WATER] },
    1301: { type: constants.PATH_PIPELINE, infra_products: [403] },
  },
  transit: {
    6: { transit_path_id: 1006, freight: true },
    8: { transit_path_id: 1008, freight: true },
  },
  agents: {
    1054: { building: true, bd_category: constants.BD_CATEGORY_POWER, supply: constants.PRODUCT_HIGH_ELECTRICITY },
    1062: { building: true, bd_category: constants.BD_CATEGORY_POWER, supply: constants.PRODUCT_ELECTRICITY, materials: { [constants.PRODUCT_HIGH_ELECTRICITY]: 0.001 } },
    1048: { building: true, bd_category: constants.BD_CATEGORY_WATER, supply: constants.PRODUCT_HIGH_WATER },
    1063: { building: true, bd_category: constants.BD_CATEGORY_WATER, supply: constants.PRODUCT_WATER_SUPPLY, materials: { [constants.PRODUCT_HIGH_WATER]: 0.001 } },
    1072: { building: true, bd_category: constants.BD_CATEGORY_RESOURCE, supply: 403 },
    1060: { building: true, bd_category: constants.BD_CATEGORY_STATION, supply: constants.PRODUCT_METRO_VEHICLE, materials: { [constants.PRODUCT_HIGH_ELECTRICITY]: 0.45 } },
    1064: { building: true, bd_category: constants.BD_CATEGORY_STATION, supply: constants.PRODUCT_MONORAIL_VEHICLE, materials: { [constants.PRODUCT_HIGH_ELECTRICITY]: 0.45 } },
    1079: { building: true, bd_category: constants.BD_CATEGORY_STATION, supply: 403 },
    404: { building: true, bd_category: constants.BD_CATEGORY_STATION, materials: { 404: 1 } },
    1999: { building: false },
  },
};

assert.deepEqual(
  getAgentInfraProducts(mockMaster.agents[1062], mockMaster),
  { consumed: [constants.PRODUCT_HIGH_ELECTRICITY], supplied: null, all: [constants.PRODUCT_HIGH_ELECTRICITY] },
);

// 電力(発電所・変電所) → 送電線カテゴリ
for (const variant of [1054, 1062]) {
  assert.deepEqual(
    resolveInfraConnectionTarget({ variant }, mockMaster),
    { textKey: "infraDisconnectedElectricity", actionLabelKey: "buildPowerLine", pathCategory: constants.PATH_ELECTRICITY },
  );
}
// 水道(取水・水道ポンプ) → 導水管カテゴリ
for (const variant of [1048, 1063]) {
  assert.deepEqual(
    resolveInfraConnectionTarget({ variant }, mockMaster),
    { textKey: "infraDisconnectedWater", actionLabelKey: "buildWaterPipe", pathCategory: constants.PATH_WATER },
  );
}
// 洋上石油プラットフォーム → パイプラインカテゴリ
assert.deepEqual(
  resolveInfraConnectionTarget({ variant: 1072 }, mockMaster),
  { textKey: "infraDisconnectedPipeline", actionLabelKey: "buildPipeline", pathCategory: constants.PATH_PIPELINE },
);
// 電化車両基地(鉄道/モノレール) → 軌道カテゴリ
assert.deepEqual(
  resolveInfraConnectionTarget({ variant: 1060, depot_node_id: 55 }, mockMaster),
  { textKey: "infraDisconnectedDepotTrack", actionLabelKey: "buildTrack", pathCategory: constants.PATH_TRACK },
);
assert.deepEqual(
  resolveInfraConnectionTarget({ variant: 1064, depot_node_id: 56 }, mockMaster),
  { textKey: "infraDisconnectedDepotTrack", actionLabelKey: "buildTrack", pathCategory: constants.PATH_MONORAIL },
);
// 貨物駅(国際貨物駅・石油積込駅) → 貨物路線作成
assert.deepEqual(
  resolveInfraConnectionTarget({ variant: 404 }, mockMaster),
  { textKey: "infraDisconnectedFreightLine", actionLabelKey: "createFreightLine", transitPathId: 1006 },
);
assert.deepEqual(
  resolveInfraConnectionTarget({ variant: 1079 }, mockMaster),
  { textKey: "infraDisconnectedFreightLine", actionLabelKey: "createFreightLine", transitPathId: 1008 },
);

const editOpts = { canEdit: true, scenarioMode: false, availableTabs: ["basic", "trade", "employment"] };
const readOnlyOpts = { canEdit: false, scenarioMode: false, availableTabs: ["basic", "trade", "employment"] };
const powerPlant = { agent_id: 10, variant: 1054, parcel_id: 20, public_facility: true };
const privateShop = { agent_id: 11, variant: 1999, parcel_id: 21, public_facility: false };

// 電力未接続カードは分かりやすい文言でボタン描画される
const powerCard = render({
  alert: constants.ALERT_AGENT_INFRA_DISCONNECTED,
  agent: powerPlant,
  masterData: mockMaster,
  onAction: () => {},
});
assert.equal(powerCard.querySelectorAll("button.agent-detail-alert-card--actionable").length, 1);
assert.ok(powerCard.textContent.includes("送電線が接続されていません"));
assert.ok(powerCard.textContent.includes(translations.agent.alerts.actions.buildPowerLine));

// 失火・犯罪の兆候はクリック不可(div描画)かつ抑止の説明を含む
const suppressedCards = render({
  alert: constants.ALERT_AGENT_ACCIDENTAL_FIRE | constants.ALERT_AGENT_CRIME_SIGN,
  agent: powerPlant,
  masterData: mockMaster,
  onAction: () => {},
});
assert.equal(suppressedCards.querySelectorAll(".agent-detail-alert-card").length, 2);
assert.equal(suppressedCards.querySelectorAll("button").length, 0, "失火・犯罪の兆候はクリック不可にする");
assert.ok(suppressedCards.textContent.includes("消防"));
assert.ok(suppressedCards.textContent.includes("警察"));

// 火災・犯罪は消防署・警察署の建設へ直接案内する
assert.deepEqual(resolveAgentAlertAction("onFire", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "building_construction",
  params: { extra: { initialVariant: constants.VARIANT_FIRE_STATION } },
  edits: true,
  labelKey: "agent.alerts.actions.buildFireStation",
});
assert.deepEqual(resolveAgentAlertAction("crime", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "building_construction",
  params: { extra: { initialVariant: constants.VARIANT_POLICE_STATION } },
  edits: true,
  labelKey: "agent.alerts.actions.buildPoliceStation",
});
assert.equal(resolveAgentAlertAction("accidentalFire", powerPlant, mockMaster, editOpts), null);
assert.equal(resolveAgentAlertAction("crimeSign", powerPlant, mockMaster, editOpts), null);

// 原材料不足・労働力不足は公共施設なら政策立案(対象施設)、民間ならパネル内タブへ案内する
assert.deepEqual(resolveAgentAlertAction("materialShortage", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "city_notifications",
  params: { extra: { initialSelection: { kind: "facility", id: 10 } } },
  labelKey: "agent.alerts.actions.openDiagnosis",
});
assert.deepEqual(resolveAgentAlertAction("materialShortage", privateShop, mockMaster, editOpts), {
  kind: "tab",
  tab: "trade",
  labelKey: "agent.alerts.actions.openTradeTab",
});
assert.deepEqual(resolveAgentAlertAction("laborShortage", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "city_notifications",
  params: { extra: { initialSelection: { kind: "facility", id: 10 } } },
  labelKey: "agent.alerts.actions.openDiagnosis",
});
assert.deepEqual(resolveAgentAlertAction("laborShortage", privateShop, mockMaster, editOpts), {
  kind: "tab",
  tab: "employment",
  labelKey: "agent.alerts.actions.openEmploymentTab",
});

// 建築規制不適合・衛生・予算・道路アクセス・高度人材・能力ひっ迫
assert.deepEqual(resolveAgentAlertAction("nonconforming", powerPlant, mockMaster, readOnlyOpts), {
  kind: "window",
  windowType: "parcel_detail",
  entityId: "20",
  labelKey: "agent.alerts.actions.openParcel",
});
assert.deepEqual(resolveAgentAlertAction("sanitationWarning", powerPlant, mockMaster, readOnlyOpts), {
  kind: "window",
  windowType: "city_notifications",
  params: { extra: { initialSelection: { kind: "indicator", id: "sanitation" } } },
  labelKey: "agent.alerts.actions.openSanitationDiagnosis",
});
assert.deepEqual(resolveAgentAlertAction("budgetCapped", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "city_budget",
  params: { extra: { initialEditing: true } },
  edits: true,
  labelKey: "agent.alerts.actions.openBudget",
});
assert.deepEqual(resolveAgentAlertAction("farFromRoad", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "path_build",
  params: { extra: { initialCategory: constants.PATH_STREET } },
  edits: true,
  labelKey: "agent.alerts.actions.buildRoad",
});
assert.deepEqual(resolveAgentAlertAction("highSkillShortage", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "building_construction",
  params: { extra: { initialCategory: constants.BD_CATEGORY_EDUCATION } },
  edits: true,
  labelKey: "agent.alerts.actions.buildEducation",
});
assert.deepEqual(resolveAgentAlertAction("capacityTight", powerPlant, mockMaster, editOpts), {
  kind: "window",
  windowType: "building_construction",
  params: { extra: { initialCategory: constants.BD_CATEGORY_POWER } },
  edits: true,
  labelKey: "agent.alerts.actions.buildFacility",
});
assert.deepEqual(resolveAgentAlertAction("capacityTight", privateShop, mockMaster, editOpts), {
  kind: "tab",
  tab: "trade",
  labelKey: "agent.alerts.actions.openTradeTab",
});
// 読み取り専用モードでは編集系アクションを抑止し、閲覧系のみ残す
assert.equal(resolveAgentAlertAction("onFire", powerPlant, mockMaster, readOnlyOpts), null);
assert.equal(resolveAgentAlertAction("infraDisconnected", powerPlant, mockMaster, readOnlyOpts), null);
assert.notEqual(resolveAgentAlertAction("facilityWarning", powerPlant, mockMaster, readOnlyOpts), null);

// パス詳細パネルの警告アクション
assert.deepEqual(resolvePathAlertAction("noStationHouse", true), {
  kind: "window",
  windowType: "path_build",
  params: { extra: { initialCategory: constants.PATH_STATION_HOUSE } },
  edits: true,
  labelKey: "path.alerts.actions.buildStationHouse",
});
assert.deepEqual(resolvePathAlertAction("constructionShortage", true), {
  kind: "window",
  windowType: "city_budget",
  params: { extra: { initialEditing: true } },
  edits: true,
  labelKey: "agent.alerts.actions.openBudget",
});
assert.deepEqual(resolvePathAlertAction("accident", true), {
  kind: "window",
  windowType: "city_regulation",
  params: { extra: { initialTab: "traffic" } },
  edits: true,
  labelKey: "path.alerts.actions.openTrafficRegulation",
});
assert.equal(resolvePathAlertAction("noStationHouse", false), null);

const pathListEl = window.document.createElement("div");
pathListEl.innerHTML = renderToStaticMarkup(createElement(AlertCardList, {
  cards: [{
    key: "noStationHouse",
    icon: "",
    title: translations.path.alerts.noStationHouse.title,
    description: translations.path.alerts.noStationHouse.description,
    action: resolvePathAlertAction("noStationHouse", true),
  }],
  onAction: () => {},
}));
assert.equal(pathListEl.querySelectorAll("button.agent-detail-alert-card--actionable").length, 1);
assert.ok(pathListEl.textContent.includes(translations.path.alerts.actions.buildStationHouse));

console.log("Agent alerts: API source, target IDs, combined cards, facility causes, distinct icons, road access, infra labels, click actions OK");
