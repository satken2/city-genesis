/**
 * Floating controls for city map layers, overlays, overview reset, reload, and overlay legends.
 *
 * CityMapWindow and the browser's development map page (web/debug-map/) share these controls.
 * This hook owns display state; callers pass it to CityMapCanvas and place toolbar, bottomRow, and actions on the map.
 *
 * The toolbar floats transparently over the map and holds only layer toggles, including underground resources.
 * bottomRow lines up everything that chooses or explains the map's colors along the bottom edge: base map switching (flat
 * -> terrain -> aerial, showing a tiled notice when no aerial photo exists yet), overlay selection, and building and road
 * color coding (MapColorCoding.tsx). Overlays all color the same areas, so select only one at a time; its settings (public
 * transport type, heatmap type, infrastructure goods, industry, or building category) and legend share one plate with the
 * selection. Overview reset / reload are returned as actions for the bottom-end corner.
 * Infrastructure choices (useInfraProducts) and the legend (InfraMapLegend) are shared with the public facility map.
 */

import { useCallback, useEffect, useMemo, useState, type ReactNode, type RefObject } from "react";
import { useTranslation } from "react-i18next";
import {
  DEFAULT_CITY_MAP_LAYERS,
  getHeatmapRampStops,
  getParcelMetricRampStops,
  type CityMapCanvasHandle,
  type CityMapHeatmapActiveKind,
  type CityMapHeatmapKind,
  type CityMapHeatmapMode,
  type CityMapHeatmapStats,
  type CityMapLayerVisibility,
  type IndustryLocation,
  type ParcelColoring,
  type ParcelMetricKind,
  type ParcelMetricStats,
} from "./CityMapCanvas";
import "./CityMapWindow.css";
import { MAP_SYMBOLS, type MapSymbol } from "./mapSymbols";
import { BaseMapPreview, type BaseMapMode } from "./BaseMapPreview";
import type { AerialPhoto } from "./aerialPhoto";
import { useInfraSelection, type InfraSelection } from "./infraOverlay";
import { InfraMapLegend } from "./InfraMapLegend";
import type { CityMapResourceArea } from "./resourceOverlay";
import { MapColorSwatch, useMapColorCoding, type MapColorCoding } from "./MapColorCoding";
import { BUILDABLE_TYPES } from "../display/displayConstants";
import {
  filterIndustryLocations,
  industryStyle,
  summarizeIndustryOptions,
} from "./industryOverlay";
import { useMasterData } from "../../contexts/MasterDataContext";
import {
  BUILDING_APARTMENT, BUILDING_FACTORY, BUILDING_FARM, BUILDING_HOUSE, BUILDING_MINE, BUILDING_OFFICE, BUILDING_OTHER,
  BUILDING_PORT, BUILDING_PUBLIC, BUILDING_RETAIL,
} from "../../constants";
import type { MasterData } from "../../types";
import { buildApiUrl, describeError, fetchApi } from "../../utils/api";
import { useCurrencyUnit } from "../../hooks/useCurrencyUnit";
import { resolveIntlLocale } from "../../utils/locale";
import { formatCompactAmount } from "../../utils/money";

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
  { symbol: "substation", layers: ["infrastructure"] },
  { symbol: "labels", layers: ["labels"] },
];

const OVERLAYS = [
  "none", "transit", "heatmap", "infra", "industry", "floors", "landPrice", "buildable", "parcelZone",
] as const;
type CityMapOverlay = (typeof OVERLAYS)[number];

const BUILDING_BITS: Record<string, number> = {
  BUILDING_APARTMENT, BUILDING_HOUSE, BUILDING_RETAIL, BUILDING_FACTORY, BUILDING_OFFICE, BUILDING_FARM, BUILDING_MINE,
  BUILDING_PORT, BUILDING_OTHER, BUILDING_PUBLIC,
};

type ApiResourceArea = {
  resource_type: number;
  product_id: number;
  polygon: [number, number][];
  center_point: [number, number] | null;
};

function buildResourceAreas(resources: ApiResourceArea[], resourceTypes?: MasterData["resource_types"]): CityMapResourceArea[] {
  return resources
    .filter(({ polygon }) => polygon.length >= 3)
    .map(({ resource_type, product_id, polygon, center_point }) => ({
      productId: product_id,
      name: resourceTypes?.[resource_type]?.display_name,
      polygon,
      center_point,
    }));
}

/** Cycle order for the base map switcher. */
const BASE_MAP_MODES: BaseMapMode[] = ["flat", "terrain", "aerial"];

/** Display order of heatmap types. */
const HEATMAP_KINDS: CityMapHeatmapActiveKind[] = ["noise", "pollution", "crime", "sunshine", "nature", "area_image"];

export type CityMapControls = {
  layers: CityMapLayerVisibility;
  heatmap: CityMapHeatmapKind;
  heatmapMode: CityMapHeatmapMode;
  /** Pass to CityMapCanvas's parcelMetric. */
  parcelMetric: ParcelMetricKind;
  /** Pass to CityMapCanvas's onParcelMetricStats. */
  onParcelMetricStats: (stats: ParcelMetricStats | null) => void;
  /** Pass to CityMapCanvas's industryLocations. */
  industryLocations: IndustryLocation[] | undefined;
  /** Pass to CityMapCanvas's transitVariant. */
  transitVariant: number | null;
  /** Pass to CityMapCanvas's infraSelection. */
  infraSelection: InfraSelection | null;
  resourceAreas: CityMapResourceArea[] | undefined;
  /** Pass to CityMapCanvas's buildingColoring, roadColoring, and parcelColoring. */
  buildingColoring: MapColorCoding["buildingColoring"];
  roadColoring: MapColorCoding["roadColoring"];
  parcelColoring: ParcelColoring | null;
  /** Pass to CityMapCanvas's aerialPhoto. */
  aerialPhoto: AerialPhoto | null;
  /** Pass to CityMapCanvas's aerialPlaceholder (non-null when aerial mode is active without a photo). */
  aerialPlaceholder: string | null;
  /** Pass to CityMapCanvas's onHeatmapStats. */
  onHeatmapStats: (stats: CityMapHeatmapStats | null) => void;
  toolbar: ReactNode;
  /** Base map switcher, overlay selection, and color coding rows along the bottom edge. */
  bottomRow: ReactNode;
  /** Fit-view and reload action buttons placed above the bottom-right scale/zoom status. */
  actions: ReactNode;
  reload: () => void;
};

export function useCityMapControls(
  apiBaseUrl: string,
  mapRef: RefObject<CityMapCanvasHandle | null>,
  onReload: () => void,
  initialInfraProductId?: number,
  aerial?: AerialPhoto | null,
): CityMapControls {
  const { t, i18n } = useTranslation();
  useCurrencyUnit();
  const locale = resolveIntlLocale(i18n.language);
  const masterData = useMasterData();
  const infra = useInfraSelection(apiBaseUrl, initialInfraProductId);
  const colorCoding = useMapColorCoding();
  const [layers, setLayers] = useState<CityMapLayerVisibility>({ ...DEFAULT_CITY_MAP_LAYERS });
  const [baseMap, setBaseMap] = useState<BaseMapMode>("flat");
  const [overlay, setOverlay] = useState<CityMapOverlay>(initialInfraProductId == null ? "none" : "infra");
  // Retain per-overlay selections separately to restore previous choices when switching overlays back.
  const [transitVariant, setTransitVariant] = useState<number | null>(null);
  const [heatmapKind, setHeatmapKind] = useState<CityMapHeatmapActiveKind>(HEATMAP_KINDS[0]);
  const [heatmapMode, setHeatmapMode] = useState<CityMapHeatmapMode>("overlay");
  const [heatmapStats, setHeatmapStats] = useState<CityMapHeatmapStats | null>(null);
  const [parcelMetricStats, setParcelMetricStats] = useState<ParcelMetricStats | null>(null);
  const [buildableId, setBuildableId] = useState(BUILDABLE_TYPES[0].id);
  const [selectedIndustry, setSelectedIndustry] = useState<number | null>(null);
  const [selectedVariant, setSelectedVariant] = useState<number | null>(null);
  const [industryResult, setIndustryResult] = useState<{ locations: IndustryLocation[] } | { error: unknown } | null>(null);
  const [resources, setResources] = useState<ApiResourceArea[]>();
  const [showResources, setShowResources] = useState(false);
  const [overlayReloadVersion, setOverlayReloadVersion] = useState(0);
  const showIndustry = overlay === "industry";

  useEffect(() => {
    setResources(undefined);
    if (!showResources || !apiBaseUrl) return;

    const controller = new AbortController();
    fetchApi<{ resources: ApiResourceArea[] }>(buildApiUrl(apiBaseUrl, "/api/v1/resources"), {
      signal: controller.signal,
      cache: "reload",
    })
      .then(({ resources }) => {
        if (!controller.signal.aborted) setResources(resources);
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) console.error("[CityMapControls] failed to load resources:", error);
      });
    return () => controller.abort();
  }, [apiBaseUrl, showResources, overlayReloadVersion]);

  useEffect(() => {
    setIndustryResult(null);
    if (!showIndustry || !apiBaseUrl) return;

    const controller = new AbortController();
    fetchApi<{ locations: IndustryLocation[] }>(buildApiUrl(apiBaseUrl, "/api/v1/city/industry-locations"), {
      signal: controller.signal,
      cache: "reload",
    })
      .then(({ locations }) => {
        if (!controller.signal.aborted) setIndustryResult({ locations: locations ?? [] });
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) setIndustryResult({ error });
      });
    return () => controller.abort();
  }, [apiBaseUrl, showIndustry, overlayReloadVersion]);

  const reload = useCallback(() => {
    setIndustryResult(null);
    setOverlayReloadVersion((version) => version + 1);
    onReload();
  }, [onReload]);

  const toggleLayer = useCallback((keys: (keyof CityMapLayerVisibility)[]) => {
    setLayers((prev) => {
      const on = !prev[keys[0]];
      return { ...prev, ...Object.fromEntries(keys.map((key) => [key, on])) };
    });
  }, []);

  const transitTypes = Object.values(masterData?.transit ?? {});
  const allIndustryLocations = showIndustry && industryResult && "locations" in industryResult
    ? industryResult.locations
    : undefined;
  const industrySummary = useMemo(
    () => (allIndustryLocations ? summarizeIndustryOptions(allIndustryLocations) : null),
    [allIndustryLocations]
  );

  // Fall back to "all" if a reload removed all businesses of the previously selected industry or variant.
  const effectiveIndustry = selectedIndustry !== null
    && industrySummary?.industries.some((row) => row.industry === selectedIndustry)
    ? selectedIndustry
    : null;
  const availableVariants = useMemo(() => {
    if (!industrySummary) return [];
    return effectiveIndustry === null
      ? industrySummary.variants
      : industrySummary.variants.filter((row) => row.industry === effectiveIndustry);
  }, [industrySummary, effectiveIndustry]);
  const effectiveVariant = selectedVariant !== null
    && availableVariants.some((row) => row.variant === selectedVariant)
    ? selectedVariant
    : null;

  const industryLocations = useMemo(
    () => (allIndustryLocations
      ? filterIndustryLocations(allIndustryLocations, effectiveIndustry, effectiveVariant)
      : undefined),
    [allIndustryLocations, effectiveIndustry, effectiveVariant]
  );

  const industryLabel = useCallback(
    (industry: number) => t(`financialPolicy.industry.${industry}`),
    [t]
  );
  const variantLabel = useCallback(
    (variant: number) => masterData?.agents?.[variant]?.display_name ?? String(variant),
    [masterData]
  );

  const variantsByIndustry = useMemo(() => {
    const groups = new Map<number, { variant: number; count: number }[]>();
    for (const row of availableVariants) {
      const list = groups.get(row.industry);
      if (list) list.push({ variant: row.variant, count: row.count });
      else groups.set(row.industry, [{ variant: row.variant, count: row.count }]);
    }
    return [...groups.entries()].sort((a, b) => a[0] - b[0]);
  }, [availableVariants]);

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
  ) : overlay === "buildable" ? (
    <select
      className="city-map-window__select"
      aria-label={t("cityMap.overlay.buildable")}
      value={buildableId}
      onChange={(e) => setBuildableId(e.target.value)}
    >
      {BUILDABLE_TYPES.map(({ id, tooltipKey }) => <option key={id} value={id}>{t(tooltipKey)}</option>)}
    </select>
  ) : overlay === "industry" ? (
    <div className="city-map-window__industry">
      <select
        className="city-map-window__select"
        aria-label={t("cityMap.industry.industryLabel")}
        value={effectiveIndustry ?? ""}
        onChange={(e) => {
          const next = e.target.value === "" ? null : Number(e.target.value);
          setSelectedIndustry(next);
          setSelectedVariant(null);
        }}
      >
        <option value="">
          {industrySummary
            ? `${t("cityMap.industry.allIndustries")} (${industrySummary.totalCount.toLocaleString(locale)})`
            : t("cityMap.industry.allIndustries")}
        </option>
        {(industrySummary?.industries ?? []).map((row) => (
          <option key={row.industry} value={row.industry}>
            {`${industryLabel(row.industry)} (${row.count.toLocaleString(locale)})`}
          </option>
        ))}
      </select>
      <select
        className="city-map-window__select"
        aria-label={t("cityMap.industry.variantLabel")}
        value={effectiveVariant ?? ""}
        disabled={!industrySummary || availableVariants.length === 0}
        onChange={(e) => setSelectedVariant(e.target.value === "" ? null : Number(e.target.value))}
      >
        <option value="">{t("cityMap.industry.allVariants")}</option>
        {effectiveIndustry !== null
          ? availableVariants.map((row) => (
              <option key={row.variant} value={row.variant}>
                {`${variantLabel(row.variant)} (${row.count.toLocaleString(locale)})`}
              </option>
            ))
          : variantsByIndustry.map(([industryId, items]) => (
              <optgroup key={industryId} label={industryLabel(industryId)}>
                {items.map((item) => (
                  <option key={item.variant} value={item.variant}>
                    {`${variantLabel(item.variant)} (${item.count.toLocaleString(locale)})`}
                  </option>
                ))}
              </optgroup>
            ))}
      </select>
    </div>
  ) : null;

  const toolbar = (
    <div className="city-map-window__toolbar">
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
      <button
        type="button"
        className={`city-map-toggle ${showResources ? "city-map-toggle--on" : ""}`}
        aria-pressed={showResources}
        aria-label={t("cityMap.layers.resources")}
        title={t("cityMap.layers.resources")}
        onClick={() => setShowResources((on) => !on)}
      >
        <MapIcon name="resources" />
      </button>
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
  const resourceTypes = masterData?.resource_types;
  const resourceAreas = useMemo(() => resources && buildResourceAreas(resources, resourceTypes), [resources, resourceTypes]);

  const parcelMetric: ParcelMetricKind = overlay === "floors" ? "floors" : overlay === "landPrice" ? "land_price" : "none";
  const buildable = BUILDABLE_TYPES.find(({ id }) => id === buildableId)!;
  const parcelColoring = useMemo<ParcelColoring | null>(
    () => overlay === "buildable" ? { mode: "buildable", buildingType: BUILDING_BITS[buildable.id], color: buildable.color }
      : overlay === "parcelZone" ? { mode: "zone" }
      : null,
    [overlay, buildable]
  );
  const parcelMetricGradient = useMemo(() => `linear-gradient(to right, ${getParcelMetricRampStops().join(", ")})`, []);
  const selectedIndustryCount = useMemo(
    () => (industryLocations ?? []).reduce((sum, loc) => sum + loc.count, 0),
    [industryLocations]
  );
  const selectedVariantIndustry = effectiveVariant !== null
    ? availableVariants.find((row) => row.variant === effectiveVariant)?.industry ?? effectiveIndustry
    : effectiveIndustry;

  // Heatmap and parcel-metric legends show citywide ranges alongside the color gradient.
  const legend = infraSelection ? (
    <div className="city-map-window__legend city-map-window__legend--infra">
      <InfraMapLegend selection={infraSelection} />
    </div>
  ) : showIndustry ? (
    <div className="city-map-window__legend city-map-window__legend--industry">
      {industrySummary ? (
        industrySummary.totalCount === 0 ? (
          <span className="city-map-window__legend-empty">{t("cityMap.industry.noData")}</span>
        ) : selectedVariantIndustry !== null ? (() => {
          const style = industryStyle(selectedVariantIndustry);
          const name = effectiveVariant !== null ? variantLabel(effectiveVariant) : industryLabel(selectedVariantIndustry);
          return (
            <span className="city-map-window__industry-key">
              <span className="city-map-window__industry-badge" style={{ backgroundColor: style.color }}>
                <MapIcon name={style.symbol} size={13} />
              </span>
              <span className="city-map-window__legend-title">{name}</span>
              <span className="city-map-window__legend-value">
                {t("cityMap.industry.locationCount", { count: selectedIndustryCount })}
              </span>
            </span>
          );
        })() : (
          industrySummary.industries.map(({ industry, count }) => {
            const style = industryStyle(industry);
            return (
              <span key={industry} className="city-map-window__industry-key">
                <span className="city-map-window__industry-badge" style={{ backgroundColor: style.color }}>
                  <MapIcon name={style.symbol} size={13} />
                </span>
                <span>{industryLabel(industry)}</span>
                <span className="city-map-window__legend-value">{count.toLocaleString(locale)}</span>
              </span>
            );
          })
        )
      ) : industryResult && "error" in industryResult ? (
        describeError(industryResult.error, t)
      ) : (
        t("common.loading")
      )}
    </div>
  ) : parcelMetric !== "none" ? (
    <div className="city-map-window__legend">
      {!parcelMetricStats || parcelMetricStats.kind !== parcelMetric ? (
        <span className="city-map-window__legend-empty">{t("common.loading")}</span>
      ) : parcelMetricStats.count === 0 ? (
        <span className="city-map-window__legend-empty">{t("cityMap.parcelMetric.noData")}</span>
      ) : (
        <>
          {parcelMetric === "land_price" && (
            <span className="city-map-window__legend-title">{t("cityMap.parcelMetric.landPricePerSqm")}</span>
          )}
          <span className="city-map-window__legend-value">
            {parcelMetric === "floors"
              ? t("cityMap.parcelMetric.floorValue", { count: Math.round(parcelMetricStats.min) })
              : formatCompactAmount(parcelMetricStats.min, locale, true)}
          </span>
          <span className="city-map-window__legend-bar" style={{ background: parcelMetricGradient }} />
          <span className="city-map-window__legend-value">
            {parcelMetric === "floors"
              ? t("cityMap.parcelMetric.floorValue", { count: Math.round(parcelMetricStats.max) })
              : formatCompactAmount(parcelMetricStats.max, locale, true)}
          </span>
        </>
      )}
    </div>
  ) : overlay === "buildable" ? (
    <MapColorSwatch color={buildable.color} />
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

  const bottomRow = (
    <div className="city-map-window__bottom-row">
      {baseMapToggle}
      <div className="city-map-window__plate city-map-window__overlay">
        <label className="city-map-window__overlay-choice">
          {t("cityMap.overlay.title")}
          <select
            className="city-map-window__select"
            value={overlay}
            onChange={(e) => setOverlay(e.target.value as CityMapOverlay)}
          >
            {OVERLAYS.map((mode) => (
              <option key={mode} value={mode}>{t(`cityMap.overlay.${mode}`)}</option>
            ))}
          </select>
        </label>
        {overlayContent}
        {legend}
      </div>
      {colorCoding.rows}
    </div>
  );

  return {
    layers: canvasLayers,
    heatmap: overlay === "heatmap" ? heatmapKind : "none",
    heatmapMode,
    parcelMetric,
    onParcelMetricStats: setParcelMetricStats,
    industryLocations,
    transitVariant,
    infraSelection,
    resourceAreas,
    buildingColoring: colorCoding.buildingColoring,
    roadColoring: colorCoding.roadColoring,
    parcelColoring,
    aerialPhoto,
    aerialPlaceholder,
    onHeatmapStats: setHeatmapStats,
    toolbar,
    bottomRow,
    actions,
    reload,
  };
}
