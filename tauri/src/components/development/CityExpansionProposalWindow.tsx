/**
 * End-of-epoch city expansion proposal window.
 * Opens centered when buildable vacant land is low and previews proposed arterials, local streets, and parcels on the
 * 2D map. Approving registers the roads and parcels; the footer's actions are described in ProposalFooter.
 *
 * The window is reused after closing, so the map view resets whenever proposal_id changes.
 */
import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";

import { useMasterData } from "../../contexts/MasterDataContext";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import { CityMapCanvas, type CityMapViewState } from "../map/CityMapCanvas";
import { drawDevelopmentOverlay, paddedBounds, type PreviewRoad } from "./developmentMapOverlay";
import { ProposalFooter, useProposalDecision } from "./ProposalFooter";
import "./CityExpansionProposalWindow.css";

export type ExpansionProposal = {
  proposal_id: string;
  roads: PreviewRoad[];
  parcels: [number, number][][];
  blocks_added: number;
  estimated_cost: number;
  bounds: [number, number, number, number];
  vacant_parcels: number;
  total_parcels: number;
  vacant_area_m2: number;
  cooldown_epochs: number;
};

type Props = {
  apiBaseUrl: string;
  proposal?: ExpansionProposal | null;
  onClose: () => void | Promise<void>;
};

const PROPOSAL_MAP_LAYERS = {
  elevation: true,
  parcels: true,
  buildings: true,
  allRoads: true,
};

const expansionModePatch = (mode: number) => ({ expansion_proposal_mode: mode });

export function CityExpansionProposalWindow({ apiBaseUrl, proposal, onClose }: Props) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);

  const [overlayVersion, setOverlayVersion] = useState(0);
  const decision = useProposalDecision({
    apiBaseUrl,
    proposalId: proposal?.proposal_id,
    endpoint: "/api/v1/city-development/expansion-proposal",
    modePatch: expansionModePatch,
    onClose,
  });
  // CityMapCanvas は地形読み込み完了後に initialBounds(未指定時は都市全体)へ合わせるため、
  // 拡張箇所の範囲を initialBounds で渡し、proposal_id が変わったら地図を作り直して表示とデータを初期化する。
  const initialBounds = useMemo(
    () => (proposal ? paddedBounds(proposal.bounds) : undefined),
    [proposal],
  );

  const overlayDraw = useCallback(
    (ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
      if (!proposal) return;
      drawDevelopmentOverlay(ctx, view, {
        plan: { roads: proposal.roads, parcels: proposal.parcels },
        masterData,
      });
    },
    [proposal, masterData],
  );

  useEffect(() => setOverlayVersion((v) => v + 1), [overlayDraw]);

  if (!proposal) {
    return (
      <div className="expansion-proposal expansion-proposal--empty">
        <p>{t("common.noData")}</p>
        <div className="expansion-proposal__actions">
          <button type="button" onClick={() => void onClose()}>{t("common.close")}</button>
        </div>
      </div>
    );
  }

  const costText = formatExactAmount(Math.round(proposal.estimated_cost), locale, true, { maximumFractionDigits: 0 });

  return (
    <div className="expansion-proposal">
      <header className="expansion-proposal__header">
        <p className="expansion-proposal__message">
          {t("cityDevelopment.proposal.message")}
        </p>
        <div className="expansion-proposal__summary">
          <span>
            {t("cityDevelopment.proposal.vacantInfo", {
              vacant: proposal.vacant_parcels,
              total: proposal.total_parcels,
            })}
          </span>
          <span>
            {t("cityDevelopment.proposal.planInfo", {
              blocks: proposal.blocks_added,
              roads: proposal.roads.length,
              parcels: proposal.parcels.length,
              cost: costText,
            })}
          </span>
        </div>
      </header>

      <div className="expansion-proposal__map">
        <CityMapCanvas
          key={proposal.proposal_id}
          apiBaseUrl={apiBaseUrl}
          layers={PROPOSAL_MAP_LAYERS}
          initialBounds={initialBounds}
          interactive
          showCompass
          overlayVersion={overlayVersion}
          overlayDraw={overlayDraw}
        />
        <div className="expansion-proposal__legend" aria-hidden={true}>
          <span className="expansion-proposal__legend-item">
            <span className="expansion-proposal__swatch expansion-proposal__swatch--arterial" />
            {t("cityDevelopment.proposal.legendArterial")}
          </span>
          <span className="expansion-proposal__legend-item">
            <span className="expansion-proposal__swatch expansion-proposal__swatch--lane" />
            {t("cityDevelopment.proposal.legendLane")}
          </span>
          <span className="expansion-proposal__legend-item">
            <span className="expansion-proposal__swatch expansion-proposal__swatch--parcel" />
            {t("cityDevelopment.proposal.legendParcel")}
          </span>
        </div>
      </div>

      {decision.error && (
        <div className="expansion-proposal__error" role="alert">
          {decision.error}
        </div>
      )}

      <ProposalFooter
        decision={decision}
        target={t("cityDevelopment.proposal.expansionTarget")}
        cooldownEpochs={proposal.cooldown_epochs}
        okGuide="expansion.apply"
      />
    </div>
  );
}
