/**
 * City map window (window_type="city_map").
 *
 * Display the shared CityMapCanvas component as a window with the CityMapControls layer toolbar above it.
 * Delegate map rendering itself to CityMapCanvas.
 *
 * Overlay the 3D view camera's position and direction as a marker (see "Camera marker" below).
 *
 * The left sidebar is collapsible and has two tabs. Search and directions show batch route calculation results read-only;
 * pins mark places on the map and in 3D. Map clicks go to the selected tab.
 *
 * When the open save has an aerial photo (taken from the mayor's office map), a button in the lower left switches between
 * the map and the photo. A retake reloads the photo when Unity reports it finished.
 */

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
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
import { useCityMapControls } from "./CityMapControls";
import { useMapNavigation } from "./CityMapNavigation";
import { useMapPins } from "./CityMapPins";
import { FlatTabs } from "../common/FlatTabs";
import { useHintbarText } from "../../utils/hintbar";

type SidebarTab = "search" | "pins";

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

export function CityMapWindow({ apiBaseUrl, initialInfraProductId }: { apiBaseUrl: string; initialInfraProductId?: number }) {
  const { t } = useTranslation();
  useHintbarText(t("hint.cityMap"));
  const mapRef = useRef<CityMapCanvasHandle>(null);
  const coordRef = useRef<HTMLSpanElement | null>(null);
  const zoomRef = useRef<HTMLSpanElement | null>(null);
  const navigation = useMapNavigation(apiBaseUrl, mapRef);
  const pins = useMapPins();
  const [tab, setTab] = useState<SidebarTab>("search");
  const [sidebarOpen, setSidebarOpen] = useState(true);
  const [camera, setCamera] = useState<CameraMarker | null>(null);
  const [aerial, setAerial] = useState<{ saveId: string; manifest: AerialManifest } | null>(null);
  const [aerialOn, setAerialOn] = useState(false);
  const aerialRequestRef = useRef(0);

  /**
 * Cursor coordinates and zoom update on every mouse movement, so write directly to the DOM
 * without React state to avoid rerendering.
 */
  const handleCursor = useCallback((pos: { x: number; z: number } | null) => {
    if (!coordRef.current) return;
    coordRef.current.textContent = pos
      ? `${pos.x.toFixed(1)}, ${pos.z.toFixed(1)}`
      : "---, ---";
  }, []);

  const handleZoom = useCallback((zoom: number) => {
    if (!zoomRef.current) return;
    zoomRef.current.textContent = `${Math.round(zoom * 100)}%`;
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

  const aerialPhoto = useMemo(() => (aerialOn ? aerial : null), [aerialOn, aerial]);

  /** Reload camera position together with map data. */
  const handleReload = useCallback(() => {
    mapRef.current?.reload();
    navigation.reload();
    void loadAerial();
    void sendCameraQueryState().catch(console.error);
  }, [navigation.reload, loadAerial]);
  const controls = useCityMapControls(apiBaseUrl, mapRef, handleReload, initialInfraProductId);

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

  const sidebarTabs: { id: SidebarTab; label: string; content: ReactNode }[] = [
    { id: "search", label: t("mapNavigation.search"), content: navigation.sidebar },
    { id: "pins", label: t("mapNavigation.pins.tab"), content: pins.panel },
  ];
  return (
    <div className="city-map-window">
      {/* タブ切替やサイドバー開閉時に入力内容と検索結果を保つため、非表示時もアンマウントしない。 */}
      <aside id="city-map-sidebar" className="map-nav" aria-label={t("mapNavigation.title")} hidden={!sidebarOpen}>
        <FlatTabs tabs={sidebarTabs} active={tab} onChange={setTab} idPrefix="city-map-sidebar" />
        {sidebarTabs.map(({ id, content }) => (
          <div key={id} className="map-nav__panel" role="tabpanel" id={`city-map-sidebar-panel-${id}`}
            aria-labelledby={`city-map-sidebar-tab-${id}`} hidden={tab !== id}>
            {content}
          </div>
        ))}
      </aside>
      <div className="city-map-window__main">
      {/* Toolbar: layer toggles and action buttons. */}
      {controls.toolbar}

      {/* Map content. */}
      <div className="city-map-window__map">
        <CityMapCanvas
          ref={mapRef}
          apiBaseUrl={apiBaseUrl}
          layers={controls.layers}
          heatmap={controls.heatmap}
          heatmapMode={controls.heatmapMode}
          transitVariant={controls.transitVariant}
          infraSelection={controls.infraSelection}
          resourceAreas={controls.resourceAreas}
          interactive
          onCursorWorldPos={handleCursor}
          onZoomChange={handleZoom}
          onHeatmapStats={controls.onHeatmapStats}
          overlayDraw={drawCameraMarker}
          overlayVersion={(camera?.seq ?? 0) + navigation.overlayVersion + pins.overlayVersion}
          onMapClick={tab === "pins" ? pins.onMapClick : navigation.onMapClick}
          onContextMenu={tab === "pins" ? pins.onContextMenu : undefined}
          cursor={tab === "pins" || navigation.picking ? "crosshair" : undefined}
          focusPathIds={navigation.roadFocus?.pathIds ?? null}
          focusColor={navigation.roadFocus?.color ?? null}
          aerialPhoto={aerialPhoto}
        />
        <button
          type="button"
          className="city-map-window__sidebar-toggle"
          aria-expanded={sidebarOpen}
          aria-controls="city-map-sidebar"
          aria-label={t(sidebarOpen ? "mapNavigation.closeSidebar" : "mapNavigation.openSidebar")}
          title={t(sidebarOpen ? "mapNavigation.closeSidebar" : "mapNavigation.openSidebar")}
          onClick={() => setSidebarOpen((open) => !open)}
        >
          <svg
            className="rtl-mirror"
            width="14"
            height="14"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.2"
            strokeLinecap="round"
            strokeLinejoin="round"
            aria-hidden="true"
          >
            <path d={sidebarOpen ? "M15 6L9 12L15 18" : "M9 6L15 12L9 18"} />
          </svg>
        </button>
        <div className="city-map-window__corner">
          {controls.legend}
          {aerial && (
            <button type="button" className="city-map-window__aerial-toggle" onClick={() => setAerialOn((on) => !on)}>
              {t(aerialOn ? "cityMap.aerial.map" : "cityMap.aerial.photo")}
            </button>
          )}
        </div>
        {/* Status overlay (cursor world coordinates and zoom). */}
        <div className="city-map-window__status">
          <span ref={coordRef}>---, ---</span>
          <span ref={zoomRef} className="city-map-window__status-zoom">
            100%
          </span>
        </div>
      </div>
      </div>
    </div>
  );
}
