/**
 * Construction proposals after an epoch, and the autosave that follows them. The cockpit runs this (`hud/useEpochProposals`).
 *
 * Proposals wait as cards at the top left (`hud/EpochProposalCards`), and a card opens the window where the player decides.
 */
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

/** A proposal waiting for the player's decision. */
export type PendingProposal =
  | { kind: "expansion"; proposal: ExpansionProposal }
  | { kind: "facility"; proposal: FacilityProposal };
/** Every proposal made after the latest epoch (PendingProposal[]). */
export const EPOCH_PROPOSALS_EVENT = "epoch:proposals";
/** The player approved or declined the proposal with this ID (string). Closing its window decides nothing. */
export const EPOCH_PROPOSAL_DECIDED_EVENT = "epoch:proposal_decided";

type EpochProposals = {
  expansion_proposal: ExpansionProposal | null;
  facility_proposals: FacilityProposal[];
  auto_constructions: AutoConstruction[];
};

async function announceProposals({ expansion_proposal: expansion, facility_proposals: facilities }: EpochProposals) {
  if (expansion) {
    // 提案を知らせる前に、新設道路の範囲を案内へ渡す。片側だけに区画ができても道路を中心に見る。
    const points = expansion.roads.flatMap((road) => road.points);
    if (points.length) {
      const xs = points.map(([x]) => x);
      const zs = points.map(([, z]) => z);
      await observe({ expansionBounds: [Math.min(...xs), Math.min(...zs), Math.max(...xs), Math.max(...zs)] }).catch(console.error);
    }
  }
  const pending: PendingProposal[] = [
    ...(expansion ? [{ kind: "expansion" as const, proposal: expansion }] : []),
    ...facilities.map((proposal) => ({ kind: "facility" as const, proposal })),
  ];
  if (pending.length > 0) await emit(EPOCH_PROPOSALS_EVENT, pending);
}

/**
 * Planning can take tens of seconds in a large city, and the player goes on playing meanwhile.
 * Saving waits for it so that automatically approved works are in the save.
 * isCurrent tells whether the city is still open; isIdle whether the next epoch has not started. Once it has, the core refuses
 * saves and approvals, and that epoch ends with proposals and an autosave of its own.
 */
export async function followEpoch(apiBaseUrl: string, isCurrent: () => boolean, isIdle: () => boolean): Promise<void> {
  try {
    const proposals = await fetchApi<EpochProposals>(buildApiUrl(apiBaseUrl, "/api/v1/epochs/proposals"), { method: "POST" });
    if (isCurrent() && proposals.auto_constructions.length > 0) {
      await emit(EPOCH_AUTO_CONSTRUCTIONS_EVENT, proposals.auto_constructions);
      await sendTurnPassed();
    }
    if (isCurrent() && isIdle()) await announceProposals(proposals);
  } catch (error) {
    console.error("failed to make epoch proposals", error);
  }
  if ((await loadAppSettings().catch(() => null))?.autosave === false) return;
  if (isCurrent() && isIdle()) await requestSave({ kind: "autosave" });
}
