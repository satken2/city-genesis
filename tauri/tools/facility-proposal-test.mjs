import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";
import ts from "typescript";

// 公共施設のカテゴリー別自動承認(AutomationTab)と、カテゴリー別提案ウィンドウ
// (CityFacilityProposalWindow・executeEpochs)の契約を検査する。

function loadModule(path, sandbox) {
  const { outputText } = ts.transpileModule(readFileSync(new URL(path, import.meta.url), "utf8"), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, jsx: ts.JsxEmit.ReactJSX },
  });
  const exports = {};
  vm.runInNewContext(outputText, { exports, console, ...sandbox });
  return exports;
}

function collectNodes(node, predicate, out = []) {
  if (!node || typeof node !== "object") return out;
  if (Array.isArray(node)) {
    for (const child of node) collectNodes(child, predicate, out);
    return out;
  }
  if (predicate(node)) out.push(node);
  if (node.props?.children !== undefined) collectNodes(node.props.children, predicate, out);
  return out;
}

const jsx = (type, props, key) => ({ type, props, key });
const Fragment = Symbol("Fragment");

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

// 2. AutomationTab はカテゴリーごとにチェックボックスを描画し、変更項目だけ modified クラスを付ける。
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
      if (name === "../../../contexts/MasterDataContext") return { useMasterData: () => master };
      if (name === "../../../utils/facilityProposalCategory") return categoryMod;
      if (name === "../RegulationForm") return RegulationForm;
      throw new Error(`unexpected import: ${name}`);
    },
  });

  const expansionCalls = [];
  const facilityCalls = [];
  const tree = AutomationTab({
    cityAutoApproval: {
      auto_approve_expansion: false,
      auto_approve_facilities: { 125: false, 303: true, education: false },
    },
    pendingAutoApproval: {
      auto_approve_facilities: { 125: true, 303: true, education: false },
    },
    onExpansionChange: (v) => expansionCalls.push(v),
    onFacilityCategoryChange: (cat, v) => facilityCalls.push([cat, v]),
  });

  const inputs = collectNodes(tree, (n) => n.type === "input" && n.props?.type === "checkbox");
  assert.equal(inputs.length, 4, "道路拡張1件 + 公共施設3カテゴリー");
  assert.deepEqual(inputs.map((n) => n.props.checked), [false, true, true, false]);

  const modifiedSpans = collectNodes(tree, (n) => n.type === "span" && n.props?.className === "regulation-immigration-checkbox--modified");
  assert.deepEqual(modifiedSpans.map((n) => n.props.children), ["消防"]);

  inputs[0].props.onChange({ target: { checked: true } });
  inputs[2].props.onChange({ target: { checked: false } });
  inputs[3].props.onChange({ target: { checked: true } });
  assert.deepEqual(expansionCalls, [true]);
  assert.deepEqual(facilityCalls, [["303", false], ["education", true]]);
}

// 3. CityFacilityProposalWindow はカテゴリー見出しを出し、自動承認・見送りを該当カテゴリーに限定して送る。
{
  const requests = [];
  let closed = 0;
  const master = {
    products: { 401: { display_name: "高圧電力" } },
    agents: { 1054: { display_name: "太陽光発電所" } },
  };
  const states = [];
  let stateIndex = 0;
  const { CityFacilityProposalWindow } = loadModule("../src/components/development/CityFacilityProposalWindow.tsx", {
    require: (name) => {
      if (name === "react") {
        return {
          useCallback: (fn) => fn,
          useEffect() {},
          useMemo: (fn) => fn(),
          useState: (value) => {
            const idx = stateIndex++;
            if (!(idx in states)) states[idx] = value;
            return [states[idx], (next) => { states[idx] = typeof next === "function" ? next(states[idx]) : next; }];
          },
        };
      }
      if (name === "react/jsx-runtime") return { jsx, jsxs: jsx, Fragment };
      if (name === "react-i18next") return { useTranslation: () => ({ t: (k) => k, i18n: { language: "ja" } }) };
      if (name === "../../contexts/MasterDataContext") return { useMasterData: () => master };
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
      if (name === "../../utils/facilityProposalCategory") return categoryMod;
      if (name === "../../utils/ipc") return { sendSessionReload: async () => {} };
      if (name === "../../utils/locale") return { resolveIntlLocale: () => "ja-JP" };
      if (name === "../../utils/money") return { formatExactAmount: (v) => String(v) };
      if (name === "../map/CityMapCanvas") return { CityMapCanvas: () => null };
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
  const tree = render();

  const headings = collectNodes(tree, (n) => n.type === "h2" && n.props?.className === "expansion-proposal__category");
  assert.deepEqual(headings.map((n) => n.props.children), ["高圧電力"]);

  // 不足量は合計の欄、能力は施設ごとの行に出す。
  const texts = collectNodes(tree, (n) => n.type === "span" && typeof n.props?.children === "string").map((n) => n.props.children);
  assert.ok(texts.includes("cityDevelopment.facilityProposal.capacity"));
  assert.ok(texts.includes("cityDevelopment.facilityProposal.shortfall"));

  const buttons = collectNodes(tree, (n) => n.type === "button");
  const cancelBtn = buttons.find((b) => b.props.children === "common.cancel");
  const autoBtn = buttons.find((b) => b.props.children === "cityDevelopment.proposal.autoApprove");
  const okBtn = buttons.find((b) => b.props.children === "common.ok");
  assert.ok(cancelBtn && autoBtn && okBtn);
  assert.equal(cancelBtn.props.disabled, false);
  assert.equal(autoBtn.props.disabled, false);
  assert.equal(okBtn.props.disabled, false);

  const flush = async () => {
    for (let i = 0; i < 6; i++) await new Promise((resolve) => setImmediate(resolve));
  };

  autoBtn.props.onClick();
  await flush();
  assert.deepEqual(JSON.parse(JSON.stringify(requests)), [
    { url: "http://core/api/v1/city/regulations", method: "PATCH", body: { auto_approve_facilities: { 401: true } } },
    { url: "http://core/api/v1/city-development/facility-proposal/apply", method: "POST", body: { proposal_id: "prop-power" } },
  ]);
  assert.equal(closed, 1);

  requests.length = 0;
  cancelBtn.props.onClick();
  await flush();
  assert.deepEqual(JSON.parse(JSON.stringify(requests)), [
    {
      url: "http://core/api/v1/city-development/facility-proposal/dismiss",
      method: "POST",
      body: { proposal_id: "prop-power", category: "401", suppress: false },
    },
  ]);
  assert.equal(closed, 2);

  const [suppressCheck] = collectNodes(tree, (n) => n.type === "input" && n.props?.type === "checkbox");
  assert.ok(suppressCheck);
  requests.length = 0;
  suppressCheck.props.onChange({ currentTarget: { checked: true } });
  const suppressedTree = render();
  const suppressedButtons = collectNodes(suppressedTree, (n) => n.type === "button");
  const suppressedCancelBtn = suppressedButtons.find((b) => b.props.children === "common.cancel");
  const suppressedAutoBtn = suppressedButtons.find((b) => b.props.children === "cityDevelopment.proposal.autoApprove");
  const suppressedOkBtn = suppressedButtons.find((b) => b.props.children === "common.ok");
  assert.equal(requests.length, 0);
  assert.equal(closed, 2);
  assert.equal(suppressedCancelBtn.props.disabled, false);
  assert.equal(suppressedAutoBtn.props.disabled, true);
  assert.equal(suppressedOkBtn.props.disabled, true);

  suppressedCancelBtn.props.onClick();
  await flush();
  assert.deepEqual(JSON.parse(JSON.stringify(requests)), [
    {
      url: "http://core/api/v1/city-development/facility-proposal/dismiss",
      method: "POST",
      body: { proposal_id: "prop-power", category: "401", suppress: true },
    },
  ]);
  assert.equal(closed, 3);
}

// 4. executeEpochs は複数の facility_proposals をカテゴリーごとの entityId 付きで別ウィンドウとして開く。
{
  const opened = [];
  const { executeEpochs } = loadModule("../src/utils/epochExecution.ts", {
    require: (name) => {
      if (name === "@tauri-apps/api/core") return { invoke: async (_cmd, args) => opened.push(args) };
      if (name === "@tauri-apps/api/event") return { emit: async () => {} };
      if (name === "./epochPresentation") {
        return {
          beginEpochPresentation: async () => ({
            ready: Promise.resolve(),
            isCurrent: async () => true,
            hideProgress: async () => {},
            sunset: async () => {},
            finish: async () => {},
          }),
        };
      }
      if (name === "./api") {
        return {
          buildApiUrl: (base, path) => base + path,
          fetchApi: async () => ({
            epoch: 5,
            current_date: 200,
            facility_proposals: [
              { proposal_id: "p1", category: "303", items: [], estimated_cost: 0, bounds: [0, 0, 1, 1], cooldown_epochs: 5 },
              { proposal_id: "p2", category: "education", items: [], estimated_cost: 0, bounds: [0, 0, 1, 1], cooldown_epochs: 5 },
            ],
          }),
        };
      }
      if (name === "./ipc") return { sendSessionReload: async () => {} };
      if (name === "./achievements") return { takeUnlockedAchievements: async () => [], showUnlockedAchievements: async () => {} };
      if (name === "./notification") return { showNotification: async () => {} };
      if (name === "./playSound") return { playSound: () => {} };
      if (name === "../assets/sounds/epoch-start.opus") return { default: "" };
      if (name === "./errors") return { errorInfo: () => ({ code: "", params: {} }), describeError: () => "" };
      if (name === "../constants") return { MAX_UNVERIFIED_POPULATION: 1000 };
      if (name === "./externalLinks") return { STEAM_WISHLIST_LINK: {} };
      if (name === "./confirmDialog") return { showNotice: async () => {} };
      if (name === "./locale") return { resolveLocalizedText: (v) => v };
      if (name === "./log") return { logInfoToFile: () => {} };
      if (name === "./saves") return { requestSave: async () => {} };
      if (name === "./settings") return { loadAppSettings: async () => ({ autosave: false }) };
      throw new Error(`unexpected import: ${name}`);
    },
  });

  const outcome = await executeEpochs({ apiBaseUrl: "http://core", count: 1, t: (k) => k, language: "ja" });
  assert.equal(outcome, "completed");
  assert.deepEqual(
    JSON.parse(JSON.stringify(opened.map((o) => ({ windowType: o.windowType, entityId: o.entityId, proposalId: o.params?.extra?.proposal?.proposal_id })))),
    [
      { windowType: "city_facility_proposal", entityId: "303", proposalId: "p1" },
      { windowType: "city_facility_proposal", entityId: "education", proposalId: "p2" },
    ],
  );
}

console.log("PASS: per-category facility auto-approval and proposal windows");
