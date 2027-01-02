import assert from "node:assert/strict";
import { Window } from "happy-dom";
import { DEFINITIONS, validateDefinition } from "../../src/tutorial/definitions";
import { evaluate, execute, findPhase, entityId } from "../../src/tutorial/engine";
import { acceptSnapshot, allowsPathBody, finishedGuidedPath, snapshot } from "../../src/tutorial/bus";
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
env.facts.pathShape = { phase: "placing", selected_points: [[73, 0, 0]] };
check(await findPhase(basic, env), 3, "place end");
env.facts.pathShape = { phase: "placing", selected_points: [[73, 0, 0], [73, 0, 210]] };
check(await findPhase(basic, env), 4, "route suggestion follows both points");
env.facts.pathShape = { phase: "editing", selected_points: [[73, 0, 0], [73, 0, 210]] };
check(await findPhase(basic, env), 5, "panel confirmation follows the drawn route");
env.facts.windows.road.visible = false;
check(await findPhase(basic, env), 0, "closing panel rewinds");
env.facts.windows.road.visible = true; delete env.facts.pathShape;
check(await findPhase(basic, env), 2, "cancel rewinds placement");
env.bindings["controls.road"] = { kind: "paths", id: 9 };
env.read = async () => [{ path_id: 9, path_variant: 221, start_point: [73, 0, 0], end_point: [73, 0, 210], curved: false, status: 1 }];
check(await findPhase(basic, env), 6, "saved road survives closed panel");
{
  const powerline = DEFINITIONS.controls.steps.find(s => s.id === "controls.powerline")!, grid = fake();
  grid.facts.windows.panel = { visible: true, window: "path_build" };
  const phase = async () => powerline.phases[await findPhase(powerline, grid)];
  check([(await phase()).textKey, (await phase()).ui.policy], [powerline.phases[0].textKey, "strict"], "opening the panel keeps the card guide and locks other cards");
  grid.facts.pathVariant = 1101;
  check((await phase()).id, "draw", "choosing the power line card moves on to drawing");
  grid.facts.pathVariant = -1;
  check((await phase()).id, "variant", "going back to the cards restores the lock");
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
const state: Snapshot = { active: true, runId: "test1", revision: 1, saveId: "A", scenario: "controls", stepId: basic.id, phaseId: "start", ui: basic.phases[2].ui, world: { ...basic.phases[2].world, path: { ...basic.phases[2].world.path!, variant: 221, auto: undefined } } };
const body = { paths: [{ path_variant: 221, curved: false, start_point: [73, 0, 0], end_point: [73, 0, 210] }] };
check(allowsPathBody(body, state), true, "exact path accepted");
for (const bad of [{ path_variant: 201 }, { curved: true }, { end_point: [-38, 0, -180] }, { end_point: [-40, 1, -180] }, { waypoints: [[0, 0, 0]] }, { start_control: [0, 0, 0] }, { embankment_heights: [1, 0] }, { follow_terrain: false }]) check(allowsPathBody({ paths: [{ ...body.paths[0], ...bad }] }, state), false, `reject ${JSON.stringify(bad)}`);
// An automatic route is free between the guided ends, but the ends and variant are still checked.
const automatic: Snapshot = { ...state, world: { ...state.world, path: { ...state.world.path!, auto: true } } };
const route = { ...body.paths[0], curved: true, waypoints: [{ position: [100, 0, 90] }], follow_terrain: 1, grade_smoothness: 2 };
check(allowsPathBody({ paths: [route] }, automatic), true, "automatic route accepted");
for (const bad of [{ path_variant: 201 }, { end_point: [73, 0, 200] }]) check(allowsPathBody({ paths: [{ ...route, ...bad }] }, automatic), false, `reject automatic ${JSON.stringify(bad)}`);
check(allowsPathBody(body, { ...state, world: { mode: "blocked" } }), false, "blocked phase rejects submit");
check(allowsPathBody({ arbitrary: true }, null), true, "normal gameplay unrestricted");
acceptSnapshot(state); acceptSnapshot({ ...state, revision: 0, active: false });
check(snapshot()?.active, true, "old revision ignored");
for (const id of ["controls.road", "controls.powerline", "controls.pipeline"]) {
  const step = DEFINITIONS.controls.steps.find(s => s.id === id)!;
  const phase = step.phases.find(p => p.ui.allow.includes("path.confirm"))!;
  const guide = { ...state, stepId: id, phaseId: phase.id, ui: phase.ui, world: phase.world };
  check(finishedGuidedPath(guide, [1]), true, id + " closes on successful placement");
  check(finishedGuidedPath(guide, [1, 2]), true, id + " also closes after a split placement");
  check(finishedGuidedPath(guide, []), false, id + " stays open without a new path");
}
check(finishedGuidedPath(null, [1]), false, "normal construction keeps continuous placement");
check(finishedGuidedPath(state, [1]), false, "unrelated tutorial phases do not end placement");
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
  const guided: Snapshot = { ...state, world: { ...state.world, path: { ...state.world.path!, points: [[73, 40, 0], [73, 40, 210]] } } };
  const line = { path_variant: 221, curved: false, start_point: [73, 40, 0], end_point: [73, 40, 210] };
  check(allowsPathBody({ paths: [line] }, guided), true, "elevated path accepted at the guided height");
  for (const bad of [{ start_point: [73, 0, 0] }, { end_point: [73, 39, 210] }, { embankment_heights: [0, 1] }]) check(allowsPathBody({ paths: [{ ...line, ...bad }] }, guided), false, `reject ${JSON.stringify(bad)}`);
}
{ const d = structuredClone(DEFINITIONS.controls); d.steps.find(s => s.id === "controls.house")!.phases[0].until = { type: "window", window: "agent_detail", target: "support.housing.building" }; validateDefinition(d); checks++; }
{ const d = structuredClone(DEFINITIONS.controls); d.steps.find(s => s.id === "controls.house")!.phases[0].until = { type: "window", window: "agent_detail", target: "house" }; throws(() => validateDefinition(d), "only core targets may be referenced without a local binding"); }
{
  // 基本操作編の建物は、アイコンでパネルを開く段階のあと、パネル内の必要な操作だけを許す段階へ進む。
  for (const [id, window, panel, allowed] of [
    ["controls.substation", "building_construction", "select", ["building.category:7", "building.variant:1062", "building.confirm"]]] as const) {
    const step = DEFINITIONS.controls.steps.find(s => s.id === id)!, shown = fake();
    const phase = async () => step.phases[await findPhase(step, shown)];
    check([(await phase()).id, (await phase()).ui.policy], ["open", "strict"], `${id}: the icon opens the panel first`);
    shown.facts.windows.panel = { visible: true, window };
    check([(await phase()).id, (await phase()).ui.policy], [panel, "strict"], `${id}: the open panel offers only the guided controls`);
    for (const target of allowed) check((await phase()).ui.highlight.includes(target) && (await phase()).ui.allow.includes(target), true, `${id}: ${target} is highlighted and allowed`);
    shown.facts.windows.panel.visible = false;
    check((await phase()).id, "open", `${id}: closing the panel rewinds`);
  }
  check(await evaluate({ type: "hudMode", mode: "bulldozer" }, fake()), false, "hudMode is false in the normal state");
  for (const target of ["parcel.mode:along_path", "parcel.confirm", "building.back", "building.cancel", "building.confirm"]) {
    const d = roadLesson(); d.steps[0].phases[0].ui.highlight.push(target); validateDefinition(d); checks++;
  }
  for (const target of ["parcel.mode:1", "parcel.mode:Along", "parcel.mode:", "path.variant:along_path", "parcel.confirm:1"]) {
    const d = roadLesson(); d.steps[0].phases[0].ui.highlight.push(target); throws(() => validateDefinition(d), `${target} is rejected`);
  }
}
{
  // 建物を建て終えてパネルが閉じても、案内は「パネルを開く段階」へ巻き戻らず最終段階のままにする。
  const substation = DEFINITIONS.controls.steps.find(s => s.id === "controls.substation")!, built = fake();
  check(await findPhase(substation, built), 0, "no building yet: the panel has to be opened first");
  built.read = async () => [{ checks: { substation: true } }];
  check(await findPhase(substation, built), 1, "a placed building keeps the last phase after the panel closes");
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
  check(selectingSteps, 7, "every building, path and transit selection step was covered");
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
  const trayDistrict = installUiGuide({ policy: "strict", allow: ["hud.displayTray:district"], highlight: ["hud.displayTray:district"] }, "display-tray");
  check(trayButtons().map(b => [b.inert, b.hasAttribute("data-tutorial-highlight")]), [[true, false], [false, true], [true, false]], "a valued tray target highlights and unlocks only its own button");
  trayDistrict();
  const summary = DEFINITIONS.controls.steps.find(s => s.id === "controls.summary")!;
  check([summary.legacyStep, summary.phases[0].world.markers, summary.phases[0].world.camera!.target], [28, undefined, [133, 4.5, 182]], "the summary shows no marker and closes on the logo");
  // 郊外住宅地の編入ステップ: 対象ブロックの詳細を開いたら、編入ボタンだけを許可・強調する。
  const suburbAnnex = DEFINITIONS.controls.steps.find(s => s.id === "controls.suburb_annex")!;
  const suburbEnv = fake();
  suburbEnv.bindings["lesson.suburb"] = { kind: "agents", id: 14 };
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
const pathResponse = { path_id: 9, path_variant: 221, start_point: [73, 0, 0], end_point: [73, 0, 210], curved: 0, status: 3 };
const originalFetch = globalThis.fetch;
try {
  globalThis.fetch = async input => Response.json(String(input).endsWith("/paths") ? { paths: [pathResponse] } : pathResponse);
  const master = { paths: { 221: { type: PATH_STREET, lanes: 2, height_editable: false, frontage_allowed: true } } } as unknown as MasterData;
  const live = await createEnvironment("http://fixture", "A", { "controls.road": { kind: "paths", id: 9 } }, {}, { windows: {} }, master, () => {}, () => {});
  check(await evaluate(basic.complete!, live), true, "numeric straight-road API response passes completion");
  check((await live.read("paths"))[0].curved, false, "path list uses the same boolean normalization");
  check(await findPhase(basic, live), 6, "saved API road survives cleared editor facts");
  pathResponse.curved = 1;
  check(await evaluate(basic.complete!, live), true, "automatic route with curves passes completion");
  pathResponse.end_point = [73, 0, 200];
  check(await evaluate(basic.complete!, live), false, "road that misses the guided end is rejected");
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
  const powerline = DEFINITIONS.controls.steps.find(s => s.id === "controls.powerline")!, projects = fake();
  const status = { grid: false };
  projects.read = async () => [{ checks: status }];
  const actions: string[] = [];
  projects.scenarioAction = async (scenario, action) => { actions.push(`${scenario}.${action}`); };
  await execute(powerline.beforeCheck!, projects);
  check(actions, ["controls.commission_grid"], "the power line is commissioned through the core action before the check");
  check(await evaluate(powerline.complete!, projects), false, "an unconnected line remains incomplete after a refused early action");
  status.grid = true;
  check(await evaluate(powerline.complete!, projects), true, "a connected line passes");
}
{
  const page = fake();
  check(await evaluate({ type: "page", id: "x" }, page), false, "a page is unsent at first");
  page.facts.pages = { x: true };
  check(await evaluate({ type: "page", id: "x" }, page), true, "a sent page passes");
  check(await evaluate({ type: "page", id: "y" }, page), false, "other pages stay unsent");
  const town = DEFINITIONS.controls.steps.find(s => s.id === "controls.tour_town")!, view = fake(), panel = fake();
  view.facts.pages = {};
  check(await findPhase(town, view), 0, "a paged step starts at the first page");
  view.facts.pages["tour.hall"] = true;
  check(await findPhase(town, view), 1, "a sent page moves to the next phase");
  for (const phase of town.phases) if (phase.until.type === "page") view.facts.pages[phase.until.id] = true;
  check(await findPhase(town, view), town.phases.length - 1, "all pages sent stops at the last phase");
  delete view.facts.pages["tour.hall"];
  check(await findPhase(town, view), 0, "an unsent page holds the tour back");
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
  const expansion = DEFINITIONS.controls.steps.find(s => s.phases.some(p => p.ui.allow.includes("hud.execute")))!;
  check(expansion.id, "controls.expansion", "the first epoch teaches automatic expansion");
  const growth = fake();
  check(await findPhase(expansion, growth), 0, "wait for a proposal");
  growth.facts.windows.card = { window: "epoch_proposals", visible: true };
  check(await findPhase(expansion, growth), 1, "point at the proposal card");
  growth.facts.windows.proposal = { window: "city_expansion_proposal", visible: true };
  check(await findPhase(expansion, growth), 2, "show the approval button");
  growth.facts.windows.proposal.visible = false;
  check(await findPhase(expansion, growth), 1, "closing without approval returns to the card");
  growth.read = async resource => resource === "tutorial" ? [{ checks: { expansion: true } }] : [];
  check(await findPhase(expansion, growth), 3, "show the planned streets after approval");
  // 街の紹介: 1か所ごとにカメラを動かす。アラートはターンの頭で消えるので、開始を許すより前に終える。
  const tour = DEFINITIONS.controls.steps.filter(s => s.id.startsWith("controls.tour_"));
  check(tour.map(s => s.legacyStep), [2, 3, 4, 5, 6, 7, 8, 9, 10, 11], "the tour comes before the first turn");
  check(tour.every(s => s.phases.every(p => p.world.camera)), true, "every stop of the tour moves the camera");
  check(tour.flatMap(s => [...s.beforeCheck ?? [], ...s.afterCheck ?? []]), [{ type: "scenarioAction", scenario: "controls", action: "expansion_proposals_on" }], "enable proposals without removing exhibits");
  const stops = tour.flatMap(s => s.phases);
  const road = stops.findIndex(p => p.id === "road");
  check(stops.slice(road, road + 5).map(p => p.id), ["road", "signs", "billboard", "street_parking", "garage"], "show the signs and the parking by the billboard right after the road works");
  const sanitation = stops.find(p => p.id === "sanitation")!.world.camera!;
  const eye = sanitation.target[1] - sanitation.distance * Math.sin(sanitation.pitch * Math.PI / 180);
  check(sanitation.lookUp && Math.abs(eye - 2) < 0.1, true, "see the rubbish from street level");
  for (const [before, after] of [["aged", "cracks"], ["cracks", "shop"], ["shop", "closed"], ["crime", "accident"], ["freight", "depot"]]) {
    check(stops[stops.findIndex(p => p.id === before) + 1].id, after, "show " + after + " after " + before);
  }
  check(stops.slice(stops.findIndex(p => p.id === "slum")).map(p => p.id), ["slum", "monorail", "ropeway", "stations", "power", "checkpoint",
    "border_freight", "overpass", "farm", "airport", "freight", "depot", "lrt", "landmark", "port", "cruise", "island", "landfill",
    "oil", "oil_base", "offshore", "ferry", "ore", "suburb", "farewell"], "the second half of the tour goes around the town without turning back");
  const tourCamera = (id: string) => stops.find(p => p.id === id)!.world.camera!;
  check(stops.some(p => p.id === "resource"), false, "omit the depleted deposit");
  const signs = tourCamera("signs");
  const signsZ = signs.target[2] - signs.distance * Math.cos(signs.pitch * Math.PI / 180) * Math.cos(signs.yaw * Math.PI / 180);
  check(signs.distance < 18 && signsZ < 0 && signsZ > -3, true, "see the sign up close from just south of the road center");
  check(tourCamera("cracks").target[0], -241.5, "show cracks on the western road");
  check(tourCamera("depot").target[0] < tourCamera("freight").target[0], true, "move west from the freight station");
  const logo = DEFINITIONS.controls.steps.at(-1)!.phases[0].world.camera!;
  check(tourCamera("farewell"), tourCamera("suburb"), "the tour closes on the suburb and leaves the logo to the summary");
  check(Math.hypot(logo.target[0] - tourCamera("suburb").target[0], logo.target[2] - tourCamera("suburb").target[2]) < 120, true, "the logo stands by the suburb");
  const airport = tourCamera("airport");
  const pitch = airport.pitch * Math.PI / 180;
  const z = airport.target[2] - airport.distance * Math.cos(pitch) * Math.cos(airport.yaw * Math.PI / 180);
  check(!airport.lookUp && Math.abs(airport.target[1] + airport.distance * Math.sin(pitch) - 15) < 0.5
    && z < -253 && z > -273 && airport.yaw > 180 && airport.yaw < 270, true, "look down at the entrance from 15 m, clear of the monorail");
  const metro = DEFINITIONS.controls.steps.find(s => s.id === "controls.metro_line")!;
  for (const phase of metro.phases) {
    check(phase.world.markers, [[355, 0, 27.6], [590, 0, 27.6]], "link the westernmost platform to the platform beyond the border");
  }
  const ore = tourCamera("ore");
  check(ore.target[0] < 124 && ore.yaw > 90 && ore.yaw < 180, true, "look east from north of the western ore platform");
  for (const id of ["overpass", "freight", "ore"]) {
    const camera = stops.find(p => p.id === id)!.world.camera!;
    const height = camera.target[1] + camera.distance * Math.sin(camera.pitch * Math.PI / 180);
    check(Math.abs(height - 20) < 1 && Math.abs(Math.sin(camera.yaw * Math.PI / 180)) > 0.9, true, id + " looks down the line from about 20 m up");
  }
  for (const mutate of [
    (d: any) => { d.steps[0].phases[d.steps[0].phases.length - 1].until = { type: "page", id: "last" }; },
    (d: any) => { d.steps[2].phases[1].until = d.steps[2].phases[0].until; },
    (d: any) => { d.steps[0].complete = { type: "page", id: "done" }; },
    (d: any) => { d.steps[0].phases[0].until = { type: "all", conditions: [{ type: "page", id: "a" }, { type: "ack" }] }; },
    (d: any) => { d.steps[0].phases[0].until = { type: "page" }; },
  ]) { const d = structuredClone(DEFINITIONS.controls); mutate(d); throws(() => validateDefinition(d), "invalid page usage rejected"); }
}
console.log(`PASS: ${checks} tutorial checks`);
