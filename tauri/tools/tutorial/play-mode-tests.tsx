import assert from "node:assert/strict";
import React, { act } from "react";
import { createRoot } from "react-dom/client";
import { Window } from "happy-dom";
import { PLAY_MODE_DIORAMA, PLAY_MODE_NORMAL, PLAY_MODE_SCENARIO, PLAY_MODE_TUTORIAL } from "../../src/constants";
import { IconPanel } from "../../src/components/hud/IconPanel";
import { SystemTray } from "../../src/components/hud/SystemTray";
import { SaveLoadWindow } from "../../src/components/taskbar/SaveLoadWindow";
import { usePlayMode } from "../../src/hooks/usePlayMode";
import { emit, invocations } from "./mock-runtime";

const browser = new Window();
for (const name of ["window", "document"]) Object.defineProperty(globalThis, name, { configurable: true,
  value: name === "window" ? browser : browser.document });
Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true,
  ResizeObserver: class { observe() {} disconnect() {} },
  Audio: class { play() { return Promise.resolve(); } pause() {} } });
const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);
const originalFetch = globalThis.fetch;
globalThis.fetch = async () => Response.json({
  play_mode: PLAY_MODE_NORMAL, current_save_id: null, city: { name: "Fixture City" },
});
function Probe() {
  const mode = usePlayMode("http://fixture");
  return <output id="mode">{mode}</output>;
}
const update = async (mode: number) => {
  await act(async () => {
    await emit("session-state", { current_save_id: "city", apiBaseUrl: "http://fixture", isLoading: false,
      session: { play_mode: mode, debug_execution: true }, city: { city: { city_hall_placed: false } } });
  });
};
const saveMenuItems = () => [...container.querySelectorAll<HTMLButtonElement>(".save-menu-group:first-child button")];
try {
  await act(async () => { root.render(<><IconPanel /><SystemTray /><Probe /><SaveLoadWindow apiBaseUrl="http://fixture" onClose={() => {}} /></>); });
  await update(PLAY_MODE_NORMAL);
  const normalIcons = [...container.querySelectorAll(".icon-panel button")].map(button => button.id);
  assert.equal(container.querySelector<HTMLButtonElement>("#stat")!.disabled, true, "normal HUD locks before founding");
  await update(PLAY_MODE_SCENARIO);
  assert.ok(container.querySelector("#scenario_tools"), "scenario mode has one editor entry point");
  assert.deepEqual([...container.querySelectorAll(".icon-panel button")].map(button => button.id), normalIcons);
  for (const id of ["resource_edit", "parameter_edit", "agent_creation"]) {
    assert.equal(container.querySelector(`#${id}`), null, `scenario tools are consolidated: ${id}`);
  }
  await act(async () => { container.querySelector<HTMLButtonElement>("#scenario_tools")!.click(); });
  assert.ok(invocations.some(([command, args]: any[]) => command === "open_registered_window" && args.windowType === "scenario_tools"));
  assert.ok(container.querySelector("#system_stats"), "the tray offers system statistics outside dioramas");
  await update(PLAY_MODE_DIORAMA);
  assert.equal(container.querySelector("#system_stats"), null, "a diorama hides system statistics");
  assert.ok(container.querySelector("#settings") && container.querySelector("#save"), "a diorama keeps settings and saving");
  const dioramaIcons = [...container.querySelectorAll(".icon-panel button")].map(button => button.id);
  assert.ok(!normalIcons.includes("diorama_brush"), "the brush belongs to dioramas only");
  assert.deepEqual(dioramaIcons.filter(id => id !== "diorama_brush"), normalIcons.filter(id => id !== "stat" && id !== "regulation"), "a diorama swaps statistics and policies for the brush");
  assert.equal(container.querySelector<HTMLButtonElement>("#road")!.disabled, false, "a diorama needs no City Hall to build");
  await act(async () => { container.querySelector<HTMLButtonElement>("#diorama_brush")!.click(); });
  assert.ok(invocations.some(([command, args]: any[]) => command === "open_registered_window" && args.windowType === "diorama_brush"));
  await update(PLAY_MODE_TUTORIAL);
  assert.equal(container.querySelector("#mode")!.textContent, String(PLAY_MODE_TUTORIAL), "shared hook follows mode changes");
  assert.deepEqual([...container.querySelectorAll(".icon-panel button")].map(button => button.id), normalIcons, "tutorial uses the normal icon set");
  assert.equal(container.querySelector<HTMLButtonElement>("#stat")!.disabled, false, "tutorial HUD works before founding");
  assert.deepEqual(saveMenuItems().map(button => button.disabled), [true, true, true], "tutorial disables all save actions");
  await act(async () => { saveMenuItems()[1].click(); });
  assert.equal(container.querySelector(".save-dialog"), null, "disabled Save As does not open a dialog");
  assert.equal(container.querySelector<HTMLButtonElement>(".save-menu-back")!.disabled, false, "return to game remains available");
  for (const id of ["scenario_tools"]) {
    assert.equal(container.querySelector(`#${id}`), null, `tutorial hides ${id}`);
  }
  await update(PLAY_MODE_NORMAL);
  assert.equal(container.querySelector("#mode")!.textContent, String(PLAY_MODE_NORMAL), "tutorial finish reaches reused windows");
  assert.deepEqual(saveMenuItems().map(button => button.disabled), [false, false, false], "tutorial finish re-enables saving");

  await act(async () => {
    await emit("session-state", { current_save_id: "city", apiBaseUrl: "http://fixture", isLoading: false,
      session: { session_id: "s1", play_mode: PLAY_MODE_NORMAL, debug_execution: true }, city: { city: { city_hall_placed: true } } });
    await emit("interior:state", { active: true, kind: "mayor_office", building_id: 1, reason: "entered", is_menu: false, allow_gameplay_ui: true });
  });
  for (const id of ["grading", "road", "land", "construction", "transport", "prop_placement"]) {
    assert.equal(container.querySelector<HTMLButtonElement>(`#${id}`)!.disabled, true, `interior disables ${id}`);
  }
  for (const id of ["district", "city_development", "construction_projects", "regulation", "stat"]) {
    assert.equal(container.querySelector<HTMLButtonElement>(`#${id}`)!.disabled, false, `interior keeps ${id} enabled`);
  }
  await act(async () => {
    await emit("interior:state", { active: false, kind: "mayor_office", building_id: 1, reason: "exited", is_menu: false, allow_gameplay_ui: false });
  });
  for (const id of ["grading", "road", "land", "construction", "transport", "prop_placement"]) {
    assert.equal(container.querySelector<HTMLButtonElement>(`#${id}`)!.disabled, false, `exiting interior re-enables ${id}`);
  }
  console.log("PASS: HUD and save menus follow normal/scenario/tutorial modes and live changes");
} finally {
  await act(async () => root.unmount());
  globalThis.fetch = originalFetch;
}
