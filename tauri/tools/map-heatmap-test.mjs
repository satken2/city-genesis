import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";
import ts from "typescript";

const { outputText } = ts.transpileModule(readFileSync(new URL("../src/components/map/mapHeatmap.ts", import.meta.url), "utf8"), {
  compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
});
const exports = {};
// The palette comes from CSS variables, which do not exist here; use its default ends.
const palette = { INDICATOR_COLORS: ["#ff4444", "#00ff00"], resolveIndicatorStops: () => [[255, 68, 68], [0, 255, 0]] };
vm.runInNewContext(outputText, { exports, require: () => palette });
const { effectiveHeatmapMode, pickHeatmapLod, heatmapPixels, getHeatmapRampStops } = exports;

for (const kind of ["noise", "pollution", "crime", "sunshine"]) {
  const pixels = heatmapPixels(new Uint16Array([0, 16384, 32768, 65535]), kind);
  const alpha = [3, 7, 11, 15].map((i) => pixels[i]);
  assert.equal(alpha[0], 0, "zero load must be transparent");
  assert.ok(alpha[0] < alpha[1] && alpha[1] < alpha[2] && alpha[2] < alpha[3]);
  assert.ok(alpha[3] < 255, "the ground remains visible at maximum load");
  assert.equal(effectiveHeatmapMode(kind, "sources"), ["noise", "pollution"].includes(kind) ? "sources" : "overlay");
  assert.equal(effectiveHeatmapMode(kind, "overlay"), "overlay");
  assert.ok(getHeatmapRampStops(kind)[0].endsWith(", 0)"));
}
// The area image is signed: its neutral midpoint is transparent, and it fades out from both ends.
const signed = heatmapPixels(new Uint16Array([0, 16384, 32767, 32768, 49151, 65535]), "area_image");
const signedAlpha = [3, 7, 11, 15, 19, 23].map((i) => signed[i]);
assert.deepEqual(signedAlpha.slice(2, 4), [0, 0], "neutral must be transparent");
assert.ok(signedAlpha[0] > signedAlpha[1] && signedAlpha[1] > 0 && signedAlpha[4] > 0 && signedAlpha[5] > signedAlpha[4]);
assert.deepEqual([...signed.slice(0, 3)], [255, 68, 68]);
assert.deepEqual([...signed.slice(20, 23)], [0, 255, 0]);
assert.equal(getHeatmapRampStops("area_image")[1], "transparent");
assert.equal(effectiveHeatmapMode("area_image", "sources"), "overlay");
const levels = [5, 20, 80].map((spacing) => ({ rows: 10, cols: 10, spacing }));
assert.equal(pickHeatmapLod(levels, 1), 0);
assert.equal(pickHeatmapLod(levels, 0.05), 1);
assert.equal(pickHeatmapLod(levels, 0.01), 2);
console.log("PASS: zero transparency, increasing opacity, zoom LOD, sources only for noise/pollution, legend alpha");
