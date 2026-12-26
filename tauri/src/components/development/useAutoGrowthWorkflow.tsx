/**
 * Workflow for the "Auto Expand" tab.
 * Uses the same incremental city-growth algorithm as end-of-epoch expansion proposals.
 * Inputs are the number of blocks to add and whether to avoid existing parcels; painting an area
 * on the map is optional and restricts candidate sites to the painted region when present.
 */
import { useCallback, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { useMasterData } from "../../contexts/MasterDataContext";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import type { CityMapBounds, CityMapViewState } from "../map/CityMapCanvas";
import { drawDevelopmentOverlay, paddedBounds, type PreviewRoad, type Stroke } from "./developmentMapOverlay";

const DEFAULT_BLOCKS = 6;
const BLOCKS_MIN = 1;
const BLOCKS_MAX = 64;

type GrowthPlan = {
  roads: PreviewRoad[];
  parcels: [number, number][][];
  rejected: Record<string, number>;
  blocks_added: number;
  area_m2: number;
  estimated_cost: number;
  bounds: [number, number, number, number] | null;
  is_relief?: boolean;
  acquisitions?: number;
};

type GrowthResult = {
  path_ids: number[];
  parcels: number; // Previewed parcel count created when the planned roads finish construction.
  rejected: Record<string, number>;
  blocks_added: number;
  is_relief?: boolean;
  acquisitions?: number;
};

export function useAutoGrowthWorkflow({
  apiBaseUrl,
  strokes,
  clearArea,
  reload,
  fitBounds,
}: {
  apiBaseUrl: string;
  strokes: Stroke[];
  clearArea: () => void;
  reload: () => Promise<void>;
  fitBounds: (bounds: CityMapBounds) => void;
}) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);
  const paintScratchRef = useRef<HTMLCanvasElement | null>(null);

  const [blocksInput, setBlocksInput] = useState(String(DEFAULT_BLOCKS));
  const [avoidExisting, setAvoidExisting] = useState(true);
  const [running, setRunning] = useState<"preview" | "create" | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  const busy = running !== null;
  const blocks = Number(blocksInput);
  const blocksValid = Number.isInteger(blocks) && blocks >= BLOCKS_MIN && blocks <= BLOCKS_MAX;

  const request = useMemo(
    () => ({
      blocks,
      strokes: strokes.map((s) => ({ radius: s.radius, points: s.points.map((p) => [p.x, p.z]) })),
      avoid_existing: avoidExisting,
    }),
    [blocks, strokes, avoidExisting],
  );

  const [preview, setPreview] = useState<{ request: typeof request; plan: GrowthPlan } | null>(null);
  const plan = preview?.request === request ? preview.plan : null;

  const overlayDraw = useCallback(
    (ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
      paintScratchRef.current ??= document.createElement("canvas");
      drawDevelopmentOverlay(ctx, view, {
        strokes,
        scratchCanvas: paintScratchRef.current,
        plan,
        masterData,
      });
    },
    [strokes, plan, masterData],
  );

  const postGrowth = <T,>(path: string) =>
    fetchApi<T>(buildApiUrl(apiBaseUrl, path), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(request),
    });

  const rejectedTotal = (rejected: Record<string, number>) => Object.values(rejected).reduce((a, b) => a + b, 0);
  const withReasons = (text: string, rejected: Record<string, number>) => {
    const reasons = Object.entries(rejected)
      .filter(([, n]) => n > 0)
      .map(([key, n]) => `${t(`scenarioTools.reject.${key}`, { defaultValue: key })}: ${n}`)
      .join(" / ");
    return text + (reasons ? ` (${reasons})` : "");
  };

  const withAcquisitions = (text: string, count: number) =>
    count > 0 ? `${text} ${t("cityDevelopment.facilityProposal.acquisitions", { count })}` : text;

  const canPreview = blocksValid && !busy;
  const canCreate = canPreview && plan !== null && (plan.roads.length > 0 || plan.parcels.length > 0);

  async function runPreview() {
    if (!canPreview) return;
    setRunning("preview");
    setMessage(null);
    setPreview(null);
    try {
      const result = await postGrowth<GrowthPlan>("/api/v1/city-development/auto-growth/preview");
      setPreview({ request, plan: result });
      // Focus the map on the planned site when searching citywide so off-screen sites are immediately visible.
      if (strokes.length === 0 && result.bounds) {
        fitBounds(paddedBounds(result.bounds));
      }
    } catch (err) {
      setMessage(describeError(err, t));
    } finally {
      setRunning(null);
    }
  }

  async function runCreate() {
    if (!canCreate) return;
    setRunning("create");
    setMessage(null);
    try {
      const result = await postGrowth<GrowthResult>("/api/v1/city-development/auto-growth");
      // Clear preview explicitly because strokes may already be empty (so clearArea won't invalidate request).
      setPreview(null);
      if (result.is_relief) {
        const acquisitions = result.acquisitions ?? 0;
        const summary = acquisitions > 0
          ? t("cityDevelopment.autoGrowth.reliefCreatedWithAcquisitions", {
              roads: result.path_ids.length,
              acquisitions,
            })
          : t("cityDevelopment.autoGrowth.reliefCreated", {
              roads: result.path_ids.length,
            });
        setMessage(summary);
      } else {
        const rejected = rejectedTotal(result.rejected);
        const summary = t("cityDevelopment.autoGrowth.created", {
          blocks: result.blocks_added,
          roads: result.path_ids.length,
          parcels: result.parcels,
          rejected,
        });
        setMessage(withReasons(withAcquisitions(summary, result.acquisitions ?? 0), result.rejected));
      }
      if (strokes.length > 0) clearArea();
      await reload();
    } catch (err) {
      setMessage(describeError(err, t));
    } finally {
      setRunning(null);
    }
  }

  const clearMessage = useCallback(() => setMessage(null), []);

  let previewSummary: string | null = null;
  if (plan) {
    if (plan.roads.length === 0 && plan.parcels.length === 0) {
      previewSummary = strokes.length > 0
        ? t("cityDevelopment.autoGrowth.noCandidate")
        : t("cityDevelopment.autoGrowth.noCandidateCity");
    } else if (plan.is_relief) {
      const cost = formatExactAmount(Math.round(plan.estimated_cost), locale, true, { maximumFractionDigits: 0 });
      const acquisitions = plan.acquisitions ?? 0;
      previewSummary = acquisitions > 0
        ? t("cityDevelopment.autoGrowth.reliefPreviewedWithAcquisitions", {
            roads: plan.roads.length,
            acquisitions,
            cost,
          })
        : t("cityDevelopment.autoGrowth.reliefPreviewed", {
            roads: plan.roads.length,
            cost,
          });
    } else {
      const summary = t("cityDevelopment.autoGrowth.previewed", {
        blocks: plan.blocks_added,
        roads: plan.roads.length,
        parcels: plan.parcels.length,
        cost: formatExactAmount(Math.round(plan.estimated_cost), locale, true, { maximumFractionDigits: 0 }),
        rejected: rejectedTotal(plan.rejected),
      });
      previewSummary = withReasons(withAcquisitions(summary, plan.acquisitions ?? 0), plan.rejected);
    }
  }

  const settings = (
    <>
      <label className="city-development__field">
        <span>{t("cityDevelopment.autoGrowth.blocks")}</span>
        <input
          type="number"
          min={BLOCKS_MIN}
          max={BLOCKS_MAX}
          step={1}
          value={blocksInput}
          aria-invalid={!blocksValid}
          disabled={busy}
          data-guide="city_development.blocks"
          onChange={(e) => setBlocksInput(e.currentTarget.value)}
        />
        <span className="city-development__unit">{t("cityDevelopment.autoGrowth.blocksUnit")}</span>
      </label>
      <label className="city-development__check">
        <input
          type="checkbox"
          checked={avoidExisting}
          disabled={busy}
          data-guide="city_development.avoid_existing"
          onChange={(e) => setAvoidExisting(e.currentTarget.checked)}
        />
        {t("cityDevelopment.autoGrowth.avoidExisting")}
      </label>

      <p className="city-development__note">
        {strokes.length > 0
          ? t("cityDevelopment.autoGrowth.scopeArea")
          : t("cityDevelopment.autoGrowth.scopeCity")}
      </p>
    </>
  );

  return {
    settings,
    running,
    hint: t("hint.cityDevelopmentAutoGrowth"),
    canPreview,
    canCreate,
    preview: runPreview,
    create: runCreate,
    message: message ?? previewSummary,
    clearMessage,
    overlayDraw,
  };
}
