import { describeError } from "./utils/errors";
import { configureBackendRequests, setBackendConnected } from "./utils/api";
import { useCallback, useEffect, useLayoutEffect, useMemo, useState, lazy, Suspense, type MouseEvent as ReactMouseEvent } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { emit, listen } from "@tauri-apps/api/event";
import "./App.css";
import closeIcon from "./assets/images/ui/close.png";
import helpIcon from "./assets/images/ui/help.png";
import type { QueryState, WindowContext, WindowDefinition } from "./types";
import { buildApiUrl } from "./utils/api";
import { IPC_EVENT_WORLD_CONFIRM_KEY } from "./utils/ipc";
import { WINDOW_HELP_TYPES, openWindowHelp, presentWindowHelpOnce } from "./components/help/WindowHelp";

/** 文字を打つ欄。ここでの Enter は欄の値を決める操作なので、確定ボタンには回さない。 */
const TEXT_ENTRY_SELECTOR = "textarea, input:not([type=checkbox], [type=radio], [type=range], [type=color])";

/**
 * Lazy imports for popup panels. These panels have heavy dependencies (recharts, three.js, etc.) and only one
 * renders at a time, so split them out of the initial bundle into separate chunks. This greatly reduces
 * JavaScript loaded for new windows, speeding initial WebView2 startup by tens to hundreds of milliseconds.
 * Chunks load immediately from disk cache, making perceived panel display latency negligible.
 */
const AgentDetailPanel = lazy(() => import("./components/agent/AgentDetailPanel").then(m => ({ default: m.AgentDetailPanel })));
const CitizenDetailPanel = lazy(() => import("./components/citizen/CitizenDetailPanel").then(m => ({ default: m.CitizenDetailPanel })));
const CitizenListWindow = lazy(() => import("./components/citizen/CitizenListWindow").then(m => ({ default: m.CitizenListWindow })));
const HouseholdDemandWindow = lazy(() => import("./components/agent/HouseholdDemandPanel").then(m => ({ default: m.HouseholdDemandWindow })));
const CitizenRelationsWindow = lazy(() => import("./components/citizen/CitizenRelationsWindow").then(m => ({ default: m.CitizenRelationsWindow })));
const ParcelDetailPanel = lazy(() => import("./components/parcel/ParcelDetailPanel").then(m => ({ default: m.ParcelDetailPanel })));
const ZoneDetailPanel = lazy(() => import("./components/zone/ZoneDetailPanel").then(m => ({ default: m.ZoneDetailPanel })));
const ZoneEditWindow = lazy(() => import("./components/zone/ZoneEditWindow").then(m => ({ default: m.ZoneEditWindow })));
const IntersectionDetailPanel = lazy(() => import("./components/intersection/IntersectionDetailPanel").then(m => ({ default: m.IntersectionDetailPanel })));
const ConfirmDialogWindow = lazy(() => import("./components/common/ConfirmDialogWindow").then(m => ({ default: m.ConfirmDialogWindow })));
const BuildingDirectAcquisitionConfirmWindow = lazy(() => import("./components/building/BuildingDirectAcquisitionConfirmWindow").then(m => ({ default: m.BuildingDirectAcquisitionConfirmWindow })));
const PathConstructionPanel = lazy(() => import("./components/path/PathConstructionPanel").then(m => ({ default: m.PathConstructionPanel })));
const PathShapeEditorPanel = lazy(() => import("./components/path/PathShapeEditorPanel").then(m => ({ default: m.PathShapeEditorPanel })));
const BuildingFootprintEditorPanel = lazy(() => import("./components/building/BuildingFootprintEditorPanel").then(m => ({ default: m.BuildingFootprintEditorPanel })));
const PathDetailPanel = lazy(() => import("./components/path/PathDetailPanel").then(m => ({ default: m.PathDetailPanel })));
const PathRebuildPanel = lazy(() => import("./components/path/PathRebuildPanel").then(m => ({ default: m.PathRebuildPanel })));
const BuildingConstructionPanel = lazy(() => import("./components/building/BuildingConstructionPanel").then(m => ({ default: m.BuildingConstructionPanel })));
const BuildingAppearancePanel = lazy(() => import("./components/building/BuildingAppearancePanel").then(m => ({ default: m.BuildingAppearancePanel })));
const ParcelCreationPanel = lazy(() => import("./components/parcel/ParcelCreationPanel").then(m => ({ default: m.ParcelCreationPanel })));
const CityBudgetWindow = lazy(() => import("./components/budget/CityBudgetWindow").then(m => ({ default: m.CityBudgetWindow })));
const PublicFacilitiesWindow = lazy(() => import("./components/budget/PublicFacilitiesWindow").then(m => ({ default: m.PublicFacilitiesWindow })));
const TransitManagementWindow = lazy(() => import("./components/transit/TransitManagementWindow").then(m => ({ default: m.TransitManagementWindow })));
const TransitCreationPanel = lazy(() => import("./components/transit/TransitCreationPanel").then(m => ({ default: m.TransitCreationPanel })));
const TransitDetailPanel = lazy(() => import("./components/transit/TransitDetailPanel").then(m => ({ default: m.TransitDetailPanel })));
const RoadDetailPanel = lazy(() => import("./components/road/RoadDetailPanel").then(m => ({ default: m.RoadDetailPanel })));
const SettingsWindow = lazy(() => import("./components/taskbar/SettingsWindow").then(m => ({ default: m.SettingsWindow })));
const CreditsWindow = lazy(() => import("./components/taskbar/CreditsWindow").then(m => ({ default: m.CreditsWindow })));
const AssetManagerWindow = lazy(() => import("./components/topmenu/AssetManagerWindow").then(m => ({ default: m.AssetManagerWindow })));
const SaveLoadWindow = lazy(() => import("./components/taskbar/SaveLoadWindow").then(m => ({ default: m.SaveLoadWindow })));
const ScenarioManagerWindow = lazy(() => import("./components/scenario/ScenarioManagerWindow").then(m => ({ default: m.ScenarioManagerWindow })));
const ScenarioMetadataWindow = lazy(() => import("./components/scenario/ScenarioMetadataWindow").then(m => ({ default: m.ScenarioMetadataWindow })));
const ScenarioSignWindow = lazy(() => import("./components/scenario/ScenarioSignWindow").then(m => ({ default: m.ScenarioSignWindow })));
const SaveListWindow = lazy(() => import("./components/taskbar/SaveListWindow").then(m => ({ default: m.SaveListWindow })));
const NewGameWindow = lazy(() => import("./components/taskbar/NewGameWindow").then(m => ({ default: m.NewGameWindow })));
const CityGovernmentWindow = lazy(() => import("./components/government/CityGovernmentWindow").then(m => ({ default: m.CityGovernmentWindow })));
const CityInsigniaEditor = lazy(() => import("./components/government/CityInsigniaEditor").then(m => ({ default: m.CityInsigniaEditor })));
const ClimateSettingsWindow = lazy(() => import("./components/climate/ClimateSettingsWindow").then(m => ({ default: m.ClimateSettingsWindow })));
const ClimateEffectsWindow = lazy(() => import("./components/climate/ClimateEffectsWindow").then(m => ({ default: m.ClimateEffectsWindow })));
const PolicyPlanningWindow = lazy(() => import("./components/policy/PolicyPlanningWindow").then(m => ({ default: m.PolicyPlanningWindow })));
const SystemStatsWindow = lazy(() => import("./components/statistics/SystemStatsWindow").then(m => ({ default: m.SystemStatsWindow })));
const ResourceDetailPanel = lazy(() => import("./components/resource/ResourceDetailPanel").then(m => ({ default: m.ResourceDetailPanel })));
const ResourceConstructionPanel = lazy(() => import("./components/resource/ResourceConstructionPanel").then(m => ({ default: m.ResourceConstructionPanel })));
const PropPlacementPanel = lazy(() => import("./components/prop/PropPlacementPanel").then(m => ({ default: m.PropPlacementPanel })));
const GradingPanel = lazy(() => import("./components/grading/GradingPanel").then(m => ({ default: m.GradingPanel })));
const AchievementsWindow = lazy(() => import("./components/achievement/AchievementsWindow").then(m => ({ default: m.AchievementsWindow })));
const GoalEditPanel = lazy(() => import("./components/achievement/GoalEditPanel").then(m => ({ default: m.GoalEditPanel })));
const CityRegulationWindow = lazy(() => import("./components/regulation/CityRegulationWindow").then(m => ({ default: m.CityRegulationWindow })));
const CityStatisticsWindow = lazy(() => import("./components/statistics/CityStatisticsWindow").then(m => ({ default: m.CityStatisticsWindow })));
const DisplayOptionsPanel = lazy(() => import("./components/display/DisplayOptionsPanel").then(m => ({ default: m.DisplayOptionsPanel })));
const EpochConfirmWindow = lazy(() => import("./components/taskbar/EpochConfirmWindow").then(m => ({ default: m.EpochConfirmWindow })));
const ConstructionProjectsWindow = lazy(() => import("./components/construction/ConstructionProjectsWindow").then(m => ({ default: m.ConstructionProjectsWindow })));
const EpochResultWindow = lazy(() => import("./components/taskbar/EpochResultWindow").then(m => ({ default: m.EpochResultWindow })));
const GoalCompleteWindow = lazy(() => import("./components/taskbar/GoalCompleteWindow").then(m => ({ default: m.GoalCompleteWindow })));
const AchievementUnlockedWindow = lazy(() => import("./components/taskbar/AchievementUnlockedWindow").then(m => ({ default: m.AchievementUnlockedWindow })));
const InfoDialogWindow = lazy(() => import("./components/common/InfoDialogWindow").then(m => ({ default: m.InfoDialogWindow })));
const TerrainEditorCanvas = lazy(() => import("./components/terrain/TerrainEditorCanvas").then(m => ({ default: m.TerrainEditorCanvas })));
const Terrain3DPreviewCanvas = lazy(() => import("./components/terrain/Terrain3DPreviewCanvas").then(m => ({ default: m.Terrain3DPreviewCanvas })));
const CityMapWindow = lazy(() => import("./components/map/CityMapWindow").then(m => ({ default: m.CityMapWindow })));
const PropertyEditPanel = lazy(() => import("./components/debug/PropertyEditPanel").then(m => ({ default: m.PropertyEditPanel })));
const CityDevelopmentWindow = lazy(() => import("./components/development/CityDevelopmentWindow").then(m => ({ default: m.CityDevelopmentWindow })));
const DioramaBrushWindow = lazy(() => import("./components/diorama/DioramaBrushWindow").then(m => ({ default: m.DioramaBrushWindow })));
const DioramaFinanceWindow = lazy(() => import("./components/diorama/DioramaFinanceWindow").then(m => ({ default: m.DioramaFinanceWindow })));
const DioramaScoreWindow = lazy(() => import("./components/diorama/DioramaScoreWindow").then(m => ({ default: m.DioramaScoreWindow })));
const CityExpansionProposalWindow = lazy(() => import("./components/development/CityExpansionProposalWindow").then(m => ({ default: m.CityExpansionProposalWindow })));
const CityFacilityProposalWindow = lazy(() => import("./components/development/CityFacilityProposalWindow").then(m => ({ default: m.CityFacilityProposalWindow })));
const ScenarioToolsWindow = lazy(() => import("./components/scenario/ScenarioToolsWindow").then(m => ({ default: m.ScenarioToolsWindow })));
const AgentCreationPanel = lazy(() => import("./components/scenario/AgentCreationPanel").then(m => ({ default: m.AgentCreationPanel })));
const SuburbDetailPanel = lazy(() => import("./components/suburb/SuburbDetailPanel").then(m => ({ default: m.SuburbDetailPanel })));
const SuburbCreationPanel = lazy(() => import("./components/suburb/SuburbCreationPanel").then(m => ({ default: m.SuburbCreationPanel })));
const MayorOfficeLetterWindow = lazy(() => import("./components/interior/MayorOfficeLetterWindow").then(m => ({ default: m.MayorOfficeLetterWindow })));
const MayorOfficeNameWindow = lazy(() => import("./components/interior/MayorOfficeNameWindow").then(m => ({ default: m.MayorOfficeNameWindow })));
const MayorOfficeMapWindow = lazy(() => import("./components/interior/MayorOfficeMapWindow").then(m => ({ default: m.MayorOfficeMapWindow })));
const VehiclePanel = lazy(() => import("./components/vehicle/VehiclePanel").then(m => ({ default: m.VehiclePanel })));
const StationSigns = lazy(() => import("./components/station/StationSigns").then(m => ({ default: m.StationSigns })));
const AerialCaptureWindow = lazy(() => import("./components/interior/AerialCaptureWindow").then(m => ({ default: m.AerialCaptureWindow })));
// EpochReport is used only as a type; use a type-only import to exclude its implementation from the bundle.
import type { EpochReport } from "./components/taskbar/EpochResultWindow";
import type { PolicySelection } from "./components/policy/PolicyPlanningWindow";
import type { ExpansionProposal } from "./components/development/CityExpansionProposalWindow";
import type { FacilityProposal } from "./components/development/CityFacilityProposalWindow";
import type { PendingDirectAcquisition } from "./components/building/BuildingDirectAcquisitionConfirmWindow";
import type { InfoDialogContent, ScenarioIntro } from "./components/common/InfoDialogWindow";
import type { VoiceRemark } from "./components/citizen/citizenVoiceRemark";
import { emitConfirmDialogResult, type ConfirmDialogRequest } from "./utils/confirmDialog";
import type { UnlockedAchievement } from "./utils/achievements";
import type { CelebratedGoal } from "./components/taskbar/GoalCompleteWindow";
import type { EpochResultParams } from "./utils/epochExecution";

import { IconPanel } from "./components/hud/IconPanel";
import { Cockpit } from "./components/hud/Cockpit";
import { SystemTray } from "./components/hud/SystemTray";
import { CitizenVoice } from "./components/hud/CitizenVoice";
import { EpochResultCard } from "./components/hud/EpochResultCard";
import { DisplayTray } from "./components/hud/DisplayTray";
import { OpeningCaption } from "./components/topmenu/OpeningCaption";
import { TopMenu } from "./components/topmenu/TopMenu";
import { extraWindow } from "./extraWindows";
import { ParameterSetupWindow } from "./components/parameter-setup/ParameterSetupWindow";
import { NotificationWindow } from "./components/notification/NotificationWindow";
import { TipsWindow } from "./components/tips/TipsWindow";
import { Hintbar } from "./components/hintbar/Hintbar";
import { HudGuide } from "./components/hud/HudGuide";
import { Tutorial } from "./components/tutorial/Tutorial";
import { TutorialLayer } from "./tutorial/TutorialLayer";
import { MasterDataProvider } from "./contexts/MasterDataContext";

/**
 * Window types with dedicated panels. Render these with dedicated components instead of the generic JSON
 * display.
 */
const SPECIALIZED_PANEL_TYPES = new Set(["agent_detail", "household_demand", "suburb_detail", "suburb_edit", "parcel_detail", "zone_detail", "intersection_detail", "building_direct_acquisition", "confirm_dialog", "path_build", "path_shape_editor", "building_footprint_editor", "path_detail", "path_rebuild", "city_budget", "public_facilities", "transit_management", "transit_creation", "transit_detail", "road_detail", "settings", "credits", "asset_manager", "citizen_detail", "vehicle_detail", "station_signs", "citizen_list", "citizen_relations", "top_page", "building_construction", "building_appearance", "parcel_creation", "save_load", "save_list", "scenario_manager", "scenario_tools", "scenario_sign", "scenario_metadata", "new_game", "city_government", "city_insignia", "climate_settings", "climate_effects", "system_stats", "resource_detail", "resource_edit", "prop_placement", "grading", "achievements", "city_regulation", "city_statistics", "display_options", "epoch_confirm", "city_notifications", "construction_projects", "epoch_result", "goal_complete", "achievement_unlocked", "info_dialog", "scenario_start", "mayor_office_letter", "mayor_office_name", "mayor_office_map", "aerial_capture", "terrain_editor", "terrain_3d_preview", "property_edit", "goal_edit", "city_map", "zone_edit", "city_development", "diorama_brush", "diorama_finance", "diorama_score", "city_expansion_proposal", "city_facility_proposal", "agent_creation"]);


/** Suspense の内側で遅延ロードしたパネルの DOM が確定した時だけ通知する。非表示中は描画フレームを待てない。 */
function PopupReady({ openSeq, windowType }: { openSeq: number; windowType: string }) {
  useLayoutEffect(() => {
    // 初回のヘルプは、この窓が表示されて前面に出てから開き、その上に重ねる。
    void invoke("popup_rendered", { openSeq })
      .then(() => presentWindowHelpOnce(windowType))
      .catch(console.error);
  }, [openSeq, windowType]);
  return null;
}

function App() {
  const { t } = useTranslation();
  const appWindow = useMemo(() => getCurrentWindow(), []);
  const [context, setContext] = useState<WindowContext | null>(null);
  const [displayedEntityId, setDisplayedEntityId] = useState<string>();
  const [apiBaseUrl, setApiBaseUrl] = useState<string>("");
  const [backendConnected, setConnection] = useState(true);
  const [queryState, setQueryState] = useState<QueryState>({ status: "idle" });
  const [actionState, setActionState] = useState<string>("");
  const [windowKind, setWindowKind] = useState<"host" | "icon-panel" | "cockpit" | "system-tray" | "display-tray" | "citizen-voice" | "epoch-result-card" | "extra" | "topmenu" | "opening-caption" | "popup" | "notification" | "hintbar" | "parameter-setup" | "tutorial" | "tips" | "hud-guide">("host");

  useEffect(() => {
    let disposed = false;
    let receivedConnectionEvent = false;
    const applyConnection = (connected: boolean) => {
      if (disposed) return;
      setBackendConnected(connected);
      setConnection(connected);
    };
    const connectionListener = listen<{ connected: boolean }>("backend-connection", (event) => {
      receivedConnectionEvent = true;
      applyConnection(event.payload.connected);
    });
    const initialize = async () => {
      await connectionListener;
      const label = appWindow.label;
      if (label === "icon-panel") {
        setWindowKind("icon-panel");
      } else if (label === "cockpit") {
        setWindowKind("cockpit");
      } else if (label === "system-tray") {
        setWindowKind("system-tray");
      } else if (label === "display-tray") {
        setWindowKind("display-tray");
      } else if (label === "citizen-voice") {
        setWindowKind("citizen-voice");
      } else if (label === "epoch-result-card") {
        setWindowKind("epoch-result-card");
      } else if (label === "opening-caption") {
        setWindowKind("opening-caption");
      } else if (label === "topmenu") {
        setWindowKind("topmenu");

      } else if (label === "notification") {
        setWindowKind("notification");
      } else if (label === "hintbar") {
        setWindowKind("hintbar");
      } else if (label === "tutorial") {
        setWindowKind("tutorial");
      } else if (label === "hud-guide") {
        setWindowKind("hud-guide");
      } else if (label === "parameter-setup") {
        setWindowKind("parameter-setup");
      } else if (label === "tips") {
        console.log("[App] tips window detected, setting windowKind");
        setWindowKind("tips");
      } else if (extraWindow(label)) {
        setWindowKind("extra");
      } else if (label !== "main") {
        setWindowKind("popup");
      }
      const status = await invoke<{ api_base_url: string; open_window_count: number; backend_connected: boolean }>("get_connection_status");
      if (!disposed) {
        setApiBaseUrl(status.api_base_url);
        if (!receivedConnectionEvent) applyConnection(status.backend_connected);
      }

      if (disposed || !label.startsWith("popup-")) return;

      // 先に購読し、初期値の取得中に割り当てられた画面を古い応答で上書きしない。
      let latest = -1;
      type Update = WindowContext | { cancelled: true; open_seq: number };
      const stop = await appWindow.listen<Update>("window-context-updated", ({ payload }) => {
        if (disposed || payload.open_seq < latest) return;
        latest = payload.open_seq;
        setDisplayedEntityId(undefined);
        setContext("cancelled" in payload ? null : payload);
      });
      if (disposed) {
        stop();
        return;
      }
      unlistenWindow = stop;
      const initial = await invoke<WindowContext | null>("get_window_context");
      if (!disposed && initial && initial.open_seq > latest) {
        latest = initial.open_seq;
        setContext(initial);
      }
    };

    let unlistenWindow: (() => void) | undefined;
    void initialize().catch(console.error);

    return () => {
      disposed = true;
      unlistenWindow?.();
      void connectionListener.then((unlisten) => unlisten());
    };
  }, [appWindow]);

  useEffect(() => {
    if (!context) {
      return;
    }

    if (context.definition.empty_shell) {
      setQueryState({ status: "idle" });
      return;
    }

    const fetchConfig = context.definition.fetch;
    if (!fetchConfig) {
      setQueryState({ status: "idle" });
      return;
    }

    // Skip generic fetching when the dedicated panel handles its own data retrieval.
    if (SPECIALIZED_PANEL_TYPES.has(context.window_type)) {
      setQueryState({ status: "idle" });
      return;
    }

    const url = buildApiUrl(context.api_base_url, fetchConfig.path_template, context.entity?.id);
    const controller = new AbortController();
    setQueryState({ status: "loading" });

    fetch(url, { method: fetchConfig.method, signal: controller.signal })
      .then(async (response) => {
        if (!response.ok) {
          throw new Error(`HTTP ${response.status}`);
        }
        const data = await response.json();
        setQueryState({ status: "success", url, data });
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) {
          return;
        }
        const message = describeError(error);
        setQueryState({ status: "error", url, message });
      });

    return () => {
      controller.abort();
    };
  }, [context]);

  const closeWindow = useCallback(async () => {
    try {
      if (context) {
        await emit("bgm:release", { id: context.window_type });
        // Closing confirmation via the window close button returns cancellation (confirmation/cancel buttons already answered; the caller ignores duplicates).
        const confirmRequest = windowExtra(context)?.confirmRequest as ConfirmDialogRequest | undefined;
        if (context.window_type === "confirm_dialog" && confirmRequest) {
          await emitConfirmDialogResult(confirmRequest.requestId, false);
        }
      }
      await invoke("close_current_window");
    } catch {
      // Ignore already closed windows or close failures.
    }
  }, [context]);

  useEffect(() => {
    if (windowKind !== "popup" || !context) return;

    // ウィンドウ内の処理が使った Escape はそこで伝播を止めるので、window まで届いた Escape だけでウィンドウを閉じる。
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== "Escape" || event.isComposing) return;
      event.preventDefault();
      if (!event.repeat) void closeWindow();
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [windowKind, context, closeWindow]);

  // data-enter-confirm を付けた確定ボタンは、このウィンドウと Unity のどちらにフォーカスがあっても Enter で押せる。
  // click() を通すので、押せない条件やチュートリアルの操作制限はマウスで押したときと同じに効く。
  useEffect(() => {
    if (windowKind !== "popup") return;
    const confirmButton = () => document.querySelector<HTMLButtonElement>("[data-enter-confirm]");
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== "Enter" || event.isComposing || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
      if (event.target instanceof Element && event.target.closest(TEXT_ENTRY_SELECTOR)) return;
      const button = confirmButton();
      if (!button) return;
      // フォーカスが残ったほかのボタン(バリアントカードなど)を Enter で押し直さない。
      event.preventDefault();
      if (!event.repeat) button.click();
    };
    window.addEventListener("keydown", onKeyDown, true);
    // 閉じても破棄されずに隠れているウィンドウでは押さない。
    let disposed = false;
    let unlisten: (() => void) | undefined;
    void appWindow.listen(IPC_EVENT_WORLD_CONFIRM_KEY, async () => {
      if (confirmButton() && await appWindow.isVisible()) confirmButton()?.click();
    }).then(fn => { if (disposed) fn(); else unlisten = fn; });
    return () => {
      disposed = true;
      window.removeEventListener("keydown", onKeyDown, true);
      unlisten?.();
    };
  }, [windowKind, appWindow]);

  async function startWindowDrag(event: ReactMouseEvent<HTMLElement>) {
    if (event.button !== 0) {
      return;
    }

    try {
      await appWindow.startDragging();
    } catch (error) {
      console.error("failed to start window drag", error);
    }
  }

  async function sendAction(action: string) {
    if (!context) {
      return;
    }

    setActionState("sending");
    try {
      await invoke("send_window_action", {
        windowType: context.window_type,
        entity: context.entity ?? null,
        action,
        params: {
          source_window: context.label,
          timestamp: new Date().toISOString(),
        },
      });
      setActionState(`sent:${action}`);
    } catch (error) {
      setActionState(describeError(error));
    }
  }

  configureBackendRequests(apiBaseUrl);
  if (appWindow.label.startsWith("popup-") && !context) return null;
  const ExtraWindow = extraWindow(appWindow.label);
  const connectionBlocked = !backendConnected && windowKind !== "topmenu" && windowKind !== "opening-caption" && windowKind !== "system-tray"
    && !["settings", "credits"].includes(context?.window_type ?? "");
  // Show the displayed entity ID in the bottom-end footer for single-entity detail panels
  // (single_per_entity windows with a fetch definition). Prefer displayedEntityId because
  // AgentDetailPanel can navigate between agents inside the same window.
  const detailEntityId =
    windowKind === "popup" &&
    context &&
    context.definition.policy === "single_per_entity" &&
    Boolean(context.definition.fetch) &&
    !context.definition.chromeless &&
    !context.definition.empty_shell &&
    !context.definition.html_path
      ? (displayedEntityId ?? context.entity?.id) || undefined
      : undefined;

  return (
    <MasterDataProvider apiBaseUrl={apiBaseUrl} connected={backendConnected}>
      <div className="connection-content" {...(connectionBlocked ? { inert: "" } : {})}>
      <TutorialLayer windowType={context?.window_type ?? windowKind} entity={displayedEntityId ?? context?.entity?.id} />
      {windowKind === "opening-caption" ? (
        <OpeningCaption />
      ) : windowKind === "topmenu" ? (
        <TopMenu apiBaseUrl={apiBaseUrl} />
      ) : windowKind === "icon-panel" ? (
        <IconPanel />
      ) : windowKind === "cockpit" ? (
        <Cockpit />
      ) : windowKind === "system-tray" ? (
        <SystemTray backendConnected={backendConnected} />
      ) : windowKind === "display-tray" ? (
        <DisplayTray />
      ) : windowKind === "citizen-voice" ? (
        <CitizenVoice />
      ) : windowKind === "epoch-result-card" ? (
        <EpochResultCard />
      ) : windowKind === "extra" && ExtraWindow ? (
        <ExtraWindow apiBaseUrl={apiBaseUrl} />
      ) : windowKind === "hintbar" ? (
        <Hintbar />
      ) : windowKind === "tutorial" ? (
        <Tutorial />
      ) : windowKind === "hud-guide" ? (
        <HudGuide />

      ) : windowKind === "parameter-setup" ? (
        <ParameterSetupWindow apiBaseUrl={apiBaseUrl} />
      ) : windowKind === "tips" ? (
        <TipsWindow />
      ) : windowKind === "notification" ? (
        <NotificationWindow />
      ) : windowKind === "popup" && context && context.window_type === "mayor_office_letter" ? (
        <Suspense
          key={`${context.window_type}:${context.label}:${context.open_seq}`}
          fallback={null}
        >
          <MayorOfficeLetterWindow
            key={String(windowExtra(context)?.openedAt ?? "")}
            apiBaseUrl={context.api_base_url}
            mode={(windowExtra(context)?.mode as "load_reveal" | "visit" | undefined) ?? null}
            scenario={(windowExtra(context)?.scenario as ScenarioIntro | undefined) ?? null}
            tutorialId={(windowExtra(context)?.tutorialId as string | undefined) ?? null}
            onClose={closeWindow}
          />
        </Suspense>
      ) : windowKind === "popup" && context ? (
        <main
          className={[
            "popup-shell",
            context.definition.chromeless && "popup-shell--chromeless",
            detailEntityId && "popup-shell--with-footer",
          ]
            .filter(Boolean)
            .join(" ")}
        >
          {!context.definition.chromeless && <header className="titlebar">
            <div
              className="titlebar-drag-region"
              onMouseDown={(event) => {
                void startWindowDrag(event);
              }}
              role="presentation"
            >
              <div className="titlebar-text">
                <span className="titlebar-title">
                  {t((windowExtra(context)?.titleKey as string | undefined) ?? `windowType.${context.window_type}`, {
                    defaultValue: context.title,
                  })}
                </span>
              </div>
            </div>
            <div className="titlebar-actions">
              {WINDOW_HELP_TYPES.has(context.window_type) && (
                <button className="titlebar-help-button" onClick={() => void openWindowHelp(context.window_type)} type="button"
                  aria-label={t("common.help")} title={t("common.help")}>
                  <img src={helpIcon} alt="" />
                </button>
              )}
              <button className="titlebar-close-button" onClick={closeWindow} type="button" aria-label={t("common.close")}>
                <img src={closeIcon} alt="Close" />
              </button>
            </div>
          </header>}

          <section
            className={
              context.definition.html_path
                ? "content-iframe"
                : context.definition.empty_shell
                  ? "content content-empty-shell"
                  : "content"
            }
          >
            {/*
             * Include open_seq so panels always remount when a hidden window is reused, avoiding stale useState
             * (selection or mount-time fetch results). See src-tauri/AGENTS.md for window reuse details.
             */}
            <Suspense
              key={`${context.window_type}:${context.entity?.id ?? ""}:${context.label}:${context.open_seq}`}
              fallback={null}
            >
            {!context.definition.headless && <PopupReady openSeq={context.open_seq} windowType={context.window_type} />}
            {context.definition.html_path ? (
              <HtmlPanel context={context} />
            ) : context.window_type === "agent_detail" ? (
              <AgentDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
                onEntityChange={setDisplayedEntityId}
                silentOpen={windowExtra(context)?.silentOpen === true}
              />
            ) : context.window_type === "household_demand" ? (
              <HouseholdDemandWindow apiBaseUrl={context.api_base_url} agentId={context.entity?.id ?? ""} />
            ) : context.window_type === "citizen_detail" ? (
              <CitizenDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
                initialVoice={windowExtra(context)?.voice as VoiceRemark | undefined}
              />
            ) : context.window_type === "vehicle_detail" ? (
              <VehiclePanel apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "station_signs" ? (
              <StationSigns apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "parcel_detail" ? (
              <ParcelDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
              />
            ) : context.window_type === "zone_detail" ? (
              <ZoneDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
              />
            ) : context.window_type === "intersection_detail" ? (
              <IntersectionDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
              />
            ) : context.window_type === "confirm_dialog" ? (
              <ConfirmDialogWindow
                request={windowExtra(context)?.confirmRequest as ConfirmDialogRequest | undefined}
                onClose={closeWindow}
              />
            ) : context.window_type === "building_direct_acquisition" ? (
              <BuildingDirectAcquisitionConfirmWindow
                pendingAcquisition={
                  (context.params as Record<string, unknown> | null)?.extra
                    ? ((context.params as Record<string, unknown>).extra as Record<string, unknown>).pendingAcquisition as PendingDirectAcquisition | undefined
                    : undefined
                }
                onClose={closeWindow}
              />
            ) : context.window_type === "path_detail" ? (
              <PathDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
                silentOpen={windowExtra(context)?.silentOpen === true}
              />
            ) : context.window_type === "path_rebuild" ? (
              <PathRebuildPanel apiBaseUrl={context.api_base_url}
                initialEntityId={context.entity?.id ?? ""} onClose={closeWindow} />
            ) : context.window_type === "path_build" ? (
              <PathConstructionPanel
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
                editPathId={windowExtra(context)?.editPathId as number | undefined}
                initialCategory={windowExtra(context)?.initialCategory as number | undefined}
              />
            ) : context.window_type === "path_shape_editor" ? (
              // 2D shape editing for a path being placed. Opens alongside the path construction panel (path_build).
              <PathShapeEditorPanel apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "building_footprint_editor" ? (
              // Footprint drawing for the building construction panel (building_construction).
              <BuildingFootprintEditorPanel apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "resource_edit" ? (
              <ResourceConstructionPanel
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
              />
            ) : context.window_type === "prop_placement" ? (
              <PropPlacementPanel
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
              />
            ) : context.window_type === "grading" ? (
              <GradingPanel
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
              />
            ) : context.window_type === "building_construction" ? (
              <BuildingConstructionPanel
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
                editAgentId={windowExtra(context)?.editAgentId as number | undefined}
                relocateCityHall={windowExtra(context)?.relocateCityHall === true}
                initialCategory={windowExtra(context)?.initialCategory as number | undefined}
                initialVariant={windowExtra(context)?.initialVariant as number | undefined}
              />
            ) : context.window_type === "building_appearance" ? (
              <BuildingAppearancePanel
                apiBaseUrl={context.api_base_url}
                initialEntityId={context.entity?.id ?? ""}
                onClose={closeWindow}
              />
            ) : context.window_type === "parcel_creation" ? (
              <ParcelCreationPanel apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "city_budget" ? (
              <CityBudgetWindow
                apiBaseUrl={context.api_base_url}
                initialEditing={windowExtra(context)?.initialEditing === true}
              />
            ) : context.window_type === "public_facilities" ? (
              <PublicFacilitiesWindow apiBaseUrl={context.api_base_url}
                initialProductId={windowExtra(context)?.initialProductId as number | undefined} />
            ) : context.window_type === "transit_management" ? (
              <TransitManagementWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "transit_creation" ? (
              // With editLineId, edit an existing line's route. Recreate by key to avoid retaining state when reopening for another line.
              <TransitCreationPanel
                key={String(windowExtra(context)?.editLineId ?? "new")}
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
                editLineId={windowExtra(context)?.editLineId as number | undefined}
                initialTransitPathId={windowExtra(context)?.initialTransitPathId as number | undefined}
              />
            ) : context.window_type === "transit_detail" ? (
              <TransitDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
              />
            ) : context.window_type === "road_detail" ? (
              <RoadDetailPanel
                apiBaseUrl={context.api_base_url}
                initialEntityId={context.entity?.id ?? ""}
                offerTrace={windowExtra(context)?.offerTrace === true}
                seedPathId={windowExtra(context)?.seedPathId as number | undefined}
              />
            ) : context.window_type === "settings" ? (
              <SettingsWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "credits" ? (
              <CreditsWindow />
            ) : context.window_type === "asset_manager" ? (
              <AssetManagerWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "top_page" ? (
              <TopMenu apiBaseUrl={apiBaseUrl} />
            ) : context.window_type === "save_load" ? (
              <SaveLoadWindow apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "scenario_manager" ? (
              <ScenarioManagerWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "scenario_sign" ? (
              <ScenarioSignWindow key={`${windowExtra(context)?.scenarioId ?? ""}:${windowExtra(context)?.openedAt ?? ""}`}
                apiBaseUrl={context.api_base_url} scenarioId={String(windowExtra(context)?.scenarioId ?? "")} onClose={closeWindow} />
            ) : context.window_type === "scenario_metadata" ? (
              <ScenarioMetadataWindow key={windowExtra(context)?.create === true ? "create" : String(windowExtra(context)?.scenarioId ?? "")}
                apiBaseUrl={context.api_base_url} scenarioId={String(windowExtra(context)?.scenarioId ?? "")}
                create={windowExtra(context)?.create === true} onClose={closeWindow} />
            ) : context.window_type === "save_list" ? (
              <SaveListWindow apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "new_game" ? (
              <NewGameWindow apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "city_government" ? (
              <CityGovernmentWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "city_insignia" ? (
              <CityInsigniaEditor apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "climate_settings" ? (
              <ClimateSettingsWindow apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "climate_effects" ? (
              <ClimateEffectsWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "citizen_list" ? (
              <CitizenListWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "citizen_relations" ? (
              <CitizenRelationsWindow apiBaseUrl={context.api_base_url} citizenId={Number(windowExtra(context)?.citizenId)} />
            ) : context.window_type === "system_stats" ? (
              <SystemStatsWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "terrain_editor" ? (
              <TerrainEditorCanvas mapId={context.entity?.id ?? ""} />

            ) : context.window_type === "terrain_3d_preview" ? (
              <Terrain3DPreviewCanvas mapId={context.entity?.id ?? ""} />

            ) : context.window_type === "resource_detail" ? (
              <ResourceDetailPanel
                apiBaseUrl={context.api_base_url}
                pathTemplate={context.definition.fetch!.path_template}
                initialEntityId={context.entity?.id ?? ""}
              />
            ) : context.window_type === "achievements" ? (
              <AchievementsWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "city_regulation" ? (
              <CityRegulationWindow apiBaseUrl={context.api_base_url} onClose={closeWindow}
                initialTab={windowExtra(context)?.initialTab as string | undefined} />
            ) : context.window_type === "city_statistics" ? (
              <CityStatisticsWindow apiBaseUrl={context.api_base_url}
                initialTab={windowExtra(context)?.initialTab as string | undefined}
                initialSubTab={windowExtra(context)?.initialSubTab as string | undefined} />
            ) : context.window_type === "display_options" ? (
              <DisplayOptionsPanel apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "epoch_confirm" ? (
              <EpochConfirmWindow apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "city_notifications" ? (
              <PolicyPlanningWindow
                apiBaseUrl={context.api_base_url}
                initialSelection={windowExtra(context)?.initialSelection as PolicySelection | undefined}
              />
            ) : context.window_type === "construction_projects" ? (
              <ConstructionProjectsWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "epoch_result" ? (
              (() => {
                // The result card (hud/EpochResultCard) passes the results through params.extra.
                const extra = (windowExtra(context) ?? {}) as Partial<EpochResultParams>;
                return (
                  <EpochResultWindow
                    report={extra.report as EpochReport}
                    epochCount={extra.epochCount ?? 1}
                    currentDate={extra.currentDate ?? 0}
                    apiBaseUrl={context.api_base_url}
                    completedGoals={extra.completedGoals ?? []}
                    onClose={closeWindow}
                  />
                );
              })()
            ) : context.window_type === "goal_complete" ? (
              <GoalCompleteWindow
                goals={(windowExtra(context)?.goals as CelebratedGoal[] | undefined) ?? []}
                openedAt={Number(windowExtra(context)?.openedAt) || undefined}
                onClose={closeWindow}
              />
            ) : context.window_type === "achievement_unlocked" ? (
              <AchievementUnlockedWindow
                achievements={(windowExtra(context)?.achievements as UnlockedAchievement[] | undefined) ?? []}
                openedAt={Number(windowExtra(context)?.openedAt) || undefined}
                onClose={closeWindow}
              />
            ) : context.window_type === "info_dialog" || context.window_type === "scenario_start" ? (
              <InfoDialogWindow apiBaseUrl={context.api_base_url} content={windowExtra(context) as InfoDialogContent} onClose={closeWindow} />
            ) : context.window_type === "mayor_office_name" ? (
              <MayorOfficeNameWindow
                key={String(windowExtra(context)?.openedAt ?? "")}
                apiBaseUrl={context.api_base_url}
                initialName={(windowExtra(context)?.currentName as string | undefined) ?? ""}
                onClose={closeWindow}
              />
            ) : context.window_type === "mayor_office_map" ? (
              <MayorOfficeMapWindow apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.window_type === "aerial_capture" ? (
              <AerialCaptureWindow saveId={String(windowExtra(context)?.saveId ?? "")} onClose={closeWindow} />
            ) : context.window_type === "city_map" ? (
              <CityMapWindow apiBaseUrl={context.api_base_url}
                initialInfraProductId={windowExtra(context)?.initialInfraProductId as number | undefined} />
            ) : context.window_type === "zone_edit" ? (
              <ZoneEditWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "scenario_tools" ? (
              <ScenarioToolsWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "city_development" ? (
              <CityDevelopmentWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "diorama_brush" ? (
              <DioramaBrushWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "diorama_finance" ? (
              <DioramaFinanceWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "diorama_score" ? (
              <DioramaScoreWindow apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "city_expansion_proposal" ? (
              <CityExpansionProposalWindow
                apiBaseUrl={context.api_base_url}
                proposal={(windowExtra(context)?.proposal as ExpansionProposal | null | undefined) ?? null}
                onClose={closeWindow}
              />
            ) : context.window_type === "city_facility_proposal" ? (
              <CityFacilityProposalWindow
                apiBaseUrl={context.api_base_url}
                proposal={(windowExtra(context)?.proposal as FacilityProposal | null | undefined) ?? null}
                onClose={closeWindow}
              />
            ) : context.window_type === "agent_creation" ? (
              // Scenario mode only. Create an already moved-in non-building agent in a shared building selected in the 3D view.
              <AgentCreationPanel apiBaseUrl={context.api_base_url} />
            ) : context.window_type === "suburb_detail" ? (
              <SuburbDetailPanel
                apiBaseUrl={context.api_base_url}
                initialEntityId={context.entity?.id ?? ""}
                onClose={closeWindow}
              />
            ) : context.window_type === "suburb_edit" ? (
              <SuburbCreationPanel
                apiBaseUrl={context.api_base_url}
                onClose={closeWindow}
              />
            ) : context.window_type === "property_edit" ? (
              <PropertyEditPanel
                apiBaseUrl={context.api_base_url}
                initialEntityType={
                  (context.params as Record<string, unknown> | null)?.extra
                    ? ((context.params as Record<string, unknown>).extra as Record<string, unknown>).entityType as string | undefined
                    : undefined
                }
                initialEntityId={
                  (context.params as Record<string, unknown> | null)?.extra
                    ? ((context.params as Record<string, unknown>).extra as Record<string, unknown>).entityId as string | undefined
                    : undefined
                }
              />
            ) : context.window_type === "goal_edit" ? (
              <GoalEditPanel apiBaseUrl={context.api_base_url} onClose={closeWindow} />
            ) : context.definition.empty_shell ? null : (
              <>
                <WindowMeta context={context} />
                <DataPanel queryState={queryState} />
                <ActionPanel
                  definition={context.definition}
                  actionState={actionState}
                  onAction={sendAction}
                />
              </>
            )}
            </Suspense>
          </section>
          {detailEntityId && (
            <footer className="popup-entity-id">
              {t("common.entityId", { id: detailEntityId })}
            </footer>
          )}
        </main>
      ) : (
        <main className="host-shell">
          <section className="host-panel" role="status">
            <h1>CITY GENESIS</h1>
            <p>{t("common.loading")}</p>
          </section>
        </main>
      )}
      </div>
      {connectionBlocked && <div className="backend-connection-overlay" role="status">{t("common.backendConnectionWaiting")}</div>}
    </MasterDataProvider>
  );
}

/**
 * Return extra information passed via params.extra when opening a window (such as the edited entity ID). If
 * titleKey is present, show that i18n text in the title bar instead of the window type's default name (for
 * sharing one window between creation and editing).
 */
function windowExtra(context: WindowContext): Record<string, unknown> | undefined {
  const params = context.params as Record<string, unknown> | null;
  return (params?.extra as Record<string, unknown> | undefined) ?? undefined;
}

function WindowMeta({ context }: { context: WindowContext }) {
  return (
    <section className="panel">
      <div className="panel-header">
        <h2>Window Context</h2>
      </div>
      <div className="meta-grid">
        <MetaRow label="Label" value={context.label} />
        <MetaRow label="Instance Key" value={context.instance_key} />
        <MetaRow label="Type" value={context.window_type} />
        <MetaRow label="Entity Type" value={context.entity?.type ?? "-"} />
        <MetaRow label="Entity ID" value={context.entity?.id ?? "-"} />
        <MetaRow label="Policy" value={context.definition.policy} />
      </div>
    </section>
  );
}

function MetaRow({ label, value }: { label: string; value: string }) {
  return (
    <>
      <span className="meta-label">{label}</span>
      <span className="meta-value">{value}</span>
    </>
  );
}

function DataPanel({ queryState }: { queryState: QueryState }) {
  return (
    <section className="panel">
      <div className="panel-header">
        <h2>REST Data</h2>
      </div>
      {queryState.status === "idle" && <p className="muted">このウィンドウには REST 定義がありません。</p>}
      {queryState.status === "loading" && <p className="muted">データを取得しています...</p>}
      {queryState.status === "error" && (
        <div className="error-box">
          <strong>取得失敗</strong>
          <p>{queryState.url}</p>
          <p>{queryState.message}</p>
        </div>
      )}
      {queryState.status === "success" && (
        <>
          <p className="muted">{queryState.url}</p>
          <pre className="json-view">{JSON.stringify(queryState.data, null, 2)}</pre>
        </>
      )}
    </section>
  );
}

function ActionPanel({
  definition,
  actionState,
  onAction,
}: {
  definition: WindowDefinition;
  actionState: string;
  onAction: (action: string) => Promise<void>;
}) {
  return (
    <section className="panel">
      <div className="panel-header">
        <h2>Actions</h2>
      </div>
      <div className="action-row">
        {definition.actions.map((action) => (
          <button key={action.id} onClick={() => onAction(action.id)} type="button">
            {action.label}
          </button>
        ))}
      </div>
      {actionState && <p className="muted">{actionState}</p>}
    </section>
  );
}

function HtmlPanel({ context }: { context: WindowContext }) {
  const htmlPath = context.definition.html_path;
  if (!htmlPath) return null;

  const separator = htmlPath.includes("?") ? "&" : "?";
  const src = `${htmlPath}${separator}api_base=${encodeURIComponent(context.api_base_url)}`;

  return (
    <iframe
      className="html-panel-iframe"
      src={src}
      title={context.title}
      sandbox="allow-scripts allow-same-origin"
    />
  );
}

export default App;
