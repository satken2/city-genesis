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
import { createStartupWindows } from "../../web/shell/windows";
import { loadSettings } from "../../web/shell/settings";
import { emit } from "../../web/shell/events";
import { STAGE_TITLE, getOpeningStage, showMenu, startWithoutOpening } from "../../web/shell/opening";
import { runCommand } from "../../web/shell/commands";
import { definition } from "../../web/shell/version";
import { endSession } from "../../web/shell/session";
import { state } from "../../web/shell/state";
import { PLAY_MODE_TUTORIAL } from "../../src/constants";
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
const actions: string[] = [];
bridge.attach((json: string) => {
  const message = JSON.parse(json);
  actions.push(message.payload?.action);
  if (message.payload?.action === "opening:stage") stages.push(message.payload.params.stage);
});
async function fromUnity(event: string, payload: unknown) {
  bridge.receive(JSON.stringify(makeEnvelope("unity", "tauri", event, payload)));
  await act(tick);
}
const ready = () => fromUnity("system:graphic_ready", { ...definition(), core_compatible: true });
const acknowledge = (stage: number) => fromUnity("opening:shown", { stage });
const menu = () => host.isVisible("topmenu");
const caption = () => host.isVisible("opening-caption");
const bgm = new BgmManager();
await tick();
showMenu();
assert.deepEqual(played, []);
assert.ok(!menu() && !caption(), "スプラッシュ中はどちらの窓も隠す");

if (mode === "no-graphic") {
  startWithoutOpening();
  assert.ok(menu() && !caption() && !loadSettings().first_launch_presented);
} else {
  await ready();
  assert.ok(!menu() && !caption());
  assert.deepEqual(stages, [STAGE_TITLE]);
  const titleState = await runCommand("topmenu", "get_topmenu_state", {}) as { active: boolean; openingStage: number | null };
  assert.deepEqual([titleState.active, titleState.openingStage], [false, STAGE_TITLE], "タイトル画面の裏で TopMenu が市長室を準備できる");

  if (mode === "returning" || mode === "legacy") {
    await acknowledge(STAGE_TITLE);
    assert.ok(!menu() && !caption(), "部屋のフェードイン完了まではメニュー操作を出さない");
    assert.deepEqual(stages, [STAGE_TITLE, -1]);
    await acknowledge(-1);
    assert.ok(menu() && !caption());
    assert.equal(getOpeningStage(), null);
    assert.deepEqual(played, []);

    // Reconnecting Unity while already in Menu skips the startup title screen.
    await ready();
    assert.deepEqual(stages, [STAGE_TITLE, -1, -1]);
    assert.ok(menu() && !caption());
  } else {
    await acknowledge(STAGE_TITLE);
    assert.ok(!menu() && !caption());
    assert.deepEqual(stages, [STAGE_TITLE, 0]);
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
    if (mode === "skip") {
      await click(".opening-skip");
      assert.deepEqual(stages, [STAGE_TITLE, 0, -1]);
    } else if (mode === "skip-waiting") {
      await click(".opening-next");
      await click(".opening-next");
      assert.deepEqual(stages, [STAGE_TITLE, 0, 1]);
      assert.equal(nextLabel(), jaCommon.common.loading, "次の景色の描画を待つ間は読み込み中と示す");
      await click(".opening-skip");
      assert.deepEqual(stages, [STAGE_TITLE, 0, 1, -1], "次の景色を待つ間もスキップできる");
      await acknowledge(1);
      assert.equal(getOpeningStage(), 0, "スキップ後に届いた場面の応答は捨てる");
    } else {
      const { welcome, mayorOffice, trophies, start } = jaWindow.opening;
      const captions = [[welcome], [mayorOffice, trophies]];
      for (const [stage, pages] of captions.entries()) {
        for (const [page, line] of pages.entries()) {
          assert.equal(nextLabel(), jaCommon.common.next);
          await click(".opening-next");
          assert.equal(surface.querySelector("p")?.textContent, line, "一度目のクリックで今の字幕を全文表示する");
          assert.equal(stages.length, stage + 2);
          assert.ok(!actions.includes("game:loading"));
          const isFinal = stage === captions.length - 1 && page === pages.length - 1;
          if (isFinal) {
            assert.equal(nextLabel(), start);
          } else {
            assert.equal(nextLabel(), jaCommon.common.next + " ▼");
          }
          if (page + 1 < pages.length) {
            await click(".opening-next");
            assert.equal(surface.querySelector("p")?.getAttribute("aria-label"), pages[page + 1]);
            assert.equal(stages.length, stage + 2, "同じ景色の字幕送りで場面を切り替えない");
          }
        }
        if (stage === captions.length - 1) {
          await click(".opening-next");
          assert.deepEqual(stages, [STAGE_TITLE, 0, 1, -1], "最後のボタンを押すと確認を挟まずメインメニューへ進む");
          const confirmDialogs = [...state.openWindows.values()].filter(w => w.windowType === "confirm_dialog" && !w.hidden);
          assert.equal(confirmDialogs.length, 0, "チュートリアル開始確認ダイアログを出さない");
          assert.ok(!menu());
          await acknowledge(-1);
          assert.ok(menu() && !caption());
          break;
        }
        await click(".opening-next");
        const next = stage + 1;
        assert.equal(stages.at(-1), next);
        assert.equal(nextLabel(), jaCommon.common.loading, "次の景色の描画を待つ間は読み込み中と示す");
        await click(".opening-next");
        assert.equal(stages.length, stage + 3, "重複クリックで場面を飛ばさない");
        await acknowledge(stage);
        assert.ok(!menu(), "前の場面からの遅延応答でメニューを出さない");
        assert.equal(getOpeningStage(), stage, "描画の応答前は現在の場面を維持する");
        await acknowledge(next);
      }
    }
    if (mode === "skip" || mode === "skip-waiting") {
      assert.ok(!menu());
      await acknowledge(-1);
      assert.ok(menu() && !caption());
    }
    assert.equal(getOpeningStage(), null);
    assert.deepEqual(played, []);
    await act(async () => root.unmount());
    surface.remove();
  }
}
if (mode === "first") {
  emit("settings-updated", { volumes: { master: 50, bgm: 40 } });
  await tick();
  for (const [month, track] of [[2, "02"], [3, "default"], [6, "06"], [8, "08"], [10, "10"], [11, "06"]] as const) {
    bgm.updateGameState(true, month);
    assert.match(played.at(-1)!.src, new RegExp("bgm-" + track + "-"));
  }
  assert.equal(played.at(-1)!.volume, .2);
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
  assert.match(played.at(-1)!.src, /bgm-12-/);
  assert.equal(played.at(-1)!.paused, false);

  // Returning to the top menu tears down HUD, tutorial, BGM, and Unity state without waiting for session polling.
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
  assert.ok(played.every(audio => audio.paused), "BGM stops immediately when returning to the top menu");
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
