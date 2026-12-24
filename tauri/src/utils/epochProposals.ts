/** Construction proposals after an epoch, and the autosave that follows them. The cockpit runs this (`hud/useEpochProposals`). */
import { invoke } from "@tauri-apps/api/core";
import { emit } from "@tauri-apps/api/event";
import { observe } from "../tutorial/bus";
import type { ExpansionProposal } from "../components/development/CityExpansionProposalWindow";
import type { FacilityProposal } from "../components/development/CityFacilityProposalWindow";
import type { AutoConstruction } from "../components/taskbar/EpochResultWindow";
import { buildApiUrl, fetchApi } from "./api";
import { sendTurnPassed } from "./ipc";
import { requestSave } from "./saves";
import { loadAppSettings } from "./settings";

/** Works registered without asking after the latest epoch. The result card adds them to its result. */
export const EPOCH_AUTO_CONSTRUCTIONS_EVENT = "epoch:auto_constructions";

type EpochProposals = {
  expansion_proposal: ExpansionProposal | null;
  facility_proposals: FacilityProposal[];
  auto_constructions: AutoConstruction[];
};

async function showProposals({ expansion_proposal: expansion, facility_proposals: facilities, auto_constructions: built }: EpochProposals) {
  if (built.length > 0) {
    await emit(EPOCH_AUTO_CONSTRUCTIONS_EVENT, built);
    await sendTurnPassed();
  }
  if (expansion) {
    // 提案を開く前に、新設道路の範囲を案内へ渡す。片側だけに区画ができても道路を中心に見る。
    const points = expansion.roads.flatMap((road) => road.points);
    if (points.length) {
      const xs = points.map(([x]) => x);
      const zs = points.map(([, z]) => z);
      await observe({ expansionBounds: [Math.min(...xs), Math.min(...zs), Math.max(...xs), Math.max(...zs)] }).catch(console.error);
    }
    await invoke("open_registered_window", {
      windowType: "city_expansion_proposal",
      params: { extra: { proposal: expansion } },
    });
  }
  for (const proposal of facilities) {
    await invoke("open_registered_window", {
      windowType: "city_facility_proposal",
      entityId: proposal.category,
      params: { extra: { proposal } },
    });
  }
}

/**
 * Planning can take tens of seconds in a large city, and the player goes on playing meanwhile.
 * Saving waits for it so that automatically approved works are in the save.
 * isCurrent tells whether the city is still open; canSave whether the core accepts a save (the next epoch may have started, and
 * it ends with an autosave of its own).
 */
export async function followEpoch(apiBaseUrl: string, isCurrent: () => boolean, canSave: () => boolean): Promise<void> {
  try {
    const proposals = await fetchApi<EpochProposals>(buildApiUrl(apiBaseUrl, "/api/v1/epochs/proposals"), { method: "POST" });
    if (isCurrent()) await showProposals(proposals);
  } catch (error) {
    console.error("failed to make epoch proposals", error);
  }
  if ((await loadAppSettings().catch(() => null))?.autosave === false) return;
  if (isCurrent() && canSave()) await requestSave({ kind: "autosave" });
}
