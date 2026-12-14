/**
 * Floating controls for city map layers, overlays, overview reset, reload, and overlay legends.
 *
 * CityMapWindow and the browser's development map page (web/debug-map/) share these controls.
 * This hook owns display state; callers pass it to CityMapCanvas and place toolbar, actions, and legend on the map.
 *
 * The toolbar floats transparently over the map in two rows: layer toggles and overlay selection first, then settings
 * for the selected overlay (public transport type, heatmap type, or infrastructure goods). Hide the second row for
 * overlays without settings. Overlays all color the map, so select only one at a time.
 * Base map switching (flat -> terrain -> aerial, showing a tiled notice when no aerial photo exists yet) is returned
 * separately as baseMapToggle for the bottom-left corner, and overview reset / reload are returned as actions for the
 * bottom-right corner.
 * Infrastructure choices (useInfraProducts) and the legend (InfraMapLegend) are shared with the public facility map.
 */

import { useCallback, useEffect, useMemo, useState, type ReactNode, type RefObject } from "react";
import { useTranslation } from "react-i18next";
import {
  DEFAULT_CITY_MAP_LAYERS,
  getHeatmapRampStops,
  type CityMapCanvasHandle,
  type CityMapHeatmapActiveKind,
  type CityMapHeatmapKind,
  type CityMapHeatmapMode,
  type CityMapHeatmapStats,
  type CityMapLayerVisibility,
  type CityMapResourceArea,
} from "./CityMapCanvas";
import "./CityMapWindow.css";
import { MAP_SYMBOLS, type MapSymbol } from "./mapSymbols";
import { BaseMapPreview, type BaseMapMode } from "./BaseMapPreview";
import type { AerialPhoto } from "./aerialPhoto";
import { useInfraSelection, type InfraSelection } from "./infraOverlay";
import { InfraMapLegend } from "./InfraMapLegend";
import { useMasterData } from "../../contexts/MasterDataContext";
import { RESOURCE_WATER } from "../../constants";
import type { MasterData } from "../../types";
import { buildApiUrl, describeError, fetchApi } from "../../utils/api";

export function MapIcon({ name, size = 20, className }: { name: MapSymbol; size?: number; className?: string }) {
  return (
    <svg
      className={className}
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.7"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d={MAP_SYMBOLS[name]} />
    </svg>
  );
}

/**
 * Toolbar layer button order and the layers each button toggles. Use the first layer's name.
 * Elevation (terrain) is switched via the bottom-left base map toggle rather than the top bar.
 * Tracks and arterial roads both show the city's structure, so toggle them together with one button.
 */
const LAYER_BUTTONS: { symbol: MapSymbol; layers: (keyof CityMapLayerVisibility)[] }[] = [
  { symbol: "contours", layers: ["contours"] },
  { symbol: "grid", layers: ["grid"] },
  { symbol: "zoneBorders", layers: ["zoneBorders"] },
  { symbol: "parcels", layers: ["parcels"] },
  { symbol: "buildings", layers: ["buildings"] },
  { symbol: "buildings3d", layers: ["buildings3d"] },
  { symbol: "station", layers: ["stations"] },
  { symbol: "interchange", layers: ["interchanges"] },
  { symbol: "allRoads", layers: ["allRoads"] },
  { symbol: "trunkRoads", layers: ["trunkRoads", "railways"] },
  { symbol: "labels", layers: ["labels"] },
];

type CityMapOverlay = "none" | "transit" | "heatmap" | "infra" | "resources";
const OVERLAYS: CityMapOverlay[] = ["none", "transit", "heatmap", "infra", "resources"];

type ApiResourceArea = {
  resource_type: number;
  resource_type_label: string;
  product_id: number;
  polygon: [number, number][];
};

type ResourceArea = CityMapResourceArea & { resourceType: number; label: string };

function buildResourceAreas(resources: ApiResourceArea[], resourceTypes?: MasterData["resource_types"]): ResourceArea[] {
  // 水源の種別 ID はマスターに従う。マスター取得前も同じ種別には同じ色を付ける。
  const waterTypes = new Set(resources
    .filter(({ resource_type, product_id }) => (resourceTypes?.[resource_type]?.product_id ?? product_id) === RESOURCE_WATER)
    .map(({ resource_type }) => resource_type));
  return resources
    .filter(({ polygon }) => polygon.length >= 3)
    .map(({ resource_type, resource_type_label, polygon }) => ({
      resourceType: resource_type,
      label: resourceTypes?.[resource_type]?.display_name ?? resource_type_label,
      polygon,
      // 水源以外は種別 ID ごとに色相を黄金角ずつずらす。
      color: waterTypes.has(resource_type) ? "#38bdf8" : `hsl(${(resource_type * 137.508) % 360}, 62%, 42%)`,
    }));
}

/** Cycle order for the bottom-left base map switcher. */
const BASE_MAP_MODES: BaseMapMode[] = ["flat", "terrain", "aerial"];

/** Display order of heatmap types. */
const HEATMAP_KINDS: CityMapHeatmapActiveKind[] = ["noise", "pollution", "crime", "sunshine", "nature"];

export type CityMapControls = {
  layers: CityMapLayerVisibility;
  heatmap: CityMapHeatmapKind;
  heatmapMode: CityMapHeatmapMode;
  /** Pass to CityMapCanvas's transitVariant. */
  transitVariant: number | null;
  /** Pass to CityMapCanvas's infraSelection. */
  infraSelection: InfraSelection | null;
  resourceAreas: CityMapResourceArea[] | undefined;
  /** Pass to CityMapCanvas's aerialPhoto. */
  aerialPhoto: AerialPhoto | null;
  /** Pass to CityMapCanvas's aerialPlaceholder (non-null when aerial mode is active without a photo). */
  aerialPlaceholder: string | null;
  /** Pass to CityMapCanvas's onHeatmapStats. */
  onHeatmapStats: (stats: CityMapHeatmapStats | null) => void;
  toolbar: ReactNode;
  /** Framed thumbnail button cycling base maps (flat -> terrain -> aerial) placed in the bottom-left corner. */
  baseMapToggle: ReactNode;
  /** Fit-view and reload action buttons placed above the bottom-right scale/zoom status. */
  actions: ReactNode;
  reload: () => void;
  /** Legend for the selected overlay. */
  legend: ReactNode;
};

export function useCityMapControls(
  apiBaseUrl: string,
  mapRef: RefObject<CityMapCanvasHandle | null>,
  onReload: () => void,
  initialInfraProductId?: number,
  aerial?: AerialPhoto | null,
): CityMapControls {
  const { t } = useTranslation();
  const masterData = useMasterData();
  const infra = useInfraSelection(apiBaseUrl, initialInfraProductId);
  const [layers, setLayers] = useState<CityMapLayerVisibility>({ ...DEFAULT_CITY_MAP_LAYERS });
  const [baseMap, setBaseMap] = useState<BaseMapMode>("flat");
  const [overlay, setOverlay] = useState<CityMapOverlay>(initialInfraProductId == null ? "none" : "infra");
  // Retain public transport type, heatmap type, and infrastructure goods separately to restore previous choices when switching overlays back.
  const [transitVariant, setTransitVariant] = useState<number | null>(null);
  const [heatmapKind, setHeatmapKind] = useState<CityMapHeatmapActiveKind>(HEATMAP_KINDS[0]);
  const [heatmapMode, setHeatmapMode] = useState<CityMapHeatmapMode>("overlay");
  const [heatmapStats, setHeatmapStats] = useState<CityMapHeatmapStats | null>(null);
  const [resourceResult, setResourceResult] = useState<{ resources: ApiResourceArea[] } | { error: unknown } | null>(null);
  const [resourceReloadVersion, setResourceReloadVersion] = useState(0);
  const showResources = overlay === "resources";

  useEffect(() => {
    setResourceResult(null);
    if (!showResources || !apiBaseUrl) return;

    const controller = new AbortController();
    fetchApi<{ resources: ApiResourceArea[] }>(buildApiUrl(apiBaseUrl, "/api/v1/resources"), {
      signal: controller.signal,
      cache: "reload",
    })
      .then(({ resources }) => {
        if (!controller.signal.aborted) setResourceResult({ resources });
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) setResourceResult({ error });
      });
    return () => controller.abort();
  }, [apiBaseUrl, showResources, resourceReloadVersion]);

  const reload = useCallback(() => {
    setResourceResult(null);
    setResourceReloadVersion((version) => version + 1);
    onReload();
  }, [onReload]);

  const toggleLayer = useCallback((keys: (keyof CityMapLayerVisibility)[]) => {
    setLayers((prev) => {
      const on = !prev[keys[0]];
      return { ...prev, ...Object.fromEntries(keys.map((key) => [key, on])) };
    });
  }, []);

  const transitTypes = Object.values(masterData?.transit ?? {});

  const overlayContent = overlay === "transit" ? (
    <select
      className="city-map-window__select"
      aria-label={t("cityMap.overlay.transit")}
      value={transitVariant ?? ""}
      onChange={(e) => setTransitVariant(e.target.value === "" ? null : Number(e.target.value))}
    >
      <option value="">{t("cityMap.overlay.transitAll")}</option>
      {transitTypes.map((type) => (
        <option key={type.transit_path_id} value={type.transit_path_id}>{type.display_name}</option>
      ))}
    </select>
  ) : overlay === "heatmap" ? (
    <div className="city-map-window__heatmap">
      {HEATMAP_KINDS.map((kind) => (
        <button
          key={kind}
          type="button"
          className={`city-map-heatmap-btn ${heatmapKind === kind ? "city-map-heatmap-btn--on" : ""}`}
          aria-pressed={heatmapKind === kind}
          aria-label={t(`cityMap.heatmap.${kind}`)}
          title={t(`cityMap.heatmap.${kind}`)}
          onClick={() => setHeatmapKind(kind)}
        >
          <MapIcon name={kind} />
        </button>
      ))}
      <label className="city-map-window__source-toggle">
        <button
          type="button"
          role="switch"
          aria-checked={heatmapMode === "sources"}
          aria-label={t("cityMap.heatmap.sources")}
          title={t("cityMap.heatmap.sources")}
          className="city-map-source-switch"
          onClick={() => setHeatmapMode((mode) => mode === "overlay" ? "sources" : "overlay")}
        >
          <span />
        </button>
        <span>{t("cityMap.heatmap.sources")}</span>
      </label>
    </div>
  ) : overlay === "infra" ? (
    <select
      className="city-map-window__select"
      aria-label={t("cityMap.overlay.infra")}
      value={infra.option?.productId ?? ""}
      onChange={(e) => infra.select(Number(e.target.value))}
    >
      {infra.options.map((p) => (
        <option key={p.productId} value={p.productId}>
          {masterData?.products[p.productId]?.display_name ?? String(p.productId)}
        </option>
      ))}
    </select>
  ) : null;

  const toolbar = (
    <div className="city-map-window__toolbar">
      <div className="city-map-window__toolbar-row">
        <div className="city-map-window__layer-toggles">
          {LAYER_BUTTONS.map(({ symbol, layers: keys }) => (
            <button
              key={keys[0]}
              type="button"
              className={`city-map-toggle ${layers[keys[0]] ? "city-map-toggle--on" : ""}`}
              aria-pressed={layers[keys[0]]}
              aria-label={t(`cityMap.layers.${keys[0]}`)}
              title={t(`cityMap.layers.${keys[0]}`)}
              onClick={() => toggleLayer(keys)}
            >
              <MapIcon name={symbol} />
            </button>
          ))}
        </div>
        <label className="city-map-window__overlay">
          <span className="city-map-window__overlay-label">{t("cityMap.overlay.title")}</span>
          <select
            className="city-map-window__select city-map-window__select--inline"
            value={overlay}
            onChange={(e) => setOverlay(e.target.value as CityMapOverlay)}
          >
            {OVERLAYS.map((mode) => (
              <option key={mode} value={mode}>{t(`cityMap.overlay.${mode}`)}</option>
            ))}
          </select>
        </label>
      </div>
      {overlayContent && <div className="city-map-window__toolbar-row">{overlayContent}</div>}
    </div>
  );

  const actions = (
    <div className="city-map-window__actions">
      <button
        type="button"
        className="city-map-window__btn"
        title={t("cityMap.fitView")}
        aria-label={t("cityMap.fitView")}
        onClick={() => mapRef.current?.resetView()}
      >
        <MapIcon name="fit" />
      </button>
      <button
        type="button"
        className="city-map-window__btn"
        title={t("cityMap.reload")}
        aria-label={t("cityMap.reload")}
        onClick={reload}
      >
        <MapIcon name="reload" />
      </button>
    </div>
  );

  const nextBaseMap = BASE_MAP_MODES[(BASE_MAP_MODES.indexOf(baseMap) + 1) % BASE_MAP_MODES.length];
  const nextBaseMapLabel = t(
    nextBaseMap === "terrain"
      ? "cityMap.layers.elevation"
      : nextBaseMap === "aerial"
        ? "cityMap.aerial.photo"
        : "cityMap.aerial.map"
  );

  const baseMapToggle = (
    <button
      type="button"
      className="city-map-window__basemap-toggle"
      data-basemap={baseMap}
      data-next-basemap={nextBaseMap}
      aria-label={nextBaseMapLabel}
      title={nextBaseMapLabel}
      onClick={() => setBaseMap(nextBaseMap)}
    >
      <BaseMapPreview mode={nextBaseMap} />
    </button>
  );

  const canvasLayers = useMemo(
    () => ({ ...layers, elevation: baseMap === "terrain", transitLines: overlay === "transit" }),
    [layers, baseMap, overlay]
  );
  const aerialPhoto = useMemo(
    () => (baseMap === "aerial" && aerial ? aerial : null),
    [baseMap, aerial]
  );
  const aerialPlaceholder = baseMap === "aerial" && !aerial ? t("cityMap.aerial.unavailable") : null;
  const infraSelection = overlay === "infra" ? infra.option?.selection ?? null : null;
  const resources = showResources && resourceResult && "resources" in resourceResult ? resourceResult.resources : undefined;
  const resourceTypes = masterData?.resource_types;
  const resourceAreas = useMemo(() => resources && buildResourceAreas(resources, resourceTypes), [resources, resourceTypes]);
  const resourceKeys = [...new Map(resourceAreas?.map((area) => [area.resourceType, area])).values()]
    .sort((a, b) => a.resourceType - b.resourceType);

  // Heatmap legend values use citywide intensity ranges for sources and fixed adverse-impact scores for grid display.
  const legend = infraSelection ? (
    <div className="city-map-window__legend city-map-window__legend--infra">
      <InfraMapLegend selection={infraSelection} />
    </div>
  ) : showResources ? (
    <div className="city-map-window__legend city-map-window__legend--resources">
      {resourceKeys.length > 0 ? resourceKeys.map(({ resourceType, label, color }) => (
        <span key={resourceType} className="city-map-window__resource-key">
          <span className="city-map-window__resource-swatch" style={{ backgroundColor: color }} />
          {label}
        </span>
      )) : resourceAreas ? t("cityMap.resources.noData")
        : resourceResult && "error" in resourceResult ? describeError(resourceResult.error, t)
        : t("common.loading")}
    </div>
  ) : overlay === "heatmap" && heatmapStats && (
    <div className="city-map-window__legend">
      {heatmapStats.count === 0 ? (
        <span className="city-map-window__legend-empty">
          {t("cityMap.heatmap.noData")}
        </span>
      ) : (
        <>
          <span className="city-map-window__legend-title">
            {t(`cityMap.heatmap.${heatmapStats.kind}`)}
            {heatmapStats.mode === "sources" && ` · ${t("cityMap.heatmap.sources")}`}
          </span>
          <span className="city-map-window__legend-value">
            {heatmapStats.min.toFixed(2)}
          </span>
          <span
            className="city-map-window__legend-bar"
            style={{
              background: `linear-gradient(to right, ${getHeatmapRampStops(
                heatmapStats.kind, heatmapStats.mode
              ).join(", ")})`,
            }}
          />
          <span className="city-map-window__legend-value">
            {heatmapStats.max.toFixed(2)}
          </span>
        </>
      )}
    </div>
  );

  return {
    layers: canvasLayers,
    heatmap: overlay === "heatmap" ? heatmapKind : "none",
    heatmapMode,
    transitVariant,
    infraSelection,
    resourceAreas,
    aerialPhoto,
    aerialPlaceholder,
    onHeatmapStats: setHeatmapStats,
    toolbar,
    baseMapToggle,
    actions,
    reload,
    legend,
  };
}
