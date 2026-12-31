import assert from "node:assert/strict";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { CityMapWindow } from "../../src/components/map/CityMapWindow";
import { BUILDING_APARTMENT, BUILDING_FACTORY, SPACE_FACTORY, SPACE_RESIDENCE } from "../../src/constants";
import type { MasterData } from "../../src/types";
import { master } from "../path-rebuild/mock-master";
import { mapActions, mapProps } from "./mock-map";
import { mockState } from "./mock-runtime";

master.data = {
  agents: {
    1004: { display_name: "食品工場", industry: 3 },
    1029: { display_name: "自動車工場", industry: 3 },
    1005: { display_name: "食料品店", industry: 6 },
  },
  products: {},
  paths: {},
  transit: {},
  resource_types: { 1: { display_name: "Ore deposit", product_id: 10 } },
} as unknown as MasterData;

const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);

const flush = async () => {
  for (let i = 0; i < 6; i++) {
    await act(async () => {
      await Promise.resolve();
    });
  }
};

const setInputValue = (input: HTMLInputElement, value: string) => {
  const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value")?.set;
  setter?.call(input, value);
  input.dispatchEvent(new window.Event("input", { bubbles: true }));
};

const samplePlace = {
  kind: "station" as const,
  id: 7,
  name: "中央駅",
  x: 120,
  z: 340,
  zone_id: 1,
  zone_name: "中央区",
  parcel_id: null,
  polygon: [],
};

let mockSaveId: string | null = null;

globalThis.fetch = (async (input: RequestInfo | URL) => {
  const url = String(input);
  if (url.includes("/api/v1/navigation/status")) {
    return Response.json({ ready: true, busy: false, snapshot: "1", session: "s1" });
  }
  if (url.includes("/api/v1/navigation/places")) {
    return Response.json({ places: [samplePlace] });
  }
  if (url.includes("/api/v1/navigation/pick")) {
    return Response.json({ place: samplePlace });
  }
  if (url.includes("/api/v1/sessions")) {
    return Response.json({ current_save_id: mockSaveId });
  }
  if (url.includes("/api/v1/infrastructure/products")) {
    return Response.json({ products: [] });
  }
  if (url.includes("/api/v1/resources")) {
    return Response.json({
      resources: [{ resource_type: 1, product_id: 10, polygon: [[0, 0], [10, 0], [10, 10]], center_point: [7, 3] }],
    });
  }
  if (url.includes("/api/v1/city/industry-locations")) {
    return Response.json({
      locations: [
        { x: 10, z: 20, industry: 3, variant: 1004, count: 2 },
        { x: 30, z: 40, industry: 3, variant: 1029, count: 1 },
        { x: 50, z: 60, industry: 6, variant: 1005, count: 4 },
      ],
    });
  }
  return Response.json({});
}) as typeof fetch;

try {
  await act(async () => {
    root.render(<CityMapWindow apiBaseUrl="http://test" />);
  });
  await flush();

  // 1. Idle state: full-bleed canvas, floating search pill + left pin toggle, NO vertical card, NO coordinates.
  assert.ok(container.querySelector(".city-map-window"), "city map root rendered");
  assert.ok(container.querySelector(".city-map-window__top .city-map-window__toolbar"), "toolbar floats inside top overlay");
  assert.equal(container.querySelector(".city-map-window__toolbar .city-map-window__actions"), null, "actions moved out of top toolbar");
  assert.equal(
    container.querySelector(".city-map-window__toolbar button[aria-label='cityMap.layers.elevation']"),
    null,
    "elevation toggle removed from top toolbar"
  );
  assert.equal(container.querySelector(".map-nav__card"), null, "no vertical card in idle state");
  assert.equal(mapProps.onCursorWorldPos, undefined, "cursor coordinates callback removed");

  // 1b. Bottom-left Google Maps-style base map toggle (without aerial photo: flat -> terrain -> aerial placeholder -> flat).
  const baseMapBtn = container.querySelector<HTMLButtonElement>(".city-map-window__bottom-row .city-map-window__basemap-toggle");
  assert.ok(baseMapBtn, "framed base map toggle exists on the bottom row");
  assert.equal(baseMapBtn.textContent?.trim(), "", "no Layers or text label rendered inside thumbnail");
  assert.ok(baseMapBtn.querySelector("svg"), "thumbnail preview SVG rendered");
  assert.equal(baseMapBtn.dataset.basemap, "flat");
  assert.equal(baseMapBtn.dataset.nextBasemap, "terrain");
  assert.equal(mapProps.layers?.elevation, false);
  assert.equal(mapProps.aerialPhoto, null);
  assert.equal(mapProps.aerialPlaceholder, null);

  await act(async () => { baseMapBtn.click(); });
  await flush();
  assert.equal(baseMapBtn.dataset.basemap, "terrain");
  assert.equal(baseMapBtn.dataset.nextBasemap, "aerial");
  assert.equal(mapProps.layers?.elevation, true);
  assert.equal(mapProps.aerialPhoto, null);
  assert.equal(mapProps.aerialPlaceholder, null);

  await act(async () => { baseMapBtn.click(); });
  await flush();
  assert.equal(baseMapBtn.dataset.basemap, "aerial");
  assert.equal(baseMapBtn.dataset.nextBasemap, "flat");
  assert.equal(mapProps.layers?.elevation, false);
  assert.equal(mapProps.aerialPhoto, null);
  assert.equal(mapProps.aerialPlaceholder, "cityMap.aerial.unavailable");

  await act(async () => { baseMapBtn.click(); });
  await flush();
  assert.equal(baseMapBtn.dataset.basemap, "flat");
  assert.equal(baseMapBtn.dataset.nextBasemap, "terrain");
  assert.equal(mapProps.layers?.elevation, false);
  assert.equal(mapProps.aerialPlaceholder, null);

  // Search bar and left pin toggle button are in the top-left bar.
  const bar = container.querySelector(".map-nav__bar");
  assert.ok(bar, "floating top-left bar exists");
  const modeToggle = bar.querySelector<HTMLButtonElement>(".map-nav__mode-toggle");
  const searchInput = bar.querySelector<HTMLInputElement>("input[role='combobox']");
  assert.ok(modeToggle, "pin/search toggle button exists");
  assert.ok(searchInput, "rounded search input exists");
  assert.equal(modeToggle.getAttribute("aria-pressed"), "false");
  assert.ok(modeToggle.compareDocumentPosition(searchInput) & window.Node.DOCUMENT_POSITION_FOLLOWING, "toggle button sits before search input");

  // 2. Bottom-end stack: fit-view and reload sit directly above scale bar + zoom percentage.
  const bottomEnd = container.querySelector(".city-map-window__bottom-end");
  assert.ok(bottomEnd, "bottom-end stack exists");
  const actionsEl = bottomEnd.querySelector(".city-map-window__actions");
  const statusEl = bottomEnd.querySelector(".city-map-window__status");
  assert.ok(actionsEl && statusEl, "actions and status are both in bottom-end stack");
  assert.ok(actionsEl.compareDocumentPosition(statusEl) & window.Node.DOCUMENT_POSITION_FOLLOWING, "actions sit above status");

  const actionButtons = actionsEl.querySelectorAll<HTMLButtonElement>("button");
  assert.equal(actionButtons.length, 2, "fit-view and reload buttons present");
  await act(async () => { actionButtons[0].click(); });
  assert.equal(mapActions.resetView, 1, "fit-view button triggers resetView");
  await act(async () => { actionButtons[1].click(); });
  assert.equal(mapActions.reload, 1, "reload button triggers reload");

  // 3. Scale bar & zoom percentage update directly via onZoomChange (no coordinate text).
  const scaleLabel = statusEl.querySelector<HTMLSpanElement>(".city-map-window__scale-label");
  const scaleBar = statusEl.querySelector<HTMLSpanElement>(".city-map-window__scale-bar");
  const zoomEl = statusEl.querySelector<HTMLSpanElement>(".city-map-window__status-zoom");
  assert.ok(scaleLabel && scaleBar && zoomEl, "scale label, scale bar, and zoom present");
  assert.ok(!statusEl.textContent?.includes("---"), "no coordinate placeholder rendered");

  mapProps.onZoomChange?.(0.1);
  assert.equal(zoomEl.textContent, "10%");
  assert.equal(scaleLabel.textContent, "1 km");
  assert.equal(scaleBar.style.width, "100px");

  mapProps.onZoomChange?.(0.5);
  assert.equal(zoomEl.textContent, "50%");
  assert.equal(scaleLabel.textContent, "200 m");
  assert.equal(scaleBar.style.width, "100px");

  // 4. Typing in the search bar opens a detached vertical card below the bar; selecting shows the place card; clearing hides it.
  await act(async () => {
    setInputValue(searchInput, "中央");
  });
  await act(async () => {
    await new Promise((r) => setTimeout(r, 260));
  });
  await flush();

  const resultsCard = container.querySelector(".map-nav__card");
  assert.ok(resultsCard, "separate vertical card appears for search results");
  assert.ok(!bar.contains(resultsCard), "results card is separate from the search bar container");
  const optionBtn = resultsCard.querySelector<HTMLButtonElement>("button[role='option']");
  assert.ok(optionBtn && optionBtn.textContent?.includes("中央駅"), "search result rendered inside card");

  mapActions.fitBounds.length = 0;
  await act(async () => { optionBtn.click(); });
  await flush();

  const placeCard = container.querySelector(".map-nav__card");
  assert.ok(placeCard?.querySelector(".map-nav__place"), "selected place card shown below search bar");
  assert.equal(searchInput.value, "中央駅");
  assert.equal(mapActions.fitBounds.length, 1, "selecting a search result zooms to the place");
  const fitted = mapActions.fitBounds[0];
  assert.ok(fitted.x2 - fitted.x1 >= 800 && fitted.z2 - fitted.z1 >= 800, "search result zoom keeps neighborhood context (>= 800m span)");

  // Entering directions switches top pill to directions bar and shows directions inside the card; Back restores search bar.
  const directionsBtn = placeCard.querySelector<HTMLButtonElement>(".map-nav__primary");
  assert.ok(directionsBtn, "directions button present");
  await act(async () => { directionsBtn.click(); });
  await flush();
  assert.ok(container.querySelector(".map-nav__directions-pill"), "directions pill replaces search bar in directions mode");
  const backBtn = container.querySelector<HTMLButtonElement>(".map-nav__back");
  assert.ok(backBtn, "back button present");
  await act(async () => { backBtn.click(); });
  await flush();
  assert.ok(container.querySelector("input[role='combobox']"), "search bar restored on back");

  // Clearing removes the detached card and returns to the idle floating search bar.
  const clearBtn = container.querySelector<HTMLButtonElement>(".map-nav-search__clear");
  assert.ok(clearBtn, "clear button present");
  await act(async () => { clearBtn.click(); });
  await flush();
  assert.equal(container.querySelector(".map-nav__card"), null, "card hides after clearing");

  // 4b. Clicking directly on the map selects the place WITHOUT zooming or panning the map.
  mapActions.fitBounds.length = 0;
  await act(async () => {
    mapProps.onMapClick?.({
      world: { x: 120, z: 340 },
      screen: { x: 300, y: 200 },
      view: { offsetX: 0, offsetY: 500, zoom: 0.5 },
      button: 0,
      event: new window.MouseEvent("click") as unknown as MouseEvent,
    });
  });
  await flush();
  assert.ok(container.querySelector(".map-nav__card .map-nav__place"), "map click opens place card");
  assert.equal(mapActions.fitBounds.length, 0, "map click must not change viewport position or zoom");
  const clearAfterPick = container.querySelector<HTMLButtonElement>(".map-nav-search__clear");
  assert.ok(clearAfterPick);
  await act(async () => { clearAfterPick.click(); });
  await flush();

  // 5. Left toggle button switches between search and pins mode.
  await act(async () => { modeToggle.click(); });
  await flush();
  assert.equal(modeToggle.getAttribute("aria-pressed"), "true");
  assert.equal(mapProps.cursor, "crosshair");
  assert.ok(container.querySelector(".map-nav__card .map-pins"), "pins panel rendered in detached card");

  // Clicking the toggle again switches back to search mode and hides the pins card.
  await act(async () => { modeToggle.click(); });
  await flush();
  assert.equal(modeToggle.getAttribute("aria-pressed"), "false");
  assert.equal(mapProps.cursor, undefined);
  assert.equal(container.querySelector(".map-nav__card"), null);

  // Focusing the search bar while in pin mode also switches back to search mode cleanly.
  await act(async () => { modeToggle.click(); });
  await flush();
  assert.equal(modeToggle.getAttribute("aria-pressed"), "true");
  const inputInPins = container.querySelector<HTMLInputElement>("input[role='combobox']");
  assert.ok(inputInPins, "search input remains accessible beside toggle");
  await act(async () => {
    inputInPins.focus();
  });
  await flush();
  assert.equal(modeToggle.getAttribute("aria-pressed"), "false");
  assert.equal(mapProps.cursor, undefined);
  assert.equal(container.querySelector(".map-nav__card"), null);

  // 6. With an aerial photo available, bottom-left toggle cycles flat -> terrain -> aerial -> flat.
  await act(async () => { root.render(null); });
  mockSaveId = "save_1";
  mockState.aerialManifest = {
    tile_size: 512,
    min_x: -500,
    min_z: -500,
    width: 1000,
    height: 1000,
    levels: [{ meters_per_pixel: 2, width: 500, height: 500, columns: 1, rows: 1 }],
  };
  await act(async () => {
    root.render(<CityMapWindow apiBaseUrl="http://test" />);
  });
  await flush();

  const aerialCycleBtn = container.querySelector<HTMLButtonElement>(".city-map-window__bottom-row .city-map-window__basemap-toggle");
  assert.ok(aerialCycleBtn, "base map toggle exists with aerial photo");
  assert.equal(aerialCycleBtn.dataset.basemap, "flat");
  assert.equal(aerialCycleBtn.dataset.nextBasemap, "terrain");

  await act(async () => { aerialCycleBtn.click(); });
  await flush();
  assert.equal(aerialCycleBtn.dataset.basemap, "terrain");
  assert.equal(aerialCycleBtn.dataset.nextBasemap, "aerial");
  assert.equal(mapProps.layers?.elevation, true);
  assert.equal(mapProps.aerialPhoto, null);

  await act(async () => { aerialCycleBtn.click(); });
  await flush();
  assert.equal(aerialCycleBtn.dataset.basemap, "aerial");
  assert.equal(aerialCycleBtn.dataset.nextBasemap, "flat");
  assert.equal(mapProps.layers?.elevation, false);
  assert.equal(mapProps.aerialPhoto?.saveId, "save_1");
  assert.equal(mapProps.aerialPlaceholder, null);

  await act(async () => { aerialCycleBtn.click(); });
  await flush();
  assert.equal(aerialCycleBtn.dataset.basemap, "flat");
  assert.equal(aerialCycleBtn.dataset.nextBasemap, "terrain");
  assert.equal(mapProps.layers?.elevation, false);
  assert.equal(mapProps.aerialPhoto, null);

  // 7. New map overlays: industry agglomeration (category + variant dropdowns) and parcel metrics (floors / land price).
  const overlaySelect = container.querySelector<HTMLSelectElement>(".city-map-window__overlay select");
  assert.ok(overlaySelect, "overlay selector exists");
  const setSelectValue = (select: HTMLSelectElement, value: string) => {
    const setter = Object.getOwnPropertyDescriptor(window.HTMLSelectElement.prototype, "value")?.set;
    setter?.call(select, value);
    select.dispatchEvent(new window.Event("change", { bubbles: true }));
  };

  await act(async () => { setSelectValue(overlaySelect, "industry"); });
  await flush();
  assert.equal(mapProps.industryLocations?.length, 3, "all industry locations passed by default");
  const industrySelect = container.querySelector<HTMLSelectElement>("select[aria-label='cityMap.industry.industryLabel']");
  const variantSelect = container.querySelector<HTMLSelectElement>("select[aria-label='cityMap.industry.variantLabel']");
  assert.ok(industrySelect && variantSelect, "industry category and business type dropdowns rendered");

  await act(async () => { setSelectValue(industrySelect, "3"); });
  await flush();
  assert.equal(mapProps.industryLocations?.length, 2, "filtered to manufacturing category");

  await act(async () => { setSelectValue(variantSelect, "1029"); });
  await flush();
  assert.equal(mapProps.industryLocations?.length, 1, "filtered to single business variant");
  assert.equal(mapProps.industryLocations?.[0].variant, 1029);

  await act(async () => { setSelectValue(overlaySelect, "floors"); });
  await flush();
  assert.equal(mapProps.parcelMetric, "floors");
  assert.equal(mapProps.industryLocations, undefined);
  await act(async () => {
    mapProps.onParcelMetricStats?.({ kind: "floors", min: 1, max: 8, count: 12 });
  });
  await flush();
  assert.ok(container.querySelector(".city-map-window__legend .city-map-window__legend-bar"), "floors legend bar rendered");

  await act(async () => { setSelectValue(overlaySelect, "landPrice"); });
  await flush();
  assert.equal(mapProps.parcelMetric, "land_price");
  await act(async () => {
    mapProps.onParcelMetricStats?.({ kind: "land_price", min: 1000, max: 50000, count: 12 });
  });
  await flush();
  assert.ok(container.querySelector(".city-map-window__legend .city-map-window__legend-bar"), "land price legend bar rendered");

  // 8. Parcel color coding overlays: buildable parcels by building category, and the district of each parcel.
  await act(async () => { setSelectValue(overlaySelect, "buildable"); });
  await flush();
  assert.equal(mapProps.parcelMetric, "none");
  assert.deepEqual(mapProps.parcelColoring, { mode: "buildable", buildingType: BUILDING_APARTMENT, color: "#2e7d32" });
  const buildableSelect = container.querySelector<HTMLSelectElement>("select[aria-label='cityMap.overlay.buildable']");
  assert.ok(buildableSelect, "building category dropdown rendered");
  await act(async () => { setSelectValue(buildableSelect, "BUILDING_FACTORY"); });
  assert.deepEqual(mapProps.parcelColoring, { mode: "buildable", buildingType: BUILDING_FACTORY, color: "#fbc02d" });

  await act(async () => { setSelectValue(overlaySelect, "parcelZone"); });
  assert.deepEqual(mapProps.parcelColoring, { mode: "zone" });
  assert.equal(container.querySelector(".city-map-window__overlay .map-color-swatch"), null, "district colors need no legend");

  // 9. Underground resources are only a layer button, shown together with any overlay.
  const resourceBtn = container.querySelector<HTMLButtonElement>("button[aria-label='cityMap.layers.resources']");
  assert.ok(resourceBtn, "resource button sits among the layer buttons");
  assert.ok(![...overlaySelect.options].some((option) => option.value === "resources"));
  await act(async () => { resourceBtn.click(); });
  await flush();
  assert.deepEqual(mapProps.resourceAreas,
    [{ productId: 10, name: "Ore deposit", polygon: [[0, 0], [10, 0], [10, 10]], center_point: [7, 3] }]);
  assert.deepEqual(mapProps.parcelColoring, { mode: "zone" }, "the overlay stays on");

  const infraBtn = container.querySelector<HTMLButtonElement>(".city-map-window__toolbar button[aria-label='cityMap.layers.infrastructure']");
  assert.ok(infraBtn);
  assert.equal(mapProps.layers?.infrastructure, false);
  await act(async () => { infraBtn.click(); });
  assert.equal(infraBtn.getAttribute("aria-pressed"), "true");
  assert.equal(mapProps.layers?.infrastructure, true);
  assert.deepEqual(mapProps.parcelColoring, { mode: "zone" });
  await act(async () => { infraBtn.click(); });
  assert.equal(mapProps.layers?.infrastructure, false);

  // 10. Building and road color coding: independent checkboxes in one row each on the bottom edge.
  const [buildingCheck, roadCheck] = container.querySelectorAll<HTMLInputElement>(".map-color-row input");
  assert.equal(mapProps.buildingColoring, null);
  assert.equal(mapProps.roadColoring, null);
  assert.equal(container.querySelector(".map-color-row__panel"), null, "no settings while both are off");
  assert.equal(container.querySelectorAll(".city-map-window__toolbar :is(select, input)").length, 0, "the top holds only layer buttons");

  await act(async () => { buildingCheck.click(); });
  await act(async () => { roadCheck.click(); });
  assert.deepEqual(mapProps.buildingColoring, { mode: "floor", space: SPACE_RESIDENCE, color: "#4caf50" });
  assert.equal(mapProps.roadColoring, "traffic");
  assert.deepEqual(
    [...container.querySelector(".city-map-window__bottom-row")!.children].map((el) => el.className.split(" ").at(-1)),
    ["city-map-window__basemap-toggle", "city-map-window__overlay", "map-color-row", "map-color-row"],
    "bottom row order"
  );

  const row = (index: number) => container.querySelectorAll<HTMLElement>(".map-color-row")[index];
  const choose = async (index: number, label: string) => {
    const button = [...row(index).querySelectorAll<HTMLButtonElement>(".map-color-row__choice")]
      .find((el) => el.textContent === label);
    assert.ok(button, `${label} is offered`);
    await act(async () => { button.click(); });
  };
  await choose(0, "display.subSpaceFactory");
  assert.deepEqual(mapProps.buildingColoring, { mode: "floor", space: SPACE_FACTORY, color: "#fbc02d" });
  assert.deepEqual([...row(0).children].slice(0, -1).map((el) => el.textContent),
    ["display.layerBuilding", "cityMap.coloring.floor", "", "display.subSpaceFactory"], "the line shows the choice and its color");
  await choose(1, "display.subPedestrian");
  assert.equal(mapProps.roadColoring, "pedestrian");
  await choose(1, "cityMap.coloring.accidentRisk");
  assert.equal(mapProps.roadColoring, "accidentRisk");
  assert.ok(![...row(1).querySelectorAll("button")].some((el) => el.textContent === "display.subPedestrian"),
    "traffic options are hidden for other kinds");
  await choose(0, "path.zoneName");
  assert.deepEqual(mapProps.buildingColoring, { mode: "zone" });

  // Turning a color coding off keeps its choice.
  await act(async () => { roadCheck.click(); });
  assert.equal(mapProps.roadColoring, null);
  assert.equal(container.querySelectorAll(".map-color-row__panel").length, 1);
  await act(async () => { roadCheck.click(); });
  assert.equal(mapProps.roadColoring, "accidentRisk");

  console.log("PASS: city-map-window");
} finally {
  act(() => root.unmount());
}
