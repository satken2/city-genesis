import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";
import ts from "typescript";

// 実コンポーネントの描画変換とイベントを動かす。DOMと通信だけを置き換え、
// 地形の北側(ワールド+Z)をクリックしたときの座標、パン、ズーム、重ね描きの整合を検査する。
const effects = [];
const canvases = [];
let frame;
let drawn;
let animated;
let clicked;
const texts = [];
const paints = [];
let pathsResponse = { paths: [] };
let buildingsResponse = { buildings: [] };
let zonesResponse = { zones: [] };
let parcelsResponse = { parcels: [] };
let sessionId = "city-a";
let nearRequests = 0;
const requests = [];
const heatmapRequests = [];
const images = [];
const patterns = [];
const arcs = [];
const grid = { origin_x: -500, origin_z: -500, width_m: 1000, height_m: 1000, min: 0, max: 1,
  levels: [{ rows: 200, cols: 200, spacing: 5 }, { rows: 50, cols: 50, spacing: 20 }, { rows: 12, cols: 12, spacing: 1000 / 12 }] };
const handle = {};
const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-8, `${a} != ${b}`);
function eventTarget() {
  const events = new Map();
  return {
    addEventListener: (name, fn) => events.set(name, fn),
    removeEventListener: (name) => events.delete(name),
    dispatch: (name, e) => events.get(name)?.({ type: name, button: 0, pointerId: 1, preventDefault() {}, ...e }),
  };
}
function context() {
  let matrix = [1, 0, 0, 1, 0, 0];
  const stack = [];
  return new Proxy({
    setTransform: (...m) => { matrix = m; },
    save: () => stack.push([...matrix]),
    restore: () => { matrix = stack.pop(); },
    translate: (x, y) => { matrix[4] += matrix[0] * x; matrix[5] += matrix[3] * y; },
    scale: (x, y) => { matrix[0] *= x; matrix[3] *= y; },
    point: (x, z) => ({ x: matrix[0] * x + matrix[4], y: matrix[3] * z + matrix[5] }),
    fillText: (text, x, y) => texts.push({ text, x: matrix[0] * x + matrix[4], y: matrix[3] * y + matrix[5], upright: matrix[3] > 0 }),
    createImageData: (w, h) => ({ data: new Uint8ClampedArray(w * h * 4) }),
    putImageData: function (image) { this.imageData = image; },
    drawImage: function (image, x, z, width, height) { images.push({ image, x, z, width, height, south: this.point(x, z), north: this.point(x, z + height) }); },
    createPattern: (tile) => { patterns.push(tile); return { setTransform() {} }; },
    measureText: (text) => ({ width: text.length * 8 }),
    fill: function () { paints.push({ op: "fill", style: this.fillStyle, alpha: this.globalAlpha ?? 1 }); },
    fillRect: function () { paints.push({ op: "fillRect", style: this.fillStyle, alpha: this.globalAlpha ?? 1 }); },
    setLineDash: function (dash) { this.dash = dash; },
    stroke: function () { paints.push({ op: "stroke", style: this.strokeStyle, alpha: this.globalAlpha ?? 1, dash: this.dash }); },
  }, { get: (obj, key) => obj[key] ?? (() => {}) });
}
function canvas() {
  const ctx = context();
  return { ...eventTarget(), style: {}, ctx, getContext: () => ctx,
    getBoundingClientRect: () => ({ left: 0, top: 0, right: 800, bottom: 600 }) };
}
function jsx(type, props) {
  if (props.ref) {
    const node = type === "canvas" ? canvas() : { clientWidth: 800, clientHeight: 600 };
    props.ref.current = node;
    if (type === "canvas") canvases.push(node);
  }
  return { type, props };
}
const windowMock = { ...eventTarget(), getComputedStyle: () => ({ getPropertyValue: () => "" }), devicePixelRatio: 2, setTimeout, clearTimeout,
  requestAnimationFrame: (cb) => { frame = cb; return 1; }, cancelAnimationFrame() {} };
const imports = {
  "react": { forwardRef: (fn) => fn, useRef: (current) => ({ current }),
    useEffect: (fn) => effects.push(fn), useImperativeHandle: (ref, fn) => Object.assign(ref, fn()) },
  "react/jsx-runtime": { jsx, jsxs: jsx },
  "react-i18next": { useTranslation: () => ({ t: (key) => key }) },
  "../../contexts/MasterDataContext": { useMasterData: () => null },
  "../../utils/api": {
    buildApiUrl: (_, path) => path,
    fetchApi: async (url) => {
      requests.push(url);
      return url.endsWith("/sessions") ? { session_id: sessionId }
      : url.startsWith("/api/v1/city/")
      ? (heatmapRequests.push(url), url.includes("environment-sources")
        ? { path_ids: [1, 2], path_values: [0, 65535], building_ids: [10], building_values: [32768], min: 0, max: 100 }
        : grid)
      : url.endsWith("settings")
      ? { map_width: 100, map_height: 200, near_map_spacing: 100, cell_size: 100 }
      : url.endsWith("/accident-risk") ? { path_ids: [1], risks: [1] }
      : url.startsWith("/api/v1/paths") ? pathsResponse
      : url.startsWith("/api/v1/zones") ? zonesResponse
      : url.startsWith("/api/v1/parcels") ? parcelsResponse
      : url.startsWith("/api/v1/buildings") ? buildingsResponse
      : { type: "Polygon", coordinates: [] };
    },
  },
  "../terrain/terrainData": { computePixelRGB: () => [0, 0, 0], decodeFloat16Array: () => new Float32Array(6), normalizeGroundCover: () => 1 },
  "../../constants": { PATH_MOTORWAY: 1, PATH_STREET: 2, PATH_WALKWAY: 3, PATH_TRACK: 4, ROAD_COLOR_PALETTE: ["#7F77DD"],
    PATH_ELECTRICITY: 11, PATH_WATER: 12, PATH_PIPELINE: 13,
    RESOURCE_OIL: 1, RESOURCE_ORE: 2, RESOURCE_WATER: 5, RESOURCE_NONMETALLIC: 6,
    VALUE_NONE: -1, PATH_TYPES_NAMED_ROAD: [2, 1], PARCEL_TEMPORARY: 9,
    MODEL_PARK: 4, MODEL_MODULAR_GROUND: 5 },
  "../../utils/ipc": { sendRefreshRoads: async () => {} },
  "../../utils/pedestrianTraffic": { pedestrianTraffic: () => 0 },
  "@tauri-apps/api/window": { getCurrentWindow: () => ({ isVisible: async () => true, onFocusChanged: async () => () => {} }) },
};
function load(path) {
  const { outputText } = ts.transpileModule(readFileSync(new URL(path, import.meta.url), "utf8"), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, jsx: ts.JsxEmit.ReactJSX },
  });
  const exports = {};
  vm.runInNewContext(outputText, {
    exports, require: (name) => { assert.ok(name in imports, name); return imports[name]; },
    window: windowMock, document: { createElement: canvas, documentElement: {} }, console, AbortController,
    ResizeObserver: class { observe() {} disconnect() {} },
    Path2D: class { rect() {} moveTo() {} lineTo() {} closePath() {} arcTo(...args) { arcs.push(args); } addPath() {} bezierCurveTo() {} },
    fetch: async (url) => {
      if (url.endsWith("/terrain/near")) nearRequests++;
      if (url.startsWith("/api/v1/city/heatmaps/")) {
        heatmapRequests.push(url);
        const level = grid.levels[Number(url.split("/").at(-1))];
        const values = new Uint16Array(level.rows * level.cols);
        values[values.length - 1] = 65535;
        return { ok: true, arrayBuffer: async () => values.buffer };
      }
      return { ok: true, arrayBuffer: async () => new ArrayBuffer(12) };
    },
  });
  return exports;
}
imports["./roadSurface"] = load("../src/components/map/roadSurface.ts");
imports["./mapHeatmap"] = load("../src/components/map/mapHeatmap.ts");
imports["../terrain/terrainRelief"] = load("../src/components/terrain/terrainRelief.ts");
imports["./mapSymbols"] = load("../src/components/map/mapSymbols.ts");
imports["../display/resourceColors"] = load("../src/components/display/resourceColors.ts");
imports["./mapLabels"] = load("../src/components/map/mapLabels.ts");
imports["@tauri-apps/api/event"] = { listen: async () => () => {}, emit: async () => {} };
// 幹線の判定は本物の hasRoad で検査する(一覧の取得だけ差し替える)
const roadApi = load("../src/components/road/roadApi.ts");
imports["../road/roadApi"] = { ...roadApi, fetchRoadList: async () => ({ version: 0, roads: [] }) };
for (const [id, expected] of [[-1, false], [0, false], [null, false], [undefined, false], [3, true]]) {
  assert.equal(roadApi.hasRoad(id), expected, `hasRoad(${id})`);
}
imports["./transitLineDraw"] = { drawTransitLines() {} };
imports["./infraOverlay"] = { buildCoverageRender() {}, buildNetworkRender() {}, drawCoverageFill() {}, drawCoverageOutlines() {}, drawNetwork() {} };
imports["./aerialPhoto"] = { AerialTiles: class { draw() {} dispose() {} } };
imports["../intersection/interchangeName"] = load("../src/components/intersection/interchangeName.ts");
imports["../constants"] = { MASHUP_CELL_SIZE: 8 };
imports["../../utils/subBuilding"] = load("../src/utils/subBuilding.ts");
imports["./parcelMetricOverlay"] = load("../src/components/map/parcelMetricOverlay.ts");
imports["./industryOverlay"] = { drawIndustryOverlay() {} };
imports["./resourceOverlay"] = load("../src/components/map/resourceOverlay.ts");
imports["../../utils/indicatorScale"] = load("../src/utils/indicatorScale.ts");
imports["../zone/zoneBrushTargets"] = load("../src/components/zone/zoneBrushTargets.ts");
imports["./featureColors"] = load("../src/components/map/featureColors.ts");
const { CityMapCanvas, DEFAULT_CITY_MAP_LAYERS } = load("../src/components/map/CityMapCanvas.tsx");
assert.deepEqual(Object.keys(DEFAULT_CITY_MAP_LAYERS).filter((key) => DEFAULT_CITY_MAP_LAYERS[key]).sort(),
  ["allRoads", "buildings", "interchanges", "labels", "railways", "stations", "trunkRoads"]);
const { worldToScreen, screenToWorld } = load("../src/components/path/pathShapeOverlay.ts");
const { drawMapLabels } = imports["./mapLabels"];
CityMapCanvas({ apiBaseUrl: "test", showCompass: false,
  layers: Object.fromEntries(Object.keys(DEFAULT_CITY_MAP_LAYERS).map((key) => [key, false])),
  overlayDraw: (ctx, view) => {
    drawn = { view, north: ctx.point(0, 50), south: ctx.point(0, -50) };
    texts.length = 0;
    drawMapLabels(ctx, view, 800, 600, [{ name: "N", center_point: [0, 50] }], []);
  },
  animatedOverlayDraw: (ctx) => { animated = ctx.point(0, 50); },
  onMapClick: (e) => { clicked = e.world; },
}, handle);
const cleanups = effects.map((fn) => fn());
await new Promise((resolve) => setImmediate(resolve));
const base = canvases[0];
const screenNorth = () => ({ x: drawn.north.x / 2, y: drawn.north.y / 2 });
const click = (p) => {
  base.dispatch("pointerdown", { clientX: p.x, clientY: p.y });
  windowMock.dispatch("pointerup", { clientX: p.x, clientY: p.y });
};
assert.ok(drawn.north.y < drawn.south.y, "North (+Z) must be above south (-Z)");
click(screenNorth()); near(clicked.x, 0); near(clicked.z, 50);
// 地名ラベルはY反転を打ち消して、北側の地点と同じ画面位置に正立で描く。
const label = texts.find((t) => t.text === "N");
assert.ok(label?.upright, "Map labels must be drawn upright");
near(label.x, drawn.north.x); near(label.y, drawn.north.y);
const point = worldToScreen(drawn.view, { x: 0, z: 50 });
near(point.x, screenNorth().x); near(point.y, screenNorth().y);
near(screenToWorld(drawn.view, point).z, 50);

const before = screenNorth();
base.dispatch("pointerdown", { clientX: before.x, clientY: before.y });
windowMock.dispatch("pointermove", { clientX: before.x + 30, clientY: before.y + 40 });
windowMock.dispatch("pointerup", { clientX: before.x + 30, clientY: before.y + 40 });
near(screenNorth().x, before.x + 30); near(screenNorth().y, before.y + 40);
const anchor = screenNorth();
base.dispatch("wheel", { clientX: anchor.x, clientY: anchor.y, deltaY: -1 });
near(screenNorth().x, anchor.x); near(screenNorth().y, anchor.y);
click(anchor); near(clicked.z, 50);
handle.fitBounds({ x1: -20, z1: 20, x2: 20, z2: 80 });
near(screenNorth().x, 400); near(screenNorth().y, 300);
frame(100);
near(animated.x, drawn.north.x); near(animated.y, drawn.north.y);
for (const cleanup of cleanups.reverse()) cleanup?.();

// 幹線道路レイヤーは高速道路と道路(road_id)に属する区間だけを描き、強調の帯は道路色で重ねる。
const street = (id, x, roadId, type = 2) => ({ path_id: id, path_type: type, path_variant: 0, road_id: roadId,
  start_point: [x, 0, 0], end_point: [x, 0, 50], curved: 0 });
pathsResponse = { paths: [street(1, 0, -1), street(2, 10, 3), street(3, 20, -1, 1), street(4, 30, 0)] };
const renderMap = async (props, layerOverrides = {}, onReady) => {
  const effectStart = effects.length;
  const map = {};
  CityMapCanvas({ apiBaseUrl: "test", showCompass: false,
    layers: { ...Object.fromEntries(Object.keys(DEFAULT_CITY_MAP_LAYERS).map((key) => [key, false])), trunkRoads: true,
      ...layerOverrides },
    ...props }, map);
  const disposers = effects.slice(effectStart).map((fn) => fn());
  for (let i = 0; i < 10; i++) await new Promise((resolve) => setImmediate(resolve));
  await onReady?.(map);
  for (const dispose of disposers.reverse()) dispose?.();
};
assert.equal(nearRequests, 0);
await renderMap({}, { contours: true });
assert.equal(nearRequests, 1);
await renderMap({}, { elevation: true });
const terrainImage = images.at(-1).image;
await renderMap({}, { elevation: true }, async (map) => {
  requests.length = 0;
  map.reload();
  await new Promise((resolve) => setImmediate(resolve));
  assert.ok(requests.includes("/api/v1/terrain/coastline"));
  assert.ok(requests.includes("/api/v1/terrain/reclaimed-lands"));
});
assert.equal(nearRequests, 1);
assert.equal(images.at(-1).image, terrainImage);
sessionId = "city-b";
await renderMap({}, { elevation: true });
assert.equal(nearRequests, 2);
assert.notEqual(images.at(-1).image, terrainImage);

let latest;
parcelsResponse = { parcels: [{ parcel_id: 21, zone_id: 2, suburb_entrance_node_ids: [1] }] };
await renderMap({ onVectorsLoaded: (value) => { latest = value; } }, { parcels: true, buildings: true }, async (map) => {
  requests.length = 0;
  zonesResponse = { zones: [{ zone_id: 7 }], street_zones: { 1: [2, 7], 2: [7, 7] }, suburb_zones: { 21: 7 } };
  map.reloadVectors("districts");
  await new Promise((resolve) => setImmediate(resolve));
  assert.deepEqual(requests, ["/api/v1/zones/?include_memberships=true"]);
  assert.equal(latest.zones[0].zone_id, 7);
  assert.equal(latest.paths[0].right_zone_id, 7);
  assert.equal(latest.paths[0].zone_id, 0);
  assert.equal(latest.paths[1].zone_id, 7);
  assert.equal(latest.parcels[0].zone_id, 7);
});
parcelsResponse = { parcels: [] };
zonesResponse = { zones: [] };
console.log("PASS: lazy per-session terrain, fresh shoreline and district-only updates");
paints.length = 0;
await renderMap({});
const fills = paints.filter((p) => p.op === "fill").map((p) => p.style);
assert.ok(fills.includes("#aab7c1"), "a street that belongs to a road is a trunk road");
assert.ok(fills.includes("#778896"), "motorways are always trunk roads");
// 幹線だけのレイヤーでは幹線でない帯を描かないので、次の assert は余計な帯が無いことだけを見る
assert.ok(!fills.includes("#c6ced3"), "nothing but trunk roads is drawn on the trunk layer");
// 全道路レイヤーも ON にすると、road_id の無い街路(-1・0)は一般の街路の色で塗られる。幹線扱いの退行ならこの色が消える
paints.length = 0;
await renderMap({}, { allRoads: true });
const allFills = paints.filter((p) => p.op === "fill").map((p) => p.style);
assert.ok(allFills.includes("#c6ced3"), "streets without a road are ordinary streets");
assert.ok(allFills.includes("#aab7c1"), "a street that belongs to a road stays a trunk road with all roads on");
assert.ok(allFills.includes("#778896"), "motorways stay trunk roads with all roads on");
paints.length = 0;
await renderMap({ focusPathIds: [2], focusColor: "#E4572E", focusDimOthers: true });
assert.ok(paints.some((p) => p.op === "stroke" && p.style === "#E4572E" && p.alpha === 1), "the focused section is drawn in the road color");
assert.ok(paints.some((p) => p.op === "fill" && p.style === "#aab7c1" && p.alpha < 1), "other roads are dimmed while focusing");

// 遠景では低解像度だけを取得し、南から北の行順を画像にも適用する。
heatmapRequests.length = 0;
images.length = 0;
await renderMap({ heatmap: "noise", initialBounds: { x1: -10000, z1: -10000, x2: 10000, z2: 10000 } });
assert.ok(heatmapRequests.includes("/api/v1/city/heatmaps/noise/1"));
assert.ok(!heatmapRequests.includes("/api/v1/city/heatmaps/noise/0"), "far view does not fetch the detailed image");
const overlay = images.find((image) => image.width === 1000);
assert.ok(overlay && overlay.north.y < overlay.south.y, "overlay rows run from south to north");
assert.equal(overlay.image.ctx.imageData.data[3], 0);
assert.ok(overlay.image.ctx.imageData.data.at(-1) > 0);

buildingsResponse = { buildings: [{ agent_id: 10, variant: 20, polygon: [[-2, -2], [2, -2], [2, 2], [-2, 2]], center_point: [0, 0] }] };
heatmapRequests.length = 0;
paints.length = 0;
let stats;
await renderMap({ heatmap: "noise", heatmapMode: "sources", onHeatmapStats: (value) => { stats = value; } }, { allRoads: true, buildings: true });
assert.ok(heatmapRequests.includes("/api/v1/city/environment-sources/noise"));
assert.ok(!heatmapRequests.some((url) => url.includes("/heatmaps/")), "sources do not request a raster");
assert.ok(paints.some((paint) => paint.op === "fill" && paint.style?.startsWith("rgb(")), "sources color road and building surfaces");

// Color coding: colored features appear even in far views, and uncolored ones keep their normal color.
const farView = { initialBounds: { x1: -5000, z1: -5000, x2: 5000, z2: 5000 } };
const box = [[-2, -2], [2, -2], [2, 2], [-2, 2]];
const RESIDENCE = 2, OFFICE = 16, BAD = "rgb(255, 68, 68)", GOOD = "rgb(0, 255, 0)";
buildingsResponse = { buildings: [
  { agent_id: 10, variant: 20, polygon: box, center_point: [0, 0], space_types: RESIDENCE, zone_id: 1 },
  { agent_id: 11, variant: 20, polygon: box, center_point: [20, 0], space_types: OFFICE, zone_id: 0 },
] };
pathsResponse = { paths: [{ ...street(1, 0, -1), utilization: 1 }, { ...street(2, 10, -1), utilization: 0 }, { ...street(4, 30, 0, 4), utilization: 0 }] };
zonesResponse = { zones: [{ zone_id: 1, color: "#123456", polygon: [[-50, -50], [50, -50], [50, 50], [-50, 50]] }] };
parcelsResponse = { parcels: [{ polygon: box, center_point: [0, 0], allowed_bd_mask: 2 }, { polygon: box, center_point: [500, 0], allowed_bd_mask: 8 }] };
const everything = { allRoads: true, buildings: true, railways: true };
const paintStyles = async (props, op = "fill") => {
  paints.length = 0;
  await renderMap({ ...farView, ...props }, everything);
  return new Set(paints.filter((paint) => paint.op === op).map((paint) => paint.style));
};
const homes = { mode: "floor", space: RESIDENCE, color: "#4caf50" };
let styles = await paintStyles({});
assert.ok(!styles.has("#e4e7ed") && !styles.has("#c6ced3"), "far views omit buildings and minor roads without color coding");
styles = await paintStyles({ buildingColoring: homes, roadColoring: "traffic" });
for (const color of ["#4caf50", "#e4e7ed", BAD, GOOD]) assert.ok(styles.has(color), `${color} is drawn in the far view`);
assert.ok((await paintStyles({ roadColoring: "rail" }, "stroke")).has(GOOD), "rail traffic colors tracks");
styles = await paintStyles({ roadColoring: "accidentRisk" });
assert.ok(styles.has(BAD) && styles.has("#c6ced3"), "roads without a risk keep their normal color");
styles = await paintStyles({ buildingColoring: { mode: "zone" } });
assert.ok(styles.has("#123456") && styles.has("#e4e7ed"), "district colors are applied after districts load");
styles = await paintStyles({ buildingColoring: homes, heatmap: "noise", heatmapMode: "sources" });
assert.ok(!styles.has("#4caf50"), "heatmap sources take precedence over color coding");
styles = await paintStyles({ parcelColoring: { mode: "buildable", buildingType: 8, color: "#fbc02d" }, buildingColoring: homes });
assert.ok(styles.has("#fbc02d") && styles.has("#4caf50"), "color-coded buildings are drawn over parcel colors");
assert.ok(!styles.has("#e4e7ed"), "buildings in the normal color do not mask parcel colors");
assert.ok((await paintStyles({ parcelColoring: { mode: "zone" } })).has("#123456"), "parcels take the color of their district");
styles = await paintStyles({ aerialPlaceholder: "photo", buildingColoring: homes, roadColoring: "accidentRisk" });
assert.ok(styles.has("#4caf50") && styles.has(BAD), "color-coded features are drawn over the aerial photo");
assert.ok(!styles.has("#e4e7ed") && !styles.has("#c6ced3"), "features without a color are left to the aerial photo");

// 地下資源は産出物の色の塗り・模様・枠線で描き、地名レイヤーが OFF でも名前を書く。模様の画像は産出物ごとに1枚を使い回す。
paints.length = 0;
texts.length = 0;
await renderMap({ resourceAreas: [
  { productId: 2, name: "Ore", polygon: [[-40, -40], [0, -40], [0, 0]], center_point: [-10, -30] },
  { productId: 5, name: "Water", polygon: [[0, 40], [40, 40], [40, 80]], center_point: [30, 50] },
  { productId: 5, name: undefined, polygon: [[0, -90], [40, -90], [40, -60]], center_point: null },
] });
for (const color of ["#e6991a", "#0099e6"]) {
  for (const op of ["fill", "stroke"]) assert.ok(paints.some((paint) => paint.op === op && paint.style === color), `${op} ${color}`);
}
assert.equal(new Set(patterns).size, 2, "one pattern image per product");
// 鋭角も直角と同じ半径で丸め、丸めの始点が辺の中央を越えるときだけ小さくする。
arcs.length = 0;
const { drawResourceAreas } = imports["./resourceOverlay"];
const spike = [[0, 0], [1000, 0], [1000, 1000]];
drawResourceAreas(context(), [{ productId: 5, name: "", polygon: spike, center_point: null }], 1);
assert.equal(arcs.length, 3, "every corner has an arc");
assert.ok(arcs.every((arc) => arc[4] === arcs[0][4] && arc[4] > 0), "acute and right corners share one radius");
arcs.length = 0;
drawResourceAreas(context(), [{ productId: 5, name: "", polygon: [[0, 0], [10, 0], [10, 10], [0, 10]], center_point: null }], 1);
for (const arc of arcs) near(arc[4], 5);
assert.deepEqual([...new Set(texts.map((entry) => entry.text))].sort(), ["Ore", "Water"]);

// 航空写真が未作成のときは白背景へ薄い灰色の案内文をタイル状に繰り返し描き、道路・建物は描かない。
texts.length = 0;
paints.length = 0;
const notice = "航空写真が作成されていません。市長室で作成できます。";
await renderMap({ aerialPlaceholder: notice }, { allRoads: true, buildings: true });
assert.ok(paints.some((p) => p.op === "fillRect" && p.style === "#ffffff"), "missing aerial fills a white background");
assert.ok(!paints.some((p) => p.op === "fill" && p.style === "#aab7c1"), "missing aerial hides roads");
const tiledNotices = texts.filter((entry) => entry.text === notice);
assert.ok(tiledNotices.length >= 6, `expected tiled watermark notices, got ${tiledNotices.length}`);
assert.ok(tiledNotices.every((entry) => entry.upright), "watermark tiles are drawn upright");
assert.equal(stats.mode, "sources");
assert.equal(stats.max, 100);

for (const kind of ["crime", "sunshine"]) {
  heatmapRequests.length = 0;
  await renderMap({ heatmap: kind, heatmapMode: "sources", onHeatmapStats: (value) => { stats = value; } });
  assert.ok(heatmapRequests.includes(`/api/v1/city/heatmaps/${kind}`));
  assert.ok(!heatmapRequests.some((url) => url.includes("environment-sources")));
  assert.equal(stats.mode, "overlay");
}
const { PATH_ELECTRICITY, PATH_WATER, PATH_PIPELINE } = imports["../../constants"];
pathsResponse = { paths: [street(5, 0, -1, PATH_WATER), street(6, 10, -1, PATH_ELECTRICITY), street(7, 20, -1, PATH_PIPELINE)] };
paints.length = 0;
await renderMap({});
const utilityStroke = (color) => paints.find((p) => p.op === "stroke" && p.style === color);
assert.ok(!utilityStroke("#1072ce") && !utilityStroke("#d95b00") && !utilityStroke("#8547a8"));
await renderMap({}, { trunkRoads: false, infrastructure: true });
assert.equal(utilityStroke("#1072ce")?.dash.length, 0);
assert.equal(utilityStroke("#d95b00")?.dash.length, 2);
assert.equal(utilityStroke("#8547a8")?.dash.length, 0);
console.log("PASS: utility networks without road layers or flow data");
console.log("PASS: overlay orientation and alpha, far LOD fetching, source surface colors, sunshine/crime fallback");
console.log("PASS: underground resource fill, pattern, boundary, and names without the labels layer");
console.log("PASS: building, road, and parcel color coding: far views, precedence, missing values, aerial photo");
console.log("PASS: north-up, upright labels, click coordinates, path editor coordinates, pan, cursor zoom, fitBounds, animated overlay (DPR=2), trunk roads = motorways + road members, road focus band");
