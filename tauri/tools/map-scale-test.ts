import assert from "node:assert/strict";
import { computeMapScale, DEFAULT_SCALE_BAR_MAX_PX } from "../src/components/map/mapScale";

// Known zoom levels produce exact 1-2-5 metric distances and matching pixel widths.
{
  const s100 = computeMapScale(1);
  assert.equal(s100.meters, 100);
  assert.equal(s100.label, "100 m");
  assert.ok(Math.abs(s100.widthPx - 100) < 1e-9);

  const s1km = computeMapScale(0.1);
  assert.equal(s1km.meters, 1000);
  assert.equal(s1km.label, "1 km");
  assert.ok(Math.abs(s1km.widthPx - 100) < 1e-9);

  const s20km = computeMapScale(0.005);
  assert.equal(s20km.meters, 20000);
  assert.equal(s20km.label, "20 km");
  assert.ok(Math.abs(s20km.widthPx - 100) < 1e-9);

  const s500m = computeMapScale(0.15);
  assert.equal(s500m.meters, 500);
  assert.equal(s500m.label, "500 m");
  assert.ok(Math.abs(s500m.widthPx - 75) < 1e-9);

  const s10cm = computeMapScale(1000);
  assert.equal(s10cm.label, "10 cm");
  assert.ok(Math.abs(s10cm.widthPx - 100) < 1e-9);
}

// Across the entire CityMapCanvas zoom range (0.005..1000), bar width stays within [40%, 100%] of maxWidthPx.
for (let z = 0.005; z <= 1000; z *= 1.13) {
  const s = computeMapScale(z);
  assert.ok(s.widthPx >= DEFAULT_SCALE_BAR_MAX_PX * 0.4 - 1e-9, `zoom=${z} widthPx=${s.widthPx} too small`);
  assert.ok(s.widthPx <= DEFAULT_SCALE_BAR_MAX_PX + 1e-9, `zoom=${z} widthPx=${s.widthPx} too large`);
  assert.ok(Math.abs(s.widthPx - s.meters * z) < 1e-9, `zoom=${z} widthPx mismatch`);
}

// Invalid zoom values safely fall back to zoom = 1.
assert.equal(computeMapScale(0).label, "100 m");
assert.equal(computeMapScale(-2).label, "100 m");
assert.equal(computeMapScale(Number.NaN).label, "100 m");

console.log("map-scale-test: ok");
