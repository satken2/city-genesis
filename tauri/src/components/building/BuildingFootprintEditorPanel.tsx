/**
 * Footprint editor (window_type="building_footprint_editor").
 *
 * Shows the footprint the construction panel is drawing over the city map, with floor count and appearance below.
 * The construction panel owns these values and checks the drawing with the core; this window draws the state it
 * receives (building_footprint:state) and sends edits back (building_footprint:command) once per operation:
 * a vertex at the end of its drag, appearance when the slider is released or a color is picked.
 *
 * Controls: left-drag a vertex = move it; left-click an edge = add a vertex there; right-click a vertex = remove it
 * (at least three remain); Esc = cancel a drag; left-drag empty space = pan; wheel = zoom.
 * Remounted on each open, so query the state on mount, and close when the state turns null.
 */

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import {
  CityMapCanvas,
  DEFAULT_CITY_MAP_LAYERS,
  type CityMapBounds,
  type CityMapPointerEvent,
  type CityMapViewState,
} from "../map/CityMapCanvas";
import { NumberStepper } from "../common/NumberStepper";
import { worldToScreen, type XZ } from "../path/pathShapeOverlay";
import { AppearanceSliders, type Appearance } from "./AppearanceSliders";
import { BuildingColorPickers } from "./BuildingColorPickers";
import {
  EVENT_FOOTPRINT_COMMAND,
  EVENT_FOOTPRINT_QUERY,
  EVENT_FOOTPRINT_STATE,
  type FootprintCommand,
  type FootprintState,
} from "./buildingFootprint";
import "./BuildingFootprintEditorPanel.css";
import { useHintbarText } from "../../utils/hintbar";

/** Click/drag movement threshold (screen px), matching Unity InputHandler. */
const DRAG_THRESHOLD_PX = 5;
const VERTEX_HIT_PX = 10;
const EDGE_HIT_PX = 8;

/** Margin around the parcel in the initial view (fraction of its size, and minimum in m). */
const FIT_PADDING_RATIO = 0.6;
const FIT_PADDING_MIN_M = 15;

/** Map layers: parcels show the neighbors' outlines; elevation colors stay off to keep the drawing readable. */
const MAP_LAYERS = { ...DEFAULT_CITY_MAP_LAYERS, parcels: true, elevation: false };

const COLOR_PARCEL = "#f5f5f5";
const COLOR_FOOTPRINT = "#4ea1ff";
const COLOR_FOOTPRINT_FILL = "rgba(78, 161, 255, 0.25)";
const COLOR_INVALID = "#f38ba8";
const COLOR_INVALID_FILL = "rgba(243, 139, 168, 0.25)";
const COLOR_VERTEX = "#f5f5f5";
const COLOR_VERTEX_EDGE = "#1e1e2e";
const COLOR_HOVER = "#f9e2af";

type Hit = { type: "vertex"; index: number } | { type: "edge"; index: number; world: XZ };

/** Vertices take priority over edges; an edge hit carries the nearest point on it for inserting a vertex. */
function hitTest(points: XZ[], screen: { x: number; y: number }, view: CityMapViewState): Hit | null {
  let vertex = -1;
  let vertexDistance = VERTEX_HIT_PX;
  for (let index = 0; index < points.length; index++) {
    const s = worldToScreen(view, points[index]);
    const d = Math.hypot(s.x - screen.x, s.y - screen.y);
    if (d < vertexDistance) { vertexDistance = d; vertex = index; }
  }
  if (vertex >= 0) return { type: "vertex", index: vertex };
  let edge: Hit | null = null;
  let edgeDistance = EDGE_HIT_PX;
  for (let index = 0; index < points.length; index++) {
    const p = points[index];
    const q = points[(index + 1) % points.length];
    const a = worldToScreen(view, p);
    const b = worldToScreen(view, q);
    const abx = b.x - a.x, aby = b.y - a.y;
    const len2 = abx * abx + aby * aby;
    const t = len2 > 0 ? Math.max(0, Math.min(1, ((screen.x - a.x) * abx + (screen.y - a.y) * aby) / len2)) : 0;
    const d = Math.hypot(a.x + abx * t - screen.x, a.y + aby * t - screen.y);
    if (d < edgeDistance) {
      edgeDistance = d;
      edge = { type: "edge", index, world: { x: p.x + (q.x - p.x) * t, z: p.z + (q.z - p.z) * t } };
    }
  }
  return edge;
}

function sendCommand(command: FootprintCommand) {
  void emit(EVENT_FOOTPRINT_COMMAND, command).catch(console.error);
}

export function BuildingFootprintEditorPanel({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  useHintbarText(t("hint.buildingFootprintEditor"));
  const [state, setState] = useState<FootprintState>(null);
  const [initialBounds, setInitialBounds] = useState<CityMapBounds | null>(null);
  const [overlayVersion, setOverlayVersion] = useState(0);
  const [cursor, setCursor] = useState("");
  const redraw = useCallback(() => setOverlayVersion((v) => v + 1), []);

  // World coordinates of the drawing. CityMapCanvas mirrors pointer handlers in refs, so keep current values in refs.
  const points = useMemo((): XZ[] => {
    if (!state) return [];
    const [cx, cz] = state.centerPoint;
    return state.polygon.map(([x, z]) => ({ x: cx + x, z: cz + z }));
  }, [state]);
  const pointsRef = useRef(points);
  pointsRef.current = points;
  const stateRef = useRef(state);
  stateRef.current = state;
  const sentAppearanceRef = useRef<Appearance | null>(null);
  const hoverRef = useRef<Hit | null>(null);
  const dragRef = useRef<{ index: number; world: XZ; start: { x: number; y: number }; moved: boolean } | null>(null);

  useEffect(() => {
    let disposed = false;
    const unlisten = listen<FootprintState>(EVENT_FOOTPRINT_STATE, (event) => {
      if (disposed) return;
      const next = event.payload;
      if (next === null) {
        void invoke("close_current_window").catch(console.error);
        return;
      }
      sentAppearanceRef.current = next.appearance;
      setState(next);
      setInitialBounds((previous) => previous ?? parcelBounds(next.parcelPolygon));
    });
    void unlisten.then(() => emit(EVENT_FOOTPRINT_QUERY)).catch(console.error);
    return () => {
      disposed = true;
      void unlisten.then((fn) => fn()).catch(() => {});
    };
  }, []);

  useEffect(() => {
    redraw();
  }, [points, redraw]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && dragRef.current) {
        e.stopPropagation();
        dragRef.current = null;
        redraw();
      }
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [redraw]);

  /** Send the drawing as world points, applying it locally so it does not revert while the panel replies. */
  const commitPoints = useCallback((next: XZ[]) => {
    const current = stateRef.current;
    if (!current) return;
    const [cx, cz] = current.centerPoint;
    const polygon = next.map((p) => [p.x - cx, p.z - cz]);
    setState({ ...current, polygon });
    sendCommand({ polygon });
  }, []);

  /** Send the slider values once the slider is released, if they differ from what the panel last sent. */
  const commitAppearance = useCallback(() => {
    const appearance = stateRef.current?.appearance;
    if (appearance && JSON.stringify(appearance) !== JSON.stringify(sentAppearanceRef.current)) sendCommand({ appearance });
  }, []);

  const handlePointerDown = useCallback((e: CityMapPointerEvent): boolean => {
    const hit = hitTest(pointsRef.current, e.screen, e.view);
    if (!hit) return false;
    if (hit.type === "edge") {
      const next = [...pointsRef.current];
      next.splice(hit.index + 1, 0, hit.world);
      commitPoints(next);
      return true;
    }
    dragRef.current = { index: hit.index, world: e.world, start: e.screen, moved: false };
    setCursor("grabbing");
    return true;
  }, [commitPoints]);

  const handlePointerMove = useCallback((e: CityMapPointerEvent) => {
    const drag = dragRef.current;
    if (drag) {
      drag.world = e.world;
      if (!drag.moved && Math.hypot(e.screen.x - drag.start.x, e.screen.y - drag.start.y) >= DRAG_THRESHOLD_PX) {
        drag.moved = true;
      }
      if (drag.moved) redraw();
      return;
    }
    const hit = hitTest(pointsRef.current, e.screen, e.view);
    const previous = hoverRef.current;
    hoverRef.current = hit;
    if (hit?.type !== previous?.type || hit?.index !== previous?.index || hit?.type === "edge") {
      setCursor(hit === null ? "" : hit.type === "edge" ? "copy" : "grab");
      redraw();
    }
  }, [redraw]);

  const handlePointerUp = useCallback(() => {
    const drag = dragRef.current;
    dragRef.current = null;
    setCursor(hoverRef.current === null ? "" : hoverRef.current.type === "edge" ? "copy" : "grab");
    if (!drag?.moved) return;
    const next = [...pointsRef.current];
    next[drag.index] = drag.world;
    commitPoints(next);
  }, [commitPoints]);

  const handleContextMenu = useCallback((e: CityMapPointerEvent) => {
    if (dragRef.current || pointsRef.current.length <= 3) return;
    const hit = hitTest(pointsRef.current, e.screen, e.view);
    if (hit?.type !== "vertex") return;
    commitPoints(pointsRef.current.filter((_, index) => index !== hit.index));
  }, [commitPoints]);

  const overlayDraw = useCallback((ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
    const current = stateRef.current;
    if (!current) return;
    const px = (v: number) => v / view.zoom;
    const drag = dragRef.current;
    const drawn = pointsRef.current.map((p, index) => (drag?.moved && drag.index === index ? drag.world : p));
    const invalid = current.message !== null && !drag?.moved;
    ctx.save();
    ctx.lineJoin = "round";

    ctx.beginPath();
    current.parcelPolygon.forEach(([x, z], index) => (index === 0 ? ctx.moveTo(x, z) : ctx.lineTo(x, z)));
    ctx.closePath();
    ctx.setLineDash([px(6), px(4)]);
    ctx.strokeStyle = COLOR_PARCEL;
    ctx.lineWidth = px(1.5);
    ctx.stroke();
    ctx.setLineDash([]);

    ctx.beginPath();
    drawn.forEach((p, index) => (index === 0 ? ctx.moveTo(p.x, p.z) : ctx.lineTo(p.x, p.z)));
    ctx.closePath();
    ctx.fillStyle = invalid ? COLOR_INVALID_FILL : COLOR_FOOTPRINT_FILL;
    ctx.fill();
    ctx.strokeStyle = invalid ? COLOR_INVALID : COLOR_FOOTPRINT;
    ctx.lineWidth = px(2.5);
    ctx.stroke();

    const hover = hoverRef.current;
    if (hover?.type === "edge" && !drag) {
      ctx.beginPath();
      ctx.arc(hover.world.x, hover.world.z, px(4), 0, Math.PI * 2);
      ctx.fillStyle = COLOR_HOVER;
      ctx.fill();
    }
    drawn.forEach((p, index) => {
      const active = (hover?.type === "vertex" && hover.index === index) || drag?.index === index;
      ctx.beginPath();
      ctx.arc(p.x, p.z, px(active ? 6 : 5), 0, Math.PI * 2);
      ctx.fillStyle = active ? COLOR_HOVER : COLOR_VERTEX;
      ctx.fill();
      ctx.strokeStyle = COLOR_VERTEX_EDGE;
      ctx.lineWidth = px(1.5);
      ctx.stroke();
    });
    ctx.restore();
  }, []);

  return (
    <div className="bfe">
      <section className="bfe-plan" tabIndex={0} onPointerDownCapture={(e) => e.currentTarget.focus()}>
        <div className="bfe-header">
          <span className="bfe-title">{t("building_footprint_editor.title")}</span>
          <span className="bfe-hint">{t("building_footprint_editor.hint")}</span>
        </div>
        <div className="bfe-map">
          {initialBounds && (
            <CityMapCanvas
              apiBaseUrl={apiBaseUrl}
              layers={MAP_LAYERS}
              initialBounds={initialBounds}
              interactive
              showCompass
              overlayDraw={overlayDraw}
              overlayVersion={overlayVersion}
              onPointerDown={handlePointerDown}
              onPointerMove={handlePointerMove}
              onPointerUp={handlePointerUp}
              onContextMenu={handleContextMenu}
              cursor={cursor}
            />
          )}
        </div>
      </section>
      {state && (
        <section className="bfe-settings">
          {state.message !== null && <div className="bfe-message">{state.message}</div>}
          <div className="bfe-row">
            <span className="bfe-label">{t("building_construction.floorCount")}</span>
            <NumberStepper
              value={state.floors}
              onChange={(floors) => sendCommand({ floors })}
              min={state.minFloors}
              max={state.maxFloors}
              step={1}
              integerOnly={true}
            />
            <span className="bfe-unit">{t("building_construction.unitFloors")}</span>
          </div>
          {state.appearance && (
            <>
              <div onPointerUp={commitAppearance} onKeyUp={commitAppearance}>
                <AppearanceSliders
                  value={state.appearance}
                  onChange={(key, value) => setState({ ...state, appearance: { ...state.appearance!, [key]: value } })}
                />
              </div>
              <BuildingColorPickers
                value={state.appearance}
                onChange={(key, value) => {
                  const appearance = { ...state.appearance!, [key]: value };
                  setState({ ...state, appearance });
                  sendCommand({ appearance });
                }}
              />
            </>
          )}
        </section>
      )}
    </div>
  );
}

/** Initial view: the parcel's bounding rectangle with a margin. */
function parcelBounds(polygon: number[][]): CityMapBounds {
  const xs = polygon.map((p) => p[0]);
  const zs = polygon.map((p) => p[1]);
  const x1 = Math.min(...xs), x2 = Math.max(...xs), z1 = Math.min(...zs), z2 = Math.max(...zs);
  const pad = Math.max((x2 - x1 + z2 - z1) / 2 * FIT_PADDING_RATIO, FIT_PADDING_MIN_M);
  return { x1: x1 - pad, z1: z1 - pad, x2: x2 + pad, z2: z2 + pad };
}
