import { forwardRef, useImperativeHandle } from "react";
import type { CityMapBounds, CityMapCanvasHandle, CityMapCanvasProps } from "../../src/components/map/CityMapCanvas";

export { DEFAULT_CITY_MAP_LAYERS } from "../../src/components/map/CityMapCanvas";
export { getHeatmapRampStops } from "../../src/components/map/mapHeatmap";
export { getParcelMetricRampStops } from "../../src/components/map/parcelMetricOverlay";

export let mapProps: CityMapCanvasProps;
export const mapActions = { resetView: 0, reload: 0, fitBounds: [] as CityMapBounds[] };

export const CityMapCanvas = forwardRef<CityMapCanvasHandle, CityMapCanvasProps>((props, ref) => {
  mapProps = props;
  useImperativeHandle(ref, () => ({
    resetView: () => { mapActions.resetView += 1; },
    reload: () => { mapActions.reload += 1; },
    fitBounds: (b: CityMapBounds) => { mapActions.fitBounds.push(b); },
    reloadVectors: () => {},
  }));
  return <div data-testid="mock-city-map-canvas" />;
});
