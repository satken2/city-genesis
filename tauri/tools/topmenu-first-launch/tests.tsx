import assert from "node:assert/strict";
import React, { act } from "react";
import { createRoot } from "react-dom/client";
import i18next from "i18next";
import { I18nextProvider } from "react-i18next";
import { BgmManager } from "../../src/utils/bgm";
import { OpeningCaption } from "../../src/components/topmenu/OpeningCaption";
import { ConfirmDialogWindow } from "../../src/components/common/ConfirmDialogWindow";
import { installGraphicBridge, makeEnvelope } from "../../web/shell/ipc";
import * as host from "../../web/shell/host";
import { closeWindowByLabel, createStartupWindows, layoutHudWindows, openWindow, popupRendered, prewarmPopups } from "../../web/shell/windows";
import { loadSettings } from "../../web/shell/settings";
import { emit } from "../../web/shell/events";
import { getOpeningStage, showMenu, startWithoutOpening } from "../../web/shell/opening";
import { runCommand } from "../../web/shell/commands";
import { definition } from "../../web/shell/version";
import { markGraphicLoaded } from "../../web/shell/process";
import { endSession } from "../../web/shell/session";
import { state } from "../../web/shell/state";
import { PLAY_MODE_TUTORIAL } from "../../src/constants";
import { CONFIRM_DIALOG_RESULT_EVENT } from "../../src/utils/confirmDialog";
import jaWindow from "../../src/i18n/ja/window.json";
import jaCommon from "../../src/i18n/ja/common.json";

const mode = new URL(import.meta.url).search.slice(1);
const tick = () => new Promise(resolve => setTimeout(resolve, 10));
const storageKey = "city-genesis.settings";
if (mode === "legacy") localStorage.setItem(storageKey, JSON.stringify({ first_launch_tutorial_prompted: true }));
else if (mode !== "returning") localStorage.removeItem(storageKey);

const played: TestAudio[] = [];
class TestAudio {
  paused = true;
  loop = false;
  volume = 1;
  constructor(readonly src: string) {}
  async play() { this.paused = false; played.push(this); }
  pause() { this.paused = true; }
}
Object.assign(globalThis, { Audio: TestAudio });

const layer = document.createElement("div");
document.body.append(layer);
host.initHost(layer, { destroyed() {}, geometryChanged() {} });
createStartupWindows();
installGraphicBridge();
const bridge = (globalThis as any).__genesisGraphicBridge;
const stages: number[] = [];
const stageCalls: { stage: number; skip?: boolean }[] = [];
const actions: string[] = [];
bridge.attach((json: string) => {
  const message = JSON.parse(json);
  actions.push(message.payload?.action);
  if (message.payload?.action === "opening:stage") {
    stages.push(message.payload.params.stage);
    stageCalls.push(message.payload.params);
  }
});
async function fromUnity(event: string, payload: unknown) {
  bridge.receive(JSON.stringify(makeEnvelope("unity", "tauri", event, payload)));
  await act(tick);
}
const ready = () => fromUnity("system:graphic_ready", { ...definition(), core_compatible: true });
const acknowledge = (stage: number, canAdvance?: boolean) =>
  fromUnity("opening:shown", canAdvance === undefined ? { stage } : { stage, can_advance: canAdvance });
const menu = () => host.isVisible("topmenu");
const caption = () => host.isVisible("opening-caption");
const findConfirmDialog = () => [...state.openWindows.values()].find(window => window.windowType === "confirm_dialog" && !window.hidden);
/** シネマモード解除後に開いたチュートリアル開始の確認に答える。 */
async function answerTutorialConfirm(confirmed: boolean) {
  const dialog = findConfirmDialog();
  assert.ok(dialog, "シネマモード解除後にチュートリアルを始めるか確認する");
  const request = (dialog.params?.extra as { confirmRequest: { requestId: string; message: string; confirmLabel: string; cancelLabel: string } }).confirmRequest;
  assert.deepEqual([request.message, request.confirmLabel, request.cancelLabel],
    [jaWindow.opening.tutorialConfirm, jaWindow.opening.yes, jaWindow.opening.no]);
  const actionsBeforeAnswer = actions.length;
  await act(async () => {
    emit(CONFIRM_DIALOG_RESULT_EVENT, { requestId: request.requestId, confirmed });
    closeWindowByLabel(dialog.label);
    await tick();
    await tick();
  });
  assert.ok(actions.slice(actionsBeforeAnswer).includes("system:focus"), "確認モーダルを閉じたらはい・いいえ問わず Unity にフォーカスを移す");
}
const assertClose = (actual: number, expected: number, message?: string) => {
  assert.ok(Math.abs(actual - expected) < 1e-6, `${message ?? "volume"}: expected ${expected}, got ${actual}`);
};
const bgm = new BgmManager();
await tick();
showMenu();
assert.deepEqual(played, []);
assert.ok(!menu() && !caption(), "スプラッシュ中はどちらの窓も隠す");

if (mode === "no-graphic") {
  startWithoutOpening();
  await tick();
  assert.ok(menu() && !caption() && !loadSettings().first_launch_presented);
  assert.match(played.at(-1)!.src, /bgm-topmenu-/);
  assert.equal(played.at(-1)!.paused, false);
  assertClose(played.at(-1)!.volume, 0.8 * 0.6 * 0.2, "トップページBGMは小さい音量で再生する");
  // メニュー表示後に購読を始めた場合も get_topmenu_state で追いついて再生する。
  const lateBgm = new BgmManager();
  await tick();
  const lateAudio = played.at(-1)!;
  assert.match(lateAudio.src, /bgm-topmenu-/);
  assert.equal(lateAudio.paused, false);
  assertClose(lateAudio.volume, 0.8 * 0.6 * 0.2);
  lateBgm.destroy();
  assert.equal(lateAudio.paused, true);
} else {
  await ready();
  assert.ok(!menu() && !caption());
  if (mode === "returning" || mode === "legacy") {
    assert.deepEqual(stages, [-1]);
    const blackoutState = await runCommand("topmenu", "get_topmenu_state", {}) as { active: boolean; openingStage: number | null };
    assert.deepEqual([blackoutState.active, blackoutState.openingStage], [false, -1], "暗転中に TopMenu が裏で市長室を準備できる");
    assert.deepEqual(played, [], "暗転フェードイン完了まではBGMを鳴らさない");
    const actionsBeforeShow = actions.length;
    await acknowledge(-1);
    assert.ok(menu() && !caption());
    assert.ok(actions.slice(actionsBeforeShow).includes("system:focus"), "起動暗転の解除後に Unity へフォーカスを移す");
    assert.equal(getOpeningStage(), null);
    const menuAudio = played.at(-1)!;
    assert.match(menuAudio.src, /bgm-topmenu-/);
    assert.equal(menuAudio.paused, false);
    assertClose(menuAudio.volume, 0.8 * 0.6 * 0.2, "トップページ表示時に小さい音量でBGMを流す");

    // Reconnecting Unity while already in Menu sends stage -1 so Unity fades out its startup blackout.
    await ready();
    assert.deepEqual(stages, [-1, -1]);
    assert.ok(menu() && !caption());
    assert.equal(played.at(-1), menuAudio, "トップページ継続中の再接続ではBGMをやり直さない");
    assert.equal(menuAudio.paused, false);
  } else {
    assert.deepEqual(stages, [0]);
    await acknowledge(0);
    assert.ok(!menu() && caption() && loadSettings().first_launch_presented);
    assert.deepEqual(played, [], "初回導入中もメインメニュー市長室に合わせて無音にする");
    const topmenuState = await runCommand("topmenu", "get_topmenu_state", {}) as { active: boolean; openingStage: number | null };
    assert.deepEqual([topmenuState.active, topmenuState.openingStage], [false, 0], "暗転中に TopMenu が裏で市長室を準備できる");

    const i18n = i18next.createInstance();
    await i18n.init({ lng: "ja", resources: { ja: { translation: { ...jaCommon, ...jaWindow } } } });
    const surface = document.createElement("div");
    document.body.append(surface);
    const root = createRoot(surface);
    await act(async () => { root.render(<I18nextProvider i18n={i18n}><OpeningCaption /></I18nextProvider>); });
    const click = async (selector: string) => { await act(async () => surface.querySelector<HTMLButtonElement>(selector)!.click()); };
    const nextLabel = () => surface.querySelector(".opening-next")?.textContent?.trim();
    const press = async (key: string) => {
      await act(async () => { window.dispatchEvent(new window.KeyboardEvent("keydown", { key })); await tick(); });
    };
    if (mode === "skip") {
      await click(".opening-skip");
      assert.deepEqual(stages, [0, -1]);
      assert.equal(stageCalls.at(-1)?.skip, true);
    } else if (mode === "skip-waiting") {
      await click(".opening-next");
      await click(".opening-next");
      assert.deepEqual(stages, [0, 1]);
      assert.equal(nextLabel(), undefined, "次の景色を待つ間は字幕を消す");
      assert.equal(surface.querySelector("p"), null);
      await click(".opening-skip");
      assert.deepEqual(stages, [0, 1, -1], "次の景色を待つ間もスキップできる");
      assert.equal(stageCalls.at(-1)?.skip, true);
      await acknowledge(1);
      assert.equal(getOpeningStage(), 0, "スキップ後に届いた場面の応答は捨てる");
    } else {
      const { welcome, mayor, mayorOffice, trophies, superMayor, start } = jaWindow.opening;
      const captions = [[welcome], [mayor, mayorOffice], [trophies], [superMayor]];
      const lastStage = captions.length - 1;
      for (const [stage, pages] of captions.entries()) {
        for (const [page, line] of pages.entries()) {
          const isFinal = stage === captions.length - 1 && page === pages.length - 1;
          if (stage >= 2) {
            // トロフィーとスーパーメイヤーの場面は、カット完了まで字幕だけを表示しっぱなしにして「次へ」を出さない。
            assert.equal(surface.querySelector("p")?.getAttribute("aria-label"), line);
            assert.equal(nextLabel(), undefined, "カット再生中は次へボタンを出さない");
            assert.ok(surface.querySelector(".opening-skip"), "カット再生中もスキップは押せる");
            await press("Enter");
            assert.equal(surface.querySelector("p")?.textContent, line, "一度目の確定キーで字幕を全文表示する");
            await press("Enter");
            assert.equal(stages.length, stage + 1, "カット完了前は確定キーで次の場面へ進まない");
            assert.equal(surface.querySelector("p")?.textContent, line, "カット完了まで字幕を表示しっぱなしにする");
            await acknowledge(stage, true);
            assert.equal(surface.querySelector("p")?.textContent, line, "カット完了で字幕をやり直さず保つ");
            assert.equal(nextLabel(), isFinal ? start : jaCommon.common.next, "カット完了のタイミングで次へを表示する");
          } else {
            assert.equal(nextLabel(), jaCommon.common.next);
            await click(".opening-next");
            assert.equal(surface.querySelector("p")?.textContent, line, "一度目のクリックで今の字幕を全文表示する");
            assert.equal(stages.length, stage + 1);
            assert.ok(!actions.includes("game:loading"));
            assert.equal(nextLabel(), isFinal ? start : jaCommon.common.next);
          }
          if (page + 1 < pages.length) {
            await press(" ");
            assert.equal(surface.querySelector("p")?.getAttribute("aria-label"), pages[page + 1]);
            assert.equal(stages.length, stage + 1, "同じ景色の字幕送りで場面を切り替えない");
          }
        }
        if (stage === captions.length - 1) {
          state.backendHealth.connected = true;
          markGraphicLoaded();
          const requests: string[] = [];
          const originalFetch = globalThis.fetch;
          globalThis.fetch = async (input, init) => {
            if (init?.method === "POST") requests.push(new URL(String(input)).search);
            return Response.json({});
          };
          try {
            await click(".opening-next");
            assert.equal(surface.querySelector("button"), null, "終了演出を待つ間は字幕とボタンを出さない");
            assert.deepEqual(stages, [0, 1, 2, lastStage, -1], "最後の字幕を進めると終了演出を要求する");
            assert.equal(stageCalls.at(-1)?.skip, false, "通常終了では最後のカットを見終えてから切り替える");
            assert.equal(findConfirmDialog(), undefined, "シネマモード解除前はチュートリアル確認を出さない");
            assert.ok(!menu());
            await acknowledge(-1);
            assert.ok(menu() && !caption(), "シネマモード解除後にメインメニューへ戻る");
            await answerTutorialConfirm(mode === "tutorial");
          } finally {
            globalThis.fetch = originalFetch;
          }
          if (mode === "tutorial") {
            assert.equal(requests.length, 1);
            const params = new URLSearchParams(requests[0]);
            assert.equal(params.get("scenario_id"), null);
            assert.equal(params.get("play_mode"), String(PLAY_MODE_TUTORIAL));
            assert.equal(params.get("tutorial_id"), "controls");
            assert.equal(params.get("language"), "ja");
            assert.deepEqual(stages, [0, 1, 2, lastStage, -1]);
            assert.ok(actions.includes("game:loading") && host.isVisible("tips") && !menu() && !caption(), "はいを押すと基本操作のチュートリアルを読み込む");
            break;
          }
          assert.equal(requests.length, 0);
          assert.deepEqual(stages, [0, 1, 2, lastStage, -1], "いいえを押すとそのままメインメニューに残る");
          assert.ok(menu() && !caption());
          break;
        }
        // 場面の最後の字幕は、次へ・Enter・3D 側からの確定キーのどれでも進む。
        if (stage === 0) await click(".opening-next");
        else if (stage === 1) await press("Enter");
        else await fromUnity("world:confirm_key", {});
        const next = stage + 1;
        assert.equal(stages.at(-1), next);
        assert.equal(nextLabel(), undefined, "次の景色を待つ間は字幕を消す");
        assert.ok(surface.querySelector(".opening-skip"), "次の景色を待つ間もスキップを残す");
        await press("Enter");
        assert.equal(stages.length, stage + 2, "重複の入力で場面を飛ばさない");
        await acknowledge(stage);
        assert.ok(!menu(), "前の場面からの遅延応答でメニューを出さない");
        assert.equal(getOpeningStage(), stage, "描画の応答前は現在の場面を維持する");
        await acknowledge(next, next < 2);
      }
    }
    if (mode === "skip" || mode === "skip-waiting") {
      assert.ok(!menu());
      const actionsBeforeSkipEnd = actions.length;
      await acknowledge(-1);
      assert.ok(menu() && !caption());
      assert.equal(findConfirmDialog(), undefined, "スキップ時はチュートリアル確認を出さない");
      assert.ok(actions.slice(actionsBeforeSkipEnd).includes("system:focus"), "スキップで導入が終わったら Unity にフォーカスを移す");
    }
    assert.equal(getOpeningStage(), null);
    if (mode === "tutorial") {
      assert.equal(played.at(-1)!.paused, true, "チュートリアルの読み込み中はトップページBGMを止める");
    } else {
      assert.match(played.at(-1)!.src, /bgm-topmenu-/, "トップページ表示でラウンジBGMを開始する");
      assert.equal(played.at(-1)!.paused, false);
      assertClose(played.at(-1)!.volume, 0.8 * 0.6 * 0.2, "トップページBGMは小さい音量で再生する");
    }
    await act(async () => root.unmount());
    surface.remove();
  }
}
if (mode === "first") {
  const topMenuAudio = played.at(-1)!;
  emit("settings-updated", { volumes: { master: 50, bgm: 40 } });
  await tick();
  assertClose(topMenuAudio.volume, 0.2 * 0.2, "音量設定変更がトップページBGMにも小さい倍率で反映される");

  // 初期ロード中はトップページBGMを止め、開始(市長室表示)と同時にゲームBGMを流し始める。
  emit("topmenu:visibility", false);
  emit("session-state", { current_save_id: "save-1", city: { city: { current_date: 30 } }, apiBaseUrl: "http://localhost", isLoading: true });
  await tick();
  assert.equal(topMenuAudio.paused, true, "ロード開始でトップページBGMを止める");
  const countBeforeStart = played.length;
  emit("initial-loading:finished", null);
  await tick();
  assert.equal(played.length, countBeforeStart + 1, "市長室表示の開始通知で即座にゲームBGMを始める");
  const mayorRoomBgm = played.at(-1)!;
  assert.match(mayorRoomBgm.src, /bgm-02-/);
  assert.equal(mayorRoomBgm.paused, false);
  assertClose(mayorRoomBgm.volume, 0.2, "ゲーム開始後は通常音量で再生する");

  // 市長室・通常世帯の訪問中もゲームBGMは止めずに継続する。
  await fromUnity("interior:state", { active: true, kind: "mayor_office", building_id: 1, reason: "entered", is_menu: false });
  assert.equal(played.at(-1), mayorRoomBgm);
  assert.equal(mayorRoomBgm.paused, false, "市長室滞在中でもゲームBGMを継続する");
  await fromUnity("interior:state", { active: false, kind: "mayor_office", building_id: 1, reason: "exited", is_menu: false });
  assert.equal(played.at(-1), mayorRoomBgm);
  assert.equal(mayorRoomBgm.paused, false);
  await fromUnity("interior:state", { active: true, kind: "household", building_id: 2, reason: "entered", is_menu: false });
  assert.equal(played.at(-1), mayorRoomBgm);
  assert.equal(mayorRoomBgm.paused, false, "通常世帯の訪問中でもゲームBGMを継続する");
  await fromUnity("interior:state", { active: false, kind: "household", building_id: 2, reason: "exited", is_menu: false });
  assert.equal(played.at(-1), mayorRoomBgm);
  assert.equal(mayorRoomBgm.paused, false);

  for (const [month, track] of [[1, "default"], [3, "03"], [6, "06"], [8, "08"], [10, "10"], [11, "06"]] as const) {
    bgm.updateGameState(true, month);
    assert.match(played.at(-1)!.src, new RegExp("bgm-" + track + "-"));
  }
  assertClose(played.at(-1)!.volume, .2);
  // エポック実行中はBGMを止めず、完了まで開始時の曲を保つ。
  const beforeEpoch = played.at(-1)!;
  emit("epoch:executing", { executing: true });
  await tick();
  assert.equal(beforeEpoch.paused, false);
  bgm.updateGameState(true, 12);
  assert.equal(played.at(-1), beforeEpoch);
  assert.equal(beforeEpoch.paused, false);
  emit("epoch:executing", { executing: false });
  await tick();
  const inGameBgm = played.at(-1)!;
  assert.match(inGameBgm.src, /bgm-12-/);
  assert.equal(inGameBgm.paused, false);

  // Returning to the top menu tears down HUD, tutorial, and Unity state, and switches back to the quiet top-menu track.
  state.backendHealth.connected = true;
  state.lastSessionId = "session-1";
  state.sessionState = { current_save_id: "save-1", session_id: "session-1", play_mode: PLAY_MODE_TUTORIAL, verification_status: 0, debug_execution: true };
  host.hide("topmenu");
  for (const label of ["cockpit", "icon-panel", "system-tray", "display-tray"]) host.show(label);
  assert.ok(host.isVisible("cockpit") && host.isVisible("icon-panel") && host.isVisible("system-tray") && host.isVisible("display-tray") && !menu());
  const actionsBeforeEnd = actions.length;
  const endRequests: [string, string][] = [];
  const originalFetch = globalThis.fetch;
  globalThis.fetch = async (input, init) => {
    endRequests.push([init?.method ?? "GET", new URL(String(input)).pathname]);
    return Response.json({ success: true });
  };
  try {
    await endSession();
  } finally {
    globalThis.fetch = originalFetch;
  }
  await tick();
  assert.deepEqual(endRequests, [["DELETE", "/api/v1/sessions"]]);
  assert.deepEqual(actions.slice(actionsBeforeEnd), ["session:reset", "game:end"]);
  for (const label of ["cockpit", "icon-panel", "system-tray", "display-tray", "hintbar", "tutorial"]) {
    assert.ok(!host.isVisible(label), `${label} hides immediately when returning to the top menu`);
  }
  assert.ok(menu(), "top menu appears immediately when returning to the top menu");
  assert.equal(inGameBgm.paused, true, "ゲーム本編のBGMはトップページ復帰で止まる");
  assert.match(played.at(-1)!.src, /bgm-topmenu-/, "トップページ復帰でラウンジBGMへ切り替わる");
  assert.equal(played.at(-1)!.paused, false);
  assertClose(played.at(-1)!.volume, 0.2 * 0.2);

  // Tutorial subtitle bar spans the top edge at 12.5% height and shifts docked panels / top HUD cards below it while shown.
  const monitor = host.monitor();
  const barHeight = monitor.height * 0.125;
  assert.deepEqual(host.rect("tutorial"), { x: monitor.x, y: monitor.y, width: monitor.width, height: barHeight });
  assert.equal(host.rect("citizen-voice")?.y, monitor.y + 8);
  assert.equal(host.rect("epoch-result-card")?.y, monitor.y + 8);
  host.show("tutorial");
  layoutHudWindows(null, null);
  assert.equal(host.rect("citizen-voice")?.y, monitor.y + barHeight + 8);
  assert.equal(host.rect("epoch-result-card")?.y, monitor.y + barHeight + 8);
  state.registry = {
    path_build: { title: "Path Construction", width: 800, height: 600, resizable: true, policy: "single", entity_type: null, layout: "left_panel_narrow", width_ratio: null, height_ratio: null, maximized: false, chromeless: false, empty_shell: true, headless: false, html_path: null, fetch: null, actions: [] },
    agent_detail: { title: "Facility Details", width: 460, height: 520, resizable: true, policy: "single_per_entity", entity_type: "agent", layout: "right_panel", width_ratio: null, height_ratio: null, maximized: false, chromeless: false, empty_shell: false, headless: false, html_path: null, fetch: null, actions: [] },
  };
  await openWindow({ window_type: "path_build", entity: null, params: null });
  await openWindow({ window_type: "agent_detail", entity: { type: "agent", id: "1" }, params: null });
  const pathBuild = [...state.openWindows.values()].find((w) => w.windowType === "path_build")!;
  const agentDetail = [...state.openWindows.values()].find((w) => w.windowType === "agent_detail")!;
  assert.equal(host.rect(pathBuild.label)?.y, monitor.y + barHeight + 8);
  assert.equal(host.rect(agentDetail.label)?.y, monitor.y + barHeight + 8);
  closeWindowByLabel(pathBuild.label);
  closeWindowByLabel(agentDetail.label);
  host.hide("tutorial");
  layoutHudWindows(null, null);
  assert.equal(host.rect("citizen-voice")?.y, monitor.y + 8);
  assert.equal(host.rect("epoch-result-card")?.y, monitor.y + 8);

  // Session load skips duplicate /validation, keeps Tips reusable (hidden) on failure, and restores the caller popup.
  prewarmPopups();
  assert.ok(host.hasWindow("tips") && !host.isVisible("tips"), "tips window is prewarmed hidden");
  state.registry.save_list = { title: "Load", width: 800, height: 600, resizable: false, policy: "single", entity_type: null, layout: "default", width_ratio: null, height_ratio: null, maximized: false, chromeless: true, empty_shell: false, headless: false, html_path: null, fetch: null, actions: [] };
  await openWindow({ window_type: "save_list", entity: null, params: null });
  const saveList = [...state.openWindows.values()].find((w) => w.windowType === "save_list")!;
  popupRendered(saveList.label, saveList.openSeq);
  assert.ok(host.isVisible(saveList.label));
  markGraphicLoaded();
  const loadRequests: [string, string][] = [];
  let failLoad = true;
  const origLoadFetch = globalThis.fetch;
  globalThis.fetch = async (input, init) => {
    const u = new URL(String(input));
    loadRequests.push([init?.method ?? "GET", u.pathname]);
    if (u.pathname === "/api/v1/system/version") return Response.json({ core_version: "1.0.0" });
    if (u.pathname === "/api/v1/sessions" && init?.method === "POST") {
      return failLoad
        ? Response.json({ code: "SAVE_CORRUPT", params: {} }, { status: 422 })
        : Response.json({ success: true });
    }
    return Response.json({});
  };
  try {
    await assert.rejects(() => Promise.resolve(runCommand(saveList.label, "start_load_game", { saveId: "bad-save", acceptBalanceChange: true })));
    assert.ok(!loadRequests.some(([, path]) => path.includes("/validation")), "start_load_game must not call /validation again");
    assert.ok(host.hasWindow("tips") && !host.isVisible("tips"), "failed load hides Tips without destroying it");
    assert.equal(state.tipsVisible, false);
    assert.ok(!saveList.hidden && host.isVisible(saveList.label), "caller popup is restored on load failure");
    const seqAfterFailure = state.tipsShowSeq;

    failLoad = false;
    await runCommand(saveList.label, "start_load_game", { saveId: "good-save", acceptBalanceChange: true });
    assert.ok(host.isVisible("tips") && state.tipsVisible, "subsequent load reuses and shows Tips");
    assert.equal(state.tipsShowSeq, seqAfterFailure + 1);
    assert.ok(saveList.hidden && !host.isVisible(saveList.label));
  } finally {
    globalThis.fetch = origLoadFetch;
  }
}
bgm.destroy();
layer.remove();
// ConfirmDialogWindow renders cancelLabel and falls back to the default cancel label when omitted.
if (mode === "first") {
  const i18n = i18next.createInstance();
  await i18n.init({ lng: "ja", fallbackLng: "ja", resources: { ja: { translation: { ...jaCommon, ...jaWindow } } } });
  const dialogHost = document.createElement("div");
  document.body.append(dialogHost);
  const root = createRoot(dialogHost);
  await act(async () => {
    root.render(
      <I18nextProvider i18n={i18n}>
        <ConfirmDialogWindow
          request={{ requestId: "r1", message: "確認テスト", confirmLabel: "はい", cancelLabel: "いいえ" }}
          onClose={() => {}}
        />
      </I18nextProvider>,
    );
    await tick();
  });
  const buttons = [...dialogHost.querySelectorAll("button")].map((b) => b.textContent);
  assert.deepEqual(buttons, ["いいえ", "はい"]);
  await act(async () => root.unmount());
  dialogHost.remove();
}

console.log("PASS: opening " + mode);
