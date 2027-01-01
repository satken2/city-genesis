/**
 * Placement methods for the path construction panel.
 *
 * Each method defines Unity's click sequence. Manual (single) placement is available for all variants. Automatic placement
 * sends the clicked points to the core (POST /paths/auto-route) and continues as manual placement with the returned
 * shape; grids are expanded by POST /paths/layout.
 */

import {
  PATH_BUILD_METHOD_AUTO, PATH_BUILD_METHOD_GRID, PATH_BUILD_METHOD_SINGLE, PATH_TYPES_AUTO_BUILD, PATH_TYPES_GRID_BUILD,
} from "../../constants";
import type { PathMasterEntry } from "../../types";

/** Names under translation keys path_construction.buildMethod.*. */
export const BUILD_METHOD_KEYS: Record<number, string> = {
  [PATH_BUILD_METHOD_AUTO]: "auto",
  [PATH_BUILD_METHOD_SINGLE]: "single",
  [PATH_BUILD_METHOD_GRID]: "grid",
};

/** Initial grid subdivision counts ([first side, second side]). */
export const DEFAULT_GRID_DIVISIONS: [number, number] = [3, 3];

/**
 * Placement methods available for the variant, in panel display order; the first is the default. Automatic placement follows
 * the same rule as the core (geo_auto_route.auto_route_allowed): it bends the path, and stations are placed by position and direction.
 */
export function buildMethodsFor(variant: PathMasterEntry | null | undefined): number[] {
  if (!variant) return [PATH_BUILD_METHOD_SINGLE];
  const methods: number[] = [];
  if (PATH_TYPES_AUTO_BUILD.includes(variant.type) && variant.curve_allowed !== false && !variant.platform_width) {
    methods.push(PATH_BUILD_METHOD_AUTO);
  }
  methods.push(PATH_BUILD_METHOD_SINGLE);
  if (PATH_TYPES_GRID_BUILD.includes(variant.type)) methods.push(PATH_BUILD_METHOD_GRID);
  return methods;
}
