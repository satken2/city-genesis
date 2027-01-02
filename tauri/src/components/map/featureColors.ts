/**
 * Color coding of buildings, roads/tracks, and parcels on the 2D city map.
 *
 * Color rules match the 3D view (Unity's VisualPathStats.ColorFor, VisualBuildingObject.MaterialFor, and
 * HeatMapColors.FromGoodness), so the same feature has the same color on both. Each function returns null for a feature
 * that has no value for the selected item; the map then keeps that feature's normal color.
 */

import {
  PARCEL_TEMPORARY, PATH_MOTORWAY, PATH_STREET, PATH_TRACK,
} from "../../constants";
import { resolveIndicatorStops } from "../../utils/indicatorScale";
import { pedestrianTraffic } from "../../utils/pedestrianTraffic";
import { pointInRing, type Ring } from "../zone/zoneBrushTargets";

/** space is a SPACE_* bit; buildings having that floor type take the color and all others keep theirs. */
export type BuildingColoring =
  | { mode: "floor"; space: number; color: string }
  | { mode: "durability" | "zone" | "public" };

/** traffic / rail / pedestrian are the three traffic volumes; rail applies to tracks and the other two to roads. */
export type RoadColoring = "traffic" | "rail" | "pedestrian" | "speed" | "durability" | "accidentRisk" | "zone";

/** buildingType is a BUILDING_* bit; parcels whose building regulations allow it take the color. */
export type ParcelColoring =
  | { mode: "buildable"; buildingType: number; color: string }
  | { mode: "zone" };

/** Color of buildings operated as public facilities. */
export const PUBLIC_FACILITY_COLOR = "#ffc107";

/** Pedestrian count drawn in the worst color, and travel speed (km/h) drawn in the best color. */
const PEDESTRIAN_FULL_SCALE = 100;
export const SPEED_FULL_SCALE = 100;

type BuildingValues = {
  space_types?: number;
  durability?: number;
  zone_id?: number;
  public_facility?: boolean | number;
};

type PathValues = {
  path_id: number;
  path_type: number;
  utilization?: number;
  path_traffic?: Record<string, number>;
  base_speed?: number;
  durability?: number;
  zone_id?: number;
};

type ParcelValues = {
  polygon?: Ring | null;
  center_point?: number[] | null;
  parcel_type?: number;
  allowed_bd_mask?: number;
};

type ZoneValues = { zone_id?: number; color?: string | null; polygon?: Ring | null };

/** Number of goodness steps. Features sharing a color are drawn as one shape, so steps bound the draw calls. */
const GOODNESS_STEPS = 24;

/**
 * Color for goodness from 0 (bad) to 1 (good). The palette is read once on first use, so create a new scale after it
 * changes.
 */
export function goodnessScale(): (goodness: number | undefined) => string | null {
  let colors: string[] | null = null;
  return (goodness) => {
    if (goodness === undefined || Number.isNaN(goodness)) return null;
    colors ??= goodnessColors();
    return colors[Math.round(Math.max(0, Math.min(1, goodness)) * (GOODNESS_STEPS - 1))];
  };
}

function goodnessColors(): string[] {
  const stops = resolveIndicatorStops();
  return Array.from({ length: GOODNESS_STEPS }, (_, step) => {
    const position = (step / (GOODNESS_STEPS - 1)) * (stops.length - 1);
    const i = Math.min(stops.length - 2, Math.floor(position));
    const channel = (k: number) => Math.round(stops[i][k] + (stops[i + 1][k] - stops[i][k]) * (position - i));
    return `rgb(${channel(0)}, ${channel(1)}, ${channel(2)})`;
  });
}

type GoodnessScale = ReturnType<typeof goodnessScale>;

export function zoneColorMap(zones: ZoneValues[]): Map<number, string> {
  return new Map(zones.flatMap((zone) => zone.zone_id && zone.color ? [[zone.zone_id, zone.color] as const] : []));
}

export function buildingColorOf(
  building: BuildingValues, coloring: BuildingColoring, goodness: GoodnessScale, zoneColors: ReadonlyMap<number, string>
): string | null {
  switch (coloring.mode) {
    case "floor":
      return (building.space_types ?? 0) & coloring.space ? coloring.color : null;
    case "durability":
      return goodness(building.durability);
    case "zone":
      return zoneColors.get(building.zone_id ?? 0) ?? null;
    case "public":
      return building.public_facility ? PUBLIC_FACILITY_COLOR : null;
  }
}

/** risks holds accident risk by path_id and is empty until it is fetched. */
export function pathColorOf(
  path: PathValues, coloring: RoadColoring, goodness: GoodnessScale,
  zoneColors: ReadonlyMap<number, string>, risks: ReadonlyMap<number, number>
): string | null {
  const isTrack = path.path_type === PATH_TRACK;
  switch (coloring) {
    case "traffic":
    case "rail":
      return isTrack === (coloring === "rail") && path.utilization !== undefined ? goodness(1 - path.utilization) : null;
    case "pedestrian":
      return isTrack ? null : goodness(1 - pedestrianTraffic(path.path_traffic) / PEDESTRIAN_FULL_SCALE);
    case "speed":
      return path.base_speed === undefined ? null : goodness(path.base_speed / SPEED_FULL_SCALE);
    case "durability":
      return goodness(path.durability);
    case "accidentRisk": {
      const risk = path.path_type === PATH_STREET || path.path_type === PATH_MOTORWAY ? risks.get(path.path_id) : undefined;
      return risk === undefined ? null : goodness(1 - risk);
    }
    case "zone":
      return zoneColors.get(path.zone_id ?? 0) ?? null;
  }
}

/** Group colored parcels by color. A parcel belongs to the district containing its center, as in the 3D view. */
export function groupParcelsByColor<P extends ParcelValues>(
  parcels: P[], coloring: ParcelColoring, zones: ZoneValues[]
): Map<string, P[]> {
  const groups = new Map<string, P[]>();
  for (const parcel of parcels) {
    // Temporary-use parcels are farmland placeholders without building regulations of their own.
    if (parcel.parcel_type === PARCEL_TEMPORARY) continue;
    const color = coloring.mode === "zone"
      ? zoneColorAt(parcel.center_point, zones)
      : (parcel.allowed_bd_mask ?? 0) & coloring.buildingType ? coloring.color : null;
    if (color === null) continue;
    const group = groups.get(color);
    if (group) group.push(parcel);
    else groups.set(color, [parcel]);
  }
  return groups;
}

function zoneColorAt(center: number[] | null | undefined, zones: ZoneValues[]): string | null {
  if (!center) return null;
  const [x, z] = center;
  return zones.find((zone) => zone.polygon && pointInRing(x, z, zone.polygon))?.color ?? null;
}
