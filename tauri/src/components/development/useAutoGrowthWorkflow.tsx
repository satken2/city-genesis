/**
 * Each click requests one more block inside the painted area. Only confirmation places orders.
 */
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { useMasterData } from "../../contexts/MasterDataContext";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError, errorInfo } from "../../utils/errors";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import type { CityMapViewState } from "../map/CityMapCanvas";
import { drawDevelopmentOverlay, type PreviewRoad, type Stroke } from "./developmentMapOverlay";

const BLOCKS_MAX = 64;

type GrowthPlan = {
  preview_id: string;
  roads: PreviewRoad[];
  parcels: [number, number][][];
  rejected: Record<string, number>;
  blocks_added: number;
  area_m2: number;
  estimated_cost: number;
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
}: {
  apiBaseUrl: string;
  strokes: Stroke[];
  clearArea: () => void;
  reload: () => Promise<void>;
}) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);
  const paintScratchRef = useRef<HTMLCanvasElement | null>(null);

  const [avoidExisting, setAvoidExisting] = useState(true);
  const queue = useRef<{ target: number } | null>(null);
  const [target, setTarget] = useState(0);
  const [creating, setCreating] = useState(false);
  const running = creating ? "create" : target > 0 ? "preview" : null;
  const [message, setMessage] = useState<string | null>(null);

  const busy = running !== null;

  const request = useMemo(
    () => ({
      strokes: strokes.map((s) => ({ radius: s.radius, points: s.points.map((p) => [p.x, p.z]) })),
      avoid_existing: avoidExisting,
    }),
    [strokes, avoidExisting, apiBaseUrl],
  );

  type Preview = { request: typeof request; blocks: number; plan: GrowthPlan; exhausted: boolean };
  const [preview, setPreview] = useState<Preview | null>(null);
  const current = preview?.request === request ? preview : null;
  const plan = current?.plan;
  useEffect(() => {
    setTarget(0);
    return () => { queue.current = null; };
  }, [request]);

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

  const postGrowth = <T,>(path: string, blocks: number, previewId?: string) =>
    fetchApi<T>(buildApiUrl(apiBaseUrl, path), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ ...request, blocks, preview_id: previewId }),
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

  const blocks = current?.blocks ?? 0;
  const canPreview = strokes.length > 0 && !creating && !current?.exhausted && (target || blocks) < BLOCKS_MAX;
  const canCreate = strokes.length > 0 && !busy && !!plan?.roads.length;

  function handleError(err: unknown) {
    if (errorInfo(err).code === "CONFLICT") setPreview(null);
    setMessage(describeError(err, t));
  }

  async function runPreview() {
    if (!canPreview) return;
    // One request at a time. Clicks during the calculation share the next cumulative target.
    if (queue.current) {
      queue.current.target = Math.min(BLOCKS_MAX, queue.current.target + 1);
      setTarget(queue.current.target);
      return;
    }
    const pending = { target: blocks + 1 };
    queue.current = pending;
    setTarget(pending.target);
    setMessage(null);
    let last = current;
    try {
      while (queue.current === pending) {
        const requested = pending.target;
        const result = await postGrowth<GrowthPlan>(
          "/api/v1/city-development/auto-growth/preview", requested, last?.plan.preview_id,
        );
        if (queue.current !== pending) return;
        if (last && result.preview_id === last.plan.preview_id) {
          setPreview({ ...last, exhausted: true });
          break;
        }
        last = { request, blocks: requested, plan: result, exhausted: !result.roads.length };
        setPreview(last);
        if (last.exhausted || requested === pending.target) break;
      }
    } catch (err) {
      if (queue.current === pending) handleError(err);
    } finally {
      if (queue.current === pending) {
        queue.current = null;
        setTarget(0);
      }
    }
  }

  async function runCreate() {
    if (!canCreate || !plan || queue.current) return;
    setCreating(true);
    setMessage(null);
    try {
      const result = await postGrowth<GrowthResult>("/api/v1/city-development/auto-growth", blocks, plan.preview_id);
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
      clearArea();
      await reload();
    } catch (err) {
      handleError(err);
    } finally {
      setCreating(false);
    }
  }

  const clearMessage = useCallback(() => setMessage(null), []);

  let previewSummary: string | null = null;
  if (plan?.roads.length) {
    if (plan.is_relief) {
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
      <label className="city-development__check">
        <input
          type="checkbox"
          checked={avoidExisting}
          disabled={busy}
          data-guide="city_development.avoid_existing"
          onChange={(e) => {
            setMessage(null);
            setAvoidExisting(e.currentTarget.checked);
          }}
        />
        {t("cityDevelopment.autoGrowth.avoidExisting")}
      </label>

      <p className="city-development__note" role="status">
        {target > 0 ? `${t("cityDevelopment.previewing")} (${target})`
          : current?.exhausted ? t("cityDevelopment.autoGrowth.noCandidate")
          : strokes.length ? t("cityDevelopment.autoGrowth.scopeArea") : t("cityDevelopment.autoGrowth.paintArea")}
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
