/**
 * Display tray (persistent bottom-left panel)
 *
 * Simplified display controls for toggling frequently used layers.
 * Detailed settings such as color modes and alert type filters belong to `display/DisplayOptionsPanel`; this
 * tray only temporarily hides/shows visible content.
 *
 * Unity (`IpcViewCoordinator`) owns the state. `useDisplayOptions` synchronizes from `view:current_state`.
 * When Unity changes layers itself, for example during road placement, its broadcast updates the tray too.
 *
 * In normal mode, where a missing City Hall also locks the HUD, a card above the tray names one basic facility the
 * city still lacks, in `MISSING_FACILITY_PRIORITY` order, and opens the building construction panel on click
 * (pre-selecting that facility's category when applicable).
 * 市役所の有無は直接判定し、品目別の警告は無限・無料供給と建設中の施設を考慮する `isFacilityMissing` に従う。
 * While nothing is missing, the scenario's goal checklist (`GoalCard`) takes its place.
 * The card extends the window upward, so report the measured size through `resize_display_tray` as with the system
 * tray. Left-docked popups do not avoid the card and cover it.
 */

import { useEffect, useRef, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";

import {
  BD_CATEGORY_PORT,
  BD_CATEGORY_POWER,
  BD_CATEGORY_WATER,
  PLAY_MODE_NORMAL,
  PLAY_MODE_SCENARIO,
  PRODUCT_ELECTRICITY,
  PRODUCT_WATER_SUPPLY,
} from "../../constants";
import { sendViewQueryState } from "../../utils/ipc";
import { useDisplayOptions } from "../display/useDisplayOptions";
import { GoalCard } from "./GoalCard";
import { openRegisteredWindow } from "./hudCommon";
import { useHudGuideTarget } from "./useHudGuide";
import { useHudSession } from "./useHudSession";
import { isFacilityMissing, TRADE_GAUGE, usePublicServiceGauges } from "./usePublicServiceGauges";
import buildingIcon from "../../assets/images/menu/display-building.svg";
import roadIcon from "../../assets/images/menu/display-road.svg";
import propIcon from "../../assets/images/menu/display-prop.svg";
import parcelIcon from "../../assets/images/menu/display-parcel.svg";
import terrainIcon from "../../assets/images/menu/display-terrain.svg";
import districtIcon from "../../assets/images/menu/display-district.svg";
import alertIcon from "../../assets/images/menu/display-alert.svg";
import planIcon from "../../assets/images/menu/display-plan.svg";
import "./hud.css";
import "./DisplayTray.css";

/** Definition of one tray toggle button */
type DisplayTrayItem = {
  /** Target display layer ID (from `displayConstants.DISPLAY_LAYERS`) */
  layerId: string;
  /** URL of the button's icon image */
  icon: string;
  /** i18n key for the layer name in the tooltip */
  labelKey: string;
  /** Color mode when enabled. All layers use "hidden" when disabled. */
  visibleMode: string;
  /** Tooltip i18n keys for enabled and disabled states */
  onStateKey: string;
  offStateKey: string;
};

/**
 * Array order is the left-to-right button order. The planned-object button follows after a divider.
 * The buttons alone give the initial window size in `window.rs` (DISPLAY_TRAY_WIDTH); update it if the count changes.
 *
 * Terrain alone toggles normal/contour display instead of visibility. Replace the submode (`contour_on` /
 * `contour_off`), not the color mode, matching the display options panel.
 */
const TRAY_ITEMS: DisplayTrayItem[] = [
  {
    layerId: "building",
    icon: buildingIcon,
    labelKey: "display.layerBuilding",
    visibleMode: "default",
    onStateKey: "display.trayStateVisible",
    offStateKey: "display.trayStateHidden",
  },
  {
    layerId: "road",
    icon: roadIcon,
    labelKey: "display.layerRoad",
    visibleMode: "default",
    onStateKey: "display.trayStateVisible",
    offStateKey: "display.trayStateHidden",
  },
  {
    layerId: "prop",
    icon: propIcon,
    labelKey: "display.layerProp",
    visibleMode: "visible",
    onStateKey: "display.trayStateVisible",
    offStateKey: "display.trayStateHidden",
  },
  {
    layerId: "parcel",
    icon: parcelIcon,
    labelKey: "display.layerParcel",
    visibleMode: "border",
    onStateKey: "display.trayStateVisible",
    offStateKey: "display.trayStateHidden",
  },
  {
    layerId: "terrain",
    icon: terrainIcon,
    labelKey: "display.layerTerrain",
    visibleMode: "default",
    onStateKey: "display.trayStateContour",
    offStateKey: "display.trayStateTerrainNormal",
  },
  {
    layerId: "district",
    icon: districtIcon,
    labelKey: "display.layerDistrict",
    visibleMode: "border_icon",
    onStateKey: "display.trayStateVisible",
    offStateKey: "display.trayStateHidden",
  },
  {
    layerId: "alert",
    icon: alertIcon,
    labelKey: "display.layerAlert",
    visibleMode: "default",
    onStateKey: "display.trayStateVisible",
    offStateKey: "display.trayStateHidden",
  },
];

/**
 * Layers whose "plan" flag the planned-object button switches together.
 * This is the same flag as the per-layer "show planned" toggles in the display options panel.
 */
const PLAN_LAYER_IDS = ["road", "building"];

/**
 * 欠けている基盤施設の表示優先順位と、クリック時に建物建設パネルで最初に開くカテゴリ。
 * 市役所は未配置時に建設パネル側が市庁舎専用配置モードへ入るためカテゴリ指定は不要。
 */
const MISSING_FACILITY_PRIORITY: readonly { id: string | number; initialCategory?: number }[] = [
  { id: "cityHall" },
  { id: TRADE_GAUGE, initialCategory: BD_CATEGORY_PORT },
  { id: PRODUCT_ELECTRICITY, initialCategory: BD_CATEGORY_POWER },
  { id: PRODUCT_WATER_SUPPLY, initialCategory: BD_CATEGORY_WATER },
];

type TrayButtonProps = {
  id: string;
  guideValue: string;
  icon: string;
  on: boolean;
  tooltip: string;
  onClick: () => void;
};

function TrayButton({ id, guideValue, icon, on, tooltip, onClick }: TrayButtonProps) {
  return (
    <button
      id={id}
      data-guide="hud.displayTray"
      data-guide-value={guideValue}
      className={`hud-icon-btn display-tray-icon${on ? "" : " display-tray-icon--off"}`}
      type="button"
      title={tooltip}
      aria-label={tooltip}
      aria-pressed={on}
      onClick={onClick}
    >
      <img src={icon} alt="" className="hud-icon-img hud-icon-img--mono" draggable={false} />
    </button>
  );
}

/**
 * Missing-facility card, mounted only while shown so that state from the previous city or mode never appears.
 * City Hall counts as missing only when the city was retrieved.
 */
function MissingFacilityCard({
  apiBaseUrl,
  epochExecuting,
  cityHallPlaced,
  children,
}: {
  apiBaseUrl: string;
  epochExecuting: boolean;
  cityHallPlaced: boolean | null;
  /** Shown in place of the card while nothing is missing. */
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const gauges = usePublicServiceGauges(apiBaseUrl, epochExecuting);
  const missing = new Set<string | number>([
    ...(cityHallPlaced === false ? ["cityHall"] : []),
    ...gauges.filter(isFacilityMissing).map((gauge) => gauge.id),
  ]);
  const facility = MISSING_FACILITY_PRIORITY.find(({ id }) => missing.has(id));
  // 不足の有無が分かる前に目標を出すと、すぐ警告に入れ替わってちらつく。
  if (facility === undefined) return gauges.every((gauge) => gauge.load !== null) ? children : null;
  return (
    <button
      type="button"
      className="display-tray-missing"
      onClick={() =>
        void openRegisteredWindow(
          "building_construction",
          facility.initialCategory !== undefined ? { initialCategory: facility.initialCategory } : undefined,
        )
      }
    >
      <span className="display-tray-missing-title">{t(`display.missingFacility.${facility.id}.title`)}</span>
      <span className="display-tray-missing-description">{t(`display.missingFacility.${facility.id}.description`)}</span>
    </button>
  );
}

export function DisplayTray() {
  const { t } = useTranslation();
  const { visible, sessionId, apiBaseUrl, playMode, cityHallPlaced, epochExecuting } = useHudSession();
  useHudGuideTarget(visible);
  const { selections, selectMode, toggleFlag } = useDisplayOptions();
  const stackRef = useRef<HTMLDivElement | null>(null);

  /**
   * Remember each layer's color mode immediately before hiding it and restore it when shown.
   * Otherwise, hiding a layer from the tray would reset a selected mode such as land price coloring to normal.
   */
  const lastVisibleModeRef = useRef<Record<string, string>>({});

  /**
   * Query Unity's current display state again when the HUD appears at session start.
   * This tray stays mounted from app startup, so `useDisplayOptions` may send its mount-time query before Unity is
   * ready.
   * Also discard remembered color modes from the previous city; Unity resets defaults at load start.
   */
  useEffect(() => {
    if (!visible) return;
    lastVisibleModeRef.current = {};
    sendViewQueryState().catch((err) => {
      console.warn("[DisplayTray] sendViewQueryState failed:", err);
    });
  }, [visible]);

  /** Report the measured size of the cards and tray, without resending identical sizes. */
  useEffect(() => {
    const element = stackRef.current;
    if (!element) return;
    let lastSent = { width: 0, height: 0 };
    const observer = new ResizeObserver(() => {
      const rect = element.getBoundingClientRect();
      const width = Math.ceil(rect.width);
      const height = Math.ceil(rect.height);
      if (width <= 0 || height <= 0) return;
      if (width === lastSent.width && height === lastSent.height) return;
      lastSent = { width, height };
      void invoke("resize_display_tray", { width, height }).catch(console.error);
    });
    observer.observe(element);
    return () => observer.disconnect();
  }, [visible]);

  function isOn(item: DisplayTrayItem): boolean {
    const selection = selections[item.layerId];
    if (!selection) return false;
    if (item.layerId === "terrain") return selection.subMode === "contour_on";
    return selection.mode !== "hidden";
  }

  function handleToggle(item: DisplayTrayItem) {
    const selection = selections[item.layerId];
    if (!selection) return;

    if (item.layerId === "terrain") {
      selectMode(item.layerId, selection.mode, isOn(item) ? "contour_off" : "contour_on");
      return;
    }

    // Preserve submodes (e.g. target type for buildability coloring) across hiding and showing.
    const subMode = selection.subMode ?? undefined;
    if (isOn(item)) {
      // 道路・建物タブを離れた後に一時的な色分けを復活させない。
      if (item.layerId !== "road" && item.layerId !== "building") lastVisibleModeRef.current[item.layerId] = selection.mode;
      selectMode(item.layerId, "hidden", subMode);
    } else {
      selectMode(item.layerId, lastVisibleModeRef.current[item.layerId] ?? item.visibleMode, subMode);
    }
  }

  const planOn = PLAN_LAYER_IDS.every((layerId) => selections[layerId]?.flags.includes("plan"));

  /** Flip only the layers that differ from the target, so a mixed state (only one layer shown) turns both on. */
  function handlePlanToggle() {
    for (const layerId of PLAN_LAYER_IDS) {
      if ((selections[layerId]?.flags.includes("plan") ?? false) === planOn) toggleFlag(layerId, "plan");
    }
  }

  if (!visible) return null;

  const goalCard = <GoalCard key={sessionId} apiBaseUrl={apiBaseUrl} epochExecuting={epochExecuting} />;

  return (
    <div ref={stackRef} className="display-tray-stack">
      {playMode === PLAY_MODE_NORMAL && (
        <MissingFacilityCard apiBaseUrl={apiBaseUrl} epochExecuting={epochExecuting} cityHallPlaced={cityHallPlaced}>
          {goalCard}
        </MissingFacilityCard>
      )}
      {playMode === PLAY_MODE_SCENARIO && goalCard}
      <div className="hud-panel display-tray">
        {TRAY_ITEMS.map((item) => {
          const on = isOn(item);
          return (
            <TrayButton
              key={item.layerId}
              id={`display_tray_${item.layerId}`}
              guideValue={item.layerId}
              icon={item.icon}
              on={on}
              tooltip={t("display.trayTooltip", {
                name: t(item.labelKey),
                state: t(on ? item.onStateKey : item.offStateKey),
              })}
              onClick={() => handleToggle(item)}
            />
          );
        })}
        <div className="display-tray-divider" />
        <TrayButton
          id="display_tray_plan"
          guideValue="plan"
          icon={planIcon}
          on={planOn}
          tooltip={t("display.trayTooltip", {
            name: t("display.trayPlan"),
            state: t(planOn ? "display.trayStateVisible" : "display.trayStateHidden"),
          })}
          onClick={handlePlanToggle}
        />
      </div>
    </div>
  );
}
