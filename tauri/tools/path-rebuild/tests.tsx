import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import i18n from "i18next";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { PathRebuildPanel } from "../../src/components/path/PathRebuildPanel";
import { PathRebuildBanner } from "../../src/components/path/PathRebuildBanner";
import { PathOperationPanel } from "../../src/components/path/PathOperationPanel";
import { PATH_REBUILD_CHANGED_EVENT } from "../../src/components/path/pathRebuildApi";
import { PATH_STREET, PATH_TRACK, PATH_TRANSPORT, STATUS_ACTIVE, STATUS_PENDING, VALUE_NONE } from "../../src/constants";
import type { MasterData, PathData } from "../../src/types";
import { master } from "./mock-master";
import { state } from "../scenarios/mock-runtime";

master.data = { paths: {
  201: { type: PATH_STREET, width: 10, display_name: "Current road" },
  202: { type: PATH_STREET, width: 16, display_name: "Wider road" },
  203: { type: PATH_STREET, width: 6, display_name: "Narrow road" },
  601: { type: PATH_TRACK, width: 4, display_name: "Railway" },
} } as unknown as MasterData;
// describeError translates reason codes through the shared i18next instance, so give it the English resources.
const i18nFolder = "src/i18n/en";
await i18n.init({ lng: "en", interpolation: { escapeValue: false }, resources: { en: { translation: Object.assign({},
  ...readdirSync(i18nFolder).filter(file => file.endsWith(".json")).map(file => JSON.parse(readFileSync(`${i18nFolder}/${file}`, "utf8")))) } } });
const path = { path_id: 7, path_variant: 201, path_type: PATH_STREET, status: STATUS_ACTIVE,
  under_maintenance: true } as PathData;
const quote = (variant: number) => ({ path_id: 7, current_variant: 201, rebuild_variant: variant,
  estimated_construction_cost: variant * 100, estimated_duration_days: 12,
  cost_per_simulation_days: 300, affordable: true, required_total: variant * 100,
  available_funds: 100000, removable_parcel_ids: [], shavable_parcel_ids: [] });
let preview = async (variant: number) => Response.json(quote(variant));
let failCommit = false;
let committedParcels = { removable_parcel_ids: [] as number[], shavable_parcel_ids: [] as number[] };
const commits: unknown[] = [];
const signals: AbortSignal[] = [];
const interference: unknown[] = [];
const offsets: Record<string, number> = { both: 0, left: -3, right: 3 };
globalThis.fetch = async (input, init) => {
  if (init?.method !== "POST") return Response.json(path);
  const body = JSON.parse(String(init.body));
  if (String(input).endsWith("/rebuild/interference")) {
    interference.push(body);
    return Response.json({ parcels: { blocking: [5], removable: [], shavable: [], exempt: [] }, building_ids: [9],
      colliding_path_ids: [], colliding_river_ids: [], section_offset: offsets[body.widen_side] });
  }
  if (body.dry_run) {
    signals.push(init.signal!);
    return preview(body.path_variant);
  }
  commits.push(body);
  return failCommit ? Response.json({ code: "CONFLICT", params: {} }, { status: 409 })
    : Response.json({ ...quote(body.path_variant), ...committedParcels });
};
const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);
let closed = 0;
const render = async (key: number) => {
  await act(async () => root.render(<PathRebuildPanel key={key} apiBaseUrl="http://test/" initialEntityId="7" onClose={() => { closed++; }} />));
};
const confirm = () => container.querySelector<HTMLButtonElement>('[data-guide="path.rebuild.confirm"]')!;
const select = async (variant: number) => {
  await act(async () => {
    const input = container.querySelector<HTMLSelectElement>("select")!;
    input.value = String(variant);
    input.dispatchEvent(new window.Event("change", { bubbles: true }));
  });
};
await render(1);
assert.ok(confirm().disabled);
assert.deepEqual([...container.querySelectorAll("option")].map(option => option.value), ["", "202", "203"]);
assert.ok(container.textContent?.includes("Current road"));
assert.ok(container.textContent?.includes("path.rebuild.repairNotice"));
await select(202);
assert.equal(confirm().disabled, false);
assert.ok(container.textContent?.includes("Wider road"));
assert.ok(container.querySelector('.money[title="20,200円"]'));
assert.equal(commits.length, 0, "preview must not place an order");
console.log("PASS: variants stay within the current type; preview shows costs without changing the city");

const lastAction = (action: string) => state.calls.filter(call => call.args?.action === action).at(-1)?.args?.params;
assert.deepEqual(lastAction("path_rebuild:preview"), { path_id: 7, path_variant: 202, section_offset: 0 });
assert.equal((lastAction("world:highlight_objects") as { source: string }).source, "path_rebuild");
const sideSelect = () => container.querySelector<HTMLSelectElement>("#rebuild-side");
assert.ok(sideSelect(), "a width change offers the side to widen");
await act(async () => {
  sideSelect()!.value = "left";
  sideSelect()!.dispatchEvent(new window.Event("change", { bubbles: true }));
});
assert.deepEqual(interference.at(-1), { path_variant: 202, widen_side: "left" });
assert.deepEqual(lastAction("path_rebuild:preview"), { path_id: 7, path_variant: 202, section_offset: -3 });
await act(async () => {
  sideSelect()!.value = "both";
  sideSelect()!.dispatchEvent(new window.Event("change", { bubbles: true }));
});
console.log("PASS: the chosen side is previewed in 3D with the interference highlights of the rebuilt shape");

let resolveOld!: (response: Response) => void;
let resolveLatest!: (response: Response) => void;
preview = variant => new Promise(resolve => { if (variant === 203) resolveOld = resolve; else resolveLatest = resolve; });
await select(203);
assert.ok(confirm().disabled);
await select(202);
assert.ok(signals.at(-2)?.aborted, "switching candidates aborts the previous preview");
await act(async () => { resolveOld(Response.json(quote(203))); });
assert.ok(confirm().disabled, "a stale result must not enable confirmation");
await act(async () => { resolveLatest(Response.json(quote(202))); });
assert.equal(confirm().disabled, false);
console.log("PASS: an old preview cannot enable confirmation for a new candidate");

preview = async variant => Response.json({ ...quote(variant), affordable: false, available_funds: 1 });
await select(203);
assert.ok(confirm().disabled);
assert.ok(container.textContent?.includes("construction.insufficientFunds"));
preview = async () => Response.json({ code: "CREATEPATH_CONFLICT", params: {} }, { status: 409 });
await select(202);
assert.ok(confirm().disabled);
assert.ok(container.querySelector('[role="alert"]')?.textContent?.includes(i18n.t("errors.CREATEPATH_CONFLICT")));
assert.equal(commits.length, 0);
console.log("PASS: funding and geometry rejection block confirmation and show the reason");

preview = async variant => Response.json(quote(variant));
await select(203);
failCommit = true;
await act(async () => confirm().click());
assert.equal(closed, 0);
assert.ok(container.querySelector('[role="alert"]')?.textContent?.includes(i18n.t("errors.CONFLICT")));
assert.equal(state.emitted.length, 0, "a rejected order must not notify or close");
failCommit = false;
await act(async () => { confirm().click(); confirm().click(); });
assert.deepEqual(commits, [
  { path_variant: 203, widen_side: "both", dry_run: false }, { path_variant: 203, widen_side: "both", dry_run: false },
]);
assert.equal(closed, 1);
assert.ok(state.emitted.includes(PATH_REBUILD_CHANGED_EVENT));
assert.ok(state.calls.every(call => !["session:reload", "world:objects_committed", "world:refresh_roads"].includes(call.args?.action)));
assert.equal(state.calls.some(call => call.args?.action === "world:change_state"), false);
console.log("PASS: failed orders stay open; accepted orders refresh the views once without entering construction mode");

await render(2);
await select(202);
committedParcels = { removable_parcel_ids: [15], shavable_parcel_ids: [16] };
await act(async () => confirm().click());
assert.equal(closed, 2);
assert.deepEqual(state.calls.find(call => call.args?.action === "world:objects_committed")?.args?.params,
  { parcel_ids: [16], agent_id: 0 });
assert.ok(state.calls.every(call => call.args?.action !== "session:reload"));
console.log("PASS: only orders that affect parcels request a graphics synchronization");

await render(3);
await select(202);
state.errors.send_window_action = "IPC disconnected";
await act(async () => confirm().click());
assert.equal(closed, 2);
assert.equal(confirm(), null, "an accepted order cannot be submitted again if refresh fails");
assert.ok(container.querySelector('[role="alert"]')?.textContent?.includes("path.rebuild.refreshFailed"));
delete state.errors.send_window_action;
await act(async () => root.unmount());
console.log("PASS: refresh failure never repeats an accepted order");

const operationRoot = createRoot(container);
const operations = async (data: PathData) => {
  await act(async () => operationRoot.render(<PathOperationPanel path={data} apiBaseUrl="http://test"
    onActionPerformed={() => {}} onStartTopologyEdit={() => {}} topologyEditMode={null} />));
  return container.querySelector<HTMLButtonElement>('[data-guide="path.rebuild.open"]');
};
const open = await operations(path);
assert.ok(open);
assert.equal(open.disabled, false);
await act(async () => open.click());
assert.deepEqual(state.calls.at(-1), { command: "open_registered_window", args: {
  windowType: "path_rebuild", entityId: "7",
} });
const rebuildingOpen = await operations({ ...path, rebuild_variant: 202 });
assert.ok(rebuildingOpen?.disabled, "rebuilding path disables the conversion open button");
const repairBtn = container.querySelector<HTMLButtonElement>('button[title="path.action.repair"]');
assert.ok(repairBtn?.disabled, "rebuilding path disables the repair button");
assert.equal(await operations({ ...path, status: STATUS_PENDING }), null);
assert.equal(await operations({ ...path, path_type: PATH_TRANSPORT }), null);
await act(async () => operationRoot.unmount());
console.log("PASS: only active physical paths expose the conversion window with the correct entity");

// PathRebuildPanel shows already-in-progress warning when opened for a rebuilding path.
const rebuildingPath = { ...path, rebuild_variant: 202, construction_progress: 37.6 } as PathData;
globalThis.fetch = async () => Response.json(rebuildingPath);
const panelRoot = createRoot(container);
await act(async () => panelRoot.render(<PathRebuildPanel apiBaseUrl="http://test/" initialEntityId="7" onClose={() => {}} />));
assert.ok(container.querySelector('[role="alert"]')?.textContent?.includes("path.rebuild.alreadyInProgress"));
assert.ok(container.querySelector<HTMLButtonElement>('[data-guide="path.rebuild.confirm"]')?.disabled);
await act(async () => panelRoot.unmount());

// PathRebuildBanner displays progress and handles cancel confirmation, failure, and success.
let deleteCalls = 0;
let failDelete = false;
globalThis.fetch = async (_input, init) => {
  if (init?.method === "DELETE") {
    deleteCalls++;
    return failDelete
      ? Response.json({ code: "VALIDATION_ERROR", params: {} }, { status: 400 })
      : Response.json({ path_id: 7, cancelled_variant: 202 });
  }
  return Response.json(rebuildingPath);
};
let cancelledCount = 0;
const bannerRoot = createRoot(container);
await act(async () => bannerRoot.render(
  <PathRebuildBanner path={{ ...path, rebuild_variant: VALUE_NONE }} apiBaseUrl="http://test/" onCancelled={() => { cancelledCount++; }} />,
));
assert.equal(container.querySelector(".path-rebuild-banner"), null, "no banner when not rebuilding");

await act(async () => bannerRoot.render(
  <PathRebuildBanner path={rebuildingPath} apiBaseUrl="http://test/" onCancelled={() => { cancelledCount++; }} />,
));
assert.ok(container.textContent?.includes("path.rebuild.inProgress"));
assert.equal(container.querySelector('[role="progressbar"]')?.getAttribute("aria-valuenow"), "38");
const cancelBtn = () => container.querySelector<HTMLButtonElement>('[data-guide="path.rebuild.cancel"]')!;

state.confirmed = false;
await act(async () => cancelBtn().click());
assert.equal(deleteCalls, 0, "declining confirmation must not cancel the rebuild");
assert.equal(cancelledCount, 0);

state.confirmed = true;
failDelete = true;
await act(async () => cancelBtn().click());
assert.equal(deleteCalls, 1);
assert.equal(cancelledCount, 0);
assert.ok(container.querySelector('[role="alert"]')?.textContent?.includes(i18n.t("errors.VALIDATION_ERROR")));

failDelete = false;
const callsBefore = state.calls.length;
await act(async () => cancelBtn().click());
assert.equal(deleteCalls, 2);
assert.equal(cancelledCount, 1);
assert.ok(state.calls.slice(callsBefore).some(call => call.args?.action === "session:reload"));
await act(async () => bannerRoot.unmount());
console.log("PASS: rebuild banner shows progress, respects confirmation, reports failure, and cancels with reload");
