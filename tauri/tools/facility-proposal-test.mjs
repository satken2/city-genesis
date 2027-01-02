import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";
import ts from "typescript";

// 提案の扱いの設定(AutomationTab)と、カテゴリー別提案ウィンドウ
// (CityFacilityProposalWindow・ProposalFooter・followEpoch)の契約を検査する。

function loadModule(path, sandbox) {
  const { outputText } = ts.transpileModule(readFileSync(new URL(path, import.meta.url), "utf8"), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, jsx: ts.JsxEmit.ReactJSX },
  });
  const exports = {};
  vm.runInNewContext(outputText, { exports, console, ...sandbox });
  return exports;
}

// 関数コンポーネントは描画して中身をたどる(フックは呼び出し側でモックする)。
function collectNodes(node, predicate, out = []) {
  if (!node || typeof node !== "object") return out;
  if (Array.isArray(node)) {
    for (const child of node) collectNodes(child, predicate, out);
    return out;
  }
  if (typeof node.type === "function") return collectNodes(node.type(node.props), predicate, out);
  if (predicate(node)) out.push(node);
  if (node.props?.children !== undefined) collectNodes(node.props.children, predicate, out);
  return out;
}

const jsx = (type, props, key) => ({ type, props, key });
const Fragment = Symbol("Fragment");
const constants = { PROPOSAL_MODE_ASK: 0, PROPOSAL_MODE_AUTO: 1, PROPOSAL_MODE_NEVER: 2 };

// 1. facilityProposalCategoryLabel は財IDをマスター製品名、education を翻訳キーへ解決する。
const categoryMod = loadModule("../src/utils/facilityProposalCategory.ts", { require: () => ({}) });
{
  const master = { products: { 303: { display_name: "電力" }, 401: { display_name: "高圧電力" } } };
  const t = (key) => (key === "regulation.autoApproveFacilityEducation" ? "初等教育" : key);
  assert.equal(categoryMod.facilityProposalCategoryLabel("303", master, t), "電力");
  assert.equal(categoryMod.facilityProposalCategoryLabel("401", master, t), "高圧電力");
  assert.equal(categoryMod.facilityProposalCategoryLabel("education", master, t), "初等教育");
  assert.equal(categoryMod.facilityProposalCategoryLabel("999", master, t), "#999");
}

// 2. AutomationTab は道路の拡張とカテゴリーごとに扱いの選択を描画し、変更項目だけ modified クラスを付ける。
{
  const master = { products: { 125: { display_name: "消防" }, 303: { display_name: "電力" } } };
  const RegulationForm = loadModule("../src/components/regulation/RegulationForm.tsx", {
    require: (name) => {
      if (name === "react/jsx-runtime") return { jsx, jsxs: jsx, Fragment };
      throw new Error(`unexpected import: ${name}`);
    },
  });
  const { AutomationTab } = loadModule("../src/components/regulation/tabs/AutomationTab.tsx", {
    require: (name) => {
      if (name === "react/jsx-runtime") return { jsx, jsxs: jsx, Fragment };
      if (name === "react-i18next") return { useTranslation: () => ({ t: (k) => k }) };
      if (name === "../../../constants") return constants;
      if (name === "../../../contexts/MasterDataContext") return { useMasterData: () => master };
      if (name === "../../../utils/facilityProposalCategory") return categoryMod;
      if (name === "../RegulationForm") return RegulationForm;
      throw new Error(`unexpected import: ${name}`);
    },
  });

  const expansionCalls = [];
  const facilityCalls = [];
  const tree = AutomationTab({
    cityProposalModes: {
      expansion_proposal_mode: 0,
      facility_proposal_modes: { 125: 0, 303: 1, education: 0 },
    },
    pendingProposalModes: {
      facility_proposal_modes: { 125: 2, 303: 1, education: 0 },
    },
    onExpansionChange: (v) => expansionCalls.push(v),
    onFacilityCategoryChange: (cat, v) => facilityCalls.push([cat, v]),
  });

  const selects = collectNodes(tree, (n) => n.type === "select");
  assert.equal(selects.length, 4, "道路拡張1件 + 公共施設3カテゴリー");
  assert.deepEqual(selects.map((n) => n.props.value), [0, 2, 1, 0]);

  const modifiedNames = collectNodes(tree, (n) => n.type === "span" && /--modified/.test(n.props?.className ?? ""));
  assert.deepEqual(modifiedNames.map((n) => n.props.children), ["消防"]);

  selects[0].props.onChange({ target: { value: "1" } });
  selects[2].props.onChange({ target: { value: "0" } });
  selects[3].props.onChange({ target: { value: "2" } });
  assert.deepEqual(expansionCalls, [1]);
  assert.deepEqual(facilityCalls, [["303", 0], ["education", 2]]);
}

// 3. CityFacilityProposalWindow はカテゴリー見出しを出し、選んだ操作を OK で該当カテゴリーに限定して送る。
{
  const requests = [], decided = [], editing = [];
  let closed = 0;
  const master = {
    products: { 401: { display_name: "高圧電力" } },
    agents: { 1054: { display_name: "太陽光発電所" } },
  };
  const states = [];
  let stateIndex = 0;
  const react = {
    useCallback: (fn) => fn,
    useEffect() {},
    useMemo: (fn) => fn(),
    useState: (value) => {
      const idx = stateIndex++;
      if (!(idx in states)) states[idx] = value;
      return [states[idx], (next) => { states[idx] = typeof next === "function" ? next(states[idx]) : next; }];
    },
  };
  const i18n = { useTranslation: () => ({ t: (k) => k, i18n: { language: "ja" } }) };
  const footerMod = loadModule("../src/components/development/ProposalFooter.tsx", {
    require: (name) => {
      if (name === "react") return react;
      if (name === "react/jsx-runtime") return { jsx, jsxs: jsx, Fragment };
      if (name === "react-i18next") return i18n;
      if (name === "@tauri-apps/api/event") return { emit: async (event, id) => { decided.push([event, id]); } };
      if (name === "../../hooks/useWindowEditing") return { useReportEditing: (value) => editing.push(value) };
      if (name === "../../utils/epochProposals") return { EPOCH_PROPOSAL_DECIDED_EVENT: "epoch:proposal_decided" };
      if (name === "../../constants") return constants;
      if (name === "../../utils/api") {
        return {
          buildApiUrl: (base, path) => base + path,
          fetchApi: async (url, init) => {
            requests.push({ url, method: init?.method, body: init?.body ? JSON.parse(init.body) : null });
            return {};
          },
        };
      }
      if (name === "../../utils/errors") return { describeError: (err) => String(err) };
      if (name === "../../utils/ipc") return { sendSessionReload: async () => {} };
      throw new Error(`unexpected import: ${name}`);
    },
  });
  const { CityFacilityProposalWindow } = loadModule("../src/components/development/CityFacilityProposalWindow.tsx", {
    require: (name) => {
      if (name === "react") return react;
      if (name === "react/jsx-runtime") return { jsx, jsxs: jsx, Fragment };
      if (name === "react-i18next") return i18n;
      if (name === "../../contexts/MasterDataContext") return { useMasterData: () => master };
      if (name === "../../utils/facilityProposalCategory") return categoryMod;
      if (name === "../../utils/locale") return { resolveIntlLocale: () => "ja-JP" };
      if (name === "../../utils/money") return { formatExactAmount: (v) => String(v) };
      if (name === "../map/CityMapCanvas") return { CityMapCanvas: () => null };
      if (name === "./ProposalFooter") return footerMod;
      if (name === "./CityExpansionProposalWindow.css") return {};
      throw new Error(`unexpected import: ${name}`);
    },
  });

  const proposal = {
    proposal_id: "prop-power",
    category: "401",
    items: [
      {
        variant: 1054,
        product_id: 401,
        reason: "short",
        count: 0,
        ratio: 0.6,
        capacity: 120,
        polygon: [[0, 0], [20, 0], [20, 20], [0, 20]],
        center: [10, 10],
        effective_radius: null,
        acquisitions: 0,
        lines: [],
        estimated_cost: 50000,
      },
    ],
    shortfall: 40,
    estimated_cost: 50000,
    bounds: [0, 0, 20, 20],
    cooldown_epochs: 5,
  };

  const render = () => {
    stateIndex = 0;
    return CityFacilityProposalWindow({
      apiBaseUrl: "http://core",
      proposal,
      onClose: () => { closed += 1; },
    });
  };
  const controls = () => {
    const tree = render();
    return {
      tree,
      check: collectNodes(tree, (n) => n.type === "input" && n.props?.type === "checkbox")[0],
      select: collectNodes(tree, (n) => n.type === "select")[0],
      ok: collectNodes(tree, (n) => n.type === "button" && n.props.children === "common.ok")[0],
    };
  };
  const flush = async () => {
    for (let i = 0; i < 6; i++) await new Promise((resolve) => setImmediate(resolve));
  };
  const sent = () => JSON.parse(JSON.stringify(requests.splice(0)));
  const dismissRequest = (suppress) => ({
    url: "http://core/api/v1/city-development/facility-proposal/dismiss",
    method: "POST",
    body: { proposal_id: "prop-power", category: "401", suppress },
  });
  const applyRequest = {
    url: "http://core/api/v1/city-development/facility-proposal/apply",
    method: "POST",
    body: { proposal_id: "prop-power" },
  };
  const modeRequest = (mode) => ({
    url: "http://core/api/v1/city/regulations",
    method: "PATCH",
    body: { facility_proposal_modes: { 401: mode } },
  });

  const { tree, check, select, ok } = controls();
  const headings = collectNodes(tree, (n) => n.type === "h2" && n.props?.className === "expansion-proposal__category");
  assert.deepEqual(headings.map((n) => n.props.children), ["高圧電力"]);

  // 不足量は合計の欄、能力は施設ごとの行に出す。
  const texts = collectNodes(tree, (n) => n.type === "span" && typeof n.props?.children === "string").map((n) => n.props.children);
  assert.ok(texts.includes("cityDevelopment.facilityProposal.capacity"));
  assert.ok(texts.includes("cityDevelopment.facilityProposal.shortfall"));

  // 操作は「承認」「このカテゴリーを今後は自動承認」「このカテゴリーを今後提案しない」の3つで、既定は承認。
  const options = collectNodes(select, (n) => n.type === "option");
  assert.deepEqual(options.map((n) => n.props.value), ["approve", "auto", "never"]);
  assert.equal(select.props.value, "approve");
  assert.equal(select.props.disabled, false);
  assert.equal(check.props.disabled, false);
  assert.equal(ok.props.disabled, false);
  assert.ok(editing.length > 0 && editing.every(Boolean), "開いている間は次のターンを待たせる");
  assert.deepEqual(decided, []);

  ok.props.onClick();
  await flush();
  assert.deepEqual(sent(), [applyRequest]);
  assert.equal(closed, 1);

  select.props.onChange({ currentTarget: { value: "auto" } });
  controls().ok.props.onClick();
  await flush();
  assert.deepEqual(sent(), [modeRequest(1), applyRequest]);
  assert.equal(closed, 2);

  controls().select.props.onChange({ currentTarget: { value: "never" } });
  controls().ok.props.onClick();
  await flush();
  assert.deepEqual(sent(), [modeRequest(2), dismissRequest(false)]);
  assert.equal(closed, 3);

  // 「しばらく提案しない」をチェックすると操作は選べず、OK は抑止付きの見送りだけを送る。
  controls().check.props.onChange({ currentTarget: { checked: true } });
  const suppressed = controls();
  assert.equal(requests.length, 0);
  assert.equal(suppressed.select.props.disabled, true);
  assert.equal(suppressed.ok.props.disabled, false);
  suppressed.ok.props.onClick();
  await flush();
  assert.deepEqual(sent(), [dismissRequest(true)]);
  assert.equal(closed, 4);
  // 承認・見送りのどれでも、判断が済んだ提案のカードを片付けさせる。
  assert.deepEqual(decided, Array(4).fill(["epoch:proposal_decided", "prop-power"]));
}

// 4. followEpoch はウィンドウを開かず、拡張と公共施設の提案を1つのイベントでカードへ渡す。次のターンが始まっていれば渡さない。
//    自動承認の工事は結果カードと3Dへ伝える。提案の後に自動保存し、設定で止めた・別の都市を開いた・次のターンが始まったときは
//    しない。提案に失敗しても自動保存へ進む。
for (const scenario of ["success", "failed", "replaced", "next-epoch", "autosave-off"]) {
  const emitted = [], requests = [];
  let turnsPassed = 0, saves = 0, current = true;
  const { followEpoch } = loadModule("../src/utils/epochProposals.ts", {
    console: { error() {} },
    require: (name) => {
      if (name === "@tauri-apps/api/event") return { emit: async (event, payload) => { emitted.push([event, payload]); } };
      if (name === "../tutorial/bus") return { observe: async () => {} };
      if (name === "./api") {
        return {
          buildApiUrl: (base, path) => base + path,
          fetchApi: async (url, init) => {
            requests.push([init.method, url]);
            if (scenario === "failed") throw new Error("core failed");
            if (scenario === "replaced") current = false;
            return {
              expansion_proposal: { proposal_id: "e1", roads: [] },
              facility_proposals: [{ proposal_id: "p1", category: "303" }, { proposal_id: "p2", category: "education" }],
              auto_constructions: [{ kind: "road", variant: null, count: 2 }],
            };
          },
        };
      }
      if (name === "./ipc") return { sendTurnPassed: async () => { turnsPassed++; } };
      if (name === "./saves") return { requestSave: async ({ kind }) => { assert.equal(kind, "autosave"); saves++; } };
      if (name === "./settings") return { loadAppSettings: async () => ({ autosave: scenario !== "autosave-off" }) };
      throw new Error(`unexpected import: ${name}`);
    },
  });
  await followEpoch("http://core", () => current, () => scenario !== "next-epoch");
  assert.deepEqual(requests, [["POST", "http://core/api/v1/epochs/proposals"]]);
  const shown = scenario !== "failed" && scenario !== "replaced";
  const proposed = emitted.find(([event]) => event === "epoch:proposals")?.[1];
  assert.deepEqual(
    JSON.parse(JSON.stringify(proposed?.map(({ kind, proposal }) => [kind, proposal.proposal_id]) ?? [])),
    shown && scenario !== "next-epoch" ? [["expansion", "e1"], ["facility", "p1"], ["facility", "p2"]] : [],
    scenario,
  );
  assert.equal(emitted.some(([event]) => event === "epoch:auto_constructions"), shown);
  assert.equal(turnsPassed, shown ? 1 : 0);
  assert.equal(saves, ["success", "failed"].includes(scenario) ? 1 : 0, scenario);
}

console.log("PASS: proposal modes, proposal windows, and proposal delivery");
