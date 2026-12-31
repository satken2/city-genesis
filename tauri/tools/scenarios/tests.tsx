import { PLAY_MODE_DIORAMA, PLAY_MODE_NORMAL, PLAY_MODE_SCENARIO, PLAY_MODE_TUTORIAL } from "../../src/constants";
import assert from "node:assert/strict";
import { Window } from "happy-dom";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { ScenarioManagerWindow } from "../../src/components/scenario/ScenarioManagerWindow";
import { ScenarioMetadataWindow } from "../../src/components/scenario/ScenarioMetadataWindow";
import { NewGameWindow } from "../../src/components/taskbar/NewGameWindow";
import { MayorOfficeLetterWindow } from "../../src/components/interior/MayorOfficeLetterWindow";
import { MayorOfficeNameWindow } from "../../src/components/interior/MayorOfficeNameWindow";
import { SaveLoadWindow } from "../../src/components/taskbar/SaveLoadWindow";
import { SaveListWindow } from "../../src/components/taskbar/SaveListWindow";
import { SAVE_REQUEST_EVENT, errorCode, prepareSaveLoad, runSave, saveError, type SaveRequest } from "../../src/utils/saves";
import { ApiError } from "../../src/utils/api";
import { SUPPORTED_LANGUAGES } from "../../src/utils/locale";
import { importedBackgroundExtent, importedMapExtent, readHeightmapInfo } from "../../src/components/scenario/heightmapImport";
import { BACKGROUND_RGB, renderImportPreview, type PreviewLayer } from "../../src/components/scenario/heightmapPreview";
import { encodeFloat16Array, uint8ToBase64 } from "../../src/components/terrain/terrainData";
import { emit, listen, state } from "./mock-runtime";
import jaScenarios from "../../src/i18n/ja/scenarios.json";
import jaTerrainEditor from "../../src/i18n/ja/terrainEditor.json";
import type { ClimateSettings } from "../../src/utils/climate";
import { TUTORIAL_SCENARIOS } from "../../src/components/tutorial/tutorialSteps";

// DOM は run.mjs が React より先に用意する(単体で読み込んだときだけここで作る)。
const window = ((globalThis as { window?: Window }).window ?? new Window()) as Window;
const climate = (name: string): ClimateSettings => ({ name, months: Array.from({ length: 12 }, () => ({
  temperature: 20, precipitation: 100, sunlight: 70, weather: { clear: 100 },
})) });
const firstTutorial = TUTORIAL_SCENARIOS[0].id;
Object.assign(globalThis, { window, document: window.document, HTMLElement: window.HTMLElement,
  IS_REACT_ACT_ENVIRONMENT: true });
const entry = { id: "local~mine", is_scenario: true, saved_at: "20261003_215934", scenario_title: { en: "My scenario" } as Record<string, string>, author: "Author",
  scenario_description: { en: "Description", ja: "説明" }, scenario_goals: [{ en: "First goal" }, { en: "Second goal" }], language: "ja",
  scenario_city_name: { ja: "見本市", en: "Sample Town" }, scenario_fixed_options: ["simulation_days"],
  scenario_disabled_achievements: ["POPULATION_10K"], simulation_days: 30, asset_pack: "standard",
  map_width: 2000, map_height: 1000, ground_cover: 4 as number | undefined, climate: climate("島の気候"),
  saved_core_version: "1.0.0", created_core_version: "1.0.0", compatibility: { loadable: true }, origin: "local",
  read_only: false, encrypted: false, required_packs: [], pack_status: {}, official: false };
const entries = [entry,
  { ...entry, id: "workshop~123~copy", origin: "workshop", read_only: true, ground_cover: undefined, climate: climate("海岸の気候"),
    scenario_credits: "Elevation: Example DEM\nSource — https://example.com/dem" },
  { ...entry, id: "dlc~pack~city", origin: "dlc", read_only: true, official: true, encrypted: true,
    required_packs: ["pack"], pack_status: { pack: "not_owned" }, compatibility: { loadable: false, code: "SCENARIO_PACK_NOT_OWNED" } },
  { ...entry, id: "local~future", compatibility: { loadable: false, code: "SAVE_VERSION_NEWER" } }];
let validation: object = { balance_changed: false };
let rejectLoad = false;
let metadataWritten: any;
/** 標高ファイルの取り込み要求(クエリ・本文・Content-Type)。rejectHeightmap なら 422 で断る */
let imported: { query: URLSearchParams; body: unknown; contentType: string | null } | undefined;
let rejectHeightmap = false;
/** シナリオの地形の取得(平面図の元)を失敗させる */
let terrainUnavailable = false;
/** プレビューの要求(クエリ・本文の大きさ)。応答は要求が背景かどうかで決まる3×4の標高(詳細は元が 101×201、背景は 61×101 画素) */
const previewRequests: { query: URLSearchParams; size: number }[] = [];
const previewElevation = uint8ToBase64(encodeFloat16Array(new Float32Array([-5, 3, 8, 2, 12, 40, 6, 1, 9, 7, 4, 3])));
/** 削除要求のURL。rejectDelete なら自作でないシナリオと同じ 422 で断る。listFetches は一覧の取得回数 */
const deleteRequests: string[] = [];
let rejectDelete = false;
let listFetches = 0;
let thumbnailUploads: { url: string; contentType: string | null; body: unknown }[] = [];
/** GET /api/v1/profile の応答(クリアしたチュートリアルの教材IDとシナリオのID) */
let profile = { version: 1, level: 1, tutorials_cleared: [] as string[], scenarios_cleared: [] as string[] };
/** システムメニュー・セーブ一覧・シナリオとして保存が送った変更系の要求と、応答に使うセッション・セーブの一覧 */
const saveRequests: { method: string; url: string; body: unknown }[] = [];
let currentSaveId: string | null = null;
/** 「都市を編集」で開いたシナリオか(GET /api/v1/sessions の current_save_is_scenario) */
let editingScenario = false;
let resumedFromAutosave = false;
let savedGames: Record<string, object> = {};
const saveEntry = { id: "", city_name: "港町", save_name: "", population: 1234, current_date: 400, epoch: 3, simulation_days: 30,
  saved_at: "20260930_120000", is_scenario: false, language: "ja", saved_core_version: "1.0.0", created_core_version: "1.0.0",
  compatibility: { loadable: true }, required_packs: [], pack_status: {} };
const playingCity = { name: "港町", scenario_title: { en: "Port" }, scenario_description: {},
  scenario_city_name: { en: "Port Town" }, scenario_fixed_options: ["ground_cover"],
  scenario_disabled_achievements: ["BUS_LINES_1"], simulation_days: 30, climate: climate("港の気候"), ground_cover: 1, asset_pack: "standard" };
/** 変更系の要求(保存・シナリオ作成・画像の保留)だけを拾う。一覧・詳細の取得はほかの分岐が返す */
function saveMenuResponse(url: string, init?: RequestInit): Response | null {
  const method = init?.method ?? "GET";
  const saveId = /\/api\/v1\/saves\/([^/?]+)$/.exec(url)?.[1];
  const scenarioSaveId = /\/api\/v1\/saves\/([^/?]+)\?scenario=true$/.exec(url)?.[1];
  if (url.endsWith("/api/v1/city/") && method === "PATCH") saveRequests.push({ method, url, body: init?.body });
  if (url.endsWith("/api/v1/city/")) return new Response(JSON.stringify({ city: playingCity }));
  if (url.endsWith("/api/v1/sessions") && method === "GET") {
    return new Response(JSON.stringify({
      current_save_id: currentSaveId, current_save_is_scenario: editingScenario, resumed_from_autosave: resumedFromAutosave,
      debug_execution: false, language: "ja",
    }));
  }
  if (editingScenario && scenarioSaveId && method === "GET") return new Response(JSON.stringify({ save: savedGames[decodeURIComponent(scenarioSaveId)] }));
  if (scenarioSaveId && method === "PUT") {
    saveRequests.push({ method, url, body: init?.body });
    return new Response(JSON.stringify({ success: true, id: decodeURIComponent(scenarioSaveId) }));
  }
  if (url.endsWith("/api/v1/saves") && method === "GET") return new Response(JSON.stringify({ success: true, saves: savedGames }));
  if (url.includes("/validation?scenario=false&full=false")) return new Response(JSON.stringify({ compatibility: { balance_changed: false } }));
  if (saveId && method === "GET") {
    const found = savedGames[decodeURIComponent(saveId)];
    return found ? new Response(JSON.stringify({ save: found })) : new Response(JSON.stringify({ success: false }), { status: 404 });
  }
  if (url.endsWith("/api/v1/scenario-tools") || url.endsWith("/api/v1/sessions/thumbnail") || url.endsWith("/api/v1/saves") || saveId) {
    saveRequests.push({ method, url, body: init?.body });
    if (saveId && method === "DELETE") {
      delete savedGames[decodeURIComponent(saveId)];
      return new Response(null, { status: 204 });
    }
    return new Response(JSON.stringify({ success: true, id: "local~created" }), { status: 201 });
  }
  return null;
}
// 3列×2行(20m×10m)の小さな地形。行0が南で、南西だけ海。
const terrainDocument = { settings: { map_width: 20, map_height: 10, near_spacing: 10, far_spacing: 200, cell_size: 500, grid_rows: 2, grid_cols: 3 },
  near_base64: uint8ToBase64(encodeFloat16Array(new Float32Array([-5, 3, 8, 2, 12, 40]))), ground_cover: 2 };
const downloads: Record<string, Record<string, unknown>> = {};
const downloadStarts: string[] = [];
globalThis.fetch = async (input, init) => {
  const url = String(input);
  const headers = new Headers(init?.headers);
  const saveMenu = saveMenuResponse(url, init);
  if (saveMenu) return saveMenu;
  if (url.endsWith("/api/v1/profile")) return new Response(JSON.stringify(profile));
  if (url.endsWith("/api/v1/scenarios/download")) {
    if (init?.method !== "POST") return new Response(JSON.stringify({ downloads: Object.values(downloads) }));
    const { scenario_id } = JSON.parse(String(init.body));
    downloadStarts.push(scenario_id);
    return new Response(JSON.stringify(downloads[scenario_id] = { scenario_id, status: "running", received: 0, total: 100, code: null }));
  }
  if (url.includes("/validation?scenario=true&full=false")) return new Response(JSON.stringify(rejectLoad
    ? { code: "SAVE_CORRUPT", message: "corrupt" } : { compatibility: validation }), { status: rejectLoad ? 422 : 200 });
  if (url.includes("/thumbnail") && init?.method === "PUT") {
    thumbnailUploads.push({ url, contentType: headers.get("Content-Type"), body: init.body });
    return new Response(JSON.stringify({ success: true }));
  }
  if (url.includes("/thumbnail")) return new Response("", { status: 404 });
  if (url.includes("/api/v1/scenarios/heightmap-preview?")) {
    const query = new URL(url).searchParams;
    previewRequests.push({ query, size: (init?.body as Blob).size });
    return new Response(JSON.stringify({ source_rows: query.has("background") ? 61 : 101, source_cols: query.has("background") ? 101 : 201,
      rows: 3, cols: 4, min_height: -12.34, max_height: 513, heights_base64: previewElevation }));
  }
  if (url.includes("/api/v1/scenarios/from-heightmap?")) {
    imported = { query: new URL(url).searchParams, body: init?.body, contentType: headers.get("Content-Type") };
    if (rejectHeightmap) return new Response(JSON.stringify({ code: "HEIGHTMAP_INVALID", message: "陸地がありません。" }), { status: 422 });
    entries.push({ ...entry, id: "local~new", scenario_title: { en: imported.query.get("title")! } });
    return new Response(JSON.stringify({ id: "local~new", map_width: 2000, map_height: 1000 }));
  }
  if (url.endsWith("/api/v1/scenarios/local~new/terrain")) {
    return terrainUnavailable ? new Response("{}", { status: 500 }) : new Response(JSON.stringify(terrainDocument));
  }
  if (init?.method === "PATCH") { metadataWritten = JSON.parse(String(init.body)); return new Response("{}"); }
  if (init?.method === "DELETE") {
    deleteRequests.push(url);
    if (rejectDelete) return new Response(JSON.stringify({ code: "SCENARIO_READ_ONLY", message: "read only" }), { status: 422 });
    entries.splice(entries.findIndex(value => url.includes(`/saves/${value.id}?`)), 1);
    return new Response(null, { status: 204 });
  }
  if (url.includes("/saves/")) return new Response(JSON.stringify({ save: entry }));
  listFetches++;
  return new Response(JSON.stringify({ scenarios: Object.fromEntries(entries.map(value => [value.id, value])),
    tutorials: Object.fromEntries(TUTORIAL_SCENARIOS.map(({ id }) => [id, { id, compatibility: { loadable: true },
      scenario_fixed_options: ["language", "simulation_days", "ground_cover", "skip_construction", "free_supply"] }])),
    upload_available: false }));
};
const settle = () => act(async () => { await new Promise(resolve => setTimeout(resolve, 0)); });

const container = window.document.createElement("div");
window.document.body.append(container);
/** 文字のボタンは表示文字、アイコンだけのボタンは aria-label で探す */
const named = (text: string) => (value: Element) => value.textContent === text || value.getAttribute("aria-label") === text;
const buttons = (text: string) => [...container.querySelectorAll("button")].filter(named(text));
const button = (text: string) => buttons(text)[0]!;
const card = (id: string) => [...container.querySelectorAll<HTMLElement>("article")].find(value => value.dataset.scenarioId === id)!;
const cardButton = (id: string, text: string) => [...card(id).querySelectorAll("button")].find(named(text))!;
const lastCall = (command: string) => state.calls.filter(call => call.command === command).at(-1)?.args;
const setText = (element: HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement, value: string) => {
  const prototype = element.tagName === "SELECT" ? window.HTMLSelectElement.prototype
    : element.tagName === "TEXTAREA" ? window.HTMLTextAreaElement.prototype : window.HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(prototype, "value")!.set!.call(element, value);
  element.dispatchEvent(new window.Event(element.tagName === "SELECT" ? "change" : "input", { bubbles: true }));
};

// シナリオ管理: 全保存元を1つの一覧に並べ、保存元ごとに操作を出し分ける。
let root = createRoot(container);
await act(async () => { root.render(<ScenarioManagerWindow apiBaseUrl="http://test" />); });
await settle();
assert.deepEqual([...container.querySelectorAll("[role=tab]")].map(tab => tab.textContent), ["scenarios.tabScenarios", "scenarios.tabTerrains"]);
assert.equal(container.querySelectorAll("article").length, 4);
// タブの下に、シナリオの作り方の説明を1つだけ出す。更新ボタンと「アップロード先が未設定」の常時表示は無い(未設定の理由は upload の title だけ)。
const hints = [...container.querySelectorAll(".scenario-hint")];
assert.deepEqual(hints.map(value => value.textContent), ["scenarios.createHint"]);
assert.ok(container.querySelector("[role=tablist]")!.compareDocumentPosition(hints[0]) & window.Node.DOCUMENT_POSITION_FOLLOWING, "the hint is below the tabs");
assert.ok(hints[0].compareDocumentPosition(container.querySelector(".scenario-grid")!) & window.Node.DOCUMENT_POSITION_FOLLOWING, "the hint is above the cards");
assert.equal(buttons("scenarios.refresh").length, 0, "the list refreshes itself, so there is no refresh button");
assert.ok(!container.textContent?.includes("scenarios.uploadUnconfigured"), "the unconfigured upload note is not shown on the page");
assert.ok(button("scenarios.upload").disabled, "unconfigured upload must be disabled");
assert.equal(buttons("scenarios.editTerrain").length, 2, "only own scenarios can edit terrain");
assert.equal(buttons("scenarios.editCity").length, 2, "only own scenarios open for editing");
assert.equal(buttons("scenarios.editMetadata").length, 2);
assert.equal(buttons("common.delete").length, 2, "only own scenarios can be deleted");
assert.ok(card("workshop~123~copy").textContent?.includes("scenarios.origin.workshop"));
assert.ok(card("dlc~pack~city").textContent?.includes("scenarios.official"));
assert.ok(card("dlc~pack~city").querySelector(".required-pack--not_owned"), "pack ownership is shown");
assert.ok(card("dlc~pack~city").textContent?.includes("saveCompatibility.SCENARIO_PACK_NOT_OWNED"));
assert.ok(card("local~future").textContent?.includes("saveCompatibility.SAVE_VERSION_NEWER"));
assert.ok(!container.textContent?.includes("scenarios.play") && !container.textContent?.includes("scenarios.export"));

// 操作はアイコンだけのボタンで、説明は title に出す。左詰めに並べ、削除だけが右端(順序: 紹介情報・地形・都市・アップロード・削除)。
const actionLabels = (id: string) => [...card(id).querySelectorAll<HTMLButtonElement>(".scenario-actions button")].map(value => value.getAttribute("aria-label"));
assert.deepEqual(actionLabels("local~mine"), ["scenarios.editMetadata", "scenarios.editTerrain", "scenarios.editCity", "scenarios.upload", "common.delete"]);
assert.ok([...card("local~mine").querySelectorAll(".scenario-actions button")].every(value => value.textContent === "" && value.querySelector("img")), "own scenario actions are icons only");
assert.ok(cardButton("local~mine", "common.delete").classList.contains("scenario-icon-button--delete"), "delete sits at the right end");
assert.equal(cardButton("local~mine", "scenarios.editCity").title, "scenarios.editCity", "the description shows on mouse over");
assert.equal(cardButton("local~mine", "scenarios.upload").title, "scenarios.upload\nscenarios.uploadUnconfigured", "a disabled reason follows the description");
assert.equal(card("workshop~123~copy").querySelector(".scenario-actions"), null, "community and DLC scenarios can only be played, so they have no actions");
assert.equal(card("dlc~pack~city").querySelector(".scenario-actions"), null);

// 削除: 確認を断れば何もしない。確認すると(元に戻せない操作なので danger の確認)ファイルを消し、一覧から外して他のウィンドウへ知らせる。
// 読み込めない(壊れた・新しすぎる)シナリオこそ片付けたいので、読み込めなくても削除は押せる。失敗しても一覧を取り直す。
assert.ok(!cardButton("local~future", "common.delete").disabled, "an unloadable scenario can still be deleted");
state.confirmed = false;
await act(async () => { cardButton("local~future", "common.delete").click(); });
await settle();
assert.deepEqual(deleteRequests, [], "declining the confirmation deletes nothing");
assert.equal(lastCall("open_registered_window").params.extra.confirmRequest.tone, "danger");
assert.equal(lastCall("open_registered_window").params.extra.confirmRequest.confirmLabel, "common.delete");
state.confirmed = true;
rejectDelete = true;
const fetchesBefore = listFetches;
await act(async () => { cardButton("local~future", "common.delete").click(); });
await settle();
assert.equal(container.querySelector("[role=alert]")?.textContent, "errors.SCENARIO_READ_ONLY");
assert.ok(listFetches > fetchesBefore, "a failed delete refreshes the list");
assert.ok(card("local~future"), "a rejected delete keeps the card");
rejectDelete = false;
entries.push({ ...entry, id: "local~doomed" });
await act(async () => { await emit("scenarios:changed"); });
await settle();
await act(async () => { cardButton("local~doomed", "common.delete").click(); });
await settle();
assert.deepEqual(deleteRequests.slice(-1), ["http://test/api/v1/saves/local~doomed?scenario=true"], "the scenario is deleted by its origin-qualified ID");
assert.equal(container.querySelectorAll("article").length, 4);
assert.ok(!container.querySelector("[data-scenario-id='local~doomed']"), "the deleted card is gone");
assert.equal(container.querySelector(".scenario-status")?.textContent, "scenarios.deleted");
assert.equal(container.querySelector("[role=alert]")?.textContent, undefined, "a successful delete shows no error");
assert.ok(!container.querySelector(".scenario-card--selected"), "the deleted card is no longer selected");
assert.ok(state.emitted.includes("scenarios:changed"), "other windows are told the list changed");

await act(async () => { cardButton("local~mine", "scenarios.editMetadata").click(); });
assert.equal(lastCall("open_registered_window").params.extra.scenarioId, entry.id);

state.results.prepare_scenario_terrain_editor = "editor-1";
await act(async () => { cardButton("local~mine", "scenarios.editTerrain").click(); });
await settle();
assert.deepEqual(lastCall("prepare_scenario_terrain_editor"), { scenarioId: "local~mine" });
assert.deepEqual(lastCall("open_registered_window"), { windowType: "terrain_editor", entityId: "editor-1" });

// 地形エディタを開けないとき: コアの理由コードは翻訳し、コードの無い Rust 側の失敗(日本語固定)は汎用の文言にする。
const logged: unknown[][] = [];
const consoleError = console.error;
console.error = (...args: unknown[]) => { logged.push(args); };
const alertText = () => container.querySelector(".scenario-error")?.textContent;
state.errors.prepare_scenario_terrain_editor = { code: "SCENARIO_READ_ONLY", params: {} };
await act(async () => { cardButton("local~mine", "scenarios.editTerrain").click(); });
await settle();
assert.equal(alertText(), "errors.SCENARIO_READ_ONLY");
state.errors.prepare_scenario_terrain_editor = "シナリオの地形を取得できません: connection refused";
await act(async () => { cardButton("local~mine", "scenarios.editTerrain").click(); });
await settle();
assert.equal(alertText(), "errors.UNKNOWN_ERROR");
assert.ok(logged.some(args => args.includes(state.errors.prepare_scenario_terrain_editor)), "the raw error is kept in the log");
console.error = consoleError;
delete state.errors.prepare_scenario_terrain_editor;

await act(async () => { cardButton("local~mine", "scenarios.editCity").click(); });
await settle();
assert.deepEqual(lastCall("create_session"), { scenarioId: "local~mine", playMode: PLAY_MODE_SCENARIO, acceptBalanceChange: true });

// 地形を取り込む: 画素数・形式は先頭のバイトから読み、マップの大きさはコアと同じく1km単位に切り上げる。
assert.deepEqual([importedMapExtent(1001, 1), importedMapExtent(1002, 1), importedMapExtent(2, 0.5), importedMapExtent(3001, 10), importedMapExtent(11, 100)],
  [1000, 2000, 1000, 30000, 1000]);
const png = (columns: number, rows: number, name = "island.png") => {
  const bytes = new Uint8Array(33);
  bytes.set([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]);
  new DataView(bytes.buffer).setUint32(16, columns);
  new DataView(bytes.buffer).setUint32(20, rows);
  return new File([bytes], name, { type: "image/png" });
};
const npy = (header: string, name = "dem.npy", version = 1) => {
  const text = new TextEncoder().encode(header);
  const prefix = version === 1 ? [0x93, 0x4e, 0x55, 0x4d, 0x50, 0x59, 1, 0, text.length & 0xff, text.length >> 8]
    : [0x93, 0x4e, 0x55, 0x4d, 0x50, 0x59, version, 0, text.length & 0xff, text.length >> 8, 0, 0];
  return new File([new Uint8Array(prefix), text, new Uint8Array(8)], name);
};
assert.deepEqual(await readHeightmapInfo(png(201, 101)), { format: "png", columns: 201, rows: 101 });
assert.deepEqual(await readHeightmapInfo(npy("{'descr': '<f4', 'fortran_order': False, 'shape': (101, 201), }")), { format: "npy", columns: 201, rows: 101 });
assert.deepEqual(await readHeightmapInfo(npy("{'descr': '<f4', 'fortran_order': False, 'shape': (7, 9), }", "v2.npy", 2)), { format: "npy", columns: 9, rows: 7 });
assert.deepEqual(await readHeightmapInfo(npy("{'descr': '<f4', 'fortran_order': False, 'shape': (4, 5, 3), }")), { format: "npy", columns: null, rows: null }, "only 2-D arrays have a size");
assert.deepEqual(await readHeightmapInfo(new File([new Uint8Array([1, 2, 3])], "notes.PNG")), { format: "png", columns: null, rows: null }, "unknown bytes fall back to the extension");

// 平面図は canvas で PNG にする(happy-dom の canvas は描けないので、描いた大きさと形式だけを見る)。
const drawn: { width: number; height: number }[] = [];
Object.assign(globalThis, { ImageData: window.ImageData });
window.HTMLCanvasElement.prototype.getContext = function () {
  return { putImageData: (image: ImageData) => { drawn.push({ width: image.width, height: image.height }); } };
} as any;
window.HTMLCanvasElement.prototype.toBlob = function (callback: (blob: Blob | null) => void, type?: string) {
  callback(new Blob([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], { type }));
} as any;
const importForm = () => container.querySelector<HTMLFormElement>(".scenario-import")!;
const fileInput = () => importForm().querySelector<HTMLInputElement>("input[type=file]")!;
// 最低・最高標高は1行に並ぶ2つの入力なので、ラベルではなく aria-label(項目名)で探す。
const fieldInput = (label: string) => importForm().querySelector<HTMLInputElement>(`input[aria-label="${label}"]`)
  ?? [...importForm().querySelectorAll("label")].find(value => value.textContent?.startsWith(label))!.querySelector("input")!;
const createButton = () => button("scenarios.createFromTerrain");
const choose = async (file: File) => {
  await act(async () => {
    Object.defineProperty(fileInput(), "files", { value: [file], configurable: true });
    fileInput().dispatchEvent(new window.Event("change", { bubbles: true }));
  });
  await settle();
};

await act(async () => { button("scenarios.tabTerrains").click(); });
await settle();
assert.equal(fileInput().accept, ".png,.npy");
assert.ok(importForm().textContent?.includes("scenarios.noFileChosen"));
assert.ok(createButton().disabled, "nothing to create before a file is chosen");
assert.ok(!importForm().querySelector(".scenario-import-size"), "the map size is unknown before a file is chosen");
await choose(png(201, 101));
assert.ok(importForm().textContent?.includes("island.png"));
assert.equal(fieldInput("scenarios.importTitle").value, "island", "the title defaults to the file name without its extension");
assert.equal(importForm().querySelector(".scenario-import-size")?.textContent, "2 × 1 km", "the map size is previewed from the PNG header");
assert.ok(!fieldInput("scenarios.importMinHeight").disabled && !fieldInput("scenarios.importMaxHeight").disabled);
assert.equal(fieldInput("scenarios.importMinHeight").parentElement, fieldInput("scenarios.importMaxHeight").parentElement, "the lowest and highest elevations share one row");
assert.equal(fieldInput("scenarios.importMinHeight").parentElement?.textContent, "〜", "a wave dash sits between the two inputs");
assert.equal(importForm().querySelector("label")?.textContent, "scenarios.importTitle", "the title comes first");
const groups = [...importForm().querySelectorAll(".scenario-group")];
assert.equal(groups.length, 2, "the terrain and the background are each framed");
assert.deepEqual(groups.map(value => value.querySelector(".scenario-group-title")?.textContent),
  ["scenarios.importDetail", "scenarios.importBackgroundscenarios.importOptional"], "each area has its own title");
assert.deepEqual(groups.map(value => value.querySelector(".scenario-hint")?.textContent), ["scenarios.importDetailHint", "scenarios.importBackgroundHint"],
  "a short description sits under each title");
assert.deepEqual(groups.map(value => value.querySelector(".scenario-import-row span")?.textContent), ["scenarios.importFile", "scenarios.importFile"]);
assert.ok(groups[0].contains(fileInput()) && groups[1].contains(importForm().querySelectorAll("input[type=file]")[1]) && !groups[0].contains(fieldInput("scenarios.importTitle")));
assert.deepEqual([...importForm().querySelectorAll(".scenario-import-info")].map(value => value.getAttribute("title")), ["scenarios.importFormats", "scenarios.importBackgroundFormats"],
  "the format explanations are tooltips next to the item names");
assert.ok(!container.textContent?.includes("scenarios.importFormats") && !container.textContent?.includes("scenarios.importBackgroundFormats"), "and they are not always shown");
assert.ok(!createButton().disabled);
await act(async () => { setText(fieldInput("scenarios.importSpacing"), "200"); });
assert.ok(importForm().textContent?.includes("scenarios.importTooLarge"), "maps over 30 km per side are rejected before sending");
assert.ok(createButton().disabled);
await act(async () => { setText(fieldInput("scenarios.importSpacing"), "10"); });
await act(async () => { setText(fieldInput("scenarios.importMinHeight"), "100"); });
await act(async () => { setText(fieldInput("scenarios.importMaxHeight"), "50"); });
assert.ok(importForm().textContent?.includes("scenarios.importInvalid"), "the highest elevation must be above the lowest");
assert.ok(createButton().disabled);
await act(async () => { setText(fieldInput("scenarios.importMaxHeight"), "900"); });
await act(async () => { setText(fieldInput("scenarios.importSeaLevel"), ""); });
assert.ok(createButton().disabled, "an empty value is not treated as 0");
await act(async () => { setText(fieldInput("scenarios.importSeaLevel"), "5"); });
await act(async () => { setText(fieldInput("scenarios.importTitle"), "Island Town"); });
assert.ok(!createButton().disabled && !importForm().textContent?.includes("scenarios.importInvalid"));

// 失敗の理由コードは翻訳して出し、タブはそのまま。
rejectHeightmap = true;
await act(async () => { createButton().click(); });
await settle();
assert.equal(container.querySelector(".scenario-error[role=alert]")?.textContent, "errors.HEIGHTMAP_INVALID");
assert.equal(container.querySelector("[role=tab][aria-selected=true]")?.textContent, "scenarios.tabTerrains");
rejectHeightmap = false;

// 生バイトを送り、作成後は平面図をシナリオ画像にしてからシナリオタブで新しいカードを選択する。
drawn.length = 0; // ここまでのプレビューの描画は平面図に数えない
await act(async () => { createButton().click(); });
await settle();
assert.equal(imported?.contentType, "application/octet-stream");
assert.ok(imported?.body instanceof File && imported.body.name === "island.png", "the file itself is the request body");
assert.deepEqual(Object.fromEntries(imported!.query), { spacing: "10", sea_level: "5", min_height: "100", max_height: "900",
  title: "Island Town", language: "ja", source_name: "island.png" });
assert.deepEqual(drawn, [{ width: 512, height: 256 }], "the thumbnail keeps the map's aspect ratio");
assert.equal(thumbnailUploads.length, 1);
assert.ok(thumbnailUploads[0].url.endsWith("/api/v1/saves/local~new/thumbnail?scenario=true"));
assert.equal(thumbnailUploads[0].contentType, "image/png");
assert.equal(container.querySelector("[role=tab][aria-selected=true]")?.textContent, "scenarios.tabScenarios");
assert.equal(container.querySelector(".scenario-status")?.textContent, "scenarios.created");
assert.equal(card("local~new").getAttribute("aria-current"), "true");
assert.ok(card("local~new").classList.contains("scenario-card--selected"));
entries.pop();

// .npy は値がそのまま標高なので最低・最高標高を送らない。平面図を作れなくても作成は成功する。
await act(async () => { button("scenarios.tabTerrains").click(); });
await settle();
assert.ok(importForm().textContent?.includes("scenarios.noFileChosen"), "the file is cleared after a successful import");
assert.equal(fieldInput("scenarios.importSpacing").value, "10", "conversion settings are kept for the next import");
await choose(npy("{'descr': '<f4', 'fortran_order': False, 'shape': (101, 201), }"));
assert.ok(fieldInput("scenarios.importMinHeight").disabled && fieldInput("scenarios.importMaxHeight").disabled);
assert.ok(!importForm().textContent?.includes("scenarios.importNpyHeights"), "no explanation is written out; the fields show the file's actual range instead");
await act(async () => { await new Promise(resolve => setTimeout(resolve, 350)); });
assert.deepEqual([fieldInput("scenarios.importMinHeight").value, fieldInput("scenarios.importMaxHeight").value], ["-12.3", "513"],
  "a .npy shows its own lowest and highest elevations (one decimal place)");
assert.equal(importForm().querySelector(".scenario-import-size")?.textContent, "2 × 1 km", "the map size is previewed from the .npy header");
assert.equal(fieldInput("scenarios.importTitle").value, "dem");
terrainUnavailable = true;
thumbnailUploads = [];
const thumbnailErrors: unknown[][] = [];
console.error = (...args: unknown[]) => { thumbnailErrors.push(args); };
await act(async () => { createButton().click(); });
await settle();
console.error = consoleError;
assert.ok(!imported!.query.has("min_height") && !imported!.query.has("max_height"));
assert.equal(imported!.query.get("source_name"), "dem.npy");
assert.equal(thumbnailUploads.length, 0);
assert.ok(thumbnailErrors.length > 0, "a thumbnail failure is logged");
assert.equal(container.querySelector("[role=tab][aria-selected=true]")?.textContent, "scenarios.tabScenarios", "a thumbnail failure does not fail the import");
assert.equal(card("local~new").getAttribute("aria-current"), "true");
terrainUnavailable = false;

// プレビューと背景地形: 選んだファイルの標高をコアから受け取って描く。標高を取り直すのはファイル・海面の高さ・PNGの標高範囲が変わったときだけで、
// 1画素あたりの距離は配置を変えるだけ。背景は .npy だけで、詳細地形の後ろへ続けて1本の本文で送る。
const backgroundInput = () => importForm().querySelectorAll<HTMLInputElement>("input[type=file]")[1];
const chooseBackground = async (file: File) => {
  await act(async () => {
    Object.defineProperty(backgroundInput(), "files", { value: [file], configurable: true });
    backgroundInput().dispatchEvent(new window.Event("change", { bubbles: true }));
  });
  await settle();
};
const waitPreview = () => act(async () => { await new Promise(resolve => setTimeout(resolve, 350)); });
const clearBackgroundButton = () => [...importForm().querySelectorAll("button")].find(value => value.textContent === "scenarios.clearBackground");
await act(async () => { button("scenarios.tabTerrains").click(); });
await settle();
previewRequests.length = 0;
drawn.length = 0;
assert.equal(backgroundInput().accept, ".npy");
assert.ok(container.querySelector(".scenario-import-preview")?.textContent?.includes("scenarios.previewEmpty"), "nothing to preview before a file is chosen");
assert.ok(!clearBackgroundButton(), "there is no background to remove yet");
assert.ok(fieldInput("scenarios.importBackgroundSpacing").disabled, "the background distance needs a background file");
await choose(png(201, 101));
await waitPreview();
assert.equal(previewRequests.length, 1);
assert.deepEqual(Object.fromEntries(previewRequests[0].query), { sea_level: "5", min_height: "100", max_height: "900" }, "a PNG is read with its elevation range");
assert.equal(previewRequests[0].size, 33, "the file itself is sent");
assert.deepEqual(drawn, [{ width: 768, height: 384 }], "the preview keeps the map's aspect ratio (2 x 1 km)");
await act(async () => { setText(fieldInput("scenarios.importSeaLevel"), "7"); });
await waitPreview();
assert.equal(previewRequests.length, 2);
assert.equal(previewRequests[1].query.get("sea_level"), "7", "the sea level changes the elevations, so they are read again");
await act(async () => { setText(fieldInput("scenarios.importSpacing"), "20"); });
await waitPreview();
assert.equal(previewRequests.length, 2, "the distance per pixel only moves the layout");
await act(async () => { setText(fieldInput("scenarios.importSpacing"), "10"); });
await act(async () => { setText(fieldInput("scenarios.importMaxHeight"), "50"); });
await waitPreview();
assert.equal(previewRequests.length, 2, "an invalid range keeps the previous preview and asks for nothing");
await act(async () => { setText(fieldInput("scenarios.importMaxHeight"), "900"); });
await waitPreview();
assert.equal(previewRequests.length, 3, "a valid range reads the file again");
assert.equal(previewRequests[2].query.get("max_height"), "900");

const backgroundFile = npy("{'descr': '<f4', 'fortran_order': False, 'shape': (61, 101), }", "bg.npy");
await chooseBackground(backgroundFile);
await waitPreview();
assert.equal(previewRequests.length, 4);
assert.deepEqual(Object.fromEntries(previewRequests[3].query), { sea_level: "7", background: "true" }, "a background is read as .npy, without an elevation range");
assert.equal(importForm().querySelectorAll(".scenario-import-size")[1]?.textContent, "5 × 3 km", "the background size is previewed from the .npy header (50 m grid)");
assert.deepEqual(drawn.at(-1), { width: 768, height: 461 }, "the preview fits the background, which is larger than the map");
assert.ok(!fieldInput("scenarios.importBackgroundSpacing").disabled && !!clearBackgroundButton());
assert.deepEqual([importedBackgroundExtent(101, 50), importedBackgroundExtent(101, 2000), importedBackgroundExtent(3, 10)], [5000, 200000, 0],
  "the extent is rounded to the 50 m grid without rounding up to whole kilometres (0 when the grid would have fewer than 2 pixels)");
await chooseBackground(npy("{'descr': '<f4', 'fortran_order': False, 'shape': (61, 201), }", "wide.npy"));
await act(async () => { setText(fieldInput("scenarios.importBackgroundSpacing"), "1000"); });
assert.ok(importForm().textContent?.includes("scenarios.importBackgroundTooLarge"), "backgrounds over 100 km per side are rejected before sending");
assert.ok(createButton().disabled);
await act(async () => { setText(fieldInput("scenarios.importBackgroundSpacing"), "0"); });
assert.ok(importForm().textContent?.includes("scenarios.importBackgroundInvalid"));
assert.ok(createButton().disabled);
await act(async () => { setText(fieldInput("scenarios.importBackgroundSpacing"), "50"); });
await chooseBackground(backgroundFile);
assert.ok(!createButton().disabled && !importForm().textContent?.includes("scenarios.importBackgroundTooLarge"));
await act(async () => { clearBackgroundButton()!.click(); });
assert.ok(!clearBackgroundButton() && fieldInput("scenarios.importBackgroundSpacing").disabled, "removing the background leaves only the terrain");
await chooseBackground(backgroundFile);
await act(async () => { createButton().click(); });
await settle();
assert.equal(imported!.query.get("background_spacing"), "50");
assert.equal(imported!.query.get("background_size"), String(backgroundFile.size));
assert.ok(imported!.body instanceof Blob && !(imported!.body instanceof File), "the background follows the terrain file in one body");
assert.equal((imported!.body as Blob).size, 33 + backgroundFile.size);
entries.pop();
await act(async () => { button("scenarios.tabTerrains").click(); });
await settle();
assert.ok(!clearBackgroundButton(), "the background is cleared with the file after a successful import");
assert.equal(importForm().textContent?.split("scenarios.noFileChosen").length, 3, "both files are cleared");
await act(async () => { root.unmount(); });
entries.pop();

// プレビューの画素: 標高0m以下(海)は透明、詳細地形は標高で色分け、背景は淡い単色。詳細地形の海の下に背景の陸地があればそれが見え、北が上。
const layer = (values: number[], rows: number, cols: number, extent: number): PreviewLayer => ({
  elev: new Float32Array(values), rows, cols, dataWidth: extent, dataHeight: extent, fillWidth: extent, fillHeight: extent });
const previewImage = renderImportPreview({
  detail: layer([-50, -50, 30, 30], 2, 2, 2000), // 行0が南: 南半分が海・北半分が陸
  background: layer([-1, -1, 5, 5], 2, 2, 4000), // 南が海・北が陸(境目は南寄り)
}, 8)!;
assert.deepEqual([previewImage.width, previewImage.height], [8, 8], "the whole background fits: 4000 m / 8 px");
const pixel = (x: number, y: number) => [...previewImage.pixels.subarray((y * 8 + x) * 4, (y * 8 + x) * 4 + 4)];
assert.deepEqual(pixel(0, 7), [0, 0, 0, 0], "the sea of the background is transparent (south-west corner)");
assert.deepEqual(pixel(0, 0), [...BACKGROUND_RGB, 255], "the background land is a flat pale colour (north-west corner)");
assert.equal(pixel(3, 2)[3], 255);
assert.notDeepEqual(pixel(3, 2).slice(0, 3), [...BACKGROUND_RGB], "the terrain is coloured by elevation (north of the centre)");
assert.deepEqual(pixel(3, 5), [...BACKGROUND_RGB, 255], "the background land shows through where the terrain is sea (south of the centre)");
assert.equal(renderImportPreview({ detail: null, background: null }, 8), null);

// DLC 由来の暗号化された自作シナリオは、地形エディタを開けない(作業コピーが平文で残るため)。都市は編集できる。
entries.push({ ...entry, id: "local~dlc-copy", encrypted: true });
root = createRoot(container);
await act(async () => { root.render(<ScenarioManagerWindow apiBaseUrl="http://test" />); });
await settle();
assert.ok(cardButton("local~dlc-copy", "scenarios.editTerrain").disabled, "encrypted scenarios cannot open the terrain editor");
assert.equal(cardButton("local~dlc-copy", "scenarios.editTerrain").title, "scenarios.editTerrain\nscenarios.terrainEncryptedHint");
assert.ok(!cardButton("local~dlc-copy", "scenarios.editCity").disabled);
assert.ok(!cardButton("local~mine", "scenarios.editTerrain").disabled);
assert.equal(cardButton("local~mine", "scenarios.editTerrain").title, "scenarios.editTerrain");
await act(async () => { root.unmount(); });
entries.pop();

// 紹介情報: 紹介文と初期の都市名を言語のタブで書き(英語が先頭で必須)、開始設定の値と固定を決める。
const submit = () => act(async () => { container.querySelector("form")!.dispatchEvent(new window.Event("submit", { bubbles: true, cancelable: true })); });
root = createRoot(container);
let closed = false;
await act(async () => { root.render(<ScenarioMetadataWindow apiBaseUrl="http://test" scenarioId={entry.id} onClose={() => { closed = true; }} />); });
await settle();
const languageTabs = [...container.querySelectorAll<HTMLButtonElement>(".localized-text [role=tab]")];
assert.equal(languageTabs.length, SUPPORTED_LANGUAGES.length);
assert.ok(languageTabs[0].textContent?.startsWith("settings.language.en"), "English comes first");
assert.ok(languageTabs[0].textContent?.includes("localizedText.required"));
assert.equal(container.querySelector(".localized-text [aria-selected=true]")?.textContent, "settings.language.ja", "the display language opens first");
assert.equal(container.querySelectorAll(".localized-text__panel textarea").length, 1);
assert.equal((container.querySelector("textarea") as HTMLTextAreaElement).value, "説明");
assert.ok(container.querySelector(".localized-text__panel")?.contains(container.querySelector("textarea")), "the fields switched by the tabs are framed");
assert.ok(!container.querySelector(".localized-text__panel")?.textContent?.includes("scenarios.author"), "the author is outside the tab frame");
assert.equal(container.querySelector(".scenario-group-title")?.textContent, "scenarios.startSettings", "the start settings title sits inside its frame");
assert.deepEqual([...container.querySelectorAll<HTMLElement>(".scenario-start-row")].map(row => row.dataset.option),
  ["language", "play_mode", "simulation_days", "ground_cover", "skip_construction", "free_supply", "asset_pack"], "the city language leads the start settings");
const changeableBox = (option: string) => container.querySelector<HTMLInputElement>(`.scenario-start-row[data-option=${option}] input[type=checkbox]`)!;
assert.ok(changeableBox("language").checked && changeableBox("language").disabled, "players can always change the language");
assert.ok(changeableBox("asset_pack").checked && changeableBox("asset_pack").disabled, "authors only choose the default asset pack");
assert.ok(!changeableBox("simulation_days").checked && changeableBox("ground_cover").checked, "the checkbox shows what players may change");
assert.ok(!container.querySelector(".scenario-start-row[data-option=skip_construction] select"), "a scenario never chooses construction skipping");
assert.ok(changeableBox("skip_construction").checked && changeableBox("free_supply").checked, "players may choose assists unless the author fixes them");
await act(async () => { changeableBox("ground_cover").click(); });
await act(async () => { changeableBox("free_supply").click(); });
await act(async () => { setText(container.querySelector<HTMLSelectElement>(".scenario-start-row[data-option=simulation_days] select")!, "7"); });
const modeSelect = container.querySelector<HTMLSelectElement>(".scenario-start-row[data-option=play_mode] select")!;
assert.equal(modeSelect.value, String(PLAY_MODE_NORMAL), "scenarios saved without a play mode start as economic simulations");
assert.ok(changeableBox("play_mode").checked, "players may choose the play mode unless the author fixes it");
await act(async () => { setText(modeSelect, String(PLAY_MODE_DIORAMA)); });
await act(async () => { changeableBox("play_mode").click(); });
// クレジットは言語のタブの外にある翻訳しない1つの文。
const creditsBox = [...container.querySelectorAll<HTMLTextAreaElement>("textarea")]
  .find(box => !container.querySelector(".localized-text__panel")?.contains(box))!;
assert.equal(creditsBox.value, "");
await act(async () => { setText(creditsBox, "Source — https://example.com/dem"); });
const achievementBox = (id: string) => container.querySelector<HTMLInputElement>(`.scenario-achievement-item[data-achievement=${id}] input[type=checkbox]`)!;
assert.ok(achievementBox("POPULATION_10K").checked && !achievementBox("POPULATION_100K").checked, "disabled achievements reflect the scenario");
await act(async () => { achievementBox("POPULATION_100K").click(); });
await submit();
assert.equal(metadataWritten.scenario_credits, "Source — https://example.com/dem");
assert.deepEqual(metadataWritten.scenario_title, { en: "My scenario" });
assert.deepEqual(metadataWritten.scenario_description, { ja: "説明", en: "Description" });
assert.deepEqual(metadataWritten.scenario_city_name, { ja: "見本市", en: "Sample Town" });
assert.deepEqual(metadataWritten.scenario_fixed_options, ["play_mode", "simulation_days", "ground_cover", "free_supply"]);
assert.deepEqual(metadataWritten.scenario_disabled_achievements, ["POPULATION_10K", "POPULATION_100K"]);
assert.equal(metadataWritten.play_mode, PLAY_MODE_DIORAMA);
assert.deepEqual([metadataWritten.simulation_days, metadataWritten.ground_cover, metadataWritten.asset_pack], [7, 4, "standard"]);
assert.equal(metadataWritten.author, entry.author);
assert.ok(!("language" in metadataWritten), "the city language is not editable here");
assert.ok(closed);
await act(async () => { root.unmount(); });

// 英語のタイトルを消すと保存しない。
metadataWritten = undefined;
root = createRoot(container);
await act(async () => { root.render(<ScenarioMetadataWindow apiBaseUrl="http://test" scenarioId={entry.id} onClose={() => {}} />); });
await settle();
await act(async () => { container.querySelector<HTMLButtonElement>(".localized-text [role=tab]")!.click(); });
await act(async () => { setText(container.querySelector<HTMLInputElement>(".localized-text input")!, ""); });
await submit();
assert.equal(metadataWritten, undefined, "a title without English is not sent");
assert.equal(container.querySelector(".scenario-error")?.textContent, "scenarios.englishRequired");
await act(async () => { root.unmount(); });

// ニューゲーム: 「シナリオを探す」は準備中で押せない。同梱の目録で地形のタグが付いたものは「地形を選択」にだけ並び、
// 標準のタグのものはほかのシナリオと一緒に並ぶ。地形から直接始める入口は無い。
currentSaveId = "unsaved-city";
const callsBeforeNewGame = state.calls.length;
let newGameClosed = 0;
// App は window まで届いた Esc でウィンドウを閉じる。
let escapesToApp = 0;
window.addEventListener("keydown", event => { if (event.key === "Escape") escapesToApp++; });
const pressEscape = () => act(async () => { document.body.dispatchEvent(new window.KeyboardEvent("keydown", { key: "Escape", bubbles: true })); });
const bundled = { ...entry, origin: "bundled", read_only: true };
entries.push({ ...bundled, id: "bundled~island", tag: "terrain", scenario_title: { en: "Bare island" } },
  { ...bundled, id: "bundled~classic", tag: "standard", scenario_title: { en: "Classic city" } });
root = createRoot(container);
await act(async () => { root.render(<NewGameWindow apiBaseUrl="http://test" onClose={() => { newGameClosed++; }} />); });
await settle();
entries.splice(-2);
const newGameTabs = [...container.querySelectorAll<HTMLButtonElement>("[role=tab]")];
assert.deepEqual(newGameTabs.map(tab => tab.textContent), ["newGame.tabSelect", "newGame.tabBrowse", "newGame.tabTerrain"]);
assert.ok(newGameTabs[1].disabled);
assert.ok(!container.textContent?.includes("newGame.fromTerrain"));
assert.equal(container.querySelectorAll(".new-game-tile--tutorial").length > 0, true);
assert.equal(container.querySelector("#new-game-tutorials"), null, "tutorials share the scenario grid without a separate section");
assert.equal(container.querySelectorAll(".new-game-section").length, 0, "no section headings appear when there are no debug cities");
assert.equal(container.querySelector(".new-game-tile--tutorial .scenario-badge--tutorial")?.textContent, "newGame.tutorialBadge",
  "tutorial tiles carry a tutorial badge in the same slot as scenario origin badges");
const tile = (title: string) => [...container.querySelectorAll<HTMLButtonElement>(".new-game-tile")].find(value => value.title === title)!;
assert.equal(container.querySelector(".new-game-tile--tutorial")?.parentElement, tile("Classic city").parentElement,
  "tutorials and ordinary scenarios share one tile grid");
assert.equal(container.querySelectorAll(".new-game-tile").length - container.querySelectorAll(".new-game-tile--tutorial").length, 5);
assert.ok(!tile("Bare island"), "terrains are not in Select Scenario");
assert.equal(tile("Classic city").querySelector(".scenario-badge")?.textContent, "scenarios.origin.bundled");
await act(async () => { tile("My scenario").click(); });
await act(async () => { newGameTabs[2].click(); });
assert.deepEqual([...container.querySelectorAll<HTMLButtonElement>(".new-game-tile")].map(value => value.title), ["Bare island"]);
assert.ok(!tile("Bare island").querySelector(".scenario-badge"), "terrains have no source badge");
assert.equal(container.querySelector(".new-game-detail-title"), null, "switching tabs clears the selection");
await act(async () => { newGameTabs[0].click(); });
assert.equal(container.querySelectorAll(".new-game-tile-cleared").length, 0, "nothing is marked cleared before a clear is recorded");
await act(async () => { tile("My scenario").click(); });
assert.ok(!button("newGame.startScenarioButton").disabled);
// 事実欄(大きさ・地表・気候)はすべて一覧の要素(都市が持つ値)から引く。
const facts = () => container.querySelector(".new-game-detail .terrain-facts");
assert.equal(facts()?.querySelector("title")?.textContent, "groundCover.4");
assert.ok(facts()?.textContent?.includes(entry.climate.name));
assert.ok(facts()?.textContent?.includes("2 × 1 km"), "the map size comes from the entry");
assert.equal(container.querySelector(".new-game-detail-block-text")?.textContent, "First goal\nSecond goal", "goals are listed in order");
assert.ok(!container.querySelector(".new-game-detail")?.textContent?.includes("flat.png"), "the terrain source file name is not shown");
const workshopTile = [...container.querySelectorAll<HTMLButtonElement>(".new-game-tile")]
  .find(value => value.textContent?.includes("scenarios.origin.workshop"))!;
// クレジットは1行の開閉で、最初は閉じている。フォーマットの版は出さない。
const creditsBlock = () => container.querySelector<HTMLDetailsElement>(".new-game-detail-credits");
assert.ok(!creditsBlock(), "scenarios without credits have no credits toggle");
assert.ok(!container.querySelector(".new-game-detail .save-version-info"), "the save format version is not shown");
await act(async () => { workshopTile.click(); });
assert.equal(creditsBlock()?.querySelector("summary")?.textContent, "newGame.detailCreditsLabel");
assert.equal(creditsBlock()?.open, false, "credits start closed");
assert.equal(creditsBlock()?.querySelector(".new-game-detail-block-text")?.textContent, "Elevation: Example DEM\nSource — https://example.com/dem",
  "credits are shown verbatim");
assert.equal(facts()?.querySelector("title")?.textContent, "groundCover.1", "entries without values use the game's default ground cover");
assert.ok(facts()?.textContent?.includes("海岸の気候"));
const unloadable = [...container.querySelectorAll<HTMLButtonElement>(".new-game-tile")]
  .filter(value => value.textContent?.includes("scenarios.origin.dlc"));
assert.equal(unloadable.length, 1);
await act(async () => { unloadable[0].click(); });
assert.ok(button("newGame.startScenarioButton").disabled, "unloadable scenarios cannot be started");
assert.ok(container.querySelector(".new-game-detail .required-pack--not_owned"));
await act(async () => { tile("My scenario").click(); });
state.results.load_app_settings = { language: "en" };
await act(async () => { button("newGame.startScenarioButton").click(); });
await settle();
// 開始設定は選択画面の上に重なるダイアログで決める。幕を押すか「戻る」で閉じ、選択は残る。
const overlay = () => container.querySelector<HTMLElement>(".new-game-confirm-overlay");
const pressDown = (element: Element) => act(async () => { element.dispatchEvent(new window.MouseEvent("mousedown", { bubbles: true })); });
assert.ok(overlay()?.querySelector("[role=dialog] .new-game-confirm-select"), "the start settings open as a dialog");
assert.equal(overlay()?.querySelector(".new-game-confirm-warning")?.textContent, "newGame.unsavedChangesWarning",
  "an active city needs a discard warning even when it has never been saved");
assert.ok(button("newGame.startButton").classList.contains("save-dialog-button--danger"));
assert.ok(container.querySelector(".new-game-list .new-game-tile") && container.querySelector(".new-game-detail-title"), "the scenario list and detail stay behind the dialog");
assert.ok(!container.textContent?.includes("newGame.closeWindowsNote"), "the dialog does not announce that windows close");
await pressDown(overlay()!.querySelector("[role=dialog]")!);
assert.ok(overlay(), "pressing inside the dialog keeps it open");
await pressDown(overlay()!);
assert.equal(overlay(), null, "pressing the backdrop closes the dialog");
assert.equal(container.querySelector(".new-game-detail-title")?.textContent, "My scenario", "the selection remains");
await act(async () => { button("newGame.startScenarioButton").click(); });
await settle();
await act(async () => { button("newGame.backButton").click(); });
assert.equal(overlay(), null, "back closes the dialog");
await act(async () => { button("newGame.startScenarioButton").click(); });
await settle();
await pressEscape();
assert.equal(overlay(), null, "Esc closes the dialog");
assert.equal(escapesToApp, 0, "the Esc that closed the dialog does not reach App");
await pressEscape();
assert.equal(escapesToApp, 1, "without a dialog, Esc is left to App, which closes the window");
await act(async () => { button("common.close").click(); });
assert.equal(newGameClosed, 1, "the footer returns to the current game");
assert.ok(!state.calls.slice(callsBeforeNewGame).some(call => ["launch_graphic", "create_session", "send_window_action"].includes(call.command)),
  "browsing scenarios and cancelling does not reset Unity or replace the city");
await act(async () => { button("newGame.startScenarioButton").click(); });
await settle();
// 都市の言語の既定はアプリ設定の言語。シナリオと違えば名前の付け直しを知らせる。
const languageSelect = container.querySelector<HTMLSelectElement>(".new-game-confirm-select")!;
assert.equal(languageSelect.value, "en");
assert.deepEqual([...languageSelect.options].map(option => option.value), [...SUPPORTED_LANGUAGES]);
assert.ok(!container.textContent?.includes("newGame.languageNote"), "city language does not single itself out as unchangeable");
assert.ok(container.querySelector(".new-game-confirm-relocalize"), "starting in another language renames the city");
await act(async () => { setText(languageSelect, "ja"); });
assert.ok(!container.querySelector(".new-game-confirm-relocalize"));
await act(async () => { setText(languageSelect, "es-ES"); });
// ロード前に決めるのは言語・地表・アセットパックだけ。都市名と日数は都市が表示されたあとの設定ページで決める。
const optionRow = (option: string) => container.querySelector(`.new-game-confirm-field[data-option=${option}]`);
assert.equal(container.querySelector(".new-game-confirm-title")?.textContent, "newGame.confirmTitle");
assert.deepEqual([...container.querySelectorAll<HTMLElement>(".new-game-confirm-field")].map(field => field.dataset.option),
  ["language", "ground_cover", "asset_pack", "play_mode", "skip_construction", "free_supply"], "city name and simulation days are chosen after the city appears");
await act(async () => { setText(optionRow("ground_cover")!.querySelector("select")!, "2"); });
// チートモード枠にジオラマ制作モード・建設期間と費用の省略・商品の無限・無料供給をまとめ、1つでも選んだら実績無効の注意書きを強調する。
const cheatGroup = container.querySelector<HTMLElement>(".new-game-confirm-cheat")!;
assert.ok(cheatGroup, "cheat options are grouped inside a framed section");
assert.equal(cheatGroup.querySelector(".new-game-confirm-cheat-title")?.textContent, "newGame.cheatModeTitle");
assert.deepEqual([...cheatGroup.querySelectorAll<HTMLElement>(".new-game-confirm-field")].map(field => field.dataset.option),
  ["play_mode", "skip_construction", "free_supply"]);
const assistNote = cheatGroup.querySelector<HTMLElement>(".new-game-confirm-note")!;
assert.equal(assistNote?.textContent, "newGame.assistNote");
assert.ok(!assistNote.classList.contains("new-game-confirm-note--danger"), "assist note stays muted before any cheat option is checked");
const assistBoxes = (option: string) => [...optionRow(option)!.querySelectorAll<HTMLInputElement>("input[type=checkbox]")];
assert.deepEqual(assistBoxes("free_supply").map(box => box.parentElement?.textContent),
  ["newGame.freeSupply.electricity", "newGame.freeSupply.water", "newGame.freeSupply.garbage", "newGame.freeSupply.sewage", "newGame.freeSupply.vehicle_lease"]);
await act(async () => { assistBoxes("skip_construction")[1].click(); });
assert.ok(assistNote.classList.contains("new-game-confirm-note--danger"), "checking a cheat option highlights the assist note");
await act(async () => { assistBoxes("skip_construction")[1].click(); });
assert.ok(!assistNote.classList.contains("new-game-confirm-note--danger"), "unchecking all cheat options restores the assist note");
await act(async () => { assistBoxes("skip_construction")[1].click(); });
await act(async () => { assistBoxes("free_supply")[4].click(); });
await act(async () => { assistBoxes("free_supply")[0].click(); });
assert.ok(assistNote.classList.contains("new-game-confirm-note--danger"));
const dioramaBox = () => assistBoxes("play_mode")[0];
assert.equal(dioramaBox().parentElement?.textContent, `newGame.playMode.${PLAY_MODE_DIORAMA}`);
assert.ok(!dioramaBox().checked, "the scenario's play mode is preselected");
// 開始に失敗したら、理由をダイアログの中に出して開いたままにする。
state.errors.create_session = { code: "SAVE_CORRUPT", params: {} };
await act(async () => { button("newGame.startButton").click(); });
await settle();
assert.ok(overlay()?.querySelector(".new-game-confirm .save-dialog-error"), "a failed start is reported in the dialog");
assert.ok(!button("newGame.startButton").disabled, "the dialog stays usable after a failure");
const economySession = lastCall("create_session");
assert.equal(economySession.playMode, PLAY_MODE_NORMAL, "without the diorama cheat the city runs the economic simulation");
assert.deepEqual([economySession.skipConstruction, economySession.freeSupply], ["path", "electricity,vehicle_lease"],
  "assists are sent in the core's order");
delete state.errors.create_session;
// ジオラマには商品の無限・無料供給が無いので、選ぶと項目が消え、先に選んであった分も送らない。
await act(async () => { assistBoxes("skip_construction")[1].click(); });
await act(async () => { dioramaBox().click(); });
assert.ok(dioramaBox().checked);
assert.equal(optionRow("free_supply"), null, "a diorama offers no free supply");
assert.ok(optionRow("skip_construction"), "a diorama can still skip construction");
assert.ok(assistNote.classList.contains("new-game-confirm-note--danger"), "the diorama alone locks achievements");
await act(async () => { button("newGame.startButton").click(); });
await settle();
const session = lastCall("create_session");
assert.equal(session.scenarioId, "local~mine");
assert.equal(session.playMode, PLAY_MODE_DIORAMA, "the chosen play mode is sent to the core");
assert.equal(session.scenarioIntro?.id, "local~mine");
assert.deepEqual(session.scenarioIntro?.scenario_description, entry.scenario_description,
  "the introduction matches the scenario details");
assert.deepEqual([session.language, session.groundCover, session.assetPack], ["es-ES", 2, "standard"]);
assert.deepEqual([session.skipConstruction, session.freeSupply], [null, null], "hidden free supply is not sent");
assert.ok(!("cityName" in session) && session.simulationDays === null,
  "city name stays for the mayor's office and fixed simulation days keep the scenario value");
delete state.results.load_app_settings;

// チュートリアルは同梱の教材の都市から始まるので、地形の情報を出さずにIDだけを送る。
await act(async () => { root.unmount(); });
root = createRoot(container);
await act(async () => { root.render(<NewGameWindow apiBaseUrl="http://test" onClose={() => {}} />); });
await settle();
await act(async () => { container.querySelector<HTMLButtonElement>(".new-game-tile--tutorial")!.click(); });
assert.equal(container.querySelector(".new-game-detail-badges .scenario-badge--tutorial")?.textContent, "newGame.tutorialBadge");
assert.equal(facts(), null, "tutorials have no map facts");
await act(async () => { button("newGame.startScenarioButton").click(); });
await settle();
// 教材は開始設定をすべて固定しているので、項目を出さずに開始するかだけを聞く。
assert.equal(container.querySelector(".new-game-confirm-title")?.textContent, "newGame.confirmStartTitle");
assert.equal(container.querySelector(".new-game-confirm-fields"), null, "a fully fixed tutorial lists no start settings");
assert.ok(container.querySelector(".new-game-confirm-warning"), "tutorials also warn before replacing the current game");
await act(async () => { await emit("session-state", { current_save_id: null, backendConnected: false }); });
assert.ok(container.querySelector(".new-game-confirm-warning"), "a connection failure does not erase the discard warning");
currentSaveId = null;
await act(async () => { await emit("session-state", { current_save_id: null, backendConnected: true }); });
assert.equal(container.querySelector(".new-game-confirm-warning"), null, "there is nothing to discard from the top menu");
assert.ok(button("newGame.startButton").classList.contains("save-dialog-button--primary"));
await act(async () => { button("newGame.startButton").click(); });
await settle();
const tutorialSession = lastCall("create_session");
assert.deepEqual([tutorialSession.playMode, tutorialSession.tutorialId, tutorialSession.scenarioId], [PLAY_MODE_TUTORIAL, firstTutorial, null]);
assert.equal(tutorialSession.language, "ja", "a fixed language follows the display language");
assert.equal(tutorialSession.scenarioIntro, null, "tutorials open their own mayor's office briefing without scenarioIntro");
assert.ok(!("terrainMapId" in tutorialSession), "no terrain is sent for tutorials");
await act(async () => { root.unmount(); });

// デバッグ都市があるときだけデバッグ・シナリオの見出しで分け、チュートリアルはシナリオ側に並べる。
entries.push({ ...entry, id: "debug~dev", origin: "debug", read_only: true, scenario_title: { en: "Debug city" } });
root = createRoot(container);
await act(async () => { root.render(<NewGameWindow apiBaseUrl="http://test" onClose={() => {}} />); });
await settle();
entries.pop();
const sections = [...container.querySelectorAll<HTMLElement>(".new-game-section")];
assert.deepEqual(sections.map(section => section.querySelector(".new-game-section-title")?.textContent),
  ["newGame.sectionDebug", "newGame.sectionScenarios"]);
assert.ok(sections[1].querySelector(".new-game-tile--tutorial"), "tutorials stay in the Scenarios section");
assert.equal(sections[1].querySelector(".new-game-tile--tutorial")?.parentElement,
  [...sections[1].querySelectorAll<HTMLButtonElement>(".new-game-tile")].find(value => value.title === "My scenario")?.parentElement);
await act(async () => { root.unmount(); });

let scenarioClosed = 0;
root = createRoot(container);
await act(async () => {
  root.render(
    <MayorOfficeLetterWindow
      apiBaseUrl="http://test"
      scenario={session.scenarioIntro}
      onClose={() => { scenarioClosed++; }}
    />,
  );
});
await settle();
assert.equal(container.innerHTML, "", "the mayor's office briefing renders on the 3D whiteboard with no overlay banner");
const enterCall = lastCall("send_window_action");
assert.equal(enterCall.action, "interior:enter");
assert.equal(enterCall.params.kind, "mayor_office");
assert.equal(enterCall.params.variant, "windowed", "even without a city hall, the mayor's office uses the windowed room");
assert.equal(enterCall.params.payload.curtain_closed, true, "curtains start closed until game:reveal");
assert.deepEqual(enterCall.params.keep_window_types, ["tips", "mayor_office_name", "city_insignia", "confirm_dialog", "mayor_office_map", "aerial_capture", "city_map"],
  "tips, confirm, and mayor's office popups stay visible over the 3D room");
assert.ok("mayor_nameplate_png_base64" in enterCall.params.payload, "interior:enter includes the desk mayor nameplate payload");
assert.ok("nameplate_png_base64" in enterCall.params.payload, "new game includes the city plaque");
assert.ok(!("mayor_caption_png_base64" in enterCall.params.payload), "the portrait belongs to the menu");
assert.ok("whiteboard_png_base64" in enterCall.params.payload, "interior:enter includes the 3D whiteboard briefing payload");

await act(async () => {
  await emit("interior:state", { active: true, kind: "mayor_office", building_id: null, reason: "entered", steam_persona_name: "satken2" });
});
await settle();
assert.equal(lastCall("send_window_action").action, "interior:update", "Steam persona fallback from Unity updates the desk mayor nameplate");
assert.ok("mayor_nameplate_png_base64" in lastCall("send_window_action").params.payload);
assert.ok(!("mayor_caption_png_base64" in lastCall("send_window_action").params.payload), "the fallback updates only the desk");

await act(async () => { await emit("interior:hotspot_clicked", { kind: "mayor_office", hotspot: "city_flag" }); });
await settle();
assert.equal(lastCall("open_registered_window").windowType, "city_insignia", "clicking the wall flag opens the insignia editor");

await act(async () => { await emit("interior:hotspot_clicked", { kind: "mayor_office", hotspot: "nameplate" }); });
await settle();
assert.equal(lastCall("open_registered_window").windowType, "mayor_office_name", "clicking the wall city plaque opens the city name dialog");

const nameContainer = document.createElement("div");
document.body.appendChild(nameContainer);
const nameRoot = createRoot(nameContainer);
let nameClosed = 0;
await act(async () => {
  nameRoot.render(<MayorOfficeNameWindow apiBaseUrl="http://test" initialName="港町" onClose={() => { nameClosed++; }} />);
});
await settle();
const mayorNameInput = nameContainer.querySelector<HTMLInputElement>("#mayor-office-city-name")!;
assert.equal(mayorNameInput.value, "港町", "the city name dialog starts with the loaded city name");
await act(async () => { setText(mayorNameInput, "新しい町"); });
const requestsBeforeRename = saveRequests.length;
await act(async () => { nameContainer.querySelector<HTMLButtonElement>("button[type=submit]")!.click(); });
await settle();
assert.deepEqual(saveRequests.slice(requestsBeforeRename).map(request => [request.method, JSON.parse(String(request.body))]),
  [["PATCH", { name: "新しい町" }]]);
assert.ok(state.emitted.includes("city:renamed"), "the HUD learns the new name immediately");
assert.equal(nameClosed, 1, "saving closes the city name dialog");
assert.equal(lastCall("send_window_action").action, "interior:update", "renaming updates the 3D wall city plaque");
await act(async () => { nameRoot.unmount(); });
nameContainer.remove();

await act(async () => { await emit("interior:hotspot_clicked", { kind: "mayor_office", hotspot: "mayor_chair" }); });
await settle();
assert.equal(scenarioClosed, 1, "clicking the chair closes the mayor's office controller");
saveRequests.length = 0;
await act(async () => { root.unmount(); });

// チュートリアル開始演出(tutorialId指定): シナリオと同じ市長室でホワイトボードを描画し、都市名・市旗編集と就任退出を許可する。
let tutorialMayorClosed = 0;
root = createRoot(container);
await act(async () => {
  root.render(
    <MayorOfficeLetterWindow
      apiBaseUrl="http://test"
      tutorialId={firstTutorial}
      onClose={() => { tutorialMayorClosed++; }}
    />,
  );
});
await settle();
const tutorialEnterCall = lastCall("send_window_action");
assert.equal(tutorialEnterCall.action, "interior:enter");
assert.equal(tutorialEnterCall.params.variant, "windowed", "tutorials use the same windowed mayor's office intro as scenarios");
assert.equal(tutorialEnterCall.params.payload.curtain_closed, true);
assert.equal(tutorialEnterCall.params.payload.nameplate_editable, true, "tutorials do not block city renaming in the mayor's office");
assert.equal(tutorialEnterCall.params.payload.auto_exit_after_curtain, undefined, "tutorials wait for taking office instead of auto-exiting");
assert.ok("whiteboard_png_base64" in tutorialEnterCall.params.payload, "tutorial mayor's office renders the briefing whiteboard");
await act(async () => { await emit("interior:hotspot_clicked", { kind: "mayor_office", hotspot: "city_flag" }); });
await settle();
assert.equal(lastCall("open_registered_window").windowType, "city_insignia");
await act(async () => { await emit("interior:hotspot_clicked", { kind: "mayor_office", hotspot: "nameplate" }); });
await settle();
assert.equal(lastCall("open_registered_window").windowType, "mayor_office_name");
await act(async () => { await emit("interior:hotspot_clicked", { kind: "mayor_office", hotspot: "mayor_chair" }); });
await settle();
assert.equal(tutorialMayorClosed, 1, "clicking the chair exits the tutorial mayor's office");
await act(async () => { root.unmount(); });

// セーブデータのロード演出(scenario=null): 閉じたカーテンで市長室へ入り、自動退室完了(active:false)で閉じる。
let loadRevealClosed = 0;
root = createRoot(container);
await act(async () => {
  root.render(<MayorOfficeLetterWindow apiBaseUrl="http://test" scenario={null} onClose={() => { loadRevealClosed++; }} />);
});
await settle();
const loadRevealEnter = lastCall("send_window_action");
assert.equal(loadRevealEnter.action, "interior:enter");
assert.equal(loadRevealEnter.params.variant, "load_reveal", "saved-game load opens the mayor's office in load_reveal mode");
assert.equal(loadRevealEnter.params.payload.curtain_closed, true, "load_reveal curtains start closed");
assert.equal(loadRevealEnter.params.payload.auto_exit_after_curtain, true, "load_reveal flies out after the curtains open");
assert.deepEqual(loadRevealEnter.params.keep_window_types, ["tips"]);
assert.ok(!("nameplate_png_base64" in loadRevealEnter.params.payload));
assert.ok(!("mayor_caption_png_base64" in loadRevealEnter.params.payload));
await act(async () => {
  await emit("interior:state", { active: false, kind: "mayor_office", building_id: null, reason: "exited", is_menu: false });
});
await settle();
assert.equal(loadRevealClosed, 1, "exiting after the load reveal closes the headless controller");
await act(async () => { root.unmount(); });

root = createRoot(container);
await act(async () => {
  root.render(<MayorOfficeLetterWindow apiBaseUrl="http://test" mode="visit" onClose={() => {}} />);
});
await settle();
const visitEnter = lastCall("send_window_action");
assert.equal(visitEnter.action, "interior:enter");
assert.ok(!("nameplate_png_base64" in visitEnter.params.payload));
assert.ok(!("mayor_caption_png_base64" in visitEnter.params.payload));
await act(async () => { root.unmount(); });

// クリア済みの札: プロフィールの記録と照らし、タイルの右上と詳細に出す。チュートリアルは教材ID、シナリオは一覧のidで引く。
profile = { ...profile, tutorials_cleared: [firstTutorial], scenarios_cleared: ["local~mine"] };
root = createRoot(container);
await act(async () => { root.render(<NewGameWindow apiBaseUrl="http://test" onClose={() => {}} />); });
await settle();
const clearedTiles = [...container.querySelectorAll<HTMLButtonElement>(".new-game-tile")].filter(value => value.querySelector(".new-game-tile-cleared"));
assert.deepEqual(clearedTiles.map(value => value.classList.contains("new-game-tile--tutorial") ? "tutorial" : value.title), ["tutorial", "My scenario"]);
assert.equal(clearedTiles[0].querySelector(".new-game-tile-cleared")?.getAttribute("alt"), "newGame.cleared");
await act(async () => { clearedTiles[1].click(); });
assert.ok(container.querySelector(".new-game-detail-head .new-game-detail-cleared"), "the detail shows the cleared badge");
const uncleared = [...container.querySelectorAll<HTMLButtonElement>(".new-game-tile")]
  .find(value => value.textContent?.includes("scenarios.origin.workshop"))!;
await act(async () => { uncleared.click(); });
assert.ok(!container.querySelector(".new-game-detail-cleared"), "a scenario that is not cleared has no badge");
await act(async () => { clearedTiles[0].click(); });
assert.ok(container.querySelector(".new-game-detail-head .new-game-detail-cleared"), "a cleared tutorial shows the badge in its detail");
await act(async () => { root.unmount(); });

// 本体が手元に無い同梱シナリオ: タイルを灰色にし、クリックでダウンロードを始めて円グラフを出す。済むまで開始は押せない。
const remote = ["a", "b"].map(key => ({ ...bundled, id: `bundled~${key}`, tag: "standard", scenario_title: { en: `Remote ${key}` }, download_size: 100 as number | null }));
entries.push(...remote);
root = createRoot(container);
await act(async () => { root.render(<NewGameWindow apiBaseUrl="http://test" onClose={() => {}} />); });
await settle();
const nextPoll = async () => { await act(async () => { await new Promise(resolve => setTimeout(resolve, 600)); }); await settle(); };
const pie = (title: string) => tile(title).querySelector("[role=progressbar]");
const isRemote = (title: string) => tile(title).classList.contains("new-game-tile--remote");
assert.deepEqual([isRemote("Remote a"), isRemote("My scenario"), pie("Remote a")], [true, false, null]);
for (const title of ["Remote a", "Remote b", "My scenario"]) { await act(async () => { tile(title).click(); }); await settle(); }
assert.deepEqual(downloadStarts, ["bundled~a", "bundled~b"], "only scenarios that are not on this PC are downloaded");
downloads["bundled~a"] = { ...downloads["bundled~a"], received: 40 };
await nextPoll();
assert.deepEqual([pie("Remote a")?.getAttribute("aria-valuenow"), pie("Remote b")?.getAttribute("aria-valuenow")], ["40", "0"]);
await act(async () => { root.unmount(); });
root = createRoot(container);
await act(async () => { root.render(<NewGameWindow apiBaseUrl="http://test" onClose={() => {}} />); });
await settle();
assert.equal(pie("Remote a")?.getAttribute("aria-valuenow"), "40", "reopening the window picks up a running download");
await act(async () => { tile("Remote a").click(); });
await settle();
assert.ok(button("newGame.startScenarioButton").disabled, "a scenario cannot start while it is downloading");
downloads["bundled~a"] = { ...downloads["bundled~a"], status: "done", received: 100 };
remote[0].download_size = null;
await nextPoll();
assert.deepEqual([pie("Remote a"), isRemote("Remote a"), button("newGame.startScenarioButton").disabled], [null, false, false]);
downloads["bundled~b"] = { ...downloads["bundled~b"], status: "failed", code: "SCENARIO_DOWNLOAD_FAILED" };
await nextPoll();
assert.deepEqual([pie("Remote b"), isRemote("Remote b")], [null, true]);
const failureShown = () => container.querySelector(".new-game-detail .save-dialog-error")?.textContent;
assert.equal(failureShown(), undefined, "the failure belongs to the other scenario");
await act(async () => { tile("Remote b").click(); });
await settle();
assert.equal(downloadStarts.at(-1), "bundled~b", "clicking again retries");
downloads["bundled~b"] = { ...downloads["bundled~b"], status: "failed", code: "SCENARIO_DOWNLOAD_FAILED" };
await nextPoll();
assert.equal(failureShown(), "errors.SCENARIO_DOWNLOAD_FAILED");
await act(async () => { root.unmount(); });
entries.splice(-2);

validation = { balance_changed: true, balance_core_version: "1.0.0", core_version: "1.1.0" };
state.confirmed = false;
assert.equal(await prepareSaveLoad("http://test", entry.id, true, ((key: string) => key) as any), false);
state.confirmed = true;
assert.equal(await prepareSaveLoad("http://test", entry.id, true, ((key: string) => key) as any), true);
rejectLoad = true;
await assert.rejects(prepareSaveLoad("http://test", entry.id, true, ((key: string) => key) as any), ApiError);

// 理由コードは構造化データから取り出し、診断文の文字列を解析・表示しない。
assert.equal(errorCode(new ApiError("NOT_FOUND", {}, 404)), "NOT_FOUND");
assert.equal(errorCode({ code: "TERRAIN_LOCKED", params: {} }), "TERRAIN_LOCKED");
assert.equal(errorCode("TERRAIN_LOCKED: 建設物があります"), null);
assert.equal(errorCode("IPC_CONTRACT_MISMATCH"), "IPC_CONTRACT_MISMATCH");
assert.equal(errorCode("HTTP 500 Internal Server Error"), null);
assert.equal(errorCode(new Error("シナリオへ保存できません: timeout")), null);
const echo = ((key: string) => key) as any;
assert.equal(saveError({ code: "SCENARIO_TOO_LARGE", params: {} }, echo), "errors.SCENARIO_TOO_LARGE");
assert.equal(saveError("HTTP 502", echo), "errors.UNKNOWN_ERROR");

// コアが返す理由コードの翻訳(日本語が原本。他の言語との揃いは check_i18n_parity.py が見る)。
for (const code of ["SCENARIO_TOO_LARGE", "SCENARIO_READ_ONLY", "SCENARIO_ENCRYPTED", "NOT_FOUND", "SESSION_ACTIVE", "HEIGHTMAP_INVALID"]) {
  assert.ok(code in jaScenarios.saveCompatibility, `saveCompatibility.${code} is translated`);
}
for (const code of ["TERRAIN_LOCKED", "TERRAIN_INVALID", "TERRAIN_SIZE_MISMATCH", "RESOURCE_VALIDATION_ERROR", "PROP_VALIDATION_ERROR"]) {
  assert.ok(code in jaTerrainEditor.terrainEditor.saveErrors, `terrainEditor.saveErrors.${code} is translated`);
}
// シナリオとして保存(紹介情報ウィンドウの作成モード): プレイ中の都市の紹介情報を初期値にし、保存を押すまで何も書かない。
state.results.request_thumbnail_capture = false; // Unityが無いときは撮影を待たずに保存する
const submitDialog = () => act(async () => {
  container.querySelector(".save-dialog")!.dispatchEvent(new window.Event("submit", { bubbles: true, cancelable: true }));
});
root = createRoot(container);
let createClosed = false;
await act(async () => { root.render(<ScenarioMetadataWindow apiBaseUrl="http://test" scenarioId="" create onClose={() => { createClosed = true; }} />); });
await settle();
assert.equal(container.querySelector(".scenario-start-row[data-option=language] .scenario-start-value")?.textContent, "settings.language.ja",
  "the city language comes from the session");
assert.ok(!container.querySelector(".save-version-info"), "an unsaved scenario has no saved format version");
await act(async () => { button("common.cancel").click(); });
assert.ok(createClosed);
assert.equal(saveRequests.length, 0, "cancelling saves nothing");
await act(async () => { root.unmount(); });
root = createRoot(container);
await act(async () => { root.render(<ScenarioMetadataWindow apiBaseUrl="http://test" scenarioId="" create onClose={() => {}} />); });
await settle();
state.emitted.length = 0;
await submit();
await settle();
const createdScenario = saveRequests.find(request => request.url.endsWith("/api/v1/scenario-tools"));
assert.ok(createdScenario && createdScenario.method === "POST", "saving creates a new scenario");
const createdBody = JSON.parse(String(createdScenario!.body));
assert.deepEqual([createdBody.scenario_title, createdBody.scenario_city_name, createdBody.scenario_fixed_options, createdBody.scenario_disabled_achievements],
  [{ en: "Port" }, { en: "Port Town" }, ["ground_cover"], ["BUS_LINES_1"]], "the playing city's introduction is the starting point");
assert.ok(lastCall("request_thumbnail_capture"), "without a chosen image the 3D view is captured first");
assert.ok(state.emitted.includes("scenarios:changed"));
await act(async () => { root.unmount(); });

// システムメニュー: まだ保存していない都市の上書きセーブは別名セーブになり、都市名を名前の初期値にする。
// 確定したらすぐ閉じ、保存はシステムトレイが裏で行う(ここではトレイの代わりに runSave で受ける)。
saveRequests.length = 0;
currentSaveId = "fresh";
let menuClosed = 0;
const traySaves: Promise<void>[] = [];
await listen(SAVE_REQUEST_EVENT, ({ payload }: { payload: SaveRequest }) => { traySaves.push(runSave("http://test", payload)); });
const renderMenu = async () => {
  root = createRoot(container);
  await act(async () => { root.render(<SaveLoadWindow apiBaseUrl="http://test" onClose={() => { menuClosed++; }} />); });
  await settle();
};
const menuItem = (label: string) => [...container.querySelectorAll<HTMLButtonElement>(".save-menu-item")]
  .find(item => item.querySelector(".save-menu-label")?.textContent === label)!;
const saveDialog = () => container.querySelector<HTMLElement>(".save-dialog");
await renderMenu();
await act(async () => { menuItem("saveLoad.overwriteSave").click(); });
assert.equal(saveDialog()?.getAttribute("aria-label"), "saveLoad.saveAs", "a city that was never saved gets a name first");
const nameInput = () => container.querySelector<HTMLInputElement>(".save-dialog-input")!;
assert.equal(nameInput().value, "港町");
assert.equal(saveRequests.length, 0, "nothing is saved before the name is confirmed");
await act(async () => { setText(nameInput(), "  港町 序盤 "); });
await submitDialog();
assert.equal(menuClosed, 1, "the menu closes as soon as saving is requested");
await Promise.all(traySaves);
await settle();
assert.deepEqual(saveRequests.map(request => [request.method, request.url.replace("http://test", "")]), [["POST", "/api/v1/saves"]]);
assert.deepEqual(JSON.parse(String(saveRequests[0].body)), { name: "港町 序盤" });
await act(async () => { root.unmount(); });

// 保存済みの都市: 上書きセーブは対象の名前を示して確認してから保存する。
saveRequests.length = 0;
currentSaveId = "slot1";
savedGames = { slot1: { ...saveEntry, id: "slot1", save_name: "港町 序盤" } };
await renderMenu();
assert.equal(menuItem("saveLoad.overwriteSave").querySelector(".save-menu-detail")?.textContent, "港町 序盤");
await act(async () => { menuItem("saveLoad.overwriteSave").click(); });
assert.equal(saveDialog()?.getAttribute("aria-label"), "saveLoad.overwriteSave");
assert.equal(saveRequests.length, 0, "overwriting waits for the confirmation");
await act(async () => { saveDialog()!.parentElement!.dispatchEvent(new window.MouseEvent("mousedown", { bubbles: true })); });
assert.equal(saveDialog(), null, "pressing the backdrop cancels");
const escapesBeforeDialog = escapesToApp;
await act(async () => { menuItem("saveLoad.overwriteSave").click(); });
await pressEscape();
assert.equal(saveDialog(), null, "Esc cancels the confirmation");
assert.equal(escapesToApp, escapesBeforeDialog, "without closing the menu");
await act(async () => { menuItem("saveLoad.overwriteSave").click(); });
assert.equal(container.querySelectorAll(".save-dialog-text").length, 1, "no autosave note for a city opened from its save");
await submitDialog();
await Promise.all(traySaves);
await settle();
assert.deepEqual(saveRequests.map(request => [request.method, request.url.replace("http://test", "")]), [["PUT", "/api/v1/saves/slot1"]]);
assert.equal(menuClosed, 2);
// シナリオとして保存は作成モードの紹介情報ウィンドウを開くだけで、ここでは保存しない。どのモードでも押せる。
saveRequests.length = 0;
assert.ok(!menuItem("saveLoad.saveAsScenario").disabled);
await act(async () => { menuItem("saveLoad.saveAsScenario").click(); });
await settle();
assert.deepEqual(lastCall("open_registered_window"),
  { windowType: "scenario_metadata", params: { extra: { create: true, titleKey: "saveLoad.saveAsScenario" } } });
assert.equal(saveRequests.length, 0);
assert.equal(menuClosed, 3);
await pressEscape();
assert.equal(escapesToApp, escapesBeforeDialog + 1, "without a dialog, Esc is left to App, which closes the menu");
await act(async () => { root.unmount(); });

// 自動保存から再開した都市: 上書きの確認に、元のセーブが置き換わる注意書きを足す。
resumedFromAutosave = true;
await renderMenu();
await act(async () => { menuItem("saveLoad.overwriteSave").click(); });
assert.deepEqual([...container.querySelectorAll(".save-dialog-text")].map(text => text.textContent),
  ["saveLoad.confirmOverwrite", "saveLoad.overwriteFromAutosaveNote"]);
resumedFromAutosave = false;
await act(async () => { root.unmount(); });

// 「都市を編集」で開いたシナリオ: 項目は上書き保存と別のシナリオとして保存だけ。上書き保存はシナリオのタイトルを示して確認し、
// 作者が選んだ画像を残すため3Dビューを撮らずにシナリオへ書く。
saveRequests.length = 0;
currentSaveId = "local~mine";
editingScenario = true;
savedGames = { "local~mine": entry };
await renderMenu();
assert.deepEqual([...container.querySelector(".save-menu-group")!.querySelectorAll(".save-menu-label")].map(label => label.textContent),
  ["saveLoad.overwriteScenario", "saveLoad.saveAsNewScenario"]);
assert.equal(menuItem("saveLoad.overwriteScenario").querySelector(".save-menu-detail")?.textContent, "My scenario");
await act(async () => { menuItem("saveLoad.overwriteScenario").click(); });
assert.equal(saveDialog()?.getAttribute("aria-label"), "saveLoad.overwriteScenario");
assert.equal(saveRequests.length, 0, "overwriting the scenario waits for the confirmation");
const capturesBeforeScenarioSave = state.calls.filter(call => call.command === "request_thumbnail_capture").length;
state.emitted.length = 0;
await submitDialog();
await Promise.all(traySaves);
await settle();
assert.deepEqual(saveRequests.map(request => [request.method, request.url.replace("http://test", "")]), [["PUT", "/api/v1/saves/local~mine?scenario=true"]]);
assert.equal(state.calls.filter(call => call.command === "request_thumbnail_capture").length, capturesBeforeScenarioSave, "the scenario keeps its image");
assert.ok(state.emitted.includes("scenarios:changed"));
await act(async () => { menuItem("saveLoad.saveAsNewScenario").click(); });
await settle();
assert.deepEqual(lastCall("open_registered_window"),
  { windowType: "scenario_metadata", params: { extra: { create: true, titleKey: "saveLoad.saveAsNewScenario" } } });
assert.equal(saveRequests.length, 1, "saving as another scenario waits for the introduction");
editingScenario = false;
await act(async () => { root.unmount(); });

// プレイ中のニューゲーム入口は選択画面を開くだけ。確認・Unityリセットは最終の開始まで行わない。
await renderMenu();
const callsBeforeNewGameMenu = state.calls.length;
const menuClosedBeforeNewGame = menuClosed;
await act(async () => { menuItem("saveLoad.newGame").click(); });
await settle();
assert.equal(saveDialog(), null, "opening the new game window does not ask to discard the current game");
assert.deepEqual(state.calls.slice(callsBeforeNewGameMenu), [{ command: "open_registered_window", args: { windowType: "new_game", params: undefined } }],
  "the new game menu only opens the scenario browser");
assert.equal(menuClosed, menuClosedBeforeNewGame + 1, "the system menu closes after opening the scenario browser");
await act(async () => { root.unmount(); });

// トップメニューに戻る: 確認後に end_session コマンドへ委譲し、失敗時はメニューを閉じずに理由を示す。
await renderMenu();
const callsBeforeReturn = state.calls.length;
const menuClosedBeforeReturn = menuClosed;
await act(async () => { menuItem("saveLoad.returnToTop").click(); });
assert.equal(saveDialog()?.getAttribute("aria-label"), "saveLoad.returnToTop");
assert.equal(state.calls.length, callsBeforeReturn, "returning waits for confirmation");
state.errors.end_session = { code: "BACKEND_DISCONNECTED", params: {} };
await act(async () => { [...saveDialog()!.querySelectorAll("button")].find(named("saveLoad.confirm"))!.click(); });
await settle();
assert.equal(container.querySelector(".save-dialog-error")?.textContent, "saveCompatibility.BACKEND_DISCONNECTED");
assert.equal(menuClosed, menuClosedBeforeReturn, "a failed return keeps the system menu open");
delete state.errors.end_session;
const callsBeforeRetryReturn = state.calls.length;
await act(async () => { [...saveDialog()!.querySelectorAll("button")].find(named("saveLoad.confirm"))!.click(); });
await settle();
assert.deepEqual(state.calls.slice(callsBeforeRetryReturn), [{ command: "end_session", args: undefined }],
  "returning to the top menu delegates session teardown to end_session");
assert.equal(menuClosed, menuClosedBeforeReturn + 1);
await act(async () => { root.unmount(); });

// セーブ一覧: 通常セーブと自動保存をタブで分け、各タブ内は新しいものが先頭。
// 名前(無ければ都市名)・元のシナリオ・言語の国旗を出し、削除は知らせずに一覧から外す。
saveRequests.length = 0;
currentSaveId = "new";
savedGames = {
  old: { ...saveEntry, id: "old", save_name: "古い", saved_at: "20260101_100000", language: "en" },
  new: { ...saveEntry, id: "new", scenario_title: { en: "Port" } },
  "auto-new": { ...saveEntry, id: "auto-new", save_name: "港町", saved_at: "20261001_120000", autosave: true },
  "auto-old": { ...saveEntry, id: "auto-old", save_name: "山町", saved_at: "20260201_120000", autosave: true },
};
let listClosed = false;
root = createRoot(container);
await act(async () => { root.render(<SaveListWindow apiBaseUrl="http://test" onClose={() => { listClosed = true; }} />); });
await settle();
const saveListTabs = () => [...container.querySelectorAll<HTMLButtonElement>("[role=tab]")];
assert.deepEqual(saveListTabs().map(tab => tab.textContent), ["saveList.tabSaves", "saveList.tabAutosave"]);
assert.equal(saveListTabs()[0].getAttribute("aria-selected"), "true");
const saveCards = () => [...container.querySelectorAll<HTMLElement>(".save-card")];
assert.deepEqual(saveCards().map(card => card.querySelector(".save-card-name")?.textContent), ["港町", "古い"],
  "autosaves do not appear in the manual saves tab");
assert.deepEqual(saveCards().map(card => card.querySelector(".save-card-flag")?.textContent), ["🇯🇵", "🇺🇸"]);
assert.equal(saveCards()[0].querySelector(".save-card-scenario")?.textContent, "Port");
assert.equal(saveCards()[1].querySelector(".save-card-scenario"), null, "saves without a scenario title show no scenario line");
assert.ok(saveCards()[0].classList.contains("save-card--current"));
await act(async () => { saveListTabs()[1].click(); });
assert.equal(saveListTabs()[1].getAttribute("aria-selected"), "true");
assert.deepEqual(saveCards().map(card => card.querySelector(".save-card-name")?.textContent),
  ["saveList.autosaveName", "saveList.autosaveName"], "switching to autosave lists only autosaves");
await act(async () => { saveCards()[0].querySelector<HTMLButtonElement>(".save-card-delete")!.click(); });
await act(async () => { [...saveDialog()!.querySelectorAll("button")].find(named("saveList.deleteButton"))!.click(); });
await settle();
assert.deepEqual(saveRequests.map(request => [request.method, request.url.replace("http://test", "")]), [["DELETE", "/api/v1/saves/auto-new"]]);
await act(async () => { saveCards()[0].querySelector<HTMLButtonElement>(".save-card-delete")!.click(); });
await act(async () => { [...saveDialog()!.querySelectorAll("button")].find(named("saveList.deleteButton"))!.click(); });
await settle();
assert.equal(saveCards().length, 0);
assert.equal(container.querySelector(".save-list-empty")?.textContent, "saveList.noAutosaves");
await act(async () => { saveListTabs()[0].click(); });
saveRequests.length = 0;
await act(async () => { saveCards()[1].querySelector<HTMLButtonElement>(".save-card-delete")!.click(); });
assert.equal(saveDialog()?.getAttribute("aria-label"), "古い");
await act(async () => { [...saveDialog()!.querySelectorAll("button")].find(named("saveList.deleteButton"))!.click(); });
await settle();
assert.deepEqual(saveRequests.map(request => [request.method, request.url.replace("http://test", "")]), [["DELETE", "/api/v1/saves/old"]]);
assert.equal(saveCards().length, 1);
assert.equal(saveDialog(), null, "a finished delete leaves no message behind");
await act(async () => { saveCards()[0].querySelector<HTMLButtonElement>(".save-card-load")!.click(); });
await submitDialog();
await settle();
assert.deepEqual(lastCall("start_load_game"), { saveId: "new", acceptBalanceChange: true });
assert.ok(listClosed);
await act(async () => { root.unmount(); });

console.log("PASS: scenario manager tabs and origin actions, icon buttons and delete, encrypted terrain lock, terrain editor open errors, heightmap import (size preview, validation, request, thumbnail, terrain preview and background terrain), new game tabs and terrain facts, tutorial start, new game language and start options, localized metadata and start settings, load confirmation and error codes, save as scenario, system menu saves, save list");
