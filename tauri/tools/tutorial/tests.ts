import assert from "node:assert/strict";
import { Window } from "happy-dom";
import { DEFINITIONS, validateDefinition } from "../../src/tutorial/definitions";
import { evaluate, execute, findPhase, entityId } from "../../src/tutorial/engine";
import { acceptSnapshot, allowsPathBody, snapshot } from "../../src/tutorial/bus";
import { findGuideTargets, installUiGuide } from "../../src/tutorial/dom";
import { createEnvironment } from "../../src/tutorial/environment";
import type { Action, Environment, Snapshot } from "../../src/tutorial/model";
import type { MasterData } from "../../src/types";
import { PATH_STREET } from "../../src/constants";
let checks = 0;
const check = (actual: unknown, expected: unknown, label: string) => { assert.deepEqual(actual, expected, label); checks++; };
const throws = (fn: () => void, label: string) => { assert.throws(fn, undefined, label); checks++; };
const rejects = async (fn: () => Promise<unknown>, label: string) => { await assert.rejects(fn, undefined, label); checks++; };
const fake = (): Environment => ({ bindings: {}, pendingCreates: {}, constants: { TUTORIAL_STREET: 221, STATUS_ACTIVE: 1, STATUS_CONSTRUCTING: 2, STATUS_SCHEDULED_CONSTRUCTION: 3 }, facts: { windows: {} }, read: async () => [], create: async () => 1, complete: async () => {}, reload: async () => {}, checkpoint: () => {}, assertCurrent: () => {} });
// 基本操作編の道路の段階。定義の検証は、この段階だけを持つ定義を土台にする。
const basic = DEFINITIONS.controls.steps.find(s => s.id === "controls.road")!;
const roadLesson = () => ({ ...structuredClone(DEFINITIONS.controls), steps: [structuredClone(basic)] });
const env = fake();
check(await findPhase(basic, env), 0, "open road panel first");
env.facts.windows.road = { visible: true, window: "path_build" };
check(await findPhase(basic, env), 1, "select variant next");
env.facts.pathVariant = 221;
check(await findPhase(basic, env), 2, "place start");
env.facts.pathShape = { phase: "placing", selected_points: [[-79, 0, 0]] };
check(await findPhase(basic, env), 3, "place end");
env.facts.pathShape = { phase: "placing", selected_points: [[-79, 0, 0], [-79, 0, -200]] };
check(await findPhase(basic, env), 4, "right-click confirmation follows left-click endpoint");
env.facts.pathShape = { phase: "editing", selected_points: [[-79, 0, 0], [-79, 0, -200]] };
check(await findPhase(basic, env), 5, "panel confirmation follows finalized shape");
env.facts.windows.road.visible = false;
check(await findPhase(basic, env), 0, "closing panel rewinds");
env.facts.windows.road.visible = true; delete env.facts.pathShape;
check(await findPhase(basic, env), 2, "cancel rewinds placement");
env.bindings["controls.road"] = { kind: "paths", id: 9 };
env.read = async () => [{ path_id: 9, path_variant: 221, start_point: [-79, 0, 0], end_point: [-79, 0, -200], curved: false, status: 1 }];
check(await findPhase(basic, env), 5, "saved road survives closed panel");
{
  const platforms = DEFINITIONS.mining.steps.find(s => s.id === "mining.platforms")!;
  const mining = fake();
  mining.facts.windows.panel = { visible: true, window: "path_build" };
  const phase = async () => platforms.phases[await findPhase(platforms, mining)];
  check([(await phase()).textKey, (await phase()).ui.policy], [platforms.phases[0].textKey, "strict"], "opening the panel keeps the card guide and locks other cards");
  mining.facts.pathVariant = 464;
  check((await phase()).id, "loading", "choosing the platform card moves on to placement");
  mining.facts.pathVariant = -1;
  check((await phase()).ui.policy, "strict", "going back to the cards restores the lock");
}
{
  const platforms = DEFINITIONS.scenario4.steps[0], metro = fake();
  const saved = { pf_town: false, pf_new: false };
  metro.read = async kind => kind === "tutorial" ? [{ checks: saved }] : [];
  const phase = async () => platforms.phases[await findPhase(platforms, metro)];
  check((await phase()).id, "open", "Metro opens the west platform panel first");
  metro.facts.windows.panel = { visible: true, window: "path_build" };
  metro.facts.pathVariant = 462;
  check((await phase()).id, "town", "462 enables west platform placement");
  saved.pf_town = true;
  check((await phase()).id, "new_variant", "saved west platform requires selecting the east variant");
  metro.facts.pathVariant = -1;
  check((await phase()).world.camera?.target, [400, 0, -20], "back keeps the camera at the east platform");
  metro.facts.windows.panel.visible = false; delete metro.facts.pathVariant;
  check((await phase()).id, "new_open", "closing after west completion asks to reopen at the east platform");
  metro.facts.windows.panel.visible = true;
  check((await phase()).id, "new_variant", "reopening selects the east platform card");
  check((await phase()).ui.allow.includes("path.variant:471"), true, "east selector allows 471");
  metro.facts.pathVariant = 471;
  check((await phase()).id, "new", "471 enables east platform placement");
  const east = await phase();
  const eastState: Snapshot = { active: true, runId: "metro", revision: 1, saveId: "Metro", scenario: "scenario4", stepId: platforms.id, phaseId: east.id, ui: east.ui, world: east.world };
  const eastPath = { path_variant: 471, curved: false, start_point: [360, 6, -20], end_point: [440, 6, -20] };
  check(allowsPathBody({ paths: [eastPath] }, eastState), true, "east platform accepts the required variant and endpoints");
  check(allowsPathBody({ paths: [{ ...eastPath, path_variant: 462 }] }, eastState), false, "east placement rejects the west variant");
  saved.pf_new = true; metro.facts.windows.panel.visible = false; delete metro.facts.pathVariant;
  check((await phase()).id, "new", "both saved platforms stay complete with the panel closed");
}
{
  const acquisition = DEFINITIONS.scenario4.steps[2], metro = fake();
  metro.facts.windows.panel = { visible: true, window: "path_build" };
  metro.facts.pathVariant = 421;
  check(acquisition.phases[await findPhase(acquisition, metro)].id, "start", "selecting the permitted railway enters acquisition placement");
  for (const [index, field, phaseId, variant] of [[1, "station_town", "new", 2001], [5, "road_track", "east", 421]] as const) {
    const step = DEFINITIONS.scenario4.steps[index], env = fake();
    env.read = async kind => kind === "tutorial" ? [{ checks: { [field]: true } }] : [];
    check(step.phases[await findPhase(step, env)].id, phaseId + "_open", "completed first segment resumes at the second segment");
    env.facts.windows.panel = { visible: true, window: "path_build" };
    check(step.phases[await findPhase(step, env)].id, phaseId + "_variant", "reopened second segment asks for its variant");
    env.facts.pathVariant = variant;
    check(step.phases[await findPhase(step, env)].id, phaseId, "second segment can be placed after selecting its variant");
  }
}
{
  const stations = DEFINITIONS.scenario4.steps[1];
  for (const [id, west, east] of [["town", -240, -140], ["new", 360, 440]] as const) {
    const phase = stations.phases.find(p => p.id === id)!;
    const [a, b] = phase.world.markers!;
    check(a[0] === b[0] && west < a[0] && a[0] < east && a[2] < -20 && b[2] > -20, true, "station markers cross the platform at a right angle");
    const span = Math.hypot(b[0] - a[0], b[2] - a[2]);
    check(span <= 18 && Math.abs((a[2] + b[2]) / 2 + 20) < 0.01, true, "station entrances stay just outside the 16m platform, centered on its tracks");
    check(phase.world.path!.radius * 2 < span, true, "station endpoint circles do not overlap");
    const state: Snapshot = { active: true, runId: "metro-station", revision: 1, saveId: "Metro", scenario: "scenario4", stepId: stations.id, phaseId: id, ui: phase.ui, world: phase.world };
    const path = { path_variant: 2001, curved: false, start_point: a, end_point: b };
    check(allowsPathBody({ paths: [path] }, state), true, "station placement accepts the short guided crossing");
    check(allowsPathBody({ paths: [{ ...path, start_point: [a[0], 0, -40], end_point: [b[0], 0, 20] }] }, state), false, "station placement rejects an unnecessarily long crossing");
  }
}
env.bindings["support.housing.building"] = { kind: "agents", id: 30 };
env.facts.windows.detail = { visible: true, window: "agent_detail", entity: 31 };
const house = { type: "window" as const, window: "agent_detail", target: "support.housing.building" };
check(await evaluate(house, env), false, "wrong house cannot pass");
env.facts.windows.detail.entity = 30;
check(await evaluate(house, env), true, "exact house detail passes");
env.facts.windows.detail.visible = false;
check(await evaluate(house, env), false, "hidden detail cannot pass");
check(entityId({ agent_id: 30, parcel_id: 4, zone_id: 2 }, "buildings"), 30, "entity ID is resource-specific");
env.read = async (kind, id) => kind === "buildings" ? id ? [{ agent_id: 30, parcel_id: 4, variant: 1 }] : [{ agent_id: 30, variant: 1 }] : [];
check(await evaluate({ type: "entity", resource: "buildings", where: [{ field: "parcel_id", equals: 4 }], bind: "found" }, env), true, "missing list fields are read from detail");
check(env.bindings.found.id, 30, "detail condition binds correct ID");
env.bindings.original = { kind: "zones", id: 2 };
env.read = async () => [{ path_id: 5, zone_id: 2 }];
const split = { type: "entity" as const, resource: "paths" as const, where: [{ field: "zone_id", greaterThan: 0 }, { field: "zone_id", notEquals: { $ref: "original" } }] };
check(await evaluate(split, env), false, "notEquals rejects the bound value");
env.read = async () => [{ path_id: 5, zone_id: 7 }];
check(await evaluate(split, env), true, "notEquals accepts another value");
env.read = async (_kind, id) => id ? [{ path_id: 5 }] : [{ path_id: 5 }];
check(await evaluate(split, env), false, "notEquals does not accept a missing field");
env.read = async (kind, id) => kind === "agents" ? [{ infra_node_id: id }] : [{ start_node_id: 1, end_node_id: 2 }, { start_node_id: 3, end_node_id: 4 }];
env.bindings.a = { kind: "agents", id: 1 }; env.bindings.b = { kind: "agents", id: 4 };
const connected = { type: "connected" as const, from: "a", to: "b", terminal: "infra_node_id", where: [] };
check(await evaluate(connected, env), false, "separate incident edges are not a connected route");
env.read = async (kind, id) => kind === "agents" ? [{ infra_node_id: id }] : [{ start_node_id: 1, end_node_id: 2 }, { start_node_id: 2, end_node_id: 4 }];
check(await evaluate(connected, env), true, "connected route passes");
const setup = fake(); let creates = 0, completions = 0, failComplete = true;
setup.create = async () => ++creates; setup.read = async () => [{ path_id: 1 }];
setup.complete = async () => { completions++; if (failComplete) throw new Error("HTTP failure"); };
const actions: Action[] = [{ type: "create", resource: "paths", bind: "road", body: {} }, { type: "completeConstruction", target: "road" }];
await rejects(() => execute(actions, setup), "action failure propagates");
failComplete = false; await execute(actions, setup);
check(creates, 1, "retry does not duplicate completed creation"); check(completions, 2, "failed idempotent completion is retried");
const uncertain = fake(); uncertain.create = async () => { throw new Error("connection lost after POST"); };
await rejects(() => execute(actions, uncertain), "unknown POST outcome stops setup");
uncertain.create = async () => { throw new Error("must not POST again"); };
await rejects(() => execute(actions, uncertain), "unknown creation is not blindly retried");
check(uncertain.pendingCreates.road, true, "unknown creation is journaled");
const state: Snapshot = { active: true, runId: "test1", revision: 1, saveId: "A", scenario: "controls", stepId: basic.id, phaseId: "start", ui: basic.phases[2].ui, world: { ...basic.phases[2].world, path: { ...basic.phases[2].world.path!, variant: 221 } } };
const body = { paths: [{ path_variant: 221, curved: false, start_point: [-79, 0, 0], end_point: [-79, 0, -200] }] };
check(allowsPathBody(body, state), true, "exact path accepted");
for (const bad of [{ path_variant: 201 }, { curved: true }, { end_point: [-38, 0, -180] }, { end_point: [-40, 1, -180] }, { waypoints: [[0, 0, 0]] }, { start_control: [0, 0, 0] }, { embankment_heights: [1, 0] }, { follow_terrain: false }]) check(allowsPathBody({ paths: [{ ...body.paths[0], ...bad }] }, state), false, `reject ${JSON.stringify(bad)}`);
check(allowsPathBody(body, { ...state, world: { mode: "blocked" } }), false, "blocked phase rejects submit");
check(allowsPathBody({ arbitrary: true }, null), true, "normal gameplay unrestricted");
acceptSnapshot(state); acceptSnapshot({ ...state, revision: 0, active: false });
check(snapshot()?.active, true, "old revision ignored");
acceptSnapshot({ ...state, runId: "test2" }); acceptSnapshot({ ...state, revision: 2, active: false });
check(snapshot()?.runId, "test2", "old run cleanup cannot clear new run");
acceptSnapshot({ ...state, runId: "test2", revision: 2, active: false }); acceptSnapshot({ ...state, runId: "test2", revision: 3 });
check(snapshot()?.active, false, "retired run cannot reactivate");
for (const mutate of [
  (d: any) => d.steps[0].phases[0].ui.allow.push("unknown"),
  (d: any) => d.steps[0].phases[0].ui.highlight.push("hud.road:1"),
  (d: any) => d.steps[0].phases[0].ui.highlight.push("path.variant:street"),
  (d: any) => d.steps[0].phases[0].ui.highlight.push("path.variant:"),
  (d: any) => d.steps[0].phases[0].world.path.variant = { $constant: "TYPO" },
  (d: any) => d.steps[0].complete.target = "typo",
  (d: any) => d.steps[0].phases[0].world.path.points[1] = d.steps[0].phases[0].world.path.points[0],
  (d: any) => d.steps[0].phases[0].ui.allow.push("window.path_build"),
  (d: any) => d.steps.push(d.steps[0]),
  (d: any) => d.steps[0].phases[0].world.camera = { target: [0, 0, 0], distance: 300, yaw: 0, pitch: 0 },
  (d: any) => d.steps[0].phases[0].world.camera = { target: [0, 0], distance: 300, yaw: 0, pitch: 45 },
  (d: any) => d.terrainMap = "flat",
  (d: any) => d.id = "",
]) { const d = roadLesson(); mutate(d); throws(() => validateDefinition(d), "invalid definition rejected"); }
{ const d = roadLesson(); d.steps[0].phases[0].world.path!.points[0][1] = 10; validateDefinition(d); checks++; }
{
  // 高架の道路は、始終点の高さ(地面からの相対Y)を定義に書いて敷く。
  const bridge = DEFINITIONS.marine.steps.find(s => s.id === "marine.bridge")!, road = fake();
  const phaseId = async () => bridge.phases[await findPhase(bridge, road)].id;
  check(await phaseId(), "open", "bridge opens the road panel first");
  road.facts.windows.road = { visible: true, window: "path_build" };
  check(await phaseId(), "variant", "bridge selects the suspension bridge next");
  road.facts.pathVariant = 254;
  check(await phaseId(), "start", "bridge places the start");
  road.facts.pathShape = { phase: "placing", selected_points: [[-1251.364, 40, 451.66]] };
  check(await phaseId(), "end", "bridge places the end");
  road.facts.pathShape = { phase: "placing", selected_points: [[-1251.364, 40, 451.66], [-1167.776, 40, -1178.141]] };
  check(await phaseId(), "finalize", "bridge finalizes the shape by right-click");
  road.facts.pathShape = { phase: "editing", selected_points: [[-1251.364, 40, 451.66], [-1167.776, 40, -1178.141]] };
  check(await phaseId(), "confirm", "bridge confirms in the panel");
  delete road.facts.pathShape; road.bindings["marine.bridge"] = { kind: "paths", id: 9 }; road.read = async () => [{ checks: { bridge: true } }];
  check(await phaseId(), "confirm", "saved bridge survives the reset editor");
  const place = bridge.phases.find(p => p.id === "start")!;
  const guided: Snapshot = { ...state, scenario: "marine", stepId: bridge.id, phaseId: "start", ui: place.ui, world: place.world };
  const line = { path_variant: 254, curved: false, start_point: [-1251.364, 40, 451.66], end_point: [-1167.776, 40, -1178.141] };
  check(allowsPathBody({ paths: [line] }, guided), true, "elevated path accepted at the guided height");
  for (const bad of [{ start_point: [-1251.364, 0, 451.66] }, { end_point: [-1167.776, 39, -1178.141] }, { embankment_heights: [0, 1] }]) check(allowsPathBody({ paths: [{ ...line, ...bad }] }, guided), false, `reject ${JSON.stringify(bad)}`);
}
{ const d = structuredClone(DEFINITIONS.controls); d.steps.find(s => s.id === "controls.house")!.phases[0].until = { type: "window", window: "agent_detail", target: "support.housing.building" }; validateDefinition(d); checks++; }
{ const d = structuredClone(DEFINITIONS.controls); d.steps.find(s => s.id === "controls.house")!.phases[0].until = { type: "window", window: "agent_detail", target: "house" }; throws(() => validateDefinition(d), "only core targets may be referenced without a local binding"); }
{
  // 基本操作編の建物は、アイコンでパネルを開く段階のあと、パネル内の必要な操作だけを許す段階へ進む。
  for (const [id, window, panel, allowed] of [
    ["controls.home", "building_construction", "select", ["building.category:1", "building.variant:2001", "building.confirm"]]] as const) {
    const step = DEFINITIONS.controls.steps.find(s => s.id === id)!, shown = fake();
    const phase = async () => step.phases[await findPhase(step, shown)];
    check([(await phase()).id, (await phase()).ui.policy], ["open", "strict"], `${id}: the icon opens the panel first`);
    shown.facts.windows.panel = { visible: true, window };
    check([(await phase()).id, (await phase()).ui.policy], [panel, "strict"], `${id}: the open panel offers only the guided controls`);
    for (const target of allowed) check((await phase()).ui.highlight.includes(target) && (await phase()).ui.allow.includes(target), true, `${id}: ${target} is highlighted and allowed`);
    shown.facts.windows.panel.visible = false;
    check((await phase()).id, "open", `${id}: closing the panel rewinds`);
  }
  // 基本操作編の地区の段階: 地区編集ウィンドウを開くまでは町の全景でボタンを案内し、開いたらマーカーの道路へカメラが寄り、ツールの「新規地区」と塗り方の「道路単位」を強調する。
  const zoning = DEFINITIONS.controls.steps.find(s => s.id === "controls.zone_split")!, editor = fake();
  const now = async () => zoning.phases[await findPhase(zoning, editor)];
  check((await now()).id, "enter", "district guide starts before the zone editor opens");
  editor.facts.windows.detail = { visible: true, window: "zone_detail" };
  check((await now()).id, "enter", "another window does not count");
  editor.facts.windows.zone = { visible: true, window: "zone_edit" };
  check([(await now()).id, (await now()).world.markers], ["create", [[-79, 0, -100]]], "opening the zone editor moves on and shows the road marker");
  check((await now()).world.camera!.distance < zoning.phases[0].world.camera!.distance, true, "the camera approaches the marker");
  check((await now()).ui.highlight, ["zone_edit.tool:create", "zone_edit.mode:road"], "the new-district tool and the street-side brush are highlighted");
  editor.facts.windows.zone.visible = false;
  check((await now()).id, "enter", "closing the zone editor rewinds");
  check(await evaluate({ type: "hudMode", mode: "bulldozer" }, editor), false, "hudMode is false in the normal state");
  for (const target of ["parcel.mode:along_path", "parcel.confirm", "building.back", "building.cancel", "building.confirm"]) {
    const d = roadLesson(); d.steps[0].phases[0].ui.highlight.push(target); validateDefinition(d); checks++;
  }
  for (const target of ["parcel.mode:1", "parcel.mode:Along", "parcel.mode:", "path.variant:along_path", "parcel.confirm:1"]) {
    const d = roadLesson(); d.steps[0].phases[0].ui.highlight.push(target); throws(() => validateDefinition(d), `${target} is rejected`);
  }
}
{
  // 建物を建て終えてパネルが閉じても、案内は「パネルを開く段階」へ巻き戻らず最終段階のままにする。
  const home = DEFINITIONS.controls.steps.find(s => s.id === "controls.home")!, built = fake();
  built.constants.VARIANT_APARTMENT = 2001;
  built.bindings["support.housing.building"] = { kind: "agents", id: 30 };
  check(await findPhase(home, built), 0, "no building yet: the panel has to be opened first");
  built.read = async () => [{ agent_id: 31, variant: 2001, status: 3 }];
  check(await findPhase(home, built), 1, "a placed building keeps the last phase after the panel closes");
  built.bindings = {};
  check(await findPhase(home, built), 0, "a condition that cannot be judged yet counts as not achieved");
}
{
  // 建物・道路・公共交通の種別を選ばせるステップは、どの段階も strict にして、案内した操作以外を押せなくする。
  const selecting = /^(building.(category|variant)|path.(type|variant)|transit.(new|type))(:|$)/;
  const covers = (allow: string[], target: string) => allow.includes(target) || allow.includes(target.split(":")[0]);
  let selectingSteps = 0;
  for (const [name, definition] of Object.entries(DEFINITIONS)) for (const step of definition.steps) {
    if (!step.phases.some(p => [...p.ui.allow, ...p.ui.highlight].some(t => selecting.test(t)))) continue;
    selectingSteps++;
    for (const phase of step.phases) {
      check([name, step.id, phase.id, phase.ui.policy], [name, step.id, phase.id, "strict"], "a selection step is strict in every phase");
      check(phase.ui.highlight.filter(t => !t.startsWith("hud.") && !covers(phase.ui.allow, t)), [], `${step.id}/${phase.id}: highlighted controls are allowed`);
    }
  }
  check(selectingSteps >= 33, true, "every building, path and transit selection step was covered");
}
const browser = new Window();
for (const key of ["document", "Element", "HTMLElement", "KeyboardEvent", "MutationObserver", "CSS"]) Object.assign(globalThis, { [key]: (browser as any)[key] });
if (!(globalThis as any).CSS?.escape) Object.assign(globalThis, { CSS: { escape: (value: string) => value.replace(/([^\w-])/g, "\\$1") } });
document.body.innerHTML = '<div class="titlebar"><button id="close">×</button></div><button id="road">Road</button><button id="other">Other</button><button id="existing" inert>Inert</button><button data-guide="path.confirm"><span>Confirm</span></button>';
let clicks = 0; document.body.addEventListener("click", () => clicks++);
const other = document.getElementById("other") as HTMLElement;
const cleanup = installUiGuide({ policy: "strict", allow: ["path.confirm"], highlight: ["path.confirm"] }, "path_build");
other.dispatchEvent(new browser.MouseEvent("click", { bubbles: true, cancelable: true }) as unknown as Event);
check(clicks, 0, "capture blocks unrelated click");
document.querySelector("span")!.dispatchEvent(new browser.MouseEvent("click", { bubbles: true }) as unknown as Event);
check(clicks, 1, "nested element of allowed button works");
check((document.getElementById("close") as HTMLElement).inert, false, "close remains available");
check(other.inert, true, "keyboard focus excluded via inert");
check(document.querySelector("[data-tutorial-highlight]")?.getAttribute("data-guide"), "path.confirm", "ordered anchor highlighted");
const appended = document.createElement("button"); document.body.append(appended); await new Promise(r => setTimeout(r, 0));
check(appended.inert, true, "late-mounted controls gated");
cleanup(); check(other.inert, false, "cleanup restores interaction"); check((document.getElementById("existing") as HTMLElement).inert, true, "existing inert preserved");
const related = installUiGuide({ policy: "related", allow: ["window.path_build"], highlight: [] }, "path_build"); check(other.inert, false, "related allows selected window"); related();
const highlight = installUiGuide({ policy: "highlight", allow: [], highlight: ["hud.road"] }, "display_options"); check(other.inert, false, "highlight allows other operations"); highlight();
const road = document.getElementById("road") as HTMLElement;
const cockpitExplain = installUiGuide({ policy: "highlight", allow: [], highlight: ["hud.road"] }, "cockpit");
clicks = 0;
road.dispatchEvent(new browser.MouseEvent("click", { bubbles: true, cancelable: true }) as unknown as Event);
check([other.inert, road.inert, road.hasAttribute("data-tutorial-highlight"), clicks], [true, true, true, 0], "cockpit highlights without allowing clicks when allow is empty");
cockpitExplain();
const cockpitAllow = installUiGuide({ policy: "highlight", allow: ["hud.road"], highlight: ["hud.road"] }, "cockpit");
check([other.inert, road.inert, road.hasAttribute("data-tutorial-highlight")], [true, false, true], "cockpit allows buttons explicitly listed in allow");
cockpitAllow();
const menu = installUiGuide({ policy: "highlight", allow: ["hud.other"], highlight: ["hud.road"] }, "icon-panel");
check([road.inert, road.hasAttribute("data-tutorial-highlight"), other.inert, (document.getElementById("close") as HTMLElement).inert], [true, true, false, false], "icon panel allows only buttons listed in allow while highlighting explained ones");
menu();
const menuOnly = installUiGuide({ policy: "highlight", allow: [], highlight: ["hud.road"] }, "icon-panel");
check([road.inert, road.hasAttribute("data-tutorial-highlight"), other.inert], [true, true, true], "icon panel blocks buttons during highlight-only explanation");
menuOnly();
{
  // Display tray buttons share data-guide="hud.displayTray" with per-layer data-guide-value so HudGuide still locates the whole tray while tutorial steps can allow and highlight a single button.
  document.body.innerHTML = '<div class="hud-panel display-tray"><button id="display_tray_building" data-guide="hud.displayTray" data-guide-value="building"></button><button id="display_tray_district" data-guide="hud.displayTray" data-guide-value="district"></button><button id="display_tray_plan" data-guide="hud.displayTray" data-guide-value="plan"></button></div>';
  check(findGuideTargets("hud.displayTray").length, 3, "HudGuide still locates every button in the display tray");
  const trayButtons = () => [...document.querySelectorAll<HTMLButtonElement>("button")];
  const trayLocked = installUiGuide({ policy: "highlight", allow: [], highlight: [] }, "display-tray");
  check(trayButtons().map(b => b.inert), [true, true, true], "display tray blocks buttons during highlight-only explanation");
  trayLocked();
  const districtDetail = DEFINITIONS.controls.steps.find(s => s.id === "controls.zone_detail")!;
  check(districtDetail.phases[0].ui, { policy: "strict", allow: ["hud.displayTray:district"], highlight: ["hud.displayTray:district"] }, "the district detail step highlights and allows only the display-tray district button");
  const trayDistrict = installUiGuide(districtDetail.phases[0].ui, "display-tray");
  check(trayButtons().map(b => [b.inert, b.hasAttribute("data-tutorial-highlight")]), [[true, false], [false, true], [true, false]], "the district detail step highlights and unlocks only the district tray button");
  trayDistrict();
  const summary = DEFINITIONS.controls.steps.find(s => s.id === "controls.summary")!;
  check([summary.legacyStep, summary.phases[0].world.markers, summary.phases[0].world.camera], [37, undefined, undefined], "summary step shows no marker and does not move the camera");
  // 郊外住宅地への接続・編入ステップ: 道路接続は延ばした道路の先端から出入口までを誘導し、編入段階は対象ブロックの詳細で編入ボタンだけを許可・強調する。
  const suburbRoad = DEFINITIONS.controls.steps.find(s => s.id === "controls.suburb_road")!;
  const suburbRoadPhase = suburbRoad.phases.find(p => p.id === "start")!;
  const suburbRoadState: Snapshot = { ...state, stepId: suburbRoad.id, phaseId: "start", ui: suburbRoadPhase.ui, world: { ...suburbRoadPhase.world, path: { ...suburbRoadPhase.world.path!, variant: 221 } } };
  check(allowsPathBody({ paths: [{ path_variant: 221, curved: false, start_point: [-79, 0, -200], end_point: [-79, 0, -260] }] }, suburbRoadState), true, "suburb road accepts the guided segment from the street end to the entrance");
  check(allowsPathBody({ paths: [{ path_variant: 221, curved: false, start_point: [-79, 0, -200], end_point: [-79, 0, -280] }] }, suburbRoadState), false, "suburb road rejects endpoints outside the entrance");
  const suburbAnnex = DEFINITIONS.controls.steps.find(s => s.id === "controls.suburb_annex")!;
  const suburbEnv = fake();
  suburbEnv.bindings["lesson.suburb_south"] = { kind: "agents", id: 14 };
  check(suburbAnnex.phases[await findPhase(suburbAnnex, suburbEnv)].id, "open", "suburb annexation waits for suburb_detail first");
  suburbEnv.facts.windows.suburb = { visible: true, window: "suburb_detail", entity: 15 };
  check(suburbAnnex.phases[await findPhase(suburbAnnex, suburbEnv)].id, "open", "another suburb block does not open the annex phase");
  suburbEnv.facts.windows.suburb.entity = 14;
  check(suburbAnnex.phases[await findPhase(suburbAnnex, suburbEnv)].id, "annex", "target suburb detail advances to the annex button");
  document.body.innerHTML = '<div class="suburb-detail"><input id="rename"><button data-guide="suburb.annex">Annex</button></div>';
  const releaseSuburb = installUiGuide(suburbAnnex.phases[1].ui, "suburb_detail");
  check([(document.getElementById("rename") as HTMLElement).inert, document.querySelector<HTMLElement>("[data-guide='suburb.annex']")!.inert, document.querySelector<HTMLElement>("[data-guide='suburb.annex']")!.hasAttribute("data-tutorial-highlight")], [true, false, true], "suburb annex phase allows and highlights only the annex button");
  releaseSuburb();
  suburbEnv.facts.windows.suburb.visible = false;
  suburbEnv.read = async () => [{ checks: { suburb_annexed: true } }];
  check(suburbAnnex.phases[await findPhase(suburbAnnex, suburbEnv)].id, "annex", "completed annexation stays at the last phase even if the panel closes");
}
{
  document.body.innerHTML = '<button data-guide="path.variant" data-guide-value="221">Street</button><button data-guide="path.variant" data-guide-value="222" disabled>Lane</button>'
    + '<button data-guide="building.variant" data-guide-value="1054">Solar</button><button data-guide="building.variant" data-guide-value="1062">Substation</button>';
  const lit = () => [...document.querySelectorAll("[data-tutorial-highlight]")].map(el => el.textContent);
  const cards = () => [...document.querySelectorAll<HTMLElement>("[data-guide='building.variant']")].map(el => el.inert);
  const generic = installUiGuide({ policy: "highlight", allow: [], highlight: ["path.variant"] }, "path_build");
  check(lit(), ["Street"], "cards that cannot be pressed are not highlighted");
  document.querySelector<HTMLButtonElement>("[data-guide-value='222']")!.disabled = false; await new Promise(r => setTimeout(r, 0));
  check(lit(), ["Street", "Lane"], "a card enabled later is highlighted");
  generic();
  const exact = installUiGuide({ policy: "highlight", allow: [], highlight: ["building.variant:1054"] }, "building_construction");
  check(lit(), ["Solar"], "a valued target highlights only its own card"); exact();
  const allowOne = installUiGuide({ policy: "strict", allow: ["building.variant:1062"], highlight: [] }, "building_construction");
  check(cards(), [true, false], "a valued target allows only its own card"); allowOne();
  const allowAll = installUiGuide({ policy: "strict", allow: ["building.variant"], highlight: [] }, "building_construction");
  check(cards(), [false, false], "a plain target covers every card of the name"); allowAll();
}
{
  // 区画作成パネル: 「道路沿いに作成」の方法と確定だけが押せて、他の方法・入力は押せない。
  document.body.innerHTML = '<div data-guide="parcel.mode" data-guide-value="along_path"><img alt="">Along</div><div data-guide="parcel.mode" data-guide-value="random">Random</div>'
    + '<input type="radio"><button data-guide="parcel.clear">Clear</button><button data-guide="parcel.confirm">Confirm</button>';
  const inert = () => [...document.querySelectorAll<HTMLElement>("[data-guide], input")].map(el => el.inert);
  const guide = installUiGuide({ policy: "strict", allow: ["parcel.mode:along_path", "parcel.clear", "parcel.confirm"], highlight: ["parcel.mode:along_path", "parcel.confirm"] }, "parcel_creation");
  check(inert(), [false, true, true, false, false], "only the guided parcel controls can be pressed");
  check([...document.querySelectorAll("[data-tutorial-highlight]")].map(el => el.textContent), ["Along", "Confirm"], "the guided tile and confirm button are highlighted");
  guide();
}
{
  // 運賃・運行間隔の入力欄のように data-guide を持つ枠は、枠だけを強調し、中のボタンと入力欄も押せる。
  document.body.innerHTML = '<div data-guide="transit.fare"><button>-</button><input><button>+</button></div><div data-guide="transit.headway"><button>-</button><input></div><button data-guide="transit.confirm">OK</button>';
  const guide = installUiGuide({ policy: "strict", allow: ["transit.fare", "transit.confirm"], highlight: ["transit.fare", "transit.confirm"] }, "transit_creation");
  check([...document.querySelectorAll("[data-tutorial-highlight]")].map(el => el.tagName + ":" + (el.getAttribute("data-guide") ?? "")), ["DIV:transit.fare", "BUTTON:transit.confirm"], "only the frame is highlighted, not the controls inside it");
  check([...document.querySelectorAll<HTMLElement>("button, input")].map(el => el.inert), [false, false, false, true, true, false], "controls inside an allowed frame stay usable and the others are blocked");
  guide();
}
for (const windowType of ["system-tray", "settings", "save_load", "save_list", "new_game", "credits", "confirm_dialog", "tutorial", "notification", "tips"]) {
  document.body.innerHTML = '<button id="settings">Settings</button><button id="save">Save</button><button id="reload">Reload</button><input><button disabled>Busy</button>';
  let handled = 0;
  const release = installUiGuide({ policy: "strict", allow: [], highlight: [] }, windowType);
  for (const button of document.querySelectorAll<HTMLButtonElement>("button:not(:disabled)")) {
    button.addEventListener("click", () => handled++);
    check(button.inert, false, `${windowType}: control stays focusable`);
    button.click();
  }
  check(handled, 3, `${windowType}: strict guide permits application controls`);
  check(document.querySelector<HTMLInputElement>("input")!.inert, false, `${windowType}: form fields stay usable`);
  check(document.querySelector<HTMLButtonElement>("button:disabled")!.disabled, true, `${windowType}: native busy state preserved`);
  release();
}
await browser.happyDOM.close();

// 実APIの道路応答から必要な項目を抜粋。curvedはJSONのbooleanではなく数値で届く。
const pathResponse = { path_id: 9, path_variant: 221, start_point: [-79, 0, 0], end_point: [-79, 0, -200], curved: 0, status: 3 };
const originalFetch = globalThis.fetch;
try {
  globalThis.fetch = async input => Response.json(String(input).endsWith("/paths") ? { paths: [pathResponse] } : pathResponse);
  const master = { paths: { 221: { type: PATH_STREET, lanes: 2, height_editable: false, frontage_allowed: true } } } as unknown as MasterData;
  const live = await createEnvironment("http://fixture", "A", { "controls.road": { kind: "paths", id: 9 } }, {}, { windows: {} }, master, () => {}, () => {});
  check(await evaluate(basic.complete!, live), true, "numeric straight-road API response passes completion");
  check((await live.read("paths"))[0].curved, false, "path list uses the same boolean normalization");
  check(await findPhase(basic, live), 5, "saved API road survives cleared editor facts");
  pathResponse.curved = 1;
  check(await evaluate(basic.complete!, live), false, "curved road remains rejected");
  pathResponse.curved = 0;
  pathResponse.end_point = [-39, 0, -180];
  check(await evaluate(basic.complete!, live), false, "wrong endpoint remains rejected after normalization");
} finally { globalThis.fetch = originalFetch; }

// 実HTTPでも同じアダプタを通す。専用のテスト都市を持つプロセスだけを指定する。
if (process.env.TUTORIAL_API_TEST_URL) {
  const base = process.env.TUTORIAL_API_TEST_URL;
  const master = { paths: (await (await fetch(`${base}/api/v1/master/paths`)).json()).paths, agents: (await (await fetch(`${base}/api/v1/master/agents`)).json()).agents } as MasterData;
  const live = await createEnvironment(base, "tutorial-qa-isolated", {}, {}, { windows: {} }, master, () => {}, () => {});
  live.reload = async () => {};
  check(typeof live.bindings["support.housing.building"]?.id, "number", "HTTP environment binds core-built targets");
  const wrongSession = await createEnvironment(base, "another-city", {}, {}, { windows: {} }, master, () => {}, () => {});
  await rejects(() => wrongSession.create("buildings", {}), "HTTP writes rejected for another save");
}
{
  const projects = fake();
  const status = { planned: false, land: false, parcel: false, hall: false };
  projects.read = async () => [{ checks: status }];
  const actions: string[] = [];
  projects.scenarioAction = async (scenario, action) => { actions.push(`${scenario}.${action}`); };
  const land = DEFINITIONS.marine.steps[1];
  await execute(land.beforeCheck!, projects);
  check(actions, ["marine.commission_grading"], "reclamation commissions through the core action before rechecking land");
  check(await evaluate(land.complete!, projects), false, "an unfinished reclamation remains incomplete after a refused early action");
  status.land = true;
  check(await evaluate(land.complete!, projects), true, "finished reclaimed land passes");
}
{
  const page = fake();
  check(await evaluate({ type: "page", id: "x" }, page), false, "a page is unsent at first");
  page.facts.pages = { x: true };
  check(await evaluate({ type: "page", id: "x" }, page), true, "a sent page passes");
  check(await evaluate({ type: "page", id: "y" }, page), false, "other pages stay unsent");
  const welcome = DEFINITIONS.controls.steps.find(s => s.id === "controls.welcome")!, view = fake(), panel = fake();
  view.facts.pages = {};
  check(await findPhase(welcome, view), 0, "the welcome tour starts at the first page");
  view.facts.pages["welcome.role"] = true;
  check(await findPhase(welcome, view), 1, "a sent page moves to the next phase");
  for (const phase of welcome.phases) if (phase.until.type === "page") view.facts.pages[phase.until.id] = true;
  check(await findPhase(welcome, view), welcome.phases.length - 1, "all pages sent stops at the last phase");
  delete view.facts.pages["welcome.role"];
  check(await findPhase(welcome, view), 0, "an unsent page holds the tour back");
  const windowPaged = {
    id: "test.window_page", legacyStep: 999,
    phases: [
      { id: "open", textKey: "test.open", ui: { policy: "highlight" as const, allow: ["hud.visibility"], highlight: ["hud.visibility"] }, world: { mode: "observe" as const }, until: { type: "window" as const, window: "display_options" } },
      { id: "tabs", textKey: "test.tabs", ui: { policy: "highlight" as const, allow: ["hud.visibility"], highlight: ["display.tabs"] }, world: { mode: "observe" as const }, until: { type: "page" as const, id: "test.tabs" } },
      { id: "modes", textKey: "test.modes", ui: { policy: "highlight" as const, allow: ["hud.visibility"], highlight: ["display.modes"] }, world: { mode: "observe" as const }, until: { type: "ack" as const } },
    ],
  };
  panel.facts.pages = { "test.tabs": true };
  check(await findPhase(windowPaged, panel), 0, "a window-gated tour waits for the panel to open");
  panel.facts.windows.display = { window: "display_options", visible: true };
  check(await findPhase(windowPaged, panel), 2, "an open panel with its page sent reaches the last phase");
  check(DEFINITIONS.controls.steps.filter(s => s.legacyStep <= 11).every(s => s.phases.every(p => p.ui.policy === "highlight" && p.ui.allow.length === 0 && p.world.mode === "observe")), true, "the opening explanations only observe and do not allow cockpit/icon clicks");
  check(DEFINITIONS.controls.steps.find(s => s.phases.some(p => p.ui.allow.includes("hud.execute")))?.id, "controls.expansion", "Start is first enabled during the expansion proposal step");
  // 街の紹介: 1か所ごとにカメラを動かし、最後の「次へ」で展示を片付けてから街づくりへ進む。アラートはターンの頭で消えるので、開始を許すより前に終える。
  const tour = DEFINITIONS.controls.steps.filter(s => s.id.startsWith("controls.tour_"));
  check(tour.map(s => s.legacyStep), [4, 5, 6, 7, 8, 9, 10, 11], "the tour comes before the first turn");
  check(tour.every(s => s.phases.every(p => p.world.camera)), true, "every stop of the tour moves the camera");
  check(tour.filter(s => s.beforeCheck || s.afterCheck).map(s => s.id), ["controls.tour_outskirts"], "only the end of the tour changes the city");
  check(tour[tour.length - 1].afterCheck, [
    { type: "scenarioAction", scenario: "controls", action: "remove_exhibits" }, { type: "reload" },
    { type: "scenarioAction", scenario: "controls", action: "expansion_proposals_on" },
  ], "the exhibits are removed before the city proposes an expansion");
  for (const mutate of [
    (d: any) => { d.steps[0].phases[d.steps[0].phases.length - 1].until = { type: "page", id: "last" }; },
    (d: any) => { d.steps[0].phases[1].until = d.steps[0].phases[0].until; },
    (d: any) => { d.steps[0].complete = { type: "page", id: "done" }; },
    (d: any) => { d.steps[0].phases[0].until = { type: "all", conditions: [{ type: "page", id: "a" }, { type: "ack" }] }; },
    (d: any) => { d.steps[0].phases[0].until = { type: "page" }; },
  ]) { const d = structuredClone(DEFINITIONS.controls); mutate(d); throws(() => validateDefinition(d), "invalid page usage rejected"); }
}
console.log(`PASS: ${checks} tutorial checks`);
