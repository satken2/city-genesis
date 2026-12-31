/**
 * District editor (window_type="zone_edit")
 *
 * 通常区画は接道の面、郊外住宅地は外周の親区画を塗る。内部街路と各戸は取得対象から除く。
 *
 * Tools (destination for brushed sides):
 * - New district: create from picked sides (POST /api/v1/zones/), then switch to Extend so painting can
 *   continue.
 * - Extend existing district: highlight the hovered district and show its name and color on this tool's button,
 *   then start brushing there to add picked sides to it (POST /api/v1/paths/batch-zone).
 * - 統合では残す地区、取り込む地区の順にクリックし、両方の名前を確認してから実行する。
 * Brush modes:
 * - Whole block: touching a block enclosed by local roads picks every block-facing boundary side.
 * - By road: pick one road section's side, also selectable through frontage parcels. If exactly one road lies
 *   between directly brushed sides at both ends, include its side too.
 * Defaults: Extend Existing District and By Road.
 * Controls: Ctrl + left drag brushes and submits on release; left drag pans; wheel zooms. Put control guidance
 * in the hint bar to preserve map space.
 *
 * Brush radius is fixed in screen pixels, so zoom changes its world coverage; there is no size setting.
 * Exclude road sides outside the city's rectangle, whose outside-city district membership cannot change.
 * Disconnected brushed roads are ignored in the live preview and discarded by the core (other districts split
 * by the edit are separated into new districts). The core still validates size (ZONE_SIZE_ERROR); this panel
 * displays any error. On success with changes, refresh map vectors and 3D through session:reload.
 *
 * Fill each road side with its district's color in addition to district outlines. An outline covers only the
 * built-up area, so planned roads added to an existing district would otherwise show no result after painting.
 *
 * District fills change only with data and belong in overlayDraw. Use animatedOverlayDraw for the moving brush,
 * highlights, and stroke trail without redrawing the whole map.
 */

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import {
  CityMapCanvas,
  DEFAULT_CITY_MAP_LAYERS,
  pathCenterline,
  type CityMapCanvasHandle,
  type CityMapLayerVisibility,
  type CityMapPointerEvent,
  type CityMapVectors,
  type CityMapViewState,
} from "../map/CityMapCanvas";
import { requestConfirm } from "../../utils/confirmDialog";
import { describeError, buildApiUrl, fetchApi } from "../../utils/api";
import { useHintbarText } from "../../utils/hintbar";
import { useReportEditing } from "../../hooks/useWindowEditing";
import { sendSessionReload } from "../../utils/ipc";
import { PATH_SIDE_LEFT, PATH_SIDE_RIGHT, PATH_STREET } from "../../constants";
import {
  buildBlocks,
  buildFrontages,
  buildRoadTargets,
  circleTouches,
  connectedBrushPathIds,
  faceKey,
  findZoneAt,
  findSingleRoadGaps,
  parseFaceKey,
  signedArea,
  ringBounds,
  pointInRing,
  type Block,
  type FaceKey,
  type Frontage,
  type Ring,
  type RoadTarget,
  type StreetEdge,
} from "./zoneBrushTargets";
import { paintThroughScratch } from "../map/paintThroughScratch";
import "./ZoneEditWindow.css";

type Tool = "create" | "expand" | "merge";
type PaintMode = "block" | "road";
type WorldPoint = { x: number; z: number };

type ZoneShape = { zoneId: number; name: string; color: string; polygon: Ring; area: number };

type Suburb = Block & { parcelId: number; zoneId: number; entrances: number[] };

/** zoneId=null は新規作成。押下時にモードと半径を固定する。 */
type Stroke = {
  zoneId: number | null;
  color: string;
  radius: number;
  mode: PaintMode;
  points: WorldPoint[];
  touched: Set<Block | RoadTarget>;
  /** Directly touched sides and sides including filled intervening roads. */
  picked: Set<Block | RoadTarget>;
  /** Subset of picked connected to the target district (or the largest component when creating), used for preview. */
  activePicked: Set<Block | RoadTarget>;
  faces: Set<FaceKey>;
  suburbs: Set<Suburb>;
  /** Submission succeeded; waiting for the map refresh. */
  committed: boolean;
};

/** Brush radius in screen pixels */
const BRUSH_RADIUS_PX = 20;

const ZONE_FILL_ALPHA = 0.3;
const TARGET_FILL_ALPHA = 0.35;
const STROKE_TRAIL_ALPHA = 0.25;
const PICKED_FILL_ALPHA = 0.5;
const FALLBACK_ZONE_COLOR = "#888888";
const BRUSH_EDGE = "rgba(30, 30, 46, 0.85)";

const TOOL_LABELS: Record<Tool, string> = { create: "zone.edit.toolCreate", expand: "zone.edit.toolExpand", merge: "zone.mergeAction" };
const MODE_LABELS: Record<PaintMode, string> = { block: "zone.edit.modeBlock", road: "zone.edit.modeRoad" };

const MAP_LAYERS: Partial<CityMapLayerVisibility> = {
  ...DEFAULT_CITY_MAP_LAYERS,
  zoneBorders: true,
  parcels: true,
};

/** Point halfway along a polyline's length */
function polylineMidpoint(points: [number, number][]): WorldPoint | null {
  if (points.length === 0) return null;
  let total = 0;
  for (let i = 1; i < points.length; i++) total += Math.hypot(points[i][0] - points[i - 1][0], points[i][1] - points[i - 1][1]);
  let remain = total / 2;
  for (let i = 1; i < points.length; i++) {
    const [ax, az] = points[i - 1];
    const [bx, bz] = points[i];
    const len = Math.hypot(bx - ax, bz - az);
    if (len >= remain && len > 0) return { x: ax + ((bx - ax) * remain) / len, z: az + ((bz - az) * remain) / len };
    remain -= len;
  }
  return { x: points[0][0], z: points[0][1] };
}

/** New district color. Vary hue only, with saturation 0.65 and value 0.90, matching backend crud_zones._generate_zone_color. */
function randomZoneColor(): string {
  const h = Math.random() * 6;
  const s = 0.65;
  const v = 0.9;
  const f = h - Math.floor(h);
  const p = v * (1 - s);
  const q = v * (1 - s * f);
  const u = v * (1 - s * (1 - f));
  const [r, g, b] = [[v, u, p], [q, v, p], [p, v, u], [p, q, v], [u, p, v], [v, p, q]][Math.floor(h) % 6];
  return `#${[r, g, b].map((c) => Math.round(c * 255).toString(16).padStart(2, "0")).join("")}`;
}

/** Combine road bands into one path per district so panning does not refill every road. */
function buildRoadBands(frontages: Frontage[], faceZones: ReadonlyMap<FaceKey, number>): Map<number, Path2D> {
  const bands = new Map<number, Path2D>();
  for (const { face, band } of frontages) {
    const zoneId = faceZones.get(face) ?? 0;
    if (zoneId <= 0 || !band) continue;
    let path = bands.get(zoneId);
    if (!path) bands.set(zoneId, (path = new Path2D()));
    // Left and right bands wind in opposite directions; align them so overlaps at intersections do not cancel out.
    const ring = signedArea(band) < 0 ? [...band].reverse() : band;
    path.moveTo(ring[0][0], ring[0][1]);
    for (let i = 1; i < ring.length; i++) path.lineTo(ring[i][0], ring[i][1]);
    path.closePath();
  }
  return bands;
}

function fillRing(ctx: CanvasRenderingContext2D, ring: Ring): void {
  // For districts without outlines, do not reuse the previous district's drawing path.
  ctx.beginPath();
  if (ring.length < 3) return;
  ctx.moveTo(ring[0][0], ring[0][1]);
  for (let i = 1; i < ring.length; i++) ctx.lineTo(ring[i][0], ring[i][1]);
  ctx.closePath();
}

export function ZoneEditWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const mapRef = useRef<CityMapCanvasHandle>(null);

  const [tool, setTool] = useState<Tool>("expand");
  const [mode, setMode] = useState<PaintMode>("road");
  const [previewColor, setPreviewColor] = useState(randomZoneColor);
  const [mergeTargetId, setMergeTargetId] = useState<number | null>(null);
  const [hoverZoneId, setHoverZoneId] = useState<number | null>(null);
  const [zones, setZones] = useState<ZoneShape[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [overlayVersion, setOverlayVersion] = useState(0);

  useHintbarText(tool === "merge" ? t("hint.zoneEdit.merge") : t(`hint.zoneEdit.${tool}.${mode}`));
  useReportEditing(true);

  // CityMapCanvas mirrors pointer/drawing callbacks through refs; read latest values from refs.
  const toolRef = useRef(tool);
  toolRef.current = tool;
  const modeRef = useRef(mode);
  modeRef.current = mode;
  const previewColorRef = useRef(previewColor);
  previewColorRef.current = previewColor;
  const busyRef = useRef(busy);
  busyRef.current = busy;
  const hoverZoneIdRef = useRef(hoverZoneId);
  hoverZoneIdRef.current = hoverZoneId;
  const zonesRef = useRef(zones);
  zonesRef.current = zones;
  const blocksRef = useRef<Block[]>([]);
  const suburbsRef = useRef<Suburb[]>([]);
  const streetsRef = useRef<StreetEdge[]>([]);
  const frontagesRef = useRef<Frontage[]>([]);
  const roadTargetsRef = useRef<RoadTarget[]>([]);
  const roadBandsRef = useRef(new Map<number, Path2D>());
  /** District membership per road side (<= 0 means unassigned). Avoid sending sides already belonging to the extension target. */
  const faceZonesRef = useRef(new Map<FaceKey, number>());
  /** Local road centerline midpoint, used to detect roads outside the city's rectangle. */
  const streetMidsRef = useRef(new Map<number, WorldPoint>());
  const strokeRef = useRef<Stroke | null>(null);
  const cursorRef = useRef<WorldPoint | null>(null);
  const zoneScratchRef = useRef<HTMLCanvasElement | null>(null);
  const targetScratchRef = useRef<HTMLCanvasElement | null>(null);
  /** City rectangle half-width/half-height in meters. null until terrain settings arrive; do not filter by extent meanwhile. */
  const cityHalfRef = useRef<{ w: number; h: number } | null>(null);

  useEffect(() => {
    void fetchApi<{ map_width: number; map_height: number }>(buildApiUrl(apiBaseUrl, "/api/v1/terrain/settings"))
      .then((settings) => {
        cityHalfRef.current = { w: settings.map_width / 2, h: settings.map_height / 2 };
      })
      .catch(console.error);
  }, [apiBaseUrl]);

  const zonesById = useMemo(() => new Map(zones.map((zone) => [zone.zoneId, zone])), [zones]);
  const mergeTarget = mergeTargetId === null ? undefined : zonesById.get(mergeTargetId);
  const zonesByIdRef = useRef(zonesById);
  zonesByIdRef.current = zonesById;

  const handleVectorsLoaded = useCallback((vectors: CityMapVectors) => {
    const streets: StreetEdge[] = [];
    const faceZones = new Map<FaceKey, number>();
    const mids = new Map<number, WorldPoint>();
    for (const path of vectors.paths) {
      if (path.path_type !== PATH_STREET || (path.suburb_block_id ?? 0) > 0) continue;
      const centerline = pathCenterline(path);
      const mid = polylineMidpoint(centerline);
      if (mid) mids.set(path.path_id, mid);
      faceZones.set(faceKey(path.path_id, PATH_SIDE_LEFT), path.left_zone_id ?? 0);
      faceZones.set(faceKey(path.path_id, PATH_SIDE_RIGHT), path.right_zone_id ?? 0);
      streets.push({
        pathId: path.path_id,
        startNodeId: path.start_node_id ?? 0,
        endNodeId: path.end_node_id ?? 0,
        centerline,
        width: path.width ?? 0,
      });
    }
    streetsRef.current = streets;
    blocksRef.current = buildBlocks(streets);
    suburbsRef.current = vectors.parcels.flatMap((p): Suburb[] => {
      const ring = p.polygon;
      if (!p.parcel_id || !ring || ring.length < 3 || !p.suburb_entrance_node_ids?.length) return [];
      const half = cityHalfRef.current;
      if (half && p.center_point && (Math.abs(p.center_point[0]) > half.w || Math.abs(p.center_point[1]) > half.h)) return [];
      return [{ ring, faces: [], bounds: ringBounds([ring]), parcelId: p.parcel_id,
        zoneId: p.zone_id ?? 0, entrances: p.suburb_entrance_node_ids }];
    });
    frontagesRef.current = buildFrontages(streets, vectors.parcels.filter(
      (p) => (p.suburb_block_id ?? 0) <= 0 && p.suburb_entrance_node_ids == null
    ));
    roadTargetsRef.current = buildRoadTargets(streets, frontagesRef.current);
    faceZonesRef.current = faceZones;
    roadBandsRef.current = buildRoadBands(frontagesRef.current, faceZones);
    streetMidsRef.current = mids;
    setZones(
      vectors.zones
        .filter((zone) => (zone.zone_id ?? 0) > 0)
        .map((zone) => ({
          zoneId: zone.zone_id!,
          name: zone.name ?? "",
          color: zone.color || FALLBACK_ZONE_COLOR,
          polygon: zone.polygon ?? [],
          area: Math.abs(signedArea(zone.polygon ?? [])),
        }))
        // Largest first, so enclaves (smaller inner districts) are painted above surrounding districts.
        .sort((a, b) => b.area - a.area)
    );
    if (strokeRef.current?.committed) strokeRef.current = null;
    setOverlayVersion((v) => v + 1);
  }, []);

  /** Prefer road sides; when selecting by outline, return the smaller inner district. */
  const zoneAt = useCallback((p: WorldPoint): number | null => {
    const parent = suburbsRef.current.find((b) => pointInRing(p.x, p.z, b.ring));
    if (parent) return parent.zoneId || null;
    return findZoneAt(p.x, p.z, zonesByIdRef.current, frontagesRef.current, faceZonesRef.current);
  }, []);

  const handleCursor = useCallback(
    (pos: WorldPoint | null) => {
      cursorRef.current = pos;
      if (strokeRef.current || toolRef.current === "create") return;
      const zoneId = pos ? zoneAt(pos) : null;
      if (zoneId !== hoverZoneIdRef.current) setHoverZoneId(zoneId);
    },
    [zoneAt]
  );

  const selectTool = useCallback((next: Tool) => {
    setTool(next);
    setMergeTargetId(null);
    setHoverZoneId(null);
    setError(null);
    // Generate a new color whenever New District is selected again.
    if (next === "create") setPreviewColor(randomZoneColor());
  }, []);

  const selectMode = useCallback((next: PaintMode) => {
    setMode(next);
    setError(null);
  }, []);

  /* ---- Brushing ---- */

  /** Whether a road side lies inside the city's rectangle */
  const isInsideCity = useCallback((face: FaceKey): boolean => {
    const half = cityHalfRef.current;
    const mid = streetMidsRef.current.get(parseFaceKey(face).pathId);
    return !half || !mid || (Math.abs(mid.x) <= half.w && Math.abs(mid.z) <= half.h);
  }, []);

  /** Pick sides from blocks/roadside parcel groups touched by the circle centered at p. */
  const stampAt = useCallback(
    (stroke: Stroke, p: WorldPoint) => {
      const targets = stroke.mode === "block" ? blocksRef.current : roadTargetsRef.current;
      const previousCount = stroke.touched.size;
      let insideSuburb = false;
      for (const b of suburbsRef.current) {
        if (!circleTouches(p.x, p.z, stroke.radius, [b.ring], b.bounds)) continue;
        stroke.touched.add(b);
        stroke.suburbs.add(b);
        if (pointInRing(p.x, p.z, b.ring)) insideSuburb = true;
      }
      // 外周を囲む道路の街区まで同時に拾うと、住宅地単体を塗れなくなる。
      for (const target of insideSuburb && stroke.mode === "block" ? [] : targets) {
        if (stroke.touched.has(target)) continue;
        const rings = "ring" in target ? [target.ring] : target.rings;
        if (!circleTouches(p.x, p.z, stroke.radius, rings, target.bounds)) continue;
        stroke.touched.add(target);
      }
      if (stroke.touched.size === previousCount) return;
      stroke.picked = new Set(stroke.touched);
      if (stroke.mode === "road") {
        for (const target of findSingleRoadGaps(roadTargetsRef.current, stroke.touched)) stroke.picked.add(target);
      }
      stroke.faces.clear();
      const pickedPathIds: number[] = [];
      for (const target of stroke.picked) {
        for (const face of target.faces) {
          if (isInsideCity(face)) {
            stroke.faces.add(face);
            pickedPathIds.push(parseFaceKey(face).pathId);
          }
        }
      }
      const connectedIds = connectedBrushPathIds(
        streetsRef.current,
        faceZonesRef.current,
        pickedPathIds,
        stroke.zoneId,
        new Set(suburbsRef.current.filter((b) => b.zoneId === stroke.zoneId).flatMap((b) => b.entrances)),
        [...stroke.suburbs].map((b) => b.entrances)
      );
      stroke.activePicked = new Set(
        [...stroke.picked].filter((target) =>
          target.faces.some((face) => isInsideCity(face) && connectedIds.has(parseFaceKey(face).pathId))
        )
      );
      const nodes = new Set<number>();
      for (const edge of streetsRef.current) {
        if (connectedIds.has(edge.pathId) ||
            faceZonesRef.current.get(faceKey(edge.pathId, PATH_SIDE_LEFT)) === stroke.zoneId ||
            faceZonesRef.current.get(faceKey(edge.pathId, PATH_SIDE_RIGHT)) === stroke.zoneId) {
          nodes.add(edge.startNodeId);
          nodes.add(edge.endNodeId);
        }
      }
      for (const b of stroke.suburbs) {
        if (stroke.zoneId === null && !connectedIds.size) {
          stroke.activePicked.add(b);
          break;
        }
        if (b.zoneId === stroke.zoneId || b.entrances.some((n) => nodes.has(n))) stroke.activePicked.add(b);
      }
    },
    [isInsideCity]
  );

  /** Sample from the previous point to p at half-radius intervals, avoiding gaps during fast movement. */
  const extendStroke = useCallback(
    (stroke: Stroke, p: WorldPoint) => {
      const last = stroke.points[stroke.points.length - 1];
      const step = stroke.radius / 2;
      const steps = Math.max(1, Math.ceil(Math.hypot(p.x - last.x, p.z - last.z) / step));
      for (let i = 1; i <= steps; i++) {
        stampAt(stroke, { x: last.x + ((p.x - last.x) * i) / steps, z: last.z + ((p.z - last.z) * i) / steps });
      }
      stroke.points.push(p);
    },
    [stampAt]
  );

  const handlePointerDown = useCallback(
    (e: CityMapPointerEvent): boolean => {
      if (toolRef.current === "merge" || !e.event.ctrlKey || busyRef.current || (strokeRef.current && !strokeRef.current.committed)) return false;
      let zoneId: number | null = null;
      let color = previewColorRef.current;
      if (toolRef.current === "expand") {
        zoneId = zoneAt(e.world);
        if (zoneId === null) return false;
        color = zonesByIdRef.current.get(zoneId)?.color ?? FALLBACK_ZONE_COLOR;
      }
      const stroke: Stroke = {
        zoneId,
        color,
        radius: BRUSH_RADIUS_PX / e.view.zoom,
        mode: modeRef.current,
        points: [e.world],
        touched: new Set(),
        picked: new Set(),
        activePicked: new Set(),
        faces: new Set(),
        suburbs: new Set(),
        committed: false,
      };
      stampAt(stroke, e.world);
      strokeRef.current = stroke;
      setError(null);
      return true;
    },
    [stampAt, zoneAt]
  );

  const handlePointerMove = useCallback(
    (e: CityMapPointerEvent) => {
      const stroke = strokeRef.current;
      if (stroke && !stroke.committed) extendStroke(stroke, e.world);
    },
    [extendStroke]
  );

  const errorMessage = useCallback(
    (err: unknown): string => describeError(err, t),
    [t]
  );

  const refreshDistricts = useCallback(() => {
    setHoverZoneId(null);
    mapRef.current?.reloadVectors("districts");
    void sendSessionReload().catch(console.error);
  }, []);

  const handleMergeClick = useCallback(async (e: CityMapPointerEvent) => {
    if (busyRef.current || e.event.button !== 0) return;
    const id = zoneAt(e.world);
    const selected = id === null ? undefined : zonesById.get(id);
    if (!selected) return;
    setError(null);
    if (!mergeTarget || selected.zoneId === mergeTarget.zoneId) {
      setMergeTargetId(mergeTarget ? null : selected.zoneId);
      return;
    }
    setBusy(true);
    try {
      const confirmed = await requestConfirm({
        message: t("zone.mergeConfirm", { source: selected.name, target: mergeTarget.name }),
        confirmLabel: t("zone.mergeAction"),
        tone: "danger",
      });
      if (!confirmed) return;
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/zones/" + mergeTarget.zoneId + "/merge"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ source_zone_id: selected.zoneId }),
      });
      refreshDistricts();
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }, [apiBaseUrl, errorMessage, mergeTarget, refreshDistricts, t, zoneAt, zonesById]);

  const handlePointerUp = useCallback(async () => {
    const stroke = strokeRef.current;
    if (!stroke || stroke.committed) return;
    const faces = [...stroke.faces]
      .filter((face) => stroke.zoneId === null || faceZonesRef.current.get(face) !== stroke.zoneId)
      .map(parseFaceKey);
    const parents = [...stroke.suburbs].filter((b) => b.zoneId !== stroke.zoneId).map((b) => b.parcelId);
    if (!faces.length && !parents.length) {
      strokeRef.current = null;
      return;
    }
    const assignment = { path_ids: faces.map((face) => face.pathId), sides: faces.map((face) => face.side),
      ...(parents.length ? { suburb_parcel_ids: parents } : {}) };
    setBusy(true);
    try {
      if (stroke.zoneId === null) {
        await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/zones/"), {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ ...assignment, color: stroke.color }),
        });
        setTool("expand");
      } else {
        const result = await fetchApi<{ updated_count?: number }>(buildApiUrl(apiBaseUrl, "/api/v1/paths/batch-zone"), {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ ...assignment, zone_id: stroke.zoneId }),
        });
        if (result?.updated_count === 0) {
          strokeRef.current = null;
          return;
        }
      }
      // Retain the stroke result until map refresh, when handleVectorsLoaded clears it.
      stroke.committed = true;
      refreshDistricts();
    } catch (err) {
      strokeRef.current = null;
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }, [apiBaseUrl, errorMessage, refreshDistricts]);

  /* ---- Drawing ---- */

  const drawZones = useCallback((ctx: CanvasRenderingContext2D) => {
    zoneScratchRef.current ??= document.createElement("canvas");
    // District geometry has only an exterior ring, so a district surrounding an enclave also covers it.
    paintThroughScratch(ctx, zoneScratchRef.current, ZONE_FILL_ALPHA, (s) => {
      for (const zone of zonesRef.current) {
        fillRing(s, zone.polygon);
        s.fillStyle = zone.color;
        s.fill();
      }
      for (const [zoneId, band] of roadBandsRef.current) {
        const zone = zonesByIdRef.current.get(zoneId);
        if (!zone) continue;
        s.fillStyle = zone.color;
        s.fill(band);
      }
    });
  }, []);

  const drawLive = useCallback((ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
    const px = (v: number) => v / view.zoom;
    const stroke = strokeRef.current;
    const targetZoneId = stroke ? stroke.zoneId : toolRef.current === "create" ? null : hoverZoneIdRef.current;
    const target = targetZoneId !== null ? zonesByIdRef.current.get(targetZoneId) : undefined;
    if (target) {
      targetScratchRef.current ??= document.createElement("canvas");
      paintThroughScratch(ctx, targetScratchRef.current, TARGET_FILL_ALPHA, (s) => {
        fillRing(s, target.polygon);
        s.fillStyle = target.color;
        s.fill();
        // Do not highlight enclaves inside the outer boundary.
        s.globalCompositeOperation = "destination-out";
        for (const zone of zonesRef.current) {
          if (zone.area >= target.area) continue;
          fillRing(s, zone.polygon);
          s.fill();
        }
      });
    }
    ctx.save();
    if (target) {
      fillRing(ctx, target.polygon);
      ctx.strokeStyle = target.color;
      ctx.lineWidth = px(3);
      ctx.stroke();
    }
    if (stroke) {
      ctx.globalAlpha = STROKE_TRAIL_ALPHA;
      ctx.strokeStyle = stroke.color;
      ctx.fillStyle = stroke.color;
      ctx.lineCap = "round";
      ctx.lineJoin = "round";
      ctx.lineWidth = stroke.radius * 2;
      ctx.beginPath();
      ctx.moveTo(stroke.points[0].x, stroke.points[0].z);
      for (const p of stroke.points) ctx.lineTo(p.x, p.z);
      ctx.stroke();
      ctx.globalAlpha = PICKED_FILL_ALPHA;
      for (const picked of stroke.activePicked) {
        for (const ring of "ring" in picked ? [picked.ring] : picked.rings) {
          fillRing(ctx, ring);
          ctx.fill();
        }
      }
    }
    const cursor = cursorRef.current;
    if (cursor && toolRef.current !== "merge") {
      ctx.globalAlpha = 1;
      ctx.beginPath();
      ctx.arc(cursor.x, cursor.z, px(BRUSH_RADIUS_PX), 0, Math.PI * 2);
      ctx.strokeStyle = BRUSH_EDGE;
      ctx.lineWidth = px(1.5);
      ctx.stroke();
    }
    ctx.restore();
  }, []);

  const hoverZone = hoverZoneId !== null ? zonesById.get(hoverZoneId) : undefined;

  return (
    <div className="zone-edit">
      <div className="zone-edit__toolbar">
        {tool === "merge" ? (
          <div className="zone-edit__group">
            <span className="zone-edit__heading">{t("zone.edit.mergeTarget")}</span>
            <button
              type="button"
              className="zone-edit__tool"
              disabled={!mergeTarget || busy}
              onClick={() => { setMergeTargetId(null); setError(null); }}
              data-guide="zone_edit.merge_target"
            >
              {mergeTarget && <span className="zone-edit__chip" style={{ background: mergeTarget.color }} />}
              {mergeTarget ? mergeTarget.name + " ×" : "—"}
            </button>
          </div>
        ) : (
          <div className="zone-edit__group">
            <span className="zone-edit__heading">{t("zone.edit.modeHeading")}</span>
            <div className="zone-edit__tools" role="group">
              {(["block", "road"] as const).map((key) => (
                <button
                  key={key}
                  type="button"
                  className={`zone-edit__tool${mode === key ? " zone-edit__tool--active" : ""}`}
                  aria-pressed={mode === key}
                  data-guide="zone_edit.mode"
                  data-guide-value={key}
                  onClick={() => selectMode(key)}
                >
                  {t(MODE_LABELS[key])}
                </button>
              ))}
            </div>
          </div>
        )}
        <div className="zone-edit__group">
          <span className="zone-edit__heading">{t("zone.edit.toolHeading")}</span>
          <div className="zone-edit__tools" role="group">
            {(["create", "expand", "merge"] as const).map((key) => (
              <button
                key={key}
                type="button"
                className={`zone-edit__tool${tool === key ? " zone-edit__tool--active" : ""}`}
                aria-pressed={tool === key}
                disabled={busy}
                data-guide="zone_edit.tool"
                data-guide-value={key}
                onClick={() => selectTool(key)}
              >
                {key === "expand" && tool === "expand" && hoverZone ? (
                  <>
                    <span className="zone-edit__chip" style={{ background: hoverZone.color }} />
                    {t("zone.edit.toolExpandZone", { name: hoverZone.name })}
                  </>
                ) : (
                  t(TOOL_LABELS[key])
                )}
              </button>
            ))}
          </div>
        </div>
      </div>
      <div className="zone-edit__map">
        <CityMapCanvas
          ref={mapRef}
          apiBaseUrl={apiBaseUrl}
          layers={MAP_LAYERS}
          districtEditing
          interactive
          showCompass
          overlayDraw={drawZones}
          overlayVersion={overlayVersion}
          animatedOverlayDraw={drawLive}
          onVectorsLoaded={handleVectorsLoaded}
          onCursorWorldPos={handleCursor}
          onMapClick={tool === "merge" ? handleMergeClick : undefined}
          onPointerDown={handlePointerDown}
          onPointerMove={handlePointerMove}
          onPointerUp={() => void handlePointerUp()}
          cursor="crosshair"
        />
        {error && <div className="zone-edit__message">{error}</div>}
      </div>
    </div>
  );
}
