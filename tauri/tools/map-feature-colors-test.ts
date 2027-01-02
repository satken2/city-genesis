import assert from "node:assert/strict";
import {
  BUILDING_FACTORY, BUILDING_HOUSE, PARCEL_TEMPORARY, PATH_STREET, PATH_TRACK, PATH_WALKWAY,
  SPACE_OFFICE, SPACE_RESIDENCE, SPACE_RETAIL,
} from "../src/constants";
import {
  buildingColorOf, goodnessScale, groupParcelsByColor, pathColorOf, zoneColorMap,
  type BuildingColoring, type RoadColoring,
} from "../src/components/map/featureColors";

const paletteOverrides: Record<string, string> = {};
Object.assign(globalThis, {
  document: { documentElement: {} },
  window: { getComputedStyle: () => ({ getPropertyValue: (name: string) => paletteOverrides[name] ?? "" }) },
});

const goodness = goodnessScale();
assert.equal(goodness(0), "rgb(255, 68, 68)");
assert.equal(goodness(1), "rgb(0, 255, 0)");
assert.equal(goodness(-3), goodness(0), "values outside 0–1 take the end colors");
assert.equal(goodness(undefined), null);

paletteOverrides["--indicator-good"] = "#3296ff";
assert.equal(goodnessScale()(1), "rgb(50, 150, 255)", "a new scale follows the selected palette");
assert.equal(goodness(1), "rgb(0, 255, 0)");

const square = (x: number): [number, number][] => [[x, 0], [x + 10, 0], [x + 10, 10], [x, 10]];
const zones = [
  { zone_id: 1, color: "#112233", polygon: square(0) },
  { zone_id: 2, color: "#445566", polygon: square(10) },
];
const zoneColors = zoneColorMap(zones);
const noRisks = new Map<number, number>();

const building = (values: object, coloring: BuildingColoring) => buildingColorOf(values, coloring, goodness, zoneColors);
const offices: BuildingColoring = { mode: "floor", space: SPACE_OFFICE, color: "#9c27b0" };
assert.equal(building({ space_types: SPACE_RETAIL | SPACE_OFFICE }, offices), "#9c27b0");
assert.equal(building({ space_types: SPACE_RESIDENCE }, offices), null);
assert.equal(building({ durability: 1 }, { mode: "durability" }), goodness(1));
assert.equal(building({ zone_id: 2 }, { mode: "zone" }), "#445566");
assert.equal(building({ zone_id: -1 }, { mode: "zone" }), null);
assert.equal(building({ public_facility: false }, { mode: "public" }), null);
assert.notEqual(building({ public_facility: true }, { mode: "public" }), null);

const path = (path_type: number, values: object, coloring: RoadColoring, risks = noRisks) =>
  pathColorOf({ path_id: 5, path_type, ...values }, coloring, goodness, zoneColors, risks);
assert.equal(path(PATH_STREET, { utilization: 1.4 }, "traffic"), goodness(0));
assert.equal(path(PATH_STREET, { utilization: 1.4 }, "rail"), null, "rail traffic colors tracks only");
assert.equal(path(PATH_TRACK, { utilization: 0 }, "rail"), goodness(1));
assert.equal(path(PATH_TRACK, { utilization: 0 }, "traffic"), null);
assert.equal(path(PATH_WALKWAY, { path_traffic: { "1": 60, "3": 40 } }, "pedestrian"), goodness(0));
assert.equal(path(PATH_STREET, { path_traffic: {} }, "pedestrian"), goodness(1));
assert.equal(path(PATH_STREET, { base_speed: 100 }, "speed"), goodness(1));
assert.equal(path(PATH_STREET, {}, "speed"), null);
assert.equal(path(PATH_STREET, {}, "accidentRisk"), null, "roads keep their color until risks arrive");
assert.equal(path(PATH_STREET, {}, "accidentRisk", new Map([[5, 1]])), goodness(0));
assert.equal(path(PATH_WALKWAY, {}, "accidentRisk", new Map([[5, 1]])), null);
assert.equal(path(PATH_STREET, { zone_id: 1 }, "zone"), "#112233");

const parcels = [
  { id: "a", center_point: [5, 5], allowed_bd_mask: BUILDING_HOUSE },
  { id: "b", center_point: [15, 5], allowed_bd_mask: BUILDING_HOUSE | BUILDING_FACTORY },
  { id: "c", center_point: [50, 5], allowed_bd_mask: 0 },
  { id: "d", center_point: [5, 5], allowed_bd_mask: BUILDING_FACTORY, parcel_type: PARCEL_TEMPORARY },
];
const idsByColor = (groups: Map<string, typeof parcels>) =>
  Object.fromEntries([...groups].map(([color, items]) => [color, items.map(({ id }) => id)]));
assert.deepEqual(
  idsByColor(groupParcelsByColor(parcels, { mode: "buildable", buildingType: BUILDING_FACTORY, color: "#fbc02d" }, zones)),
  { "#fbc02d": ["b"] }
);
assert.deepEqual(idsByColor(groupParcelsByColor(parcels, { mode: "zone" }, zones)), { "#112233": ["a"], "#445566": ["b"] });

console.log("PASS: map-feature-colors");
