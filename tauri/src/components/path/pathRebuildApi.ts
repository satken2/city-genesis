import { STATUS_ACTIVE, VALUE_NONE } from "../../constants";
import { fetchApi } from "../../utils/api";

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

export function requestPathRebuild(apiBaseUrl: string, pathId: number, variant: number, dryRun: boolean, signal?: AbortSignal) {
  return fetchApi<PathRebuildEstimate>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/paths/${pathId}/rebuild`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ path_variant: variant, dry_run: dryRun }),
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
