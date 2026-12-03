/**
 * Cross-window events between the construction panel (building_construction) and the footprint editor
 * (building_footprint_editor). The construction panel owns the drawing, floors, and appearance; the editor only
 * draws the state it receives and sends commands, so neither window echoes the other.
 */
import type { Appearance } from "./AppearanceSliders";

/** Construction panel → editor: current state, sent on every change and in reply to EVENT_FOOTPRINT_QUERY. */
export const EVENT_FOOTPRINT_STATE = "building_footprint:state";
/** Editor → construction panel: a changed drawing, floor count, or appearance. */
export const EVENT_FOOTPRINT_COMMAND = "building_footprint:command";
/** Editor → construction panel: request the current state after mounting. */
export const EVENT_FOOTPRINT_QUERY = "building_footprint:query";

/** null while no footprint is being drawn; the editor closes itself then. */
export type FootprintState = {
  /** Site parcel outline (world XZ). */
  parcelPolygon: number[][];
  /** Origin of polygon (world XZ of the parcel's center_point). */
  centerPoint: number[];
  /** Drawn footprint, relative to centerPoint (same coordinates as the building API's polygon). */
  polygon: number[][];
  /** Why the core would reject the drawing (already translated), or null when it can be built. */
  message: string | null;
  floors: number;
  minFloors: number;
  maxFloors: number;
  appearance: Appearance | null;
} | null;

export type FootprintCommand =
  | { polygon: number[][] }
  | { floors: number }
  | { appearance: Appearance };
