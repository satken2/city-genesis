import { STATUS_ACTIVE, VALUE_NONE } from "../../constants";
import { fetchApi } from "../../utils/api";
import type { PathInterferenceHighlight } from "../../utils/ipc";

/** After rebuild acceptance or cancellation, notify open path details to refetch. */
export const PATH_REBUILD_CHANGED_EVENT = "path:rebuild_changed";

/** 稼働中のパスが別の種類へ変更工事中かを判定する。 */
export function isPathRebuilding(
  path: { status: number; rebuild_variant?: number | null } | null | undefined,
): boolean {
  return path != null
    && path.status === STATUS_ACTIVE
    && path.rebuild_variant != null
    && path.rebuild_variant !== VALUE_NONE;
}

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

/** Rebuilt centerline geometry sent to Unity for the 3D rebuild preview. */
export type PathRebuildPreviewGeometry = {
  start_point: number[];
  end_point: number[];
  start_control: number[] | null;
  end_control: number[] | null;
  waypoints: Array<{
    position: number[];
    control_in?: number[] | null;
    control_out?: number[] | null;
  }>;
};

/** Interference of the rebuilt shape (same as the planned-path check) plus the rebuilt centerline for the 3D preview. */
export type PathRebuildInterference = PathInterferenceHighlight & { geometry: PathRebuildPreviewGeometry };

export function fetchPathRebuildInterference(apiBaseUrl: string, pathId: number, variant: number, widenSide: WidenSide,
  signal?: AbortSignal) {
  return fetchApi<PathRebuildInterference>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/paths/${pathId}/rebuild/interference`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ path_variant: variant, widen_side: widenSide }),
    signal,
  });
}

/** 進行中の変更工事を取り消す。進捗と残需要はクリアされ、元の種類のまま稼働を続ける。 */
export function cancelPathRebuild(apiBaseUrl: string, pathId: number) {
  return fetchApi<{ path_id: number; cancelled_variant: number }>(
    `${apiBaseUrl.replace(/\/+$/, "")}/api/v1/paths/${pathId}/rebuild`,
    { method: "DELETE" },
  );
}
