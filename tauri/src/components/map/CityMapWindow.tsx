/**
 * City map window (window_type="city_map").
 *
 * Fill the window with the shared CityMapCanvas and float controls directly over it:
 *   - Top-start: a small toggle button switching between search and pins beside a rounded floating search bar,
 *     with search results, place details, directions, or the pins panel appearing in a separate vertical card below.
 *   - Top: transparent floating layer toggle buttons from CityMapControls.
 *   - Bottom edge: base map switcher, overlay selection, and building/road color coding lined up from the start side.
 *   - Bottom-end: fit-view and reload buttons stacked above a Google Maps-style metric scale bar and zoom percentage.
 *
 * Overlay the 3D view camera's position and direction as a marker (see "Camera marker" below).
 */

import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { listen } from "@tauri-apps/api/event";
import {
  CityMapCanvas,
  type CityMapCanvasHandle,
  type CityMapViewState,
} from "./CityMapCanvas";
import { IPC_EVENT_AERIAL_FINISHED, IPC_EVENT_CAMERA_STATE, sendCameraQueryState, type AerialFinished } from "../../utils/ipc";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { loadAerialManifest, type AerialManifest } from "./aerialPhoto";
import "./CityMapWindow.css";
import { MapIcon, useCityMapControls } from "./CityMapControls";
import { useMapNavigation } from "./CityMapNavigation";
import { useMapPins } from "./CityMapPins";
import { computeMapScale } from "./mapScale";
import { useHintbarText } from "../../utils/hintbar";

type LeftMode = "search" | "pins";

/*
 * ---- Camera marker ----
 * An arrow on the map indicates where the 3D camera points. Do not track its movement continuously;
 * query Unity once when opening or reloading the map (continuous streaming would needlessly fill MMF).
 */

/** camera:state payload. */
type CameraStatePayload = {
  /** Camera world coordinates [x, y, z]. */
  position?: number[];
  /** Viewing azimuth (clockwise degrees from north = world +Z = 0). */
  yaw?: number;
};

/**
 * Camera marker to draw. seq increments on each received update and is passed to CityMapCanvas
 * as overlayVersion to request an overlay redraw.
 */
type CameraMarker = { x: number; z: number; yaw: number; seq: number };

/** Camera marker color. Use a warm color that remains visible over terrain and heatmaps. */
const CAMERA_MARKER = "#f9e2af";
const CAMERA_MARKER_EDGE = "#1e1e2e";

/** Camera marker dimensions (screen pixels, independent of zoom). */
const CAMERA_MARKER_TIP_PX = 17;
const CAMERA_MARKER_HALF_WIDTH_PX = 8;
const CAMERA_MARKER_RADIUS_PX = 4;

const INITIAL_SCALE = computeMapScale(1);

export function CityMapWindow({ apiBaseUrl, initialInfraProductId }: { apiBaseUrl: string; initialInfraProductId?: number }) {
  const { t } = useTranslation();
  useHintbarText(t("hint.cityMap"));
  const mapRef = useRef<CityMapCanvasHandle>(null);
  const scaleLabelRef = useRef<HTMLSpanElement | null>(null);
  const scaleBarRef = useRef<HTMLSpanElement | null>(null);
  const zoomRef = useRef<HTMLSpanElement | null>(null);
  const [mode, setMode] = useState<LeftMode>("search");
  const activateSearch = useCallback(() => setMode("search"), []);
  const navigation = useMapNavigation(apiBaseUrl, mapRef, {
    active: mode === "search",
    onActivate: activateSearch,
  });
  const pins = useMapPins();
  const [camera, setCamera] = useState<CameraMarker | null>(null);
  const [aerial, setAerial] = useState<{ saveId: string; manifest: AerialManifest } | null>(null);
  const aerialRequestRef = useRef(0);

  /**
   * Zoom and scale bar update on every wheel/pinch frame, so write directly to the DOM
   * without React state to avoid rerendering.
   */
  const handleZoom = useCallback((zoom: number) => {
    if (zoomRef.current) {
      zoomRef.current.textContent = `${Math.round(zoom * 100)}%`;
    }
    const scale = computeMapScale(zoom);
    if (scaleLabelRef.current) scaleLabelRef.current.textContent = scale.label;
    if (scaleBarRef.current) scaleBarRef.current.style.width = `${Math.round(scale.widthPx)}px`;
  }, []);

  /** Receive camera position/direction from Unity and request a marker redraw. */
  useEffect(() => {
    let unlisten: (() => void) | undefined;
    listen<CameraStatePayload>(IPC_EVENT_CAMERA_STATE, (event) => {
      const pos = event.payload?.position;
      if (!pos || pos.length < 3) return;
      setCamera((prev) => ({
        x: pos[0],
        z: pos[2],
        yaw: event.payload.yaw ?? 0,
        seq: (prev?.seq ?? 0) + 1,
      }));
    })
      .then((fn) => {
        unlisten = fn;
      })
      .catch(console.error);

    // Fetch the camera position when the map opens.
    void sendCameraQueryState().catch(console.error);

    return () => {
      unlisten?.();
    };
  }, []);

  /** The photo belongs to the open save, so look it up by the session's current save ID. */
  const loadAerial = useCallback(async () => {
    const request = ++aerialRequestRef.current;
    const session = await fetchApi<{ current_save_id: string | null }>(buildApiUrl(apiBaseUrl, "/api/v1/sessions")).catch(() => null);
    const saveId = session?.current_save_id ?? null;
    const manifest = saveId ? await loadAerialManifest(saveId).catch(() => null) : null;
    if (request === aerialRequestRef.current) setAerial(saveId && manifest ? { saveId, manifest } : null);
  }, [apiBaseUrl]);

  useEffect(() => {
    void loadAerial();
    let disposed = false;
    let unlisten: (() => void) | undefined;
    listen<AerialFinished>(IPC_EVENT_AERIAL_FINISHED, ({ payload }) => {
      if (payload?.result === "done") void loadAerial();
    })
      .then((fn) => {
        if (disposed) fn();
        else unlisten = fn;
      })
      .catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, [loadAerial]);

  /** Reload camera position together with map data. */
  const handleReload = useCallback(() => {
    mapRef.current?.reload();
    navigation.reload();
    void loadAerial();
    void sendCameraQueryState().catch(console.error);
  }, [navigation.reload, loadAerial]);
  const controls = useCityMapControls(apiBaseUrl, mapRef, handleReload, initialInfraProductId, aerial);

  /**
   * Camera position marker overlay. ctx already has the world-coordinate view transform, allowing direct world-coordinate
   * drawing (divide only dimensions that must stay constant on screen by zoom).
   */
  const drawCameraMarker = useCallback(
    (ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
      navigation.draw(ctx, view);
      pins.draw(ctx, view);
      if (!camera) return;
      const px = (v: number) => v / view.zoom;

      // Convert azimuth (clockwise from north = +Z) to a horizontal unit vector.
      const yawRad = (camera.yaw * Math.PI) / 180;
      const dx = Math.sin(yawRad);
      const dz = Math.cos(yawRad);
      const tip = px(CAMERA_MARKER_TIP_PX);
      const half = px(CAMERA_MARKER_HALF_WIDTH_PX);

      // Triangle pointing in the viewing direction, with its base perpendicular to that direction.
      ctx.beginPath();
      ctx.moveTo(camera.x + dx * tip, camera.z + dz * tip);
      ctx.lineTo(camera.x + dz * half, camera.z - dx * half);
      ctx.lineTo(camera.x - dz * half, camera.z + dx * half);
      ctx.closePath();
      ctx.fillStyle = CAMERA_MARKER;
      ctx.fill();
      ctx.strokeStyle = CAMERA_MARKER_EDGE;
      ctx.lineWidth = px(1);
      ctx.setLineDash([]);
      ctx.stroke();

      // Circle marking the camera position itself (draw at the position so it does not shift to the triangle's centroid).
      ctx.beginPath();
      ctx.arc(camera.x, camera.z, px(CAMERA_MARKER_RADIUS_PX), 0, Math.PI * 2);
      ctx.fillStyle = CAMERA_MARKER;
      ctx.fill();
      ctx.stroke();
    },
    [camera, navigation.draw, pins.draw]
  );

  const cardContent = mode === "pins" ? pins.panel : navigation.card;

  return (
    <div className="city-map-window">
      <CityMapCanvas
        ref={mapRef}
        apiBaseUrl={apiBaseUrl}
        layers={controls.layers}
        heatmap={controls.heatmap}
        heatmapMode={controls.heatmapMode}
        parcelMetric={controls.parcelMetric}
        onParcelMetricStats={controls.onParcelMetricStats}
        industryLocations={controls.industryLocations}
        transitVariant={controls.transitVariant}
        infraSelection={controls.infraSelection}
        resourceAreas={controls.resourceAreas}
        buildingColoring={controls.buildingColoring}
        roadColoring={controls.roadColoring}
        parcelColoring={controls.parcelColoring}
        interactive
        onZoomChange={handleZoom}
        onHeatmapStats={controls.onHeatmapStats}
        overlayDraw={drawCameraMarker}
        overlayVersion={(camera?.seq ?? 0) + navigation.overlayVersion + pins.overlayVersion}
        onMapClick={mode === "pins" ? pins.onMapClick : navigation.onMapClick}
        onContextMenu={mode === "pins" ? pins.onContextMenu : undefined}
        cursor={mode === "pins" || navigation.picking ? "crosshair" : undefined}
        focusPathIds={navigation.roadFocus?.pathIds ?? null}
        focusColor={navigation.roadFocus?.color ?? null}
        aerialPhoto={controls.aerialPhoto}
        aerialPlaceholder={controls.aerialPlaceholder}
      />

      <div className="city-map-window__top">
        <aside className="map-nav" aria-label={t("mapNavigation.title")}>
          <div className="map-nav__bar">
            <button
              type="button"
              className="map-nav__mode-toggle"
              aria-pressed={mode === "pins"}
              aria-label={t("mapNavigation.pins.tab")}
              title={t("mapNavigation.pins.tab")}
              onClick={() => setMode((current) => (current === "pins" ? "search" : "pins"))}
            >
              <MapIcon name="pin" size={18} />
            </button>
            {navigation.topBar}
          </div>
          {cardContent && <div className="map-nav__card">{cardContent}</div>}
        </aside>
        {controls.toolbar}
      </div>

      <div className="city-map-window__bottom">
        {controls.bottomRow}
        <div className="city-map-window__bottom-end">
          {controls.actions}
          <div className="city-map-window__status">
            <span className="city-map-window__scale">
              <span ref={scaleLabelRef} className="city-map-window__scale-label">
                {INITIAL_SCALE.label}
              </span>
              <span
                ref={scaleBarRef}
                className="city-map-window__scale-bar"
                style={{ width: `${Math.round(INITIAL_SCALE.widthPx)}px` }}
                aria-hidden="true"
              />
            </span>
            <span ref={zoomRef} className="city-map-window__status-zoom">
              100%
            </span>
          </div>
        </div>
      </div>
    </div>
  );
}
