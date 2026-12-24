/**
 * Brush for dioramas
 *
 * Paint parcels with building regulations: the building categories to allow and a height limit. The core saves the
 * paint as each parcel's own regulations, demolishes private buildings that no longer fit, and starts construction on
 * vacant parcels right away, so there is nothing to confirm. The eraser returns parcels to unpainted and leaves their
 * buildings in place. As in district editing, the brush keeps its size on screen, so zooming changes its reach.
 */
import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import {
  BUILDING_APARTMENT, BUILDING_FACTORY, BUILDING_FARM, BUILDING_HOUSE, BUILDING_MINE, BUILDING_OFFICE, BUILDING_OTHER,
  BUILDING_PORT, BUILDING_PUBLIC, BUILDING_RETAIL,
} from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { describeError } from "../../utils/errors";
import { useHintbarText } from "../../utils/hintbar";
import { sendObjectsCommitted } from "../../utils/ipc";
import { showNotification } from "../../utils/notification";
import { Meter } from "../common/Meter";
import { useBrushStrokes, type Stroke } from "../development/developmentMapOverlay";
import { CityMapCanvas, type CityMapCanvasHandle, type CityMapViewState } from "../map/CityMapCanvas";
import { useFitToCamera } from "../map/useFitToCamera";
import { AllowedBdMaskInput } from "../parcel/AllowedBdMaskInput";
import { fetchDioramaPlan, paintDiorama, type DioramaPlan, type GoodsBalance } from "./dioramaApi";
import "../development/CityDevelopmentWindow.css";
import "../parcel/RestrictionFields.css";
import "./DioramaBrushWindow.css";

/** Map color of each building category. Parcels that allow several show the average. */
const CATEGORY_COLORS: Record<number, [number, number, number]> = {
  [BUILDING_APARTMENT]: [37, 125, 224],
  [BUILDING_HOUSE]: [125, 184, 245],
  [BUILDING_RETAIL]: [244, 114, 48],
  [BUILDING_FACTORY]: [0, 184, 148],
  [BUILDING_OFFICE]: [142, 91, 208],
  [BUILDING_FARM]: [190, 205, 90],
  [BUILDING_MINE]: [150, 115, 75],
  [BUILDING_PORT]: [70, 160, 180],
  [BUILDING_OTHER]: [225, 180, 60],
  [BUILDING_PUBLIC]: [110, 110, 120],
};
const ERASER_COLOR = "#ffffff";
const PAINT_ALPHA = 0.55;
const MAP_LAYERS = { elevation: true, parcels: true, buildings: true };
const DEFAULT_MASK = BUILDING_APARTMENT | BUILDING_HOUSE;
const DEFAULT_HEIGHT = 20;

function maskColor(mask: number): string {
  const colors = Object.entries(CATEGORY_COLORS).filter(([bit]) => (mask & Number(bit)) !== 0).map(([, color]) => color);
  if (colors.length === 0) return ERASER_COLOR;
  return `rgb(${[0, 1, 2].map((i) => Math.round(colors.reduce((sum, color) => sum + color[i], 0) / colors.length)).join(" ")})`;
}

function GoodsRow({ goods }: { goods: GoodsBalance }) {
  const { t } = useTranslation();
  const master = useMasterData();
  const name = goods.goods_name
    ? t(`dioramaBrush.goods.${goods.goods_name}`)
    : (goods.product_id !== null && master?.products[goods.product_id]?.display_name) || "";
  return (
    <li className="diorama-brush__goods-row">
      <span className="diorama-brush__goods-name">{name}</span>
      <span className="diorama-brush__goods-building">{master?.agents[goods.variant]?.display_name}</span>
      <Meter value={Math.min(goods.supply / goods.demand, 1)} />
    </li>
  );
}

export function DioramaBrushWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const mapRef = useRef<CityMapCanvasHandle>(null);
  useFitToCamera(mapRef);
  const [mask, setMask] = useState(DEFAULT_MASK);
  const [height, setHeight] = useState(String(DEFAULT_HEIGHT));
  const [erasing, setErasing] = useState(false);
  const [plan, setPlan] = useState<DioramaPlan | null>(null);
  const [painting, setPainting] = useState(false);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    try {
      setPlan(await fetchDioramaPlan(apiBaseUrl, signal));
      mapRef.current?.reloadVectors();
    } catch (error) {
      if (!signal?.aborted) console.error("failed to load the diorama plan", error);
    }
  }, [apiBaseUrl]);
  const executing = useEpochExecuting(() => void refresh());
  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    return () => controller.abort();
  }, [refresh]);

  const { strokes, clearArea, pointerProps } = useBrushStrokes(
    painting || executing || (!erasing && mask === 0), undefined, erasing ? ERASER_COLOR : maskColor(mask),
  );
  useHintbarText(t("hint.dioramaBrush"));

  const paint = useCallback(async (stroke: Stroke) => {
    setPainting(true);
    try {
      const result = await paintDiorama(apiBaseUrl, {
        points: stroke.points.map((p) => [p.x, p.z]),
        radius: stroke.radius,
        allowed_bd_mask: erasing ? null : mask,
        limit_height: height.trim() === "" ? 0 : Math.max(Number(height) || 0, 0),
      });
      if (result.parcel_ids.length > 0) {
        await sendObjectsCommitted(result.parcel_ids).catch(console.error);
        await refresh();
      }
    } catch (error) {
      void showNotification({ message: describeError(error), durationMs: 5000 }).catch(console.error);
    } finally {
      setPainting(false);
    }
  }, [apiBaseUrl, erasing, height, mask, refresh]);

  // A finished stroke is applied at once with the settings it was drawn with.
  useEffect(() => {
    if (strokes.length === 0) return;
    clearArea();
    void paint(strokes[strokes.length - 1]);
  }, [strokes, clearArea, paint]);

  const overlayDraw = useCallback((ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
    ctx.save();
    ctx.lineWidth = 1 / view.zoom;
    for (const parcel of plan?.parcels ?? []) {
      ctx.beginPath();
      parcel.polygon.forEach(([x, z], i) => (i === 0 ? ctx.moveTo(x, z) : ctx.lineTo(x, z)));
      ctx.closePath();
      ctx.globalAlpha = PAINT_ALPHA;
      ctx.fillStyle = maskColor(parcel.allowed_bd_mask);
      ctx.fill();
    }
    ctx.restore();
  }, [plan]);
  const [overlayVersion, setOverlayVersion] = useState(0);
  useEffect(() => setOverlayVersion((version) => version + 1), [overlayDraw]);

  const wanted = (plan?.goods ?? [])
    .filter((goods) => goods.demand > 0)
    .sort((a, b) => a.supply / a.demand - b.supply / b.demand);

  return (
    <div className="city-development">
      <aside className="city-development__sidebar">
        <div className="city-development__panel diorama-brush">
          <AllowedBdMaskInput value={mask} onChange={setMask} disabled={erasing} getLabel={(key) => t(key)} />
          <label className="diorama-brush__height">
            <span>{t("parcel.limitHeight")}</span>
            <span className="restriction-input-with-suffix">
              <input
                className="restriction-input restriction-input--narrow"
                type="number"
                min={0}
                step={5}
                value={height}
                placeholder="—"
                disabled={erasing}
                onChange={(event) => setHeight(event.target.value)}
              />
              <span className="restriction-input-unit">{t("parcel.unitMeter")}</span>
            </span>
          </label>
          <button
            type="button"
            className={`diorama-brush__tool${erasing ? " active" : ""}`}
            aria-pressed={erasing}
            onClick={() => setErasing((value) => !value)}
          >
            {t("dioramaBrush.eraser")}
          </button>
          {wanted.length > 0 && (
            <section className="diorama-brush__goods">
              <h3 className="agent-detail-section-title">{t("dioramaBrush.balance")}</h3>
              <ul>{wanted.map((goods) => <GoodsRow key={goods.variant} goods={goods} />)}</ul>
            </section>
          )}
        </div>
      </aside>
      <div className="city-development__map">
        <CityMapCanvas
          ref={mapRef}
          apiBaseUrl={apiBaseUrl}
          layers={MAP_LAYERS}
          interactive
          showCompass
          overlayVersion={overlayVersion}
          cursor={painting ? "progress" : "crosshair"}
          overlayDraw={overlayDraw}
          {...pointerProps}
        />
      </div>
    </div>
  );
}
