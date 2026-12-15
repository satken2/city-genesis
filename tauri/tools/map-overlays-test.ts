import assert from "node:assert/strict";
import {
  INDUSTRY_ACCOMMODATION,
  INDUSTRY_AGRICULTURE,
  INDUSTRY_BUSINESS_SERVICES,
  INDUSTRY_CONSTRUCTION,
  INDUSTRY_GOVERNMENT,
  INDUSTRY_HEALTH,
  INDUSTRY_INFORMATION,
  INDUSTRY_MANUFACTURING,
  INDUSTRY_MINING,
  INDUSTRY_OTHER_SERVICES,
  INDUSTRY_REAL_ESTATE,
  INDUSTRY_TRADE,
  INDUSTRY_TRANSPORT,
  INDUSTRY_UTILITIES,
} from "../src/constants";
import { MAP_SYMBOLS } from "../src/components/map/mapSymbols";
import {
  getParcelMetricRampStops,
  normalizeParcelMetric,
  parcelMetricBinIndex,
  parcelMetricDomain,
} from "../src/components/map/parcelMetricOverlay";
import {
  clusterIndustryLocations,
  filterIndustryLocations,
  formatClusterCount,
  industryClusterRadius,
  industryStyle,
  summarizeIndustryOptions,
  type IndustryLocation,
} from "../src/components/map/industryOverlay";

// 1. Parcel metric ramp starts at pure white and ends at deep red.
const stops = getParcelMetricRampStops();
assert.equal(stops[0], "rgb(255, 255, 255)");
assert.equal(stops[stops.length - 1], "rgb(185, 28, 28)");

// 2. Floor domain anchors low end at 1F so 1-story parcels stay white while scaling high end to max floors.
assert.deepEqual(parcelMetricDomain("floors", 2, 10, 5), { min: 1, max: 10 });
assert.deepEqual(parcelMetricDomain("floors", 1, 1, 3), { min: 1, max: 1 });
assert.equal(normalizeParcelMetric(1, 1, 10), 0);
assert.equal(normalizeParcelMetric(10, 1, 10), 1);
assert.equal(parcelMetricBinIndex(0), 0);
assert.equal(parcelMetricBinIndex(1), 23);

// Land price uses the citywide min–max domain directly.
assert.deepEqual(parcelMetricDomain("land_price", 500, 2500, 10), { min: 500, max: 2500 });
assert.equal(normalizeParcelMetric(1500, 500, 2500), 0.5);

// 3. Every INDUSTRY_* classification resolves to a valid MAP_SYMBOLS path.
const allIndustries = [
  INDUSTRY_AGRICULTURE,
  INDUSTRY_MINING,
  INDUSTRY_MANUFACTURING,
  INDUSTRY_UTILITIES,
  INDUSTRY_CONSTRUCTION,
  INDUSTRY_TRADE,
  INDUSTRY_TRANSPORT,
  INDUSTRY_ACCOMMODATION,
  INDUSTRY_INFORMATION,
  INDUSTRY_REAL_ESTATE,
  INDUSTRY_BUSINESS_SERVICES,
  INDUSTRY_GOVERNMENT,
  INDUSTRY_HEALTH,
  INDUSTRY_OTHER_SERVICES,
];
for (const industry of allIndustries) {
  const style = industryStyle(industry);
  assert.ok(MAP_SYMBOLS[style.symbol], `symbol missing for industry ${industry}`);
  assert.ok(style.color.startsWith("#"), `color missing for industry ${industry}`);
}

// 4. Industry filtering and option summarization.
const locations: IndustryLocation[] = [
  { x: 0, z: 0, industry: INDUSTRY_MANUFACTURING, variant: 1029, count: 2 },
  { x: 10, z: 0, industry: INDUSTRY_MANUFACTURING, variant: 1004, count: 3 },
  { x: 200, z: 0, industry: INDUSTRY_TRADE, variant: 1005, count: 4 },
  { x: 0, z: 0, industry: INDUSTRY_TRADE, variant: 1005, count: 1 },
];

const summary = summarizeIndustryOptions(locations);
assert.equal(summary.totalCount, 10);
assert.deepEqual(summary.industries, [
  { industry: INDUSTRY_MANUFACTURING, count: 5 },
  { industry: INDUSTRY_TRADE, count: 5 },
]);
assert.deepEqual(summary.variants, [
  { industry: INDUSTRY_MANUFACTURING, variant: 1004, count: 3 },
  { industry: INDUSTRY_MANUFACTURING, variant: 1029, count: 2 },
  { industry: INDUSTRY_TRADE, variant: 1005, count: 5 },
]);

assert.equal(filterIndustryLocations(locations, INDUSTRY_MANUFACTURING, null).length, 2);
assert.equal(filterIndustryLocations(locations, INDUSTRY_MANUFACTURING, 1029).length, 1);
assert.equal(filterIndustryLocations(locations, null, 1005).length, 2);

// 5. Screen-space clustering merges close same-industry sites when zoomed out and splits when zoomed in.
const zoomedOut = clusterIndustryLocations(
  filterIndustryLocations(locations, INDUSTRY_MANUFACTURING, null),
  { offsetX: -100, offsetY: 100, zoom: 1 },
  400,
  400
);
assert.equal(zoomedOut.length, 1, "nearby manufacturing sites cluster into one hub");
assert.equal(zoomedOut[0].count, 5);
assert.ok(zoomedOut[0].radius > industryClusterRadius(1), "cluster radius grows with count");

const zoomedIn = clusterIndustryLocations(
  filterIndustryLocations(locations, INDUSTRY_MANUFACTURING, null),
  { offsetX: -10, offsetY: 10, zoom: 10 },
  400,
  400
);
assert.equal(zoomedIn.length, 2, "zooming in separates the two sites");

// When viewing all industries, overlapping hubs keep the largest industry on top.
const allView = clusterIndustryLocations(
  locations,
  { offsetX: -100, offsetY: 100, zoom: 1 },
  400,
  400
);
assert.equal(allView.length, 2, "manufacturing hub at (0,0) hides smaller trade point at (0,0), keeps distant trade at (200,0)");
assert.equal(allView.find((c) => c.industry === INDUSTRY_MANUFACTURING)?.count, 5);
assert.equal(allView.find((c) => c.industry === INDUSTRY_TRADE)?.count, 4);

assert.equal(formatClusterCount(12), "12");
assert.equal(formatClusterCount(1500), "1k+");

console.log("PASS: map-overlays");
