/**
 * End-of-epoch city expansion proposal window.
 * Opens centered when buildable vacant land is low and previews proposed arterials, local streets, and parcels on the
 * 2D map. OK registers the roads and parcels; "auto-approve" also enables future auto-approval (toggled in the
 * regulations window). Checking "don't suggest again for a while" disables OK and auto-approve so only cancel can
 * dismiss the proposal with suppression.
 *
 * The window is reused after closing, so internal state and the map view reset whenever proposal_id changes.
 */
import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";

import { useMasterData } from "../../contexts/MasterDataContext";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { sendSessionReload } from "../../utils/ipc";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import { CityMapCanvas, type CityMapBounds, type CityMapViewState } from "../map/CityMapCanvas";
import { drawDevelopmentOverlay, type PreviewRoad } from "./developmentMapOverlay";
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

function paddedBounds(bounds: [number, number, number, number]): CityMapBounds {
  const [x1, z1, x2, z2] = bounds;
  const span = Math.max(x2 - x1, z2 - z1);
  const pad = Math.max(80, span * 0.2);
  return {
    x1: x1 - pad,
    z1: z1 - pad,
    x2: x2 + pad,
    z2: z2 + pad,
  };
}

export function CityExpansionProposalWindow({ apiBaseUrl, proposal, onClose }: Props) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);

  const [suppress, setSuppress] = useState(false);
  const [submitting, setSubmitting] = useState<"apply" | "dismiss" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [overlayVersion, setOverlayVersion] = useState(0);
  const proposalId = proposal?.proposal_id;
  // CityMapCanvas は地形読み込み完了後に initialBounds(未指定時は都市全体)へ合わせるため、
  // 拡張箇所の範囲を initialBounds で渡し、proposal_id が変わったら地図を作り直して表示とデータを初期化する。
  const initialBounds = useMemo(
    () => (proposal ? paddedBounds(proposal.bounds) : undefined),
    [proposal],
  );

  useEffect(() => {
    setSuppress(false);
    setSubmitting(null);
    setError(null);
  }, [proposalId]);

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

  const handleDismiss = useCallback(async () => {
    if (submitting !== null) return;
    setSubmitting("dismiss");
    setError(null);
    try {
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city-development/expansion-proposal/dismiss"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ proposal_id: proposalId ?? null, suppress }),
      });
    } catch (err) {
      // Close the window even when dismissing fails so it never blocks play.
      console.error("failed to dismiss expansion proposal", err);
    } finally {
      setSubmitting(null);
    }
    await onClose();
  }, [apiBaseUrl, onClose, proposalId, submitting, suppress]);

  const handleApply = useCallback(async (autoApprove: boolean) => {
    if (!proposal || submitting !== null || suppress) return;
    setSubmitting("apply");
    setError(null);
    try {
      if (autoApprove) {
        await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city/regulations"), {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ auto_approve_expansion: true }),
        });
      }
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city-development/expansion-proposal/apply"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ proposal_id: proposal.proposal_id }),
      });
      await sendSessionReload().catch(console.error);
      setSubmitting(null);
      await onClose();
    } catch (err) {
      setError(describeError(err, t));
      setSubmitting(null);
    }
  }, [apiBaseUrl, onClose, proposal, submitting, suppress, t]);

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== "Escape") return;
      event.stopPropagation();
      void handleDismiss();
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [handleDismiss]);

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

  const busy = submitting !== null;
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

      {error && (
        <div className="expansion-proposal__error" role="alert">
          {error}
        </div>
      )}

      <footer className="expansion-proposal__footer">
        <label className="expansion-proposal__suppress">
          <input
            type="checkbox"
            checked={suppress}
            disabled={busy}
            onChange={(e) => setSuppress(e.currentTarget.checked)}
          />
          <span>
            {t("cityDevelopment.proposal.suppressLabel", { epochs: proposal.cooldown_epochs })}
          </span>
        </label>
        <div className="expansion-proposal__actions">
          <button
            type="button"
            disabled={busy}
            onClick={() => void handleDismiss()}
          >
            {t("common.cancel")}
          </button>
          <button
            type="button"
            disabled={busy || suppress}
            onClick={() => void handleApply(true)}
          >
            {t("cityDevelopment.proposal.autoApprove")}
          </button>
          <button
            type="button"
            className="expansion-proposal__primary"
            data-guide="expansion.apply"
            disabled={busy || suppress}
            onClick={() => void handleApply(false)}
          >
            {submitting === "apply" ? t("cityDevelopment.creating") : t("common.ok")}
          </button>
        </div>
      </footer>
    </div>
  );
}
