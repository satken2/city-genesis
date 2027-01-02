/**
 * Cards of the construction proposals waiting for the player's decision (below the epoch result card)
 *
 * Clicking a card opens its proposal window. Closing that window keeps the card, so the player can look at the site in
 * the 3D view and come back. A card goes away when its proposal is approved or declined, and all of them when the next
 * epoch starts, because that epoch makes its own proposals.
 */
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

import { useMasterData } from "../../contexts/MasterDataContext";
import { observe } from "../../tutorial/bus";
import { useGuideSnapshot } from "../../tutorial/TutorialLayer";
import { EPOCH_PROPOSAL_DECIDED_EVENT, EPOCH_PROPOSALS_EVENT, type PendingProposal } from "../../utils/epochProposals";
import { facilityProposalCategoryLabel } from "../../utils/facilityProposalCategory";
import { resolveIntlLocale } from "../../utils/locale";
import { formatCompactAmount } from "../../utils/money";
import { iconUrl } from "./hudCommon";
import "./EpochProposalCards.css";

/** Proposals still undecided. `active` is false without a city and while an epoch runs. */
export function usePendingProposals(active: boolean): PendingProposal[] {
  const [proposals, setProposals] = useState<PendingProposal[]>([]);

  useEffect(() => {
    let disposed = false;
    const unlisten: (() => void)[] = [];
    const keep = (fn: () => void) => { if (disposed) fn(); else unlisten.push(fn); };
    listen<PendingProposal[]>(EPOCH_PROPOSALS_EVENT, ({ payload }) => setProposals(payload)).then(keep).catch(console.error);
    listen<string>(EPOCH_PROPOSAL_DECIDED_EVENT, ({ payload }) => {
      setProposals((current) => current.filter(({ proposal }) => proposal.proposal_id !== payload));
    }).then(keep).catch(console.error);
    return () => {
      disposed = true;
      unlisten.forEach((fn) => fn());
    };
  }, []);

  useEffect(() => {
    if (!active) setProposals([]);
  }, [active]);

  // The HUD window itself is always visible, so the guide is told about the cards under a name of their own.
  const guide = useGuideSnapshot();
  const waiting = proposals.length > 0;
  useEffect(() => {
    void observe({ label: "epoch_proposals", window: "epoch_proposals", visible: waiting }).catch(console.error);
  }, [waiting, guide?.runId, guide?.revision]);

  return proposals;
}

function openProposal({ kind, proposal }: PendingProposal) {
  const target = kind === "expansion"
    ? { windowType: "city_expansion_proposal" }
    : { windowType: "city_facility_proposal", entityId: proposal.category };
  void invoke("open_registered_window", { ...target, params: { extra: { proposal } } }).catch(console.error);
}

export function EpochProposalCards({ proposals }: { proposals: PendingProposal[] }) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);

  const cards = proposals.map((pending) => {
    const { kind, proposal } = pending;
    const expansion = kind === "expansion";
    return (
      <button
        key={proposal.proposal_id}
        type="button"
        className="hud-panel epoch-proposal-card"
        data-guide="proposal.open"
        onClick={() => openProposal(pending)}
      >
        <img
          className="epoch-proposal-card-icon"
          src={iconUrl(expansion ? "menu_city_development.png" : "menu_construction.png")}
          alt=""
          draggable={false}
        />
        <span className="epoch-proposal-card-text">
          <span className="epoch-proposal-card-title">
            {t(expansion ? "cityDevelopment.proposal.ready" : "cityDevelopment.facilityProposal.ready")}
          </span>
          <span className="epoch-proposal-card-detail">
            <span>
              {expansion
                ? t("cityDevelopment.proposal.roads", { roads: proposal.roads.length })
                : facilityProposalCategoryLabel(proposal.category, masterData, t)}
            </span>
            <span>{t("cityDevelopment.facilityProposal.cost", { cost: formatCompactAmount(proposal.estimated_cost, locale, true) })}</span>
          </span>
        </span>
      </button>
    );
  });

  return cards.length > 0 && <div className="epoch-proposal-cards">{cards}</div>;
}
