/**
 * Confirmation message builder for scenario-mode bulldozer deletion requests (`remove_object:request_confirm`).
 *
 * Unity sends this event before deleting irreversible targets in scenario authoring mode: started/completed
 * buildings, started/completed paths, and scattered prop areas (such as forests).
 */
import type { TFunction } from "i18next";

import type { MasterData } from "../../types";

export type RemoveObjectConfirmPayload = {
  object_type: string;
  id: number;
  prop_type?: number;
  variant?: number;
  name?: string;
};

/**
 * Build the confirmation dialog body for a bulldozer confirmation request.
 * Returns null for unrecognized target types so the caller can immediately reject and unblock Unity.
 */
export function resolveRemoveObjectConfirmMessage(
  payload: RemoveObjectConfirmPayload,
  masterData: MasterData | null,
  t: TFunction,
): string | null {
  switch (payload.object_type) {
    case "prop_scatter": {
      const name =
        payload.prop_type != null
          ? masterData?.prop_types?.[payload.prop_type]?.display_name ?? String(payload.prop_type)
          : "";
      return t("taskbar.bulldozerConfirmScatter", { name });
    }
    case "building": {
      const name =
        payload.name?.trim()
        || (payload.variant != null ? masterData?.agents?.[payload.variant]?.display_name : undefined)
        || `#${payload.id}`;
      return t("taskbar.bulldozerConfirmBuilding", { name });
    }
    case "path": {
      const name =
        payload.name?.trim()
        || (payload.variant != null ? masterData?.paths?.[payload.variant]?.display_name : undefined)
        || `#${payload.id}`;
      return t("taskbar.bulldozerConfirmPath", { name });
    }
    default:
      return null;
  }
}
