import assert from "node:assert/strict";
import { build } from "esbuild";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { Window } from "happy-dom";

const browser = new Window({
  url: "http://localhost/",
  width: 1920,
  height: 1080,
  settings: { disableIframePageLoading: true },
});
Object.assign(globalThis, {
  window: browser,
  document: browser.document,
  location: browser.location,
  HTMLElement: browser.HTMLElement,
  localStorage: browser.localStorage,
});
Object.defineProperty(globalThis, "navigator", { value: browser.navigator, configurable: true });

const output = resolve("node_modules/.cache/tests/window-tutorial-geometry-bundle.mjs");
await build({
  stdin: {
    contents: `
      export * as host from "./web/shell/host";
      export { state } from "./web/shell/state";
      export * as windows from "./web/shell/windows";
    `,
    resolveDir: resolve("."),
    loader: "ts",
  },
  outfile: output,
  bundle: true,
  platform: "node",
  format: "esm",
  packages: "external",
  define: { "import.meta.env": JSON.stringify({ DEV: true, VITE_CORE_API_URL: "http://localhost" }) },
  loader: { ".css": "empty" },
});

const { host, state, windows } = await import(pathToFileURL(output).href);

try {
  host.initHost(document.body, {
    destroyed: (label) => windows.onWindowDestroyed(label),
    geometryChanged: (label, moved) => windows.recordWindowGeometry(label, moved),
  });
  windows.createStartupWindows();

  const findLabel = (windowType) =>
    [...state.openWindows.values()].find((w) => w.windowType === windowType)?.label;

  // 1. First-launch tutorial: panels narrow below the top subtitle bar and must not save those sizes.
  host.show("tutorial");
  windows.layoutHudWindows(null, null);
  const topReserved = 1080 * 0.125;

  for (const type of ["building_construction", "city_budget", "path_shape_editor"]) {
    await windows.openWindow({ window_type: type, entity: null, params: null });
  }
  const buildLabel = findLabel("building_construction");
  const budgetLabel = findLabel("city_budget");
  const shapeLabel = findLabel("path_shape_editor");
  assert.ok(buildLabel && budgetLabel && shapeLabel);

  const tutorialBuildRect = host.rect(buildLabel);
  const tutorialBudgetRect = host.rect(budgetLabel);
  const tutorialShapeRect = host.rect(shapeLabel);
  assert.ok(tutorialBuildRect.y >= topReserved, "left panel sits below tutorial bar");
  assert.ok(tutorialBudgetRect.y >= topReserved, "free panel sits below tutorial bar");
  assert.ok(tutorialShapeRect.y >= topReserved, "right_top panel sits below tutorial bar");
  assert.equal(state.savedGeometries.size, 0, "tutorial subtitle layout must never be saved");

  // Close all popups (leaving them hidden for reuse) and leave the tutorial.
  windows.closeAllPopupWindows();
  host.hide("tutorial");
  windows.layoutHudWindows(null, null);

  // Reopen the same hidden windows in normal play: each must recompute to full normal-play size.
  for (const type of ["building_construction", "city_budget", "path_shape_editor"]) {
    await windows.openWindow({ window_type: type, entity: null, params: null });
  }
  const normalBuildRect = host.rect(buildLabel);
  const normalBudgetRect = host.rect(budgetLabel);
  const normalShapeRect = host.rect(shapeLabel);
  assert.equal(normalBuildRect.y, 8);
  assert.ok(normalBuildRect.height > tutorialBuildRect.height, "reopened left panel regains full height");
  assert.ok(normalBudgetRect.height > tutorialBudgetRect.height, "reopened ratio panel regains full height");
  assert.equal(normalShapeRect.y, 8);
  assert.ok(normalShapeRect.height > tutorialShapeRect.height, "reopened right_top panel regains full height");

  // 2. Normal-play customizations must survive entering and leaving a tutorial.
  const customBuildWidth = 460;
  host.place(buildLabel, { ...normalBuildRect, width: customBuildWidth });
  const customBudgetRect = { x: 240, y: 90, width: 1200, height: 740 };
  host.place(budgetLabel, customBudgetRect);
  assert.equal(state.savedGeometries.get("building_construction").width, customBuildWidth);
  assert.deepEqual(state.savedGeometries.get("city_budget"), customBudgetRect);

  windows.closeAllPopupWindows();
  host.show("tutorial");
  await windows.openWindow({ window_type: "building_construction", entity: null, params: null });
  await windows.openWindow({ window_type: "city_budget", entity: null, params: null });
  assert.ok(host.rect(buildLabel).height < normalBuildRect.height, "saved panel still clamps during tutorial");
  assert.equal(state.savedGeometries.get("building_construction").height, normalBuildRect.height, "tutorial does not overwrite saved height");
  assert.deepEqual(state.savedGeometries.get("city_budget"), customBudgetRect, "tutorial does not overwrite saved free geometry");

  windows.closeAllPopupWindows();
  host.hide("tutorial");
  await windows.openWindow({ window_type: "building_construction", entity: null, params: null });
  await windows.openWindow({ window_type: "city_budget", entity: null, params: null });
  assert.equal(host.rect(buildLabel).width, customBuildWidth);
  assert.equal(host.rect(buildLabel).height, normalBuildRect.height);
  assert.deepEqual(host.rect(budgetLabel), customBudgetRect);

  // 3. Resize-only recording on a fresh free window initializes its position instead of jumping to (0, 0).
  state.savedGeometries.delete("settings");
  await windows.openWindow({ window_type: "settings", entity: null, params: null });
  const settingsLabel = findLabel("settings");
  const initialSettingsRect = host.rect(settingsLabel);
  windows.recordWindowGeometry(settingsLabel, false);
  const savedSettings = state.savedGeometries.get("settings");
  assert.equal(savedSettings.x, initialSettingsRect.x);
  assert.equal(savedSettings.y, initialSettingsRect.y);

  // 4. Icon panel restores its reported height after being clamped by the tutorial bar on short viewports.
  browser.happyDOM.setViewport({ width: 1280, height: 720 });
  windows.resizeIconPanel(634);
  assert.equal(host.rect(windows.LABEL_ICON_PANEL).height, 634);
  host.show("tutorial");
  windows.layoutHudWindows(null, null);
  assert.equal(host.rect(windows.LABEL_ICON_PANEL).height, 720 - 720 * 0.125 - 16);
  host.hide("tutorial");
  windows.layoutHudWindows(null, null);
  assert.equal(host.rect(windows.LABEL_ICON_PANEL).height, 634);

  console.log("PASS: tutorial subtitle layout is never remembered and hidden windows restore full size in normal play");
} finally {
  await browser.happyDOM.close();
}
