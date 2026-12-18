import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";
import ts from "typescript";

// 拡張提案ウィンドウが都市全体ではなく拡張範囲の initialBounds を渡し、
// 地形ロード完了後や 0×0 からのレイアウト確定後も拡張範囲へ拡大したまま保つことを検査する。

function findElement(node, predicate) {
  if (!node || typeof node !== "object") return null;
  if (predicate(node)) return node;
  const children = node.props?.children;
  if (Array.isArray(children)) {
    for (const child of children) {
      const hit = findElement(child, predicate);
      if (hit) return hit;
    }
  } else if (children) {
    return findElement(children, predicate);
  }
  return null;
}

function loadModule(path, sandbox) {
  const { outputText } = ts.transpileModule(readFileSync(new URL(path, import.meta.url), "utf8"), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, jsx: ts.JsxEmit.ReactJSX },
  });
  const exports = {};
  vm.runInNewContext(outputText, { exports, console, ...sandbox });
  return exports;
}

// 1. CityExpansionProposalWindow は proposal.bounds から余白付き initialBounds と proposal_id の key を渡す。
{
  const CityMapCanvas = () => null;
  const jsx = (type, props, key) => ({ type, props, key });
  const imports = {
    react: {
      useCallback: (fn) => fn,
      useEffect() {},
      useMemo: (fn) => fn(),
      useState: (value) => [value, () => {}],
    },
    "react/jsx-runtime": { jsx, jsxs: jsx },
    "react-i18next": { useTranslation: () => ({ t: (key) => key, i18n: { language: "ja" } }) },
    "../../contexts/MasterDataContext": { useMasterData: () => null },
    "../../utils/api": { buildApiUrl: (base, path) => base + path, fetchApi: async () => ({}) },
    "../../utils/errors": { describeError: (err) => String(err) },
    "../../utils/ipc": { sendSessionReload: async () => {} },
    "../../utils/locale": { resolveIntlLocale: () => "ja-JP" },
    "../../utils/money": { formatExactAmount: (value) => String(value) },
    "../map/CityMapCanvas": { CityMapCanvas },
    "./developmentMapOverlay": {
      drawDevelopmentOverlay() {},
      paddedBounds(bounds) {
        const [x1, z1, x2, z2] = bounds;
        const pad = Math.max(80, Math.max(x2 - x1, z2 - z1) * 0.2);
        return { x1: x1 - pad, z1: z1 - pad, x2: x2 + pad, z2: z2 + pad };
      },
    },
    "./CityExpansionProposalWindow.css": {},
  };
  const { CityExpansionProposalWindow } = loadModule("../src/components/development/CityExpansionProposalWindow.tsx", {
    require: (name) => {
      assert.ok(name in imports, `unexpected import: ${name}`);
      return imports[name];
    },
  });

  const proposal = {
    proposal_id: "prop-1",
    roads: [{ path_variant: 1, points: [[1000, 500], [1200, 650]] }],
    parcels: [],
    blocks_added: 4,
    estimated_cost: 50000,
    bounds: [1000, 500, 1200, 650],
    vacant_parcels: 2,
    total_parcels: 100,
    vacant_area_m2: 800,
    cooldown_epochs: 5,
  };
  const tree = CityExpansionProposalWindow({ apiBaseUrl: "http://test", proposal, onClose: () => {} });
  const mapEl = findElement(tree, (node) => node.type === CityMapCanvas);
  assert.ok(mapEl, "CityMapCanvas が描画される");
  assert.equal(mapEl.key, "prop-1", "proposal_id が変わったら地図を作り直す");
  assert.deepEqual(
    JSON.parse(JSON.stringify(mapEl.props.initialBounds)),
    { x1: 920, z1: 420, x2: 1280, z2: 730 },
    "拡張範囲に周囲の文脈分の余白だけを足した initialBounds を渡す",
  );

  // 広い提案では長辺の 20% を余白にする。
  const wideTree = CityExpansionProposalWindow({
    apiBaseUrl: "http://test",
    proposal: { ...proposal, proposal_id: "prop-2", bounds: [-300, -100, 300, 100] },
    onClose: () => {},
  });
  const wideMap = findElement(wideTree, (node) => node.type === CityMapCanvas);
  assert.equal(wideMap.key, "prop-2");
  assert.deepEqual(
    JSON.parse(JSON.stringify(wideMap.props.initialBounds)),
    { x1: -420, z1: -220, x2: 420, z2: 220 },
  );
}

// 2. CityMapCanvas は大都市(4000×4000m)でも地形ロード完了後に initialBounds を保ち、
// ロード完了時点で 0×0 でも ResizeObserver の確定後に initialBounds へ合わせる。
{
  function eventTarget() {
    const events = new Map();
    return {
      addEventListener: (name, fn) => events.set(name, fn),
      removeEventListener: (name) => events.delete(name),
    };
  }
  function createCtx() {
    let matrix = [1, 0, 0, 1, 0, 0];
    const stack = [];
    return new Proxy({
      setTransform: (...m) => { matrix = m; },
      save: () => stack.push([...matrix]),
      restore: () => { matrix = stack.pop(); },
      translate: (x, y) => { matrix[4] += matrix[0] * x; matrix[5] += matrix[3] * y; },
      scale: (x, y) => { matrix[0] *= x; matrix[3] *= y; },
      point: (x, z) => ({ x: matrix[0] * x + matrix[4], y: matrix[3] * z + matrix[5] }),
      createImageData: (w, h) => ({ data: new Uint8ClampedArray(w * h * 4) }),
      putImageData() {},
    }, { get: (obj, key) => obj[key] ?? (() => {}) });
  }
  function createCanvas() {
    const ctx = createCtx();
    return { ...eventTarget(), style: {}, ctx, getContext: () => ctx,
      getBoundingClientRect: () => ({ left: 0, top: 0, right: 800, bottom: 500 }) };
  }

  for (const deferResize of [false, true]) {
    const effects = [];
    const wrapNode = { clientWidth: deferResize ? 0 : 800, clientHeight: deferResize ? 0 : 500 };
    let resizeCb = null;
    const vectorUrls = [];
    let drawnView = null;
    const jsx = (type, props) => {
      if (props?.ref) {
        props.ref.current = type === "canvas" ? createCanvas() : wrapNode;
      }
      return { type, props };
    };
    const windowMock = { ...eventTarget(), devicePixelRatio: 1, setTimeout, clearTimeout,
      requestAnimationFrame: () => 1, cancelAnimationFrame() {} };
    const imports = {
      react: {
        forwardRef: (fn) => fn,
        useRef: (current) => ({ current }),
        useEffect: (fn) => effects.push(fn),
        useImperativeHandle() {},
      },
      "react/jsx-runtime": { jsx, jsxs: jsx },
      "react-i18next": { useTranslation: () => ({ t: (key) => key }) },
      "../../contexts/MasterDataContext": { useMasterData: () => null },
      "../../utils/api": {
        buildApiUrl: (_, path) => path,
        fetchApi: async (url) => {
          if (url.endsWith("/terrain/settings")) return { map_width: 4000, map_height: 4000, near_map_spacing: 2000, cell_size: 500 };
          if (url.startsWith("/api/v1/paths") || url.startsWith("/api/v1/parcels") || url.startsWith("/api/v1/buildings")) {
            vectorUrls.push(url);
            return { paths: [], parcels: [], buildings: [] };
          }
          if (url.startsWith("/api/v1/zones")) return { zones: [] };
          if (url.startsWith("/api/v1/interchanges")) return { interchanges: [] };
          return { type: "Polygon", coordinates: [] };
        },
      },
      "../terrain/terrainData": { decodeFloat16Array: () => new Float32Array(9) },
      "../../constants": {
        PATH_MOTORWAY: 1, PATH_STREET: 2, PATH_WALKWAY: 3, PATH_TRACK: 4,
        MODEL_PARK: "park", MODEL_MODULAR_GROUND: "ground", ROAD_COLOR_PALETTE: ["#7F77DD"],
        VALUE_NONE: -1, PATH_TYPES_NAMED_ROAD: [2, 1],
      },
      "../../utils/ipc": { sendRefreshRoads: async () => {} },
      "@tauri-apps/api/event": { listen: async () => () => {}, emit: async () => {} },
      "@tauri-apps/api/window": { getCurrentWindow: () => ({ isVisible: async () => true, onFocusChanged: async () => () => {} }) },
    };
    const sandbox = {
      require: (name) => { assert.ok(name in imports, `unexpected import: ${name}`); return imports[name]; },
      window: windowMock,
      document: { createElement: createCanvas },
      AbortController,
      ResizeObserver: class {
        constructor(cb) { resizeCb = cb; }
        observe() {}
        disconnect() {}
      },
      Path2D: class { rect() {} moveTo() {} lineTo() {} closePath() {} addPath() {} bezierCurveTo() {} },
      fetch: async () => ({ ok: true, arrayBuffer: async () => new ArrayBuffer(18) }),
    };
    imports["./roadSurface"] = loadModule("../src/components/map/roadSurface.ts", sandbox);
    imports["./mapHeatmap"] = loadModule("../src/components/map/mapHeatmap.ts", sandbox);
    imports["../terrain/terrainRelief"] = loadModule("../src/components/terrain/terrainRelief.ts", sandbox);
    imports["./mapSymbols"] = loadModule("../src/components/map/mapSymbols.ts", sandbox);
    imports["./mapLabels"] = loadModule("../src/components/map/mapLabels.ts", sandbox);
    imports["../road/roadApi"] = { ...loadModule("../src/components/road/roadApi.ts", sandbox), fetchRoadList: async () => ({ version: 0, roads: [] }) };
    imports["./transitLineDraw"] = { drawTransitLines() {} };
    imports["./infraOverlay"] = { buildCoverageRender() {}, buildNetworkRender() {}, drawCoverageFill() {}, drawCoverageOutlines() {}, drawNetwork() {} };
    imports["../intersection/interchangeName"] = loadModule("../src/components/intersection/interchangeName.ts", sandbox);
    imports["../constants"] = { MASHUP_CELL_SIZE: 8 };
    imports["../../utils/subBuilding"] = loadModule("../src/utils/subBuilding.ts", sandbox);
    const { CityMapCanvas } = loadModule("../src/components/map/CityMapCanvas.tsx", sandbox);

    const bounds = { x1: 920, z1: 420, x2: 1280, z2: 730 };
    CityMapCanvas({
      apiBaseUrl: "http://test",
      initialBounds: bounds,
      layers: { elevation: true, parcels: true, buildings: true, allRoads: true },
      showCompass: false,
      overlayDraw: (_ctx, view) => { drawnView = view; },
    }, {});
    const cleanups = effects.map((fn) => fn());
    for (let i = 0; i < 6; i++) await new Promise((resolve) => setImmediate(resolve));

    if (deferResize) {
      assert.equal(drawnView, null, "0×0 の間は不正な初期ズームで確定しない");
      assert.equal(vectorUrls.length, 0, "0×0 の間はベクター取得を走らせない");
      wrapNode.clientWidth = 800;
      wrapNode.clientHeight = 500;
      resizeCb();
      for (let i = 0; i < 6; i++) await new Promise((resolve) => setImmediate(resolve));
    }

    assert.ok(drawnView, `deferResize=${deferResize}: overlayDraw が呼ばれる`);
    // 800×500(余白20px×2)に 360×310m を収めるズームは約 1.48 px/m。都市全体(4000m→0.115 px/m)にはならない。
    const expectedZoom = Math.min((800 - 40) / 360, (500 - 40) / 310);
    assert.ok(Math.abs(drawnView.zoom - expectedZoom) < 1e-6, `zoom=${drawnView.zoom} expected=${expectedZoom}`);
    // 拡張範囲の中心 (1100, 575) がキャンバス中心 (400, 250) に来る。
    const centerScreenX = (1100 - drawnView.offsetX) * drawnView.zoom;
    const centerScreenY = (drawnView.offsetY - 575) * drawnView.zoom;
    assert.ok(Math.abs(centerScreenX - 400) < 1e-6, `centerScreenX=${centerScreenX}`);
    assert.ok(Math.abs(centerScreenY - 250) < 1e-6, `centerScreenY=${centerScreenY}`);
    assert.ok(vectorUrls.length > 0, "確定した拡張範囲のベクターを取得する");
    for (const cleanup of cleanups.reverse()) cleanup?.();
  }
}

console.log("PASS: expansion proposal zooms to proposed bounds on load and after deferred layout");
