/**
 * End-of-epoch public facility proposal window (one window per category).
 *
 * Opens when a public service category keeps falling short. Lists the proposed facilities for that category with the
 * shortage behind them and each facility's capacity, and previews each site, service range, and utility connection
 * line on the 2D map. Amounts are per epoch in the product's unit (primary schools count seats). Capacity is what the
 * facility supplies even in the worst month and wind, the figure the core sizes it by, so solar and wind farms show
 * less than the construction panel's nominal production.
 * Approving registers the listed facilities; the footer's actions are described in ProposalFooter and apply to this
 * category only.
 *
 * The window is reused after closing, so the map view resets whenever proposal_id changes.
 */
import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";

import { useMasterData } from "../../contexts/MasterDataContext";
import { FACILITY_PROPOSAL_EDUCATION_CATEGORY, facilityProposalCategoryLabel } from "../../utils/facilityProposalCategory";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import { CityMapCanvas, type CityMapBounds, type CityMapViewState } from "../map/CityMapCanvas";
import { ProposalFooter, useProposalDecision } from "./ProposalFooter";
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

  const [overlayVersion, setOverlayVersion] = useState(0);
  const category = proposal?.category ?? null;
  const dismissFields = useMemo(() => ({ category }), [category]);
  const modePatch = useCallback((mode: number) => ({ facility_proposal_modes: { [category ?? ""]: mode } }), [category]);
  const decision = useProposalDecision({
    apiBaseUrl,
    proposalId: proposal?.proposal_id,
    endpoint: "/api/v1/city-development/facility-proposal",
    dismissFields,
    modePatch,
    onClose,
  });
  const initialBounds = useMemo(() => (proposal ? paddedBounds(proposal.bounds) : undefined), [proposal]);

  const overlayDraw = useCallback(
    (ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
      if (proposal) drawFacilities(ctx, view, proposal.items);
    },
    [proposal],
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

      {decision.error && (
        <div className="expansion-proposal__error" role="alert">
          {decision.error}
        </div>
      )}

      <ProposalFooter decision={decision} target={categoryLabel} cooldownEpochs={proposal.cooldown_epochs} />
    </div>
  );
}
