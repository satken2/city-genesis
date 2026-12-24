import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import ts from "typescript";
import vm from "node:vm";
import { createRequire } from "node:module";
import { renderToStaticMarkup } from "react-dom/server";

const flush = () => new Promise((resolve) => setImmediate(resolve));

// 初期ロードの準備完了は手動開始を保つ。
{
  const require = createRequire(import.meta.url);
  const tipsSource = await readFile(new URL("../src/components/tips/TipsWindow.tsx", import.meta.url), "utf8");
  const code = ts.transpileModule(tipsSource, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, jsx: ts.JsxEmit.ReactJSX },
  }).outputText;
  let stateIndex = 0, queries = 0, starts = 0;
  const effects = [], exports = {};
  vm.runInNewContext(code, {
    exports, console, setTimeout: () => 1, clearTimeout: () => {}, setInterval: () => 1, clearInterval: () => {},
    localStorage: { getItem: () => null, setItem: () => {} },
    window: { addEventListener: () => {}, removeEventListener: () => {} },
    require: (name) => {
      // TipsWindow の3番目の useState(ready)だけを true にして、準備完了の画面を描く。
      if (name === "react") return {
        useState: (initial) => [stateIndex++ === 2 ? true : typeof initial === "function" ? initial() : initial, () => {}],
        useEffect: (effect) => effects.push(effect),
        useCallback: (callback) => callback,
        useRef: (current) => ({ current }),
      };
      if (name === "react/jsx-runtime") return require(name);
      if (name === "react-i18next") return { useTranslation: () => ({ t: (key) => key }) };
      if (name.endsWith("/ipc")) return {
        getInitialLoadingReady: async () => { queries++; return true; },
        startGameFromTips: async () => { starts++; },
      };
      if (name.endsWith("/hudCommon")) return { iconUrl: () => "test-image" };
      return { default: "test-image" };
    },
  });
  const html = renderToStaticMarkup(exports.TipsWindow());
  const cleanup = effects.map((effect) => effect());
  await flush();
  assert.equal(html.includes("tips.startGame"), true);
  assert.equal(queries, 1);
  assert.equal(starts, 0);
  cleanup.forEach((fn) => fn?.());
}

// 計算前の同期と花火の打ち終わりを別々に待ち、実行IDの照合・通信失敗時の解放を両方で検査する。
{
  const source = await readFile(new URL("../src/utils/epochPresentation.ts", import.meta.url), "utf8");
  const code = ts.transpileModule(source, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText;
  for (const stage of ["prepare", "fireworks"]) for (const scenario of ["connected", "disconnected", "timeout", "send-error"]) {
    let listener, eventName, timeout, unsubscribed = 0, completed = false;
    const command = stage === "prepare" ? "begin_epoch_presentation" : "begin_epoch_fireworks";
    const exports = {};
    vm.runInNewContext(code, {
      exports, console, crypto: { randomUUID: () => "epoch-id" },
      setTimeout: (fn) => { timeout = fn; return 1; }, clearTimeout: () => {},
      require: (name) => name.endsWith("/core") ? { invoke: async (requested, args) => {
        assert.equal(eventName, requested === "begin_epoch_fireworks" ? "epoch:fireworks_done" : "epoch:ready");
        if (requested !== command) return true;
        if (scenario === "send-error") throw new Error("IPC unavailable");
        return scenario !== "disconnected";
      } } : name.endsWith("/event") ? { listen: async (event, fn) => {
        eventName = event; listener = fn; return () => { unsubscribed++; };
      } } : { logInfoToFile: () => {} },
    });
    let presentation;
    if (stage === "fireworks") {
      presentation = await exports.beginEpochPresentation();
      listener({ payload: { id: "epoch-id" } });
      await presentation.ready;
      unsubscribed = 0;
    }
    if (scenario === "send-error") {
      await assert.rejects(stage === "prepare" ? exports.beginEpochPresentation() : presentation.fireworks(), /IPC unavailable/);
    } else {
      const ready = stage === "prepare" ? (await exports.beginEpochPresentation()).ready : presentation.fireworks();
      void ready.then(() => { completed = true; });
      await flush();
      if (scenario !== "disconnected") {
        listener({ payload: { id: "old-id" } }); await flush();
        assert.equal(completed, false);
        if (scenario === "timeout") timeout();
        else listener({ payload: { id: "epoch-id" } });
      }
      await ready;
    }
    assert.equal(unsubscribed, 1);
  }
}

// 計算の成功後に完了を知らせて夜のまま再取得し、描き終えたら操作を返す。実績があれば花火の応答と実績の表示を閉じるのを
// 待ってから、結果をカードへ渡し、祝いを出して演出を終え、提案づくりと自動保存へ進む合図を出す。
// 編集中は、残り時間が 0 になって始めるとき以外は始めない。
{
  const source = await readFile(new URL("../src/utils/epochExecution.ts", import.meta.url), "utf8");
  const code = ts.transpileModule(source, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText;
  for (const scenario of ["success", "failure", "population-limit", "no-report", "cancel-complete", "complete-error", "cancel-achievements", "result-error", "redraw-error", "editing", "automatic", "achievements", "cancel-fireworks"]) {
    const calls = [], playedSounds = [], notices = [], exports = {};
    const wishlistLink = { url: "steam-store-url", labelKey: "common.wishlistOnSteam" };
    const unlocks = scenario === "achievements" || scenario === "cancel-fireworks";
    let resolveReady, resolveCore, resolveFireworks, resolveClosed, current = true, reloads = 0, finishes = 0, notifications = 0, signals = 0;
    const ready = new Promise(resolve => { resolveReady = resolve; });
    const core = new Promise(resolve => { resolveCore = resolve; });
    const fireworks = new Promise(resolve => { resolveFireworks = resolve; });
    const closed = new Promise(resolve => { resolveClosed = resolve; });
    vm.runInNewContext(code, {
      exports, console: { error: () => {} },
      require: (name) => {
        if (name.endsWith("/core")) return { invoke: async (command, args) => {
          if (command === "is_world_editing") return scenario === "editing" || scenario === "automatic";
          calls.push(args.windowType);
        } };
        if (name.endsWith("/event")) return { emit: async (event) => {
          if (event === "epoch:finished") { signals++; return; }
          calls.push(event);
          if (scenario === "result-error") throw new Error("cannot show results");
        } };
        if (name === "./epochPresentation") return { redrawForEpoch: async (reload) => {
          assert.equal(reload, false);
          calls.push("redraw");
          if (scenario === "redraw-error") throw new Error("IPC unavailable");
          return true;
        }, beginEpochPresentation: async () => {
          return {
            id: "epoch-id", ready, isCurrent: async () => current,
            unlock: async () => { calls.push("unlock"); },
            complete: async () => {
              calls.push("complete");
              if (scenario === "cancel-complete") current = false;
              if (scenario === "complete-error") throw new Error("IPC unavailable");
              return true;
            },
            fireworks: async () => { calls.push("fireworks"); await fireworks; },
            finish: async () => { finishes++; calls.push("finish"); },
          };
        } };
        if (name === "./api") return {
          buildApiUrl: (base, path) => base + path,
          fetchApi: async (url) => {
            assert.equal(url, "http://core/api/v1/epochs?count=3");
            calls.push("compute");
            if (scenario === "failure") throw new Error("core failed");
            if (scenario === "population-limit") throw { code: "UNVERIFIED_POPULATION_LIMIT", params: { limit: 1200 } };
            return await core;
          },
        };
        if (name === "./ipc") return { sendSessionReload: async () => { reloads++; calls.push("reload"); } };
        if (name === "./achievements") return {
          takeUnlockedAchievements: async () => {
            if (scenario === "cancel-achievements") current = false;
            return unlocks ? [{ id: "a", polygon: null }] : [];
          },
          showUnlockedAchievements: async () => { calls.push("achievements"); await closed; },
        };
        if (name === "./notification") return { showNotification: async () => { notifications++; } };
        if (name === "./playSound") return { playEpochStartSound: () => { playedSounds.push("epoch-start"); } };
        if (name === "./errors") return {
          errorInfo: (error) => ({ code: error.code, params: error.params ?? {} }),
          describeError: (error) => error.params ? `${error.code}: ${error.params.limit}` : "failed",
        };
        if (name === "../constants") return { MAX_UNVERIFIED_POPULATION: 1000 };
        if (name === "./externalLinks") return { STEAM_WISHLIST_LINK: wishlistLink };
        if (name === "./confirmDialog") return { showNotice: async (notice) => { notices.push(notice); calls.push("notice"); } };
        if (name === "./locale") return { resolveLocalizedText: value => value };
        if (name === "./log") return { logInfoToFile: () => {} };
        throw new Error(`unexpected import: ${name}`);
      },
    });
    const outcome = exports.executeEpochs({ apiBaseUrl: "http://core", count: 3, t: key => key, language: "ja", automatic: scenario === "automatic" });
    await flush();
    if (scenario === "editing") {
      assert.equal(await outcome, "failed");
      assert.deepEqual([calls, playedSounds, notifications], [[], [], 1]);
      continue;
    }
    assert.deepEqual(playedSounds, ["epoch-start"]);
    assert.deepEqual(calls, []);
    resolveReady();
    await flush();
    if (scenario === "population-limit") {
      assert.equal(await outcome, "population-limit");
      assert.deepEqual(calls, ["compute", "finish", "notice"]);
      assert.equal(notices[0].titleKey, "windowType.info_dialog");
      assert.equal(notices[0].message, "UNVERIFIED_POPULATION_LIMIT: 1200");
      assert.equal(notices[0].link, wishlistLink);
      assert.equal(notifications, 0);
      assert.equal(signals, 0);
      continue;
    }
    assert.deepEqual(calls, scenario === "failure" ? ["compute", "finish"] : ["compute"]);
    if (scenario === "failure") {
      assert.equal(await outcome, "failed");
      assert.equal(finishes, 1);
      assert.equal(notifications, 1);
      assert.equal(notices.length, 0);
      assert.equal(signals, 0);
      continue;
    }
    resolveCore({
      epoch: 3, current_date: 123, epoch_report: scenario === "no-report" ? undefined : {},
      completed_quests: [{ id: 1, name: "q", notify: "modal" }],
    });
    await flush();
    if (unlocks) {
      assert.deepEqual(calls, ["compute", "complete", "reload", "redraw", "unlock", "fireworks"]);
      if (scenario === "cancel-fireworks") current = false;
      resolveFireworks();
      await flush();
      if (scenario === "achievements") {
        assert.deepEqual(calls.slice(-2), ["fireworks", "achievements"]);
        assert.equal(finishes, 0);
        resolveClosed();
      }
    }
    const cancelled = scenario.startsWith("cancel-");
    assert.equal(await outcome, cancelled ? "superseded" : "completed");
    assert.deepEqual(calls.slice(0, 2), ["compute", "complete"]);
    assert.equal(reloads, scenario === "cancel-complete" ? 0 : 1);
    assert.equal(calls.includes("achievements"), scenario === "achievements");
    assert.equal(calls.includes("epoch:result"), !cancelled && scenario !== "no-report");
    assert.equal(finishes, cancelled ? 0 : 1);
    assert.equal(signals, cancelled ? 0 : 1);
    const drawn = ["compute", "complete", "reload", "redraw", "unlock"];
    const results = ["epoch:result", "quest_complete", "finish"];
    if (["success", "redraw-error", "automatic"].includes(scenario)) assert.deepEqual(calls, [...drawn, ...results]);
    if (scenario === "achievements") assert.deepEqual(calls, [...drawn, "fireworks", "achievements", ...results]);
  }
}
// ブラウザ版も同じ要求と応答を中継し、古い実行IDと未接続時の送信を除外する。
{
  const state = { epochPresentationId: null, epochEditing: false, epochUnlocked: false, worldEditing: false, graphicConnected: true, isLoading: false };
  const actions = [], events = [];
  const modules = {
    "./state": { state },
    "./events": { emit: (event, payload) => events.push({ event, payload }) },
    "./ipc": { sendUiAction: (_window, _entity, action, params) => actions.push({ action, params }) },
    "./session": { requireBackend: () => {} },
    "./windows": {},
  };
  const source = await readFile(new URL("../web/shell/commands.ts", import.meta.url), "utf8");
  const exports = {};
  vm.runInNewContext(ts.transpileModule(source, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText, { exports, console, require: name => modules[name] ?? {} });
  assert.equal(await exports.runCommand("cockpit", "begin_epoch_presentation", { id: "web-epoch" }), true);
  assert.equal(actions[0].action, "epoch:prepare");
  assert.equal(await exports.runCommand("cockpit", "begin_epoch_fireworks", { id: "old" }), false);
  assert.equal(actions.length, 1);
  assert.equal(await exports.runCommand("cockpit", "notify_epoch_completed", { id: "web-epoch" }), true);
  assert.equal(actions[1].action, "epoch:completed");
  assert.equal(await exports.runCommand("cockpit", "begin_epoch_fireworks", { id: "web-epoch" }), true);
  assert.equal(actions[2].action, "epoch:fireworks");
  assert.equal(actions[2].params.id, "web-epoch");
  state.graphicConnected = false;
  assert.equal(await exports.runCommand("cockpit", "begin_epoch_fireworks", { id: "web-epoch" }), false);
  assert.equal(actions.length, 3);
  assert.equal(await exports.runCommand("cockpit", "request_epoch_redraw", { id: "redraw", reload: true }), false);
  state.graphicConnected = true;
  assert.equal(await exports.runCommand("cockpit", "request_epoch_redraw", { id: "redraw", reload: true }), true);
  assert.equal(JSON.stringify(actions[3]), JSON.stringify({ action: "epoch:redraw", params: { id: "redraw", reload: true } }));

  const ipcSource = await readFile(new URL("../web/shell/ipc.ts", import.meta.url), "utf8");
  const ipcSandbox = { exports: {}, console, queueMicrotask, require: name => modules[name] ?? {} };
  vm.runInNewContext(ts.transpileModule(ipcSource, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText, ipcSandbox);
  ipcSandbox.exports.installGraphicBridge();
  events.length = 0;
  state.graphicConnected = true;
  for (const event of ["epoch:ready", "epoch:fireworks_done"]) {
    ipcSandbox.__genesisGraphicBridge.receive(JSON.stringify({ event, payload: { id: "old" } }));
    ipcSandbox.__genesisGraphicBridge.receive(JSON.stringify({ event, payload: { id: "web-epoch" } }));
  }
  await flush();
  assert.deepEqual(events.map(item => item.event), ["epoch:ready", "epoch:fireworks_done"]);
}

// 計算の途中の道路・建物の配置は、形が変わらない段階に入って3Dを描き直してから、コア・ウィンドウの順に開ける。
// コアが編集の終わりを待ち始めたら、配置のウィンドウが無くなったところで閉じてコアを進める。複数エポックの実行では開けない。
{
  const require = createRequire(import.meta.url);
  const React = require("react");
  const { createRoot } = require("react-dom/client");
  const { Window } = require("happy-dom");
  const source = await readFile(new URL("../src/components/hud/useEpochStage.ts", import.meta.url), "utf8");
  const code = ts.transpileModule(source, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText;
  const previous = { window: globalThis.window, document: globalThis.document, act: globalThis.IS_REACT_ACT_ENVIRONMENT };
  const dom = new Window();
  Object.assign(globalThis, { window: dom.window, document: dom.window.document, IS_REACT_ACT_ENVIRONMENT: true });
  try {
    for (const scenario of ["open", "not-drawn", "core-refused", "ui-refused", "several"]) {
      const calls = [], exports = {};
      let progress = { index: 1, count: scenario === "several" ? 3 : 1, step: "route", stage: "start", waiting_for_editing: false };
      let placing = true, poll;
      vm.runInNewContext(code, {
        exports, console, setTimeout: (fn) => { poll = fn; return 1; }, clearTimeout: () => { poll = undefined; },
        require: (name) => {
          if (name === "react") return React;
          if (name.endsWith("/core")) return { invoke: async (command, { editing }) => {
            assert.equal(command, "set_epoch_editing");
            const done = editing ? scenario !== "ui-refused" : !placing;
            calls.push(`ui:${editing}:${done}`);
            return done;
          } };
          if (name.endsWith("/epochPresentation")) return { redrawForEpoch: async (reload) => {
            calls.push(`redraw:${reload}`);
            return scenario !== "not-drawn";
          } };
          if (name.endsWith("/api")) return {
            buildApiUrl: (base, path) => base + path,
            fetchApi: async (url, init) => {
              if (url.endsWith("/progress")) return progress;
              const { editing } = JSON.parse(init.body);
              assert.deepEqual([init.method, url], ["PUT", "http://core/api/v1/epochs/editing"]);
              calls.push(`core:${editing}`);
              return { editing: editing && scenario !== "core-refused" };
            },
          };
          throw new Error(`unexpected import: ${name}`);
        },
      });
      let latest;
      const Harness = ({ executing }) => { latest = exports.useEpochStage("http://core", executing); return null; };
      const root = createRoot(dom.window.document.createElement("div"));
      const render = (executing) => React.act(async () => { root.render(React.createElement(Harness, { executing })); await flush(); });
      const next = (change) => React.act(async () => { progress = { ...progress, ...change }; poll(); await flush(); await flush(); });

      await render(true);
      assert.deepEqual(calls, [], "始めの着工が済むまでは描き直さない");
      await next({ stage: "main" });
      await next({});
      const opened = {
        open: ["redraw:true", "core:true", "ui:true:true"],
        "not-drawn": ["redraw:true"],
        "core-refused": ["redraw:true", "core:true"],
        "ui-refused": ["redraw:true", "core:true", "ui:true:false", "core:false"],
        several: [],
      }[scenario];
      assert.deepEqual(calls, opened, scenario);
      if (scenario === "open") {
        await next({ waiting_for_editing: true });
        assert.equal(latest.waiting_for_editing, true);
        assert.deepEqual(calls.slice(3), ["ui:false:false"], "配置中はコアを待たせたままにする");
        placing = false;
        await next({});
        assert.deepEqual(calls.slice(4), ["ui:false:true", "core:false"]);
      }
      await render(false);
      assert.equal(latest, null);
      assert.equal(poll, undefined);
      await React.act(async () => root.unmount());
    }
  } finally {
    Object.assign(globalThis, { window: previous.window, document: previous.document, IS_REACT_ACT_ENVIRONMENT: previous.act });
    dom.close();
  }
}

// useEpochClock は受信リスナーの登録完了を待ってから clock:set を送り、都市開始時の 2 連送信(stopped: true→false)を起こさない。
// 周期は直近3ターンにかけた実時間の平均を10秒単位で切り上げたもの(記録が無ければ2分、最短30秒)。
{
  const require = createRequire(import.meta.url);
  const React = require("react");
  const { createRoot } = require("react-dom/client");
  const { Window } = require("happy-dom");
  const clockSource = await readFile(new URL("../src/components/hud/useEpochClock.ts", import.meta.url), "utf8");
  const clockCode = ts.transpileModule(clockSource, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
  }).outputText;

  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevAct = globalThis.IS_REACT_ACT_ENVIRONMENT;
  const dom = new Window();
  globalThis.window = dom.window;
  globalThis.document = dom.window.document;
  globalThis.IS_REACT_ACT_ENVIRONMENT = true;

  try {
    for (const strict of [false, true]) {
      const activeListeners = new Map();
      const pendingListens = [];
      const sent = [];
      const exports = {};
      let now = 1000;
      vm.runInNewContext(clockCode, {
        exports,
        console,
        performance: { now: () => now },
        Promise,
        Number,
        Math,
        require: (name) => {
          if (name === "react") return React;
          if (name.endsWith("/constants")) return { PLAY_MODE_NORMAL: 0, PLAY_MODE_TUTORIAL: 2 };
          if (name === "@tauri-apps/api/event") {
            return {
              listen: (event, handler) =>
                new Promise((resolve) => {
                  pendingListens.push({
                    event,
                    complete: () => {
                      const entry = { handler };
                      const list = activeListeners.get(event) ?? [];
                      list.push(entry);
                      activeListeners.set(event, list);
                      resolve(() => {
                        const current = activeListeners.get(event) ?? [];
                        const idx = current.indexOf(entry);
                        if (idx >= 0) current.splice(idx, 1);
                      });
                    },
                  });
                }),
            };
          }
          if (name.endsWith("/ipc")) {
            return {
              IPC_EVENT_CLOCK_STATE: "clock:state",
              IPC_EVENT_EPOCH_DUE: "epoch:due",
              sendClockExtension: async () => {},
              sendClockSettings: async (cycleSeconds, stopped, sky) => {
                sent.push({ cycleSeconds, stopped, sky });
                // Unity の応答を模擬し、送信時点の購読者へ即座に clock:state を返す。
                const listeners = [...(activeListeners.get("clock:state") ?? [])];
                for (const entry of listeners) {
                  entry.handler({ payload: { remaining_seconds: cycleSeconds, running: !stopped } });
                }
              },
            };
          }
          if (name.endsWith("/playSound")) return { resolveSfxVolume: () => 0.56 };
          if (name.endsWith("/settings")) {
            return { loadAppSettings: async () => ({ volumes: { master: 80, sfx: 70 }, turn_sky: "evening" }) };
          }
          throw new Error(`unexpected import: ${name}`);
        },
      });

      const drainListens = async (filter) => {
        const remaining = [];
        for (const item of pendingListens.splice(0)) {
          if (!filter || filter(item.event)) item.complete();
          else remaining.push(item);
        }
        pendingListens.push(...remaining);
        await React.act(async () => {
          await flush();
        });
      };

      let latest;
      function Harness(props) {
        latest = exports.useEpochClock(props);
        return null;
      }
      const wrap = (props) => {
        const el = React.createElement(Harness, props);
        return strict ? React.createElement(React.StrictMode, null, el) : el;
      };

      const container = dom.window.document.createElement("div");
      const root = createRoot(container);

      // プレイモードごとの既定の停止状態。通常モードだけ進めて始める。
      assert.equal(exports.defaultStoppedForPlayMode(0), false);
      assert.equal(exports.defaultStoppedForPlayMode(2), true);
      assert.equal(exports.defaultStoppedForPlayMode(1), true);
      assert.equal(exports.defaultStoppedForPlayMode(3), true);
      assert.equal(exports.defaultStoppedForPlayMode(4), true);

      // 1. トップメニュー相当(visible=false)で起動し、設定読み込みを完了させる。
      await React.act(async () => {
        root.render(wrap({ visible: false, playMode: 0, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      await drainListens();
      assert.deepEqual(sent, []);

      // 2. 通常モードで都市を開く。clock:state 購読が完了するまでは送信しない。
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, [], `strict=${strict}: must wait for clock:state listener before sending`);

      // clock:state / epoch:due の登録完了後に graphic-reconnected 購読を経て 1 回だけ stopped: false を送る。
      await drainListens((ev) => ev === "clock:state" || ev === "epoch:due");
      await drainListens((ev) => ev === "graphic-reconnected");
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: false, sky: "evening" }], `strict=${strict}: single running clock:set`);
      assert.equal(latest.stopped, false);
      assert.equal(latest.clock?.running, true);
      assert.equal(latest.clock?.remainingSeconds, 120);

      // 3. 手動で一時停止してから都市を閉じ、通常都市を開き直しても初回から stopped: false のみ送る。
      await React.act(async () => {
        latest.toggleStopped();
        await flush();
      });
      await drainListens();
      assert.equal(sent.at(-1)?.stopped, true);
      assert.equal(latest.clock?.running, false);

      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: false, playMode: 0, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, []);
      await drainListens((ev) => ev === "clock:state" || ev === "epoch:due");
      await drainListens((ev) => ev === "graphic-reconnected");
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: false, sky: "evening" }]);
      assert.equal(latest.clock?.running, true);

      // 4. シナリオ作成モードへ切り替えると既定の stopped: true を 1 回だけ送る。
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 1, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      await drainListens();
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: true, sky: "evening" }]);
      assert.equal(latest.stopped, true);
      assert.equal(latest.clock?.running, false);

      // 5. チュートリアルは止めたまま正午に置く。
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 2, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      await drainListens();
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: true, sky: "noon" }]);
      assert.equal(latest.stopped, true);
      assert.equal(latest.fixed, true);

      // 6. 通常モードで誰も住んでいない間も止めたままにする。空は設定に従う。住み始めると、手で止めていなければ進める。
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 5000, blocked: false, onDue: () => {} }));
        await flush();
      });
      await drainListens();
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 0, blocked: false, onDue: () => {} }));
        await flush();
      });
      await drainListens();
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: true, sky: "evening" }]);
      assert.equal(latest.stopped, true);
      assert.equal(latest.awaitingResidents, true);
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 12, blocked: false, onDue: () => {} }));
        await flush();
      });
      await drainListens();
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: false, sky: "evening" }]);
      assert.equal(latest.stopped, false);
      assert.equal(latest.awaitingResidents, false);

      // 7. 周期は直近3ターンにかけた秒数の平均を10秒単位で切り上げ、最短30秒とする。記録が無ければ2分。
      assert.deepEqual(
        [[], [0], [0.1], [20], [30], [31], [45], [50], [45, 100], [45, 100, 31]].map((turns) => exports.epochCycleSeconds(turns)),
        [120, 30, 30, 30, 30, 40, 50, 50, 80, 60],
      );

      // 8. かけた時間は前のエポックの完了から次のエポックの開始までの実時間。完了時に周期と停止の解除を1回で送る。
      const turn = async (props) => {
        await React.act(async () => {
          root.render(wrap({ visible: true, playMode: 0, population: 5000, blocked: false, sessionId: "city-a", onDue: () => {}, ...props }));
          await flush();
        });
      };
      sent.length = 0;
      await turn({ epochSeq: 0, epochExecuting: false });
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: false, sky: "evening" }]);
      await React.act(async () => {
        latest.toggleStopped();
        await flush();
      });
      assert.equal(latest.stopped, true);
      now += 45_000;
      await turn({ epochSeq: 0, epochExecuting: true });
      now += 30_000;
      sent.length = 0;
      await turn({ epochSeq: 1, epochExecuting: true });
      assert.deepEqual(sent, [{ cycleSeconds: 50, stopped: false, sky: "evening" }]);
      assert.equal(latest.stopped, false);
      assert.equal(latest.clock?.running, true);
      sent.length = 0;
      await turn({ epochSeq: 1, epochExecuting: false });
      assert.deepEqual(sent, []);
      // 失敗した実行を挟んでも、記録するのはターンが進んだ実行の開始まで。
      now += 20_000;
      await turn({ epochSeq: 1, epochExecuting: true });
      await turn({ epochSeq: 1, epochExecuting: false });
      now += 80_000;
      await turn({ epochSeq: 1, epochExecuting: true });
      now += 30_000;
      await turn({ epochSeq: 2, epochExecuting: true });
      assert.deepEqual(sent.at(-1), { cycleSeconds: 80, stopped: false, sky: "evening" });
      for (const [seconds, epochSeq, cycleSeconds] of [[31, 3, 60], [200, 4, 120]]) {
        await turn({ epochSeq: epochSeq - 1, epochExecuting: false });
        now += seconds * 1000;
        await turn({ epochSeq: epochSeq - 1, epochExecuting: true });
        await turn({ epochSeq, epochExecuting: true });
        assert.deepEqual(sent.at(-1), { cycleSeconds, stopped: false, sky: "evening" });
      }
      await turn({ epochSeq: 4, epochExecuting: false });

      // 9. 手動停止中に visible=true のまま別都市(人口0)へ切り替えると記録を捨てる。エポック完了で人口>0 になると、
      //    都市を開いてからの時間を周期にして進行開始する。
      await React.act(async () => {
        latest.toggleStopped();
        await flush();
      });
      assert.equal(latest.stopped, true);
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 0, blocked: false, sessionId: "city-b", epochSeq: 4, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: true, sky: "evening" }]);
      assert.equal(latest.stopped, true);
      assert.equal(latest.fixed, true);
      sent.length = 0;
      now += 30_000;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 12, blocked: false, sessionId: "city-b", epochSeq: 5, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, [{ cycleSeconds: 30, stopped: false, sky: "evening" }]);
      assert.equal(latest.stopped, false);
      assert.equal(latest.fixed, false);
      assert.equal(latest.clock?.running, true);
      assert.equal(latest.clock?.remainingSeconds, 30);

      // 10. 人口0へ入る前に手動停止していた場合でも、人口0の待機を抜ければ通常モードでは進行に戻る。
      await React.act(async () => {
        latest.toggleStopped();
        await flush();
      });
      assert.equal(latest.stopped, true);
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 0, blocked: false, sessionId: "city-b", epochSeq: 5, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, []); // すでに止めているので、送る内容は変わらない
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 20, blocked: false, sessionId: "city-b", epochSeq: 5, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, [{ cycleSeconds: 30, stopped: false, sky: "evening" }]);
      assert.equal(latest.stopped, false);
      assert.equal(latest.clock?.running, true);

      // 11. シナリオ作成モードで停止したままエポック完了しても、勝手に進行状態にしない。
      sent.length = 0;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 1, population: 500, blocked: false, sessionId: "city-b", epochSeq: 5, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, [{ cycleSeconds: 120, stopped: true, sky: "evening" }]);
      sent.length = 0;
      now += 20_000;
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 1, population: 500, blocked: false, sessionId: "city-b", epochSeq: 6, onDue: () => {} }));
        await flush();
      });
      assert.deepEqual(sent, [{ cycleSeconds: 30, stopped: true, sky: "evening" }]);
      assert.equal(latest.stopped, true);

      // 12. graphic-reconnected 受信時に最新設定を再送する。
      sent.length = 0;
      await React.act(async () => {
        for (const entry of activeListeners.get("graphic-reconnected") ?? []) {
          entry.handler({ payload: {} });
        }
        await flush();
      });
      assert.deepEqual(sent, [{ cycleSeconds: 30, stopped: true, sky: "evening" }]);

      // 13. 空の設定を変えるとすぐ送る。誰も住んでいない間も設定に従い、チュートリアルは設定によらず昼のままにする。
      const changeTurnSky = (turn_sky) => React.act(async () => {
        for (const entry of activeListeners.get("settings-updated") ?? []) {
          entry.handler({ payload: { volumes: { master: 80, sfx: 70 }, turn_sky } });
        }
        await flush();
      });
      sent.length = 0;
      await changeTurnSky("night");
      assert.deepEqual(sent, [{ cycleSeconds: 30, stopped: true, sky: "night" }]);
      await changeTurnSky("noon");
      assert.equal(sent.at(-1).sky, "noon");
      await changeTurnSky("night");
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 0, population: 0, blocked: false, sessionId: "city-b", epochSeq: 6, onDue: () => {} }));
        await flush();
      });
      assert.equal(sent.at(-1).sky, "night");
      assert.equal(sent.at(-1).stopped, true);
      await React.act(async () => {
        root.render(wrap({ visible: true, playMode: 2, population: 500, blocked: false, sessionId: "city-b", epochSeq: 6, onDue: () => {} }));
        await flush();
      });
      assert.equal(sent.at(-1).sky, "noon");
      sent.length = 0;
      await changeTurnSky("evening");
      assert.deepEqual(sent, []);

      await React.act(async () => {
        root.unmount();
        await flush();
      });
    }
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    globalThis.IS_REACT_ACT_ENVIRONMENT = prevAct;
    await dom.close();
  }
}

console.log("PASS: Tips manual start, correlated stage replies, computation/fireworks/card/finish order, recovery, epoch clock sync and Web IPC");
