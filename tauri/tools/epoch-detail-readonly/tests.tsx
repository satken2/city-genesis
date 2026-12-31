import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import vm from "node:vm";
import ts from "typescript";
import i18n from "i18next";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { useEpochExecuting } from "../../src/hooks/useEpochExecuting";
import { AgentDetailPanel } from "../../src/components/agent/AgentDetailPanel";
import { TransitDetailPanel } from "../../src/components/transit/TransitDetailPanel";
import { PathDetailPanel } from "../../src/components/path/PathDetailPanel";
import {
  PATH_STREET,
  PLAY_MODE_SCENARIO,
  STATUS_ACTIVE,
  STATUS_PENDING,
  STATUS_PENDING_ACTIVATION,
  TYPE_STANDARD,
} from "../../src/constants";
import type { AgentData, MasterData, PathData } from "../../src/types";
import { master } from "../path-rebuild/mock-master";
import { deliver, mockState, resetMockState } from "./mock-runtime";

const flush = () => new Promise((resolve) => setTimeout(resolve, 0));

await i18n.init({
  lng: "ja",
  interpolation: { escapeValue: false },
  resources: { ja: { translation: {} } },
});

// 1. Web shell getConnectionStatus exposes epoch_executing from epochPresentationId.
{
  const windowsSource = await readFile(new URL("../../web/shell/windows.ts", import.meta.url), "utf8");
  const winState = {
    apiBaseUrl: "http://core",
    backendHealth: { connected: true },
    openWindows: new Map(),
    epochPresentationId: null as string | null,
  };
  const winExports: Record<string, any> = {};
  vm.runInNewContext(
    ts.transpileModule(windowsSource, {
      compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
    }).outputText,
    { exports: winExports, console, require: (name: string) => (name === "./state" ? { state: winState } : {}) },
  );
  assert.equal(winExports.getConnectionStatus().epoch_executing, false);
  winState.epochPresentationId = "epoch-1";
  assert.equal(winExports.getConnectionStatus().epoch_executing, true);
}

const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);

// 2. useEpochExecuting: initial status, live transition, hidden-window suppression, stale status race.
{
  resetMockState();
  mockState.deferStatusQuery = true;
  let latest = false;
  let finished = 0;
  function Probe() {
    latest = useEpochExecuting(() => { finished++; });
    return null;
  }

  await act(async () => { root.render(<Probe />); await flush(); });
  await act(async () => { mockState.statusResolver?.({ epoch_executing: true }); await flush(); });
  assert.equal(latest, true, "reads initial epoch_executing=true on mid-epoch mount");

  await act(async () => { deliver("epoch:executing", { executing: false }); await flush(); });
  assert.equal(latest, false);
  assert.equal(finished, 1, "visible window triggers onFinished when epoch completes");

  mockState.windowVisible = false;
  await act(async () => { deliver("epoch:executing", { executing: true }); await flush(); });
  assert.equal(latest, true);
  await act(async () => { deliver("epoch:executing", { executing: false }); await flush(); });
  assert.equal(latest, false);
  assert.equal(finished, 1, "hidden pooled popup must not trigger onFinished");

  // Stale initial get_connection_status must not overwrite an earlier epoch:executing event.
  await act(async () => { root.unmount(); });
  const root2 = createRoot(container);
  resetMockState();
  mockState.deferStatusQuery = true;
  await act(async () => { root2.render(<Probe />); await flush(); });
  await act(async () => { deliver("epoch:executing", { executing: true }); await flush(); });
  await act(async () => { mockState.statusResolver?.({ epoch_executing: false }); await flush(); });
  assert.equal(latest, true, "stale get_connection_status must not overwrite newer event");
  await act(async () => { root2.unmount(); });
}

// Setup master data and mock fetch for full detail panel mounts.
master.data = {
  agents: { 100: { display_name: "Power Plant", production_headroom: 1 } },
  paths: { 201: { type: PATH_STREET, width: 10, display_name: "Street", default_color: "#808080", streetlight_allowed: true } },
  products: {},
  skills: {},
  transit: {},
  landmarks: {},
} as unknown as MasterData;

const agentFixture = {
  agent_id: 10,
  name: "Central Power",
  type: TYPE_STANDARD,
  variant: 100,
  status: STATUS_ACTIVE,
  public_facility: true,
  is_bd: true,
  parcel_id: 5,
  infra_node_id: 77,
  depot_node_id: 0,
  durability: 0.9,
  abandoned: false,
  under_maintenance: false,
  utilization_target: 1.0,
  utilization: [0.5],
} as AgentData;

const pathFixture = {
  path_id: 7,
  name: "Main St",
  path_type: PATH_STREET,
  path_variant: 201,
  status: STATUS_ACTIVE,
  road_id: 3,
  zone_id: 1,
  zone_name: "Central",
  nearby_zones: [{ zone_id: 1, zone_name: "Central" }, { zone_id: 2, zone_name: "North" }],
  color: "#FF0000",
  appearance: 0,
  max_speed: 60,
  override_max_speed: false,
  durability: 0.8,
  under_maintenance: false,
  polygon: [[0, 0], [10, 0]],
  streetlight: 0,
} as unknown as PathData;

// 3. AgentDetailPanel opened mid-epoch: displays data, disables mutations, skips STATE_EDIT_CONNECTOR, then unlocks & refreshes on finish.
{
  resetMockState();
  mockState.epochExecuting = true;
  let agentFetches = 0;
  let mutationFetches = 0;
  globalThis.fetch = async (input, init) => {
    const url = String(input);
    const method = init?.method ?? "GET";
    if (method !== "GET") {
      mutationFetches++;
      return Response.json({ economic_agent: agentFixture });
    }
    if (url.endsWith("/api/v1/sessions")) return Response.json({ play_mode: PLAY_MODE_SCENARIO });
    if (url.includes("/api/v1/agents/10/diagnosis")) return Response.json({ pending: mockState.epochExecuting });
    if (url.includes("/api/v1/agents/10")) {
      agentFetches++;
      return Response.json({ economic_agent: agentFixture });
    }
    if (url.includes("/api/v1/spatial-warnings")) return Response.json({ warnings: [] });
    if (url.includes("/api/v1/tags")) return Response.json({ tag: "", tags: [] });
    return Response.json({});
  };

  const agentRoot = createRoot(container);
  await act(async () => {
    agentRoot.render(
      <AgentDetailPanel
        apiBaseUrl="http://test"
        pathTemplate="/api/v1/agents/{id}"
        initialEntityId="10"
        silentOpen={true}
      />,
    );
    await flush();
    await flush();
  });

  assert.ok(container.textContent?.includes("Central Power"), "AgentDetailPanel renders mid-epoch");
  const connectorActions = () =>
    mockState.invocations.filter((c) => c.command === "send_window_action").map((c) => c.args?.action);
  assert.ok(connectorActions().includes("edit_connector:show"), "shows read-only connector markers mid-epoch");
  assert.equal(connectorActions().includes("world:change_state"), false, "must NOT enter STATE_EDIT_CONNECTOR mid-epoch");
  assert.equal(container.querySelector(".editable-label-btn"), null, "InfoHeader rename is hidden mid-epoch");

  const propBtns = [...container.querySelectorAll<HTMLButtonElement>(".property-edit-open-btn")];
  assert.equal(propBtns.length, 2, "appearance and scenario property edit buttons render");
  for (const btn of propBtns) assert.equal(btn.disabled, true, "appearance/property edit buttons disabled mid-epoch");

  // Expand utilization slider and verify the range input is disabled.
  await act(async () => {
    container.querySelector<HTMLButtonElement>(".operation-btn--util")!.click();
    await flush();
  });
  const slider = container.querySelector<HTMLInputElement>(".agent-detail-utilization-target-slider");
  assert.ok(slider?.disabled, "utilization range slider is disabled mid-epoch");

  // Complete epoch: re-enables mutations, refetches agent, and enters STATE_EDIT_CONNECTOR.
  const fetchesBeforeFinish = agentFetches;
  mockState.epochExecuting = false;
  await act(async () => {
    deliver("epoch:executing", { executing: false });
    await flush();
    await flush();
  });
  assert.ok(agentFetches > fetchesBeforeFinish, "AgentDetailPanel refetches when epoch finishes");
  assert.ok(connectorActions().includes("world:change_state"), "enters STATE_EDIT_CONNECTOR after epoch finishes");
  for (const btn of container.querySelectorAll<HTMLButtonElement>(".property-edit-open-btn")) {
    assert.equal(btn.disabled, false, "buttons re-enable after epoch finishes");
  }
  assert.equal(mutationFetches, 0, "no mutating requests fired during read-only inspection");
  await act(async () => { agentRoot.unmount(); });
}

// 4. PathDetailPanel opened mid-epoch: displays data, disables mutations while keeping road-detail link enabled, then unlocks & refreshes on finish.
{
  resetMockState();
  mockState.epochExecuting = true;
  let pathFetches = 0;
  let mutationFetches = 0;
  globalThis.fetch = async (input, init) => {
    const url = String(input);
    const method = init?.method ?? "GET";
    if (method !== "GET") {
      mutationFetches++;
      return Response.json(pathFixture);
    }
    if (url.endsWith("/api/v1/sessions")) return Response.json({ play_mode: PLAY_MODE_SCENARIO });
    if (url.includes("/api/v1/paths/7")) {
      pathFetches++;
      return Response.json(pathFixture);
    }
    if (url.includes("/api/v1/roads")) return Response.json({ roads: [{ road_id: 3, name: "Route 3", color: "#338ced", path_ids: [7] }] });
    if (url.includes("/api/v1/city/")) return Response.json({ city: { max_speed: { "201": 50 } } });
    return Response.json({});
  };

  const pathRoot = createRoot(container);
  await act(async () => {
    pathRoot.render(
      <PathDetailPanel
        apiBaseUrl="http://test"
        pathTemplate="/api/v1/paths/{id}"
        initialEntityId="7"
        silentOpen={true}
      />,
    );
    await flush();
    await flush();
  });

  assert.ok(container.textContent?.includes("Main St"), "PathDetailPanel renders mid-epoch");
  assert.equal(container.querySelector(".editable-label-btn"), null, "PathDetailPanel InfoHeader rename is hidden mid-epoch");
  for (const btn of container.querySelectorAll<HTMLButtonElement>(".operation-panel .operation-btn")) {
    assert.equal(btn.disabled, true, `PathOperationPanel button "${btn.title}" disabled mid-epoch`);
  }
  assert.equal(container.querySelector<HTMLSelectElement>(".zone-change-select")?.disabled, true, "zone select disabled mid-epoch");
  assert.equal(container.querySelector<HTMLInputElement>(".path-speed-limit__input")?.disabled, true, "speed limit input disabled mid-epoch");
  assert.equal(container.querySelector<HTMLInputElement>(".path-color-input")?.disabled, true, "color picker disabled mid-epoch");
  assert.equal(container.querySelector<HTMLButtonElement>(".property-edit-open-btn")?.disabled, true, "property edit disabled mid-epoch");
  // Road membership dropdown is disabled, while "open road detail" navigation button stays enabled.
  assert.equal(container.querySelector<HTMLSelectElement>(".road-membership-row select")?.disabled, true, "road select disabled mid-epoch");
  assert.equal(container.querySelector<HTMLButtonElement>(".road-membership-row button")?.disabled, false, "open road detail button stays enabled mid-epoch");

  // Pending path status check as well: finish epoch and verify refetch + re-enable.
  const fetchesBeforeFinish = pathFetches;
  mockState.epochExecuting = false;
  await act(async () => {
    deliver("epoch:executing", { executing: false });
    await flush();
    await flush();
  });
  assert.ok(pathFetches > fetchesBeforeFinish, "PathDetailPanel refetches when epoch finishes");
  assert.equal(container.querySelector<HTMLSelectElement>(".zone-change-select")?.disabled, false, "zone select re-enabled after epoch");
  assert.equal(container.querySelector<HTMLInputElement>(".path-speed-limit__input")?.disabled, false, "speed limit re-enabled after epoch");
  assert.equal(container.querySelector<HTMLButtonElement>(".property-edit-open-btn")?.disabled, false, "property edit re-enabled after epoch");
  assert.equal(mutationFetches, 0, "no mutating requests fired on PathDetailPanel");
  await act(async () => { pathRoot.unmount(); });
}

// 5. Pending AgentDetailPanel mid-epoch disables the pending-banner start button.
{
  resetMockState();
  mockState.epochExecuting = true;
  const pendingAgent = { ...agentFixture, status: STATUS_PENDING, infra_node_id: 0 } as AgentData;
  globalThis.fetch = async (input) => {
    const url = String(input);
    if (url.endsWith("/api/v1/sessions")) return Response.json({ play_mode: PLAY_MODE_SCENARIO });
    if (url.includes("/api/v1/agents/names")) return Response.json({ agents: { "10": "Central Power" } });
    if (url.includes("/api/v1/agents/10")) return Response.json({ economic_agent: pendingAgent });
    if (url.includes("/api/v1/spatial-warnings")) return Response.json({ warnings: [] });
    if (url.includes("/api/v1/tags")) return Response.json({ tag: "", tags: [] });
    return Response.json({});
  };
  const pendingRoot = createRoot(container);
  await act(async () => {
    pendingRoot.render(
      <AgentDetailPanel
        apiBaseUrl="http://test"
        pathTemplate="/api/v1/agents/{id}"
        initialEntityId="10"
        silentOpen={true}
      />,
    );
    await flush();
    await flush();
  });
  assert.equal(container.querySelector<HTMLButtonElement>(".pending-banner__btn")?.disabled, true, "pending start button disabled mid-epoch");
  assert.equal(container.querySelector<HTMLSelectElement>(".tag-select__select")?.disabled, true, "tag picker disabled mid-epoch");
  assert.equal(container.querySelector<HTMLButtonElement>(".tag-row__eye")?.disabled, false, "visibility eye toggle stays enabled mid-epoch");
  await act(async () => { pendingRoot.unmount(); });
}

// 計算中は新設の取り消しだけを許可し、取り消し確認の途中で確定した路線を廃止しない。
for (const action of ["cancel", "advance", "finish"]) {
  let pending = true;
  resetMockState();
  mockState.epochExecuting = true;
  const deletes: string[] = [];
  globalThis.fetch = async (input, init) => {
    const url = String(input);
    if (init?.method === "DELETE") deletes.push(url);
    if (url.endsWith("/api/v1/sessions")) return Response.json({ play_mode: PLAY_MODE_SCENARIO });
    if (url.endsWith("/api/v1/transit/lines/7")) {
      return Response.json({
        line_agent_id: 7, path_variant: 1001, name: "Line 7", line_color: "#114477",
        status: pending ? STATUS_PENDING_ACTIVATION : STATUS_ACTIVE,
        stops: [], route_points: [], edges: [], segments: [], path_count: 0, fare_price: 0,
        target_headway: 10, cars_per_train: 1, vehicle_count: 0, required_vehicle_count: 0,
        revenues: 0, expenses: 0, ridership: 0, max_utilization: 0,
      });
    }
    return Response.json({});
  };
  const panel = createRoot(container);
  await act(async () => {
    panel.render(<TransitDetailPanel apiBaseUrl="http://test" pathTemplate="/api/v1/transit/lines/{id}" initialEntityId="7" />);
    await flush();
  });
  const button = (selector: string) => container.querySelector<HTMLButtonElement>(selector);
  assert.ok(container.textContent?.includes("transit.pendingNotice"));
  assert.equal(container.querySelector(".transit-detail__notice"), null);
  await act(async () => { button(".agent-detail-tab:nth-child(2)")!.click(); });
  assert.equal(button(".transit-detail__route-row button")?.disabled, true);
  await act(async () => { button(".transit-detail__btn--danger")!.click(); });
  assert.equal(button(".transit-detail__btn--danger-solid")?.disabled, false);
  if (action !== "cancel") {
    pending = false;
    if (action === "advance") {
      await act(async () => { deliver("epoch:advanced", { index: 2 }); await flush(); });
      assert.equal(button(".transit-detail__btn--danger-solid"), null);
      assert.equal(button(".transit-detail__btn--danger")?.disabled, true);
      assert.ok(!container.textContent?.includes("transit.pendingNotice"));
    }
    mockState.epochExecuting = false;
    await act(async () => { deliver("epoch:executing", { executing: false }); await flush(); });
    assert.equal(button(".transit-detail__btn--danger-solid"), null);
    assert.equal(button(".transit-detail__btn--danger")?.disabled, false);
    await act(async () => { deliver("epoch:executing", { executing: true }); });
    assert.equal(button(".transit-detail__btn--danger")?.disabled, true);
    assert.deepEqual(deletes, []);
  } else {
    await act(async () => { button(".transit-detail__btn--danger-solid")!.click(); await flush(); });
    assert.deepEqual(deletes, ["http://test/api/v1/transit/lines/7?pending_only=true"]);
  }
  await act(async () => { panel.unmount(); });
}

console.log("PASS: epoch detail panels (Web shell status, useEpochExecuting, agents, paths, transit)");
