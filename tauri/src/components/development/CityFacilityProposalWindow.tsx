/**
 * End-of-epoch public facility proposal window (one window per category).
 *
 * Opens when a public service category keeps falling short. Lists the proposed facilities for that category with the
 * shortage behind them and each facility's capacity, and previews each site, service range, and utility connection
 * line on the 2D map. Amounts are per epoch in the product's unit (primary schools count seats). Capacity is what the
 * facility supplies even in the worst month and wind, the figure the core sizes it by, so solar and wind farms show
 * less than the construction panel's nominal production.
 * OK registers the listed facilities; "auto-approve" also turns on auto-approval for this category only (toggled in
 * the regulations window). Checking "don't suggest again for a while" disables OK and auto-approve so only cancel can
 * dismiss the proposal with suppression.
 *
 * The window is reused after closing, so internal state and the map view reset whenever proposal_id changes.
 */
import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";

import { useMasterData } from "../../contexts/MasterDataContext";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { FACILITY_PROPOSAL_EDUCATION_CATEGORY, facilityProposalCategoryLabel } from "../../utils/facilityProposalCategory";
import { sendSessionReload } from "../../utils/ipc";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import { CityMapCanvas, type CityMapBounds, type CityMapViewState } from "../map/CityMapCanvas";
import "./CityExpansionProposalWindow.css";

export type FacilityProposalItem = {
  variant: number;
  product_id: number | null;
  reason: "out_of_range" | "short" | "school";
  count: number;
  ratio: number;
  capacity: number;
  polygon: [number, number][];
  center: [number, number];
  effective_radius: number | null;
  acquisitions: number;
  lines: { path_variant: number; points: [number, number][] }[];
  estimated_cost: number;
};

export type FacilityProposal = {
  proposal_id: string;
  category: string;
  items: FacilityProposalItem[];
  shortfall: number;
  estimated_cost: number;
  bounds: [number, number, number, number];
  cooldown_epochs: number;
};

type Props = {
  apiBaseUrl: string;
  proposal?: FacilityProposal | null;
  onClose: () => void | Promise<void>;
};

const MAP_LAYERS = {
  elevation: true,
  parcels: true,
  buildings: true,
  allRoads: true,
};

const SITE_FILL = "rgba(166, 227, 161, 0.45)";
const SITE_EDGE = "rgba(166, 227, 161, 0.95)";
const RANGE_EDGE = "rgba(137, 180, 250, 0.9)";
const LINE_COLOR = "rgba(243, 139, 168, 0.95)";

function paddedBounds(bounds: [number, number, number, number]): CityMapBounds {
  const [x1, z1, x2, z2] = bounds;
  const pad = Math.max(120, Math.max(x2 - x1, z2 - z1) * 0.2);
  return { x1: x1 - pad, z1: z1 - pad, x2: x2 + pad, z2: z2 + pad };
}

function drawFacilities(ctx: CanvasRenderingContext2D, view: CityMapViewState, items: FacilityProposalItem[]) {
  const px = (v: number) => v / view.zoom;
  ctx.save();
  for (const item of items) {
    if (item.effective_radius) {
      ctx.strokeStyle = RANGE_EDGE;
      ctx.lineWidth = px(1.5);
      ctx.setLineDash([px(6), px(4)]);
      ctx.beginPath();
      ctx.arc(item.center[0], item.center[1], item.effective_radius, 0, Math.PI * 2);
      ctx.stroke();
      ctx.setLineDash([]);
    }
    ctx.strokeStyle = LINE_COLOR;
    ctx.lineWidth = Math.max(px(2), 3);
    for (const line of item.lines) {
      ctx.beginPath();
      ctx.moveTo(line.points[0][0], line.points[0][1]);
      for (const [x, z] of line.points.slice(1)) ctx.lineTo(x, z);
      ctx.stroke();
    }
    if (item.polygon.length >= 3) {
      ctx.fillStyle = SITE_FILL;
      ctx.strokeStyle = SITE_EDGE;
      ctx.lineWidth = px(1.5);
      ctx.beginPath();
      ctx.moveTo(item.polygon[0][0], item.polygon[0][1]);
      for (const [x, z] of item.polygon.slice(1)) ctx.lineTo(x, z);
      ctx.closePath();
      ctx.fill();
      ctx.stroke();
    }
  }
  ctx.restore();
}

export function CityFacilityProposalWindow({ apiBaseUrl, proposal, onClose }: Props) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);

  const [suppress, setSuppress] = useState(false);
  const [submitting, setSubmitting] = useState<"apply" | "dismiss" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [overlayVersion, setOverlayVersion] = useState(0);
  const proposalId = proposal?.proposal_id;
  const initialBounds = useMemo(() => (proposal ? paddedBounds(proposal.bounds) : undefined), [proposal]);

  useEffect(() => {
    setSuppress(false);
    setSubmitting(null);
    setError(null);
  }, [proposalId]);

  const overlayDraw = useCallback(
    (ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
      if (proposal) drawFacilities(ctx, view, proposal.items);
    },
    [proposal],
  );

  useEffect(() => setOverlayVersion((v) => v + 1), [overlayDraw]);

  const handleDismiss = useCallback(async () => {
    if (submitting !== null) return;
    setSubmitting("dismiss");
    setError(null);
    try {
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city-development/facility-proposal/dismiss"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ proposal_id: proposalId ?? null, category: proposal?.category ?? null, suppress }),
      });
    } catch (err) {
      // Close the window even when dismissing fails so it never blocks play.
      console.error("failed to dismiss facility proposal", err);
    } finally {
      setSubmitting(null);
    }
    await onClose();
  }, [apiBaseUrl, onClose, proposal?.category, proposalId, submitting, suppress]);

  const handleApply = useCallback(async (autoApprove: boolean) => {
    if (!proposal || submitting !== null || suppress) return;
    setSubmitting("apply");
    setError(null);
    try {
      if (autoApprove) {
        await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city/regulations"), {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ auto_approve_facilities: { [proposal.category]: true } }),
        });
      }
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city-development/facility-proposal/apply"), {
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
  const amount = (value: number) => formatExactAmount(Math.round(value), locale, true, { maximumFractionDigits: 0 });
  const reasonText = (item: FacilityProposalItem) =>
    item.reason === "out_of_range"
      ? t("cityDevelopment.facilityProposal.reasonOutOfRange", { count: item.count })
      : item.reason === "school"
        ? t("cityDevelopment.facilityProposal.reasonSchool", { count: item.count })
        : t("cityDevelopment.facilityProposal.reasonShort", { percent: Math.round(item.ratio * 100) });

  const categoryLabel = facilityProposalCategoryLabel(proposal.category, masterData, t);
  const unit = masterData?.products?.[Number(proposal.category)]?.unit ?? "";
  const quantityText = (key: "shortfall" | "capacity", value: number) =>
    proposal.category === FACILITY_PROPOSAL_EDUCATION_CATEGORY
      ? t(`cityDevelopment.facilityProposal.${key}School`, { count: Math.round(value) })
      : t(`cityDevelopment.facilityProposal.${key}`, {
        amount: value.toLocaleString(locale, { maximumFractionDigits: 1 }),
        unit,
      });

  return (
    <div className="expansion-proposal">
      <header className="expansion-proposal__header">
        <h2 className="expansion-proposal__category">{categoryLabel}</h2>
        <p className="expansion-proposal__message">{t("cityDevelopment.facilityProposal.message")}</p>
        <ul className="expansion-proposal__items">
          {proposal.items.map((item, index) => (
            <li key={index} className="expansion-proposal__item">
              <span className="expansion-proposal__item-name">
                {masterData?.agents?.[item.variant]?.display_name ?? `#${item.variant}`}
              </span>
              <span>{reasonText(item)}</span>
              <span>{quantityText("capacity", item.capacity)}</span>
              <span className="expansion-proposal__item-cost">
                {t("cityDevelopment.facilityProposal.cost", { cost: amount(item.estimated_cost) })}
                {item.acquisitions > 0 && ` / ${t("cityDevelopment.facilityProposal.acquisitions", { count: item.acquisitions })}`}
              </span>
            </li>
          ))}
        </ul>
        <div className="expansion-proposal__summary">
          <span>{quantityText("shortfall", proposal.shortfall)}</span>
          <span>{t("cityDevelopment.facilityProposal.total", { cost: amount(proposal.estimated_cost) })}</span>
        </div>
      </header>

      <div className="expansion-proposal__map">
        <CityMapCanvas
          key={proposal.proposal_id}
          apiBaseUrl={apiBaseUrl}
          layers={MAP_LAYERS}
          initialBounds={initialBounds}
          interactive
          showCompass
          overlayVersion={overlayVersion}
          overlayDraw={overlayDraw}
        />
        <div className="expansion-proposal__legend" aria-hidden={true}>
          <span className="expansion-proposal__legend-item">
            <span className="expansion-proposal__swatch expansion-proposal__swatch--site" />
            {t("cityDevelopment.facilityProposal.legendSite")}
          </span>
          <span className="expansion-proposal__legend-item">
            <span className="expansion-proposal__swatch expansion-proposal__swatch--range" />
            {t("cityDevelopment.facilityProposal.legendRange")}
          </span>
          <span className="expansion-proposal__legend-item">
            <span className="expansion-proposal__swatch expansion-proposal__swatch--line" />
            {t("cityDevelopment.facilityProposal.legendLine")}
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
          <span>{t("cityDevelopment.proposal.suppressLabel", { epochs: proposal.cooldown_epochs })}</span>
        </label>
        <div className="expansion-proposal__actions">
          <button type="button" disabled={busy} onClick={() => void handleDismiss()}>
            {t("common.cancel")}
          </button>
          <button type="button" disabled={busy || suppress} onClick={() => void handleApply(true)}>
            {t("cityDevelopment.proposal.autoApprove")}
          </button>
          <button
            type="button"
            className="expansion-proposal__primary"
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
