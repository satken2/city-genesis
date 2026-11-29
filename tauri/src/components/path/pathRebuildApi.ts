import { fetchApi } from "../../utils/api";
import type { PathInterferenceHighlight } from "../../utils/ipc";

/** After rebuild acceptance, notify open path details to refetch. */
export const PATH_REBUILD_CHANGED_EVENT = "path:rebuild_changed";

export type PathRebuildEstimate = {
  path_id: number;
  current_variant: number;
  rebuild_variant: number;
  estimated_construction_cost: number;
  estimated_duration_days: number;
  cost_per_simulation_days: number;
  affordable: boolean;
  required_total: number;
  available_funds: number | null;
  removable_parcel_ids: number[];
  shavable_parcel_ids: number[];
};

/** Side to widen, relative to the path's start → end direction. Only road types accept left/right. */
export type WidenSide = "both" | "left" | "right";

export function requestPathRebuild(apiBaseUrl: string, pathId: number, variant: number, widenSide: WidenSide,
  dryRun: boolean, signal?: AbortSignal) {
  return fetchApi<PathRebuildEstimate>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/paths/${pathId}/rebuild`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ path_variant: variant, widen_side: widenSide, dry_run: dryRun }),
    signal,
  });
}

/** Interference of the rebuilt shape (same as the planned-path check) plus the rebuilt cross-section shift for the 3D preview. */
export type PathRebuildInterference = PathInterferenceHighlight & { section_offset: number };

export function fetchPathRebuildInterference(apiBaseUrl: string, pathId: number, variant: number, widenSide: WidenSide,
  signal?: AbortSignal) {
  return fetchApi<PathRebuildInterference>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/paths/${pathId}/rebuild/interference`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ path_variant: variant, widen_side: widenSide }),
    signal,
  });
}
