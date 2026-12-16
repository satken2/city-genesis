import assert from "node:assert/strict";
import {
  buildPowerGenerationRows,
  buildPowerGenerationSeries,
  type PowerGenerationStatsData,
} from "../src/components/budget/powerGeneration";
import type { AgentMasterEntry } from "../src/types";

const masterEntry = (display_name: string, production_headroom: number): AgentMasterEntry => ({
  display_name,
  type: 10,
  building: true,
  description: "",
  space_type: 1,
  production_headroom,
});

const agentsMaster: Record<number, AgentMasterEntry> = {
  1054: masterEntry("Solar", -1),
  1055: masterEntry("Wind", -1),
  1056: masterEntry("Thermal", 1.2),
  1057: masterEntry("Nuclear", -1),
  1071: masterEntry("Offshore Wind", -1),
};

const baseData: PowerGenerationStatsData = {
  epoch: 3,
  unit: "MWh",
  variants: [1054, 1055, 1056, 1057, 1071],
  history: [
    { epoch: 1, by_variant: { "1056": 50 } },
    { epoch: 2, by_variant: { "1054": 30, "1056": 20 } },
    { epoch: 3, by_variant: { "1054": 40, "1057": 60 } },
  ],
};

// Only variants with positive generation appear; constant-output sources stack below demand-following sources.
const series = buildPowerGenerationSeries(baseData, agentsMaster);
assert.deepEqual(
  series.map((s) => s.variant),
  [1054, 1057, 1056],
  "constant-output generators precede demand-following generators, ordered by variant ID within each group",
);
assert.deepEqual(
  series.map((s) => s.name),
  ["Solar", "Nuclear", "Thermal"],
);

// Colors stay stable when another generator type starts producing in a later epoch.
const thermalOnly: PowerGenerationStatsData = {
  ...baseData,
  history: [{ epoch: 1, by_variant: { "1056": 50 } }],
};
const thermalColorBefore = buildPowerGenerationSeries(thermalOnly, agentsMaster)[0].color;
const thermalColorAfter = series.find((s) => s.variant === 1056)?.color;
assert.equal(thermalColorBefore, thermalColorAfter, "adding another power source must not shift existing colors");

// Rows are scaled to kWh and aligned to the same relative-years axis as PublicServiceTrendChart.
const rows = buildPowerGenerationRows(baseData, series, 30, 1000);
assert.equal(rows.length, 3);
assert.equal(rows[0].years, -2 / 12);
assert.equal(rows[0]["1054"], 0);
assert.equal(rows[0]["1056"], 50000);
assert.equal(rows[0].total, 50000);
assert.equal(rows[1]["1054"], 30000);
assert.equal(rows[1]["1056"], 20000);
assert.equal(rows[1].total, 50000);
assert.equal(rows[2].years, 0);
assert.equal(rows[2]["1054"], 40000);
assert.equal(rows[2]["1057"], 60000);
assert.equal(rows[2]["1056"], 0);
assert.equal(rows[2].total, 100000);

// Empty or all-zero history yields no series or rows.
const emptyData: PowerGenerationStatsData = {
  epoch: 2,
  unit: "MWh",
  variants: [1054, 1056],
  history: [
    { epoch: 1, by_variant: {} },
    { epoch: 2, by_variant: { "1054": 0 } },
  ],
};
assert.deepEqual(buildPowerGenerationSeries(emptyData, agentsMaster), []);
assert.deepEqual(buildPowerGenerationRows(emptyData, [], 30, 1000), []);

console.log("PASS: power generation mix series ordering, color stability and scaling");
