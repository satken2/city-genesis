import assert from "node:assert/strict";
import React, { act } from "react";
import { createRoot } from "react-dom/client";
import { Window } from "happy-dom";
import { useTutorialGuide } from "../../src/tutorial/useTutorialGuide";
import { snapshot, GUIDE_OBSERVE } from "../../src/tutorial/bus";
import { DEFINITIONS } from "../../src/tutorial/definitions";
import { displayChanges, emit, fixture } from "./mock-runtime";
const browser = new Window();
for (const name of ["window", "document", "navigator", "localStorage"]) Object.defineProperty(globalThis, name, { configurable: true, value: name === "window" ? browser : (browser as any)[name] });
Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
let guide: ReturnType<typeof useTutorialGuide>;
function Harness({ scenario, step, save = "A" }: { scenario: string; step: number; save?: string }) { guide = useTutorialGuide(true, scenario, step, save, "http://test"); return null; }
const root = createRoot(document.createElement("div"));
const settle = async (fn: () => void | Promise<void>) => {
  await act(async () => { await fn(); });
  await act(async () => { await new Promise(r => setTimeout(r, 10)); });
};
const observation = async (data: object) => { const current = snapshot()!; await settle(() => emit(GUIDE_OBSERVE, { runId: current.runId, revision: current.revision, ...data })); };
await settle(() => root.render(<Harness scenario="controls" step={15} />));
assert.equal(guide!.ready, true, JSON.stringify({ guide, snapshot: snapshot() })); assert.equal(snapshot()?.phaseId, "open");
await observation({ label: "road", window: "path_build", visible: true, pathVariant: 201 });
assert.equal(snapshot()?.phaseId, "variant");
await observation({ pathVariant: 221 }); assert.equal(snapshot()?.phaseId, "start");
await observation({ pathShape: { selected_points: [[73, 0, 0]], phase: "placing" } }); assert.equal(snapshot()?.phaseId, "end");
await settle(() => emit("tutorial:window_visibility", { label: "road", window: "path_build", visible: false }));
assert.equal(snapshot()?.phaseId, "open");
await observation({ label: "road", window: "path_build", visible: true, pathVariant: 221 }); assert.equal(snapshot()?.phaseId, "start");
await observation({ pathShape: { selected_points: [[73, 0, 0], [73, 0, 210]], phase: "placing" } }); assert.equal(snapshot()?.phaseId, "finalize");
await settle(async () => { assert.equal(await guide!.check(), false); });
await observation({ pathShape: { selected_points: [[73, 0, 0], [73, 0, 210]], phase: "editing" } }); assert.equal(snapshot()?.phaseId, "confirm");
fixture.records.set("paths:9", { path_id: 9, path_variant: 221, start_point: [73, 0, 0], end_point: [73, 0, 210], curved: false, status: 3 });
await observation({ savedPaths: [9] });
await settle(() => emit("tutorial:window_visibility", { label: "road", window: "path_build", visible: false }));
assert.equal(snapshot()?.phaseId, "confirmed");
assert.equal(snapshot()?.world.path, undefined);
await settle(async () => { assert.equal(await guide!.check(), true); });
const former = snapshot()!;
await settle(() => root.render(<Harness scenario="controls" step={15} save="B" />));
assert.equal(snapshot()?.phaseId, "open");
await settle(() => emit(GUIDE_OBSERVE, { runId: former.runId, revision: former.revision, savedPaths: [999] }));
assert.equal(JSON.parse(localStorage.getItem("tutorial_runtime_v1:controls:B")!).bindings["controls.road"], undefined);
fixture.actions = 0; fixture.failAction = true;
// 失敗時のログをこのケースだけ抑え、例外を成功と取り違えないよう状態を確認する。
const log = console.error; console.error = () => {};
DEFINITIONS.controls.setup = [{ type: "scenarioAction", scenario: "controls", action: "baseline" }];
try { await settle(() => root.render(<Harness scenario="controls" step={4} save="C" />)); } finally { console.error = log; }
assert.equal(guide!.failed, true); assert.equal(guide!.ready, false); assert.equal(fixture.actions, 1);
await settle(() => guide!.retry());
assert.equal(guide!.failed, false); assert.equal(guide!.ready, true); assert.equal(fixture.actions, 2);
assert.deepEqual(snapshot()?.world.camera, DEFINITIONS.controls.steps[3].phases[0].world.camera, "phase camera reaches the snapshot");
delete DEFINITIONS.controls.setup;
localStorage.setItem("tutorial_runtime_v1:controls:incident", JSON.stringify({ bindings: { "support.road_accident": { kind: "paths", id: 17 } } }));
await settle(() => root.render(<Harness scenario="controls" step={6} save="incident" />));
for (const id of ["sanitation", "crime", "accident"]) {
  await settle(async () => { assert.equal(await guide!.advance(), true); });
  assert.equal(snapshot()?.phaseId, id);
}
assert.equal(snapshot()?.world.camera?.accidentPath, 17);
fixture.records.set("tutorial:1", { id: 1, checks: { expansion: false } });
await settle(() => root.render(<Harness scenario="controls" step={14} save="growth" />));
assert.equal(snapshot()?.world.camera, undefined, "keep the current view until a road is proposed");
await observation({ expansionBounds: [-220, -120, 20, 0] });
await observation({ label: "growth", window: "city_expansion_proposal", visible: true });
assert.equal(snapshot()?.phaseId, "proposal");
assert.deepEqual(snapshot()?.world.camera?.target, [-100, 1, -60]);
fixture.records.set("tutorial:1", { id: 1, checks: { expansion: true } });
await observation({ label: "growth", window: "city_expansion_proposal", visible: false });
assert.equal(snapshot()?.phaseId, "explain");
assert.deepEqual(snapshot()?.world.camera?.target, [-100, 1, -60]);
// 建て終えてパネルが閉じても、達成条件を満たしていれば「次へ」で進める(案内は最終段階のまま)。
fixture.records.set("tutorial:1", { id: 1, checks: { substation: true } });
await settle(() => root.render(<Harness scenario="controls" step={19} save="E" />));
await observation({ label: "construction", window: "building_construction", visible: false });
assert.equal(snapshot()?.phaseId, "select");
await settle(async () => { assert.equal(await guide!.check(), true); });
// 接続の確認のように、確認時の代行(beforeCheck)の後でしか達成しないステップも、パネルが閉じていて進める。
fixture.records.set("tutorial:1", { id: 1, checks: { grid: false } });
fixture.onAction = () => { fixture.records.set("tutorial:1", { id: 1, checks: { grid: true } }); };
fixture.actions = 0;
await settle(() => root.render(<Harness scenario="controls" step={20} save="F" />));
assert.equal(snapshot()?.phaseId, "open");
await settle(async () => { assert.equal(await guide!.check(), true); });
assert.ok(fixture.actions >= 1, "the commissioning action ran before the completion check");
// ページ送り: 「次へ」(advance)でフェーズが進み、最終ページでは false を返して達成確認(check)へ回る。
await settle(() => root.render(<Harness scenario="controls" step={1} save="G" />));
assert.equal(snapshot()?.phaseId, "role");
await settle(async () => { assert.equal(await guide!.advance(), true); });
assert.equal(snapshot()?.phaseId, "goal");
await settle(async () => { assert.equal(await guide!.advance(), true); });
assert.equal(snapshot()?.phaseId, "epoch");
await settle(async () => { assert.equal(await guide!.advance(), false); assert.equal(await guide!.check(), true); });
// complete の無いステップは、表示パネルを閉じても到達した段階から戻らず、閉じたまま「次へ」で進める。
const panelTourStep = {
  id: "test.panel_tour", legacyStep: 999,
  phases: [
    { id: "open", textKey: "test.open", ui: { policy: "highlight" as const, allow: ["hud.visibility"], highlight: ["hud.visibility"] }, world: { mode: "observe" as const }, until: { type: "window" as const, window: "display_options" } },
    { id: "tabs", textKey: "test.tabs", ui: { policy: "highlight" as const, allow: ["hud.visibility"], highlight: ["display.tabs"] }, world: { mode: "observe" as const }, until: { type: "page" as const, id: "test.tabs" } },
    { id: "modes", textKey: "test.modes", ui: { policy: "highlight" as const, allow: ["hud.visibility"], highlight: ["display.modes"] }, world: { mode: "observe" as const }, until: { type: "ack" as const } },
  ],
} satisfies (typeof DEFINITIONS.controls.steps)[number];
DEFINITIONS.controls.steps.push(panelTourStep);
await settle(() => root.render(<Harness scenario="controls" step={999} save="H" />));
assert.equal(snapshot()?.phaseId, "open");
await settle(async () => { assert.equal(await guide!.advance(), false); });
await settle(() => emit("tutorial:window_visibility", { label: "display", window: "display_options", visible: true }));
assert.equal(snapshot()?.phaseId, "tabs");
await settle(async () => { assert.equal(await guide!.advance(), true); });
assert.equal(snapshot()?.phaseId, "modes");
await settle(() => emit("tutorial:window_visibility", { label: "display", window: "display_options", visible: false }));
assert.equal(snapshot()?.phaseId, "modes", "closing the panel keeps the reached stage");
await settle(async () => { assert.equal(await guide!.check(), true); });
DEFINITIONS.controls.steps.pop();
// 水源の段階: 資源を表示して表示パネルを閉じても戻らず、開いた資源の詳細を閉じてからでも「次へ」で進める。
await settle(() => root.render(<Harness scenario="controls" step={23} save="I" />));
assert.equal(snapshot()?.phaseId, "open");
await settle(() => emit("tutorial:window_visibility", { label: "display", window: "display_options", visible: true }));
assert.equal(snapshot()?.phaseId, "show");
await settle(() => emit("tutorial:window_visibility", { label: "display", window: "display_options", visible: false }));
assert.equal(snapshot()?.phaseId, "show", "closing the display panel keeps the resource guidance");
await settle(async () => { assert.equal(await guide!.check(), false, "the resource detail has not been opened yet"); });
await settle(() => emit("tutorial:window_visibility", { label: "resource", window: "resource_detail", visible: true }));
await settle(() => emit("tutorial:window_visibility", { label: "resource", window: "resource_detail", visible: false }));
await settle(async () => { assert.equal(await guide!.check(), true, "the opened detail counts after it is closed"); });
fixture.onAction = undefined;

// 前のステップからブルドーザが有効なら、トグルを押し直さず次の案内に進める。
const bulldozerStep = {
  id: "test.bulldozer", legacyStep: 1000,
  phases: [
    { id: "enable", textKey: "test.enable", ui: { policy: "highlight", allow: [], highlight: [] }, world: { mode: "observe" }, until: { type: "hudMode", mode: "bulldozer" } },
    { id: "enabled", textKey: "test.enabled", ui: { policy: "highlight", allow: [], highlight: [] }, world: { mode: "observe" }, until: { type: "ack" } },
  ],
} satisfies (typeof DEFINITIONS.controls.steps)[number];
DEFINITIONS.controls.steps.push(bulldozerStep);
await settle(() => emit("session-state", { current_save_id: "I", session: { session_id: "first-city" } }));
await settle(() => emit("hud:mode_changed", { mode: "bulldozer" }));
await settle(() => root.render(<Harness scenario="controls" step={1000} save="I" />));
assert.equal(snapshot()?.phaseId, "enabled");
await settle(() => emit("session-state", { current_save_id: "J", session: { session_id: "second-city" } }));
await settle(() => root.render(<Harness scenario="controls" step={1000} save="J" />));
assert.equal(snapshot()?.phaseId, "enable");
DEFINITIONS.controls.steps.pop();
// 訪問先の住み替え、早すぎる再訪、退出後の達成保持を一つのセーブで確認する。
localStorage.setItem("tutorial_runtime_v1:controls:visit", JSON.stringify({ bindings: { "support.resident": { kind: "agents", id: 50 } } }));
fixture.records.set("agents:50", { parcel_id: 15 });
fixture.records.set("parcels:15", { center_point: [70, 20] });
const visit = (id: number, powered: boolean) => emit("interior:state", { kind: "household", active: true, reason: "entered", household_id: id, powered });
const leave = () => emit("interior:state", { kind: "household", active: false, reason: "exited" });
await settle(() => root.render(<Harness scenario="controls" step={18} save="visit" />));
assert.deepEqual(snapshot()?.world.markers, [[70, 0, 20]]);
const showAgent = (entity: number, visible = true) => observation({ label: "building", window: "agent_detail", entity, visible });
await showAgent(15);
assert.equal(guide!.textKey, "tutorial.controls.step18.description");
await showAgent(51);
assert.equal(snapshot()?.phaseId, "select");
await showAgent(50);
assert.equal(guide!.textKey, "tutorial.controls.step18.visit");
assert.deepEqual(snapshot()?.ui, { policy: "strict", allow: ["visit-home"], highlight: ["visit-home"] });
await settle(async () => { assert.equal(await guide!.check(), false); });
await showAgent(50, false);
assert.equal(snapshot()?.phaseId, "select");
assert.deepEqual(snapshot()?.world.markers, [[70, 0, 20]]);
await settle(() => visit(51, false));
await settle(leave);
await settle(async () => { assert.equal(await guide!.check(), false); });
await showAgent(50);
await showAgent(50, false);
await settle(() => visit(50, false));
assert.equal(guide!.visit?.powered, false);
assert.equal(snapshot()?.phaseId, "observed");
await settle(async () => { assert.equal(await guide!.check(), false); });
await settle(leave);
assert.equal(guide!.textKey, "tutorial.guide.homeDark");
assert.equal(snapshot()?.world.night, undefined);
await settle(async () => { assert.equal(await guide!.advance(), true); });
assert.equal(guide!.textKey, "tutorial.controls.step18.night");
assert.equal(snapshot()?.world.night, true);
await settle(async () => { assert.equal(await guide!.advance(), false); assert.equal(await guide!.check(), true); });
await settle(() => root.render(<Harness scenario="controls" step={22} save="visit" />));
await settle(() => visit(50, false));
await settle(leave);
await settle(async () => { assert.equal(await guide!.check(), false); });
fixture.records.set("agents:50", { parcel_id: 17 });
fixture.records.set("parcels:17", { center_point: [-14, 29] });
await settle(() => emit("epoch:executing", { executing: false }));
assert.deepEqual(snapshot()?.world.camera?.target, [-14, 7, 29]);
await settle(() => visit(50, true));
await settle(leave);
assert.equal(guide!.textKey, "tutorial.guide.homeLit");
await settle(async () => { assert.equal(await guide!.advance(), true); });
assert.equal(snapshot()?.world.night, true);
assert.deepEqual(snapshot()?.world.camera?.target, [-14, 8, 29]);
assert.equal(snapshot()?.world.markers, undefined);
await settle(async () => { assert.equal(await guide!.check(), true); });
// 検問所を見た後、編入ステップは対象ブロックの詳細開閉と完了判定に追従する。
fixture.records.set("tutorial:1", { id: 1, checks: { suburb_annexed: false } });
localStorage.setItem("tutorial_runtime_v1:controls:suburb", JSON.stringify({ bindings: { "lesson.suburb": { kind: "agents", id: 14 } }, setupDone: true }));
await settle(() => root.render(<Harness scenario="controls" step={28} save="suburb" />));
assert.equal(snapshot()?.phaseId, "checkpoint");
await settle(async () => { assert.equal(await guide!.check(), true); });
await settle(() => root.render(<Harness scenario="controls" step={29} save="suburb" />));
assert.equal(snapshot()?.phaseId, "open");
await observation({ label: "suburb", window: "suburb_detail", entity: 15, visible: true });
assert.equal(snapshot()?.phaseId, "open");
await observation({ label: "suburb", window: "suburb_detail", entity: 14, visible: true });
assert.equal(snapshot()?.phaseId, "annex");
await settle(async () => { assert.equal(await guide!.check(), false); });
await observation({ label: "suburb", window: "suburb_detail", entity: 14, visible: false });
assert.equal(snapshot()?.phaseId, "open");
fixture.records.set("tutorial:1", { id: 1, checks: { suburb_annexed: true } });
await settle(async () => { assert.equal(await guide!.check(), true); });
fixture.records.set("tutorial:1", { id: 1, checks: { intake: false } });
await settle(() => root.render(<Harness scenario="controls" step={24} save="water" />));
await observation({ label: "construction", window: "building_construction", visible: true });
assert.equal(snapshot()?.phaseId, "select");
await observation({ label: "construction", window: "building_construction", visible: false });
assert.deepEqual(displayChanges, [], "cancelling must leave resources visible");
await observation({ label: "construction", window: "building_construction", visible: true });
fixture.records.set("tutorial:1", { id: 1, checks: { intake: true } });
await observation({ label: "construction", window: "building_construction", visible: false });
assert.equal(snapshot()?.phaseId, "confirmed");
assert.deepEqual(displayChanges, [["resource", "hidden"]]);
await settle(async () => { assert.equal(await guide!.check(), true); });
await settle(() => root.render(<Harness scenario="controls" step={32} save="logo" />));
assert.deepEqual(displayChanges.at(-1), ["alert", "hidden"]);
await settle(() => emit("graphic-reconnected", {}));
assert.deepEqual(displayChanges.slice(1), [["alert", "hidden"], ["alert", "hidden"]]);
await settle(() => root.unmount());
assert.equal(snapshot()?.active, false);
await browser.happyDOM.close();
console.log("PASS: tutorial hook progression, close/reopen, observation steps keep reached stages, stale events, save isolation, setup retry and cleanup");
