/**
 * Cockpit (persistent panel at the bottom center)
 *
 * Combines the most frequently used information and controls:
 * [common tools] [public service adequacy] [city name/date / realized climate / score/budget] [alerts] [epoch
 * countdown / start now].
 *
 * - Tracking list: open citizens added through Track in the citizen panel. This persistent window also shows
 *   notifications explaining why a citizen could not be identified after clicking a car or pedestrian in the
 *   paused 3D view (`citizen:pick_failed`).
 * - Common tools: a 2×2 grid with display options/city map above and tracking list/bulldozer below.
 *   Bulldozer enters Unity's removal state without opening a window, mutually exclusive with district editing in
 *   the icon panel (`hudMode`, shared across windows).
 *   While enabled, use construction-site yellow/black stripes (`cockpit--bulldozer`) across the panel to prevent
 *   accidental deletion after forgetting to exit.
 *   In scenario authoring mode (scenarioMode), clicking buildings/roads deletes them immediately without
 *   confirmation or undo. Normally, only vacant land, planned buildings/roads, and terrain props are eligible.
 * - Public service adequacy: vertical bars show electricity/water demand against the smaller of service and
 *   high-voltage goods capacity, and import/export handling against trade hub capacity. A bar shows a cross
 *   instead when its capacity is zero, i.e. the facility is not built yet. Click to open public facilities.
 * - Realized climate: temperature, precipitation, sunlight, and wind speed of the most recently started epoch in
 *   a 2×2 layout. Click to open climate settings in scenario authoring mode, or the climate window otherwise.
 * - Alerts: L1 notifications use two severity levels. One or more warnings (city functions are deteriorating and
 *   action can be taken now) trigger blinking and a red badge. Cautions (not immediately solvable, or affecting
 *   only growth/spare capacity) use a yellow badge without blinking. Persistent blinking for nonurgent issues
 *   would weaken the signal for real crises. Blinking is sufficient to attract attention, so no interrupting
 *   toast is shown.
 *   アイコンから開く窓(政策立案)が、通知ごとの原因と対策を示す。
 * - Unstarted work: while the city has planned works that have not started or works on hold awaiting the order to
 *   start, a yellow band extends the panel upward with both counts. Click to open construction projects, whose
 *   "All" card lists them. The counts come with the shared session state, so they follow orders within one poll.
 * - Epoch countdown: time until the next epoch starts by itself (`useEpochClock`). Click the countdown itself to
 *   stop/resume time (outlined in yellow while stopped), with a small start-now button beside it of the same height
 *   (opens the confirmation as before, where several epochs can be chosen).
 *   An epoch started by the countdown goes through the same checks as start now, and stops time when it cannot run.
 *   時間を固定している間(チュートリアルと、通常モードで誰も住んでいない間。`useEpochClock`)は --:-- を出し、
 *   止める・進めるは切り替えられない(開始だけで進む)。
 *   通常モードで誰も住んでいない間は、開始ボタンが押せるようになると、その上で揺れる吹き出しが開始を促す。
 *   残り時間のツールチップには今の周期の長さも出す(「自動」では人口で変わるため)。
 *   進行中に残り1分を切ると警告アイコンと同じ赤点滅を始め、残り10秒を切ると1秒ごとに短い電子音を鳴らす。
 * - Epoch execution: from start until the simulation returns, an overlay covering the whole panel shows the core's
 *   progress (`epoch:progress_visible` from Rust). Afterwards the panel stays dimmed through the sunset until the
 *   presentation finishes.
 *
 * This is the only HUD window guaranteed to exist once, so it owns BGM playback and opening windows for 3D
 * object selections, preventing duplicate playback/opening.
 * It also handles the 3D view's `drive:request` so the selection screen receives text in the current language.
 */
import { MAX_UNVERIFIED_POPULATION, PLAY_MODE_SCENARIO } from "../../constants";


import { useCallback, useEffect, useRef, useState, type MouseEvent } from "react";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";

import {
  sendChangeState,
  openDriveMode,
  sendRemoveObjectConfirmResult,
  IPC_EVENT_REMOVE_OBJECT_REQUEST_CONFIRM,
  IPC_EVENT_WORLD_SELECT_OBJECT,
  IPC_EVENT_CITIZEN_PICK_FAILED,
  IPC_EVENT_DRIVE_REQUEST,
} from "../../utils/ipc";
import { clearFollowedCitizen, listenFollowState } from "../../utils/citizenTracking";
import { showNotification } from "../../utils/notification";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useHintbarText } from "../../utils/hintbar";
import { formatEpochDate } from "../../utils/date";
import { resolveIntlLocale } from "../../utils/locale";
import { BgmManager } from "../../utils/bgm";
import { playSound } from "../../utils/playSound";
import uiConfirmTickSound from "../../assets/sounds/ui-confirm-tick.opus";
import { requestConfirm } from "../../utils/confirmDialog";
import {
  fetchL1Notifications,
  isCautionNotification,
  type L1Notification,
} from "../../utils/cityNotifications";
import { executeEpochs } from "../../utils/epochExecution";
import { BudgetMiniMeter } from "./BudgetMiniMeter";
import { EpochCountdown } from "./EpochCountdown";
import { EpochProgressOverlay } from "./EpochProgressOverlay";
import { PublicServiceGauges } from "./PublicServiceGauges";
import { ScoreMiniMeter } from "./ScoreMiniMeter";
import { TOOL_ICONS, iconUrl, openRegisteredWindow, type HudIconDef } from "./hudCommon";
import { setHudMode, useHudMode } from "./hudMode";
import { useEpochClock } from "./useEpochClock";
import { useHudSession } from "./useHudSession";
import { useWeather } from "./useWeather";
import { WeatherStatus } from "./WeatherStatus";
import { CLIMATE_ELEMENTS, ClimateIcon, formatClimateValue, type ClimateValues } from "../climate/climateDisplay";
import "./hud.css";
import "./Cockpit.css";

/** Polling interval for L1 (major) notifications in milliseconds. A longer interval suffices because notifications mainly change during epoch execution. */
const L1_NOTIFICATION_POLL_INTERVAL_MS = 30_000;

export function Cockpit() {
  const { t, i18n } = useTranslation();
  const { visible, apiBaseUrl, isLocked, populationLimitReached, cityName, population, currentDate, epochExecuting, playMode,
    epochTemperature, epochPrecipitation, epochSunlight, epochWindSpeed, scheduledWorks, pendingWorks } = useHudSession();
  const scenarioMode = playMode === PLAY_MODE_SCENARIO;
  const { weather, failed: weatherFailed, select: selectWeather } = useWeather(visible);
  const mode = useHudMode();
  const panelRef = useRef<HTMLDivElement | null>(null);
  // Used to show the prop type name in the bulldozer deletion confirmation.
  const masterData = useMasterData();

  // Currently active L1 notifications (major events requiring immediate action), used for badges and blinking.
  const [l1Notifications, setL1Notifications] = useState<L1Notification[]>([]);
  const [progressVisible, setProgressVisible] = useState(false);

  // Report the measured panel size (width follows language, date, and font size; height grows with the
  // unstarted-work band), keeping transparent margins from blocking the 3D view.
  useEffect(() => {
    const element = panelRef.current;
    if (!element) return;
    let lastSent = { width: 0, height: 0 };
    const observer = new ResizeObserver(() => {
      const rect = element.getBoundingClientRect();
      const width = Math.ceil(rect.width);
      const height = Math.ceil(rect.height);
      if (width <= 0 || height <= 0) return;
      if (width === lastSent.width && height === lastSent.height) return;
      lastSent = { width, height };
      void invoke("resize_cockpit", { width, height }).catch(console.error);
    });
    observer.observe(element);
    return () => observer.disconnect();
  }, [visible]);

  // Manage the BGM controller lifecycle.
  useEffect(() => {
    const bgm = new BgmManager();
    return () => {
      bgm.destroy();
    };
  }, []);

  // Receive object selection events from the graphics program and open the corresponding detail window.
  useEffect(() => {
    const appWindow = getCurrentWindow();
    let unlistenSelect: (() => void) | undefined;
    let disposed = false;

    appWindow
      .listen<{ window_type: string; entity: { type: string; id: string } }>(
        IPC_EVENT_WORLD_SELECT_OBJECT,
        (event) => {
          const payload = event.payload;
          if (payload.window_type === "zone_detail" && payload.entity?.type === "zone") {
            void invoke("open_registered_window", {
              windowType: "zone_detail",
              entityId: payload.entity.id,
            });
          }
        },
      )
      .then((fn) => (disposed ? fn() : (unlistenSelect = fn)))
      .catch(console.error);

    return () => {
      disposed = true;
      unlistenSelect?.();
    };
  }, []);

  /**
   * Confirmed bulldozer deletion. Unity asks this persistent window before removing area-placed props (such as
   * forests).
   * Removing an entire scatter area is irreversible, so show confirmation and always return an answer, including
   * cancellation.
   * Otherwise Unity remains pending and rejects the next click on area-placed props.
   */
  useEffect(() => {
    const appWindow = getCurrentWindow();
    let unlisten: (() => void) | undefined;
    let disposed = false;

    appWindow
      .listen<{ object_type: string; id: number; prop_type?: number }>(
        IPC_EVENT_REMOVE_OBJECT_REQUEST_CONFIRM,
        async (event) => {
          const payload = event.payload;
          if (!payload?.object_type || payload.id == null) return;
          const name =
            payload.prop_type != null
              ? masterData?.prop_types?.[payload.prop_type]?.display_name ?? String(payload.prop_type)
              : "";
          // Cancel and closing with × also return false, ensuring Unity's pending confirmation is cleared.
          const accepted = await requestConfirm({
            message: t("taskbar.bulldozerConfirmScatter", { name }),
            confirmLabel: t("common.delete"),
            tone: "danger",
          });
          void sendRemoveObjectConfirmResult(payload.object_type, payload.id, accepted).catch(console.error);
        },
      )
      .then((fn) => (disposed ? fn() : (unlisten = fn)))
      .catch(console.error);

    return () => {
      disposed = true;
      unlisten?.();
    };
  }, [masterData, t]);

  useEffect(() => {
    const appWindow = getCurrentWindow();
    let unlisten: (() => void) | undefined;
    appWindow
      .listen<{ visible: boolean }>("epoch:progress_visible", (event) => {
        setProgressVisible(event.payload.visible);
      })
      .then((fn) => {
        unlisten = fn;
      })
      .catch(console.error);
    return () => {
      unlisten?.();
    };
  }, []);

  // Clear the shared followed-citizen state at app startup (Unity also restarts with no citizen being followed),
  // then keep receiving updates even while the citizen panel and tracking list are closed.
  useEffect(() => {
    clearFollowedCitizen();
    return listenFollowState();
  }, []);

  /** Notify why a citizen could not be identified after clicking a car or pedestrian while paused. */
  useEffect(() => {
    const appWindow = getCurrentWindow();
    let unlisten: (() => void) | undefined;
    let disposed = false;
    appWindow
      .listen<{ status: string }>(IPC_EVENT_CITIZEN_PICK_FAILED, (event) => {
        const fallback = t("citizenTracking.pickFailed.error");
        void showNotification({
          message: t(`citizenTracking.pickFailed.${event.payload?.status ?? "error"}`, { defaultValue: fallback }),
          durationMs: 5000,
        }).catch(console.error);
      })
      .then((fn) => (disposed ? fn() : (unlisten = fn)))
      .catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, [t]);

  /**
   * Start request from the 3D drive button. Exit persistent bulldozer/district editing modes, then start with
   * selection text in the current language.
   * Reject requests until City Hall has been placed.
   */
  useEffect(() => {
    const appWindow = getCurrentWindow();
    let unlisten: (() => void) | undefined;
    // Unity treats a second drive:open as a close, so a listener left behind by a cleanup that ran before
    // registration finished (as StrictMode does in development) would close the drive right after opening it.
    let disposed = false;
    appWindow
      .listen(IPC_EVENT_DRIVE_REQUEST, () => {
        if (isLocked) return;
        void (async () => {
          if (mode !== null) {
            await sendChangeState("STATE_NORMAL", undefined, "cockpit");
            await setHudMode(null);
          }
          await openDriveMode(t("drive", { returnObjects: true }) as Record<string, string>);
        })().catch(console.error);
      })
      .then((fn) => (disposed ? fn() : (unlisten = fn)))
      .catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, [isLocked, mode, t]);

  // Clear notifications on session disconnection so reloading a different city
  // does not retain the previous city's count badge.
  useEffect(() => {
    if (visible) return;
    setL1Notifications([]);
  }, [visible]);

  /**
   * Poll L1 (major) notifications.
   * - When at least one notification exists, blink the alert icon and show the count badge; click the icon to read
   *   the list.
   * - When epoch execution finishes (epochExecuting: true→false), rerun this effect to apply the latest state
   *   immediately. Stop polling during execution.
   */
  useEffect(() => {
    if (!apiBaseUrl || epochExecuting) return;
    const controller = new AbortController();
    let cancelled = false;

    async function refresh() {
      try {
        const items = await fetchL1Notifications(apiBaseUrl, controller.signal);
        if (cancelled) return;
        setL1Notifications(items);
      } catch {
        // Keep the previous value on retrieval failure (including aborts) to avoid flicker, as in BudgetMiniMeter.
      }
    }

    void refresh();
    const timer = setInterval(() => void refresh(), L1_NOTIFICATION_POLL_INTERVAL_MS);
    return () => {
      cancelled = true;
      controller.abort();
      clearInterval(timer);
    };
  }, [apiBaseUrl, epochExecuting]);

  /**
   * Toggle bulldozer (object removal) mode.
   * Enable sends STATE_REMOVE_OBJECTS; disable restores STATE_NORMAL in Unity.
   * In scenario authoring mode (scenarioMode), include instant_remove to delete buildings/roads immediately,
   * regardless of status and without confirmation. The UI supplies this because Unity does not know the play mode.
   * windowType "bulldozer" is only a sender label; no window opens.
   */
  const toggleBulldozer = useCallback(async () => {
    const next = mode !== "bulldozer";
    try {
      await sendChangeState(
        next ? "STATE_REMOVE_OBJECTS" : "STATE_NORMAL",
        next && scenarioMode ? { instant_remove: true } : undefined,
        "bulldozer",
      );
      await setHudMode(next ? "bulldozer" : null);
    } catch (error) {
      console.error("failed to toggle bulldozer mode", error);
    }
  }, [mode, scenarioMode]);

  // 編集ウィンドウを開くと Rust がモードを解除するので、案内はモードから決める。
  useHintbarText(mode === "bulldozer" ? t(scenarioMode ? "hint.bulldozerInstant" : "hint.bulldozer") : "");

  const handleToolClick = useCallback(
    async (icon: HudIconDef) => {
      if (icon.id === "bulldozer") {
        await toggleBulldozer();
        return;
      }
      if (icon.windowType) await openRegisteredWindow(icon.windowType);
    },
    [toggleBulldozer],
  );

  // Keep the button enabled at the unverified population limit and explain the reason on click, because a
  // disabled button alone does not tell players why they cannot proceed.
  const notifyPopulationLimit = useCallback(() => {
    if (!populationLimitReached) return false;
    void showNotification({
      message: t("errors.UNVERIFIED_POPULATION_LIMIT", { limit: MAX_UNVERIFIED_POPULATION }),
      durationMs: 8000,
    }).catch(console.error);
    return true;
  }, [populationLimitReached, t]);

  const handleExecuteClick = useCallback(() => {
    if (notifyPopulationLimit()) return;
    void openRegisteredWindow("epoch_confirm");
  }, [notifyPopulationLimit]);

  const runDueEpoch = useCallback((stop: () => void) => {
    if (notifyPopulationLimit()) {
      stop();
      return;
    }
    void executeEpochs({ apiBaseUrl, count: 1, t, language: i18n.language })
      .then((outcome) => {
        if (outcome === "failed") stop();
      })
      .catch(console.error);
  }, [apiBaseUrl, i18n.language, notifyPopulationLimit, t]);

  const { clock, stopped, holdNoon, awaitingResidents, intervalMinutes, sfxVolume, toggleStopped } = useEpochClock({
    visible,
    playMode,
    population,
    blocked: isLocked,
    onDue: runDueEpoch,
  });

  const handleCockpitClick = useCallback((event: MouseEvent<HTMLDivElement>) => {
    const button = (event.target as HTMLElement).closest<HTMLButtonElement>("button");
    if (button && !button.disabled) {
      playSound(uiConfirmTickSound);
    }
  }, []);

  if (!visible) return null;

  const locale = resolveIntlLocale(i18n.language);
  const formattedDate = currentDate != null ? formatEpochDate(currentDate, locale) : "—";
  const epochClimate: ClimateValues = {
    temperature: epochTemperature, precipitation: epochPrecipitation, sunlight: epochSunlight, wind_speed: epochWindSpeed,
  };
  // Only warnings (crises with actions available now) trigger blinking and a red badge. Cautions (not immediately
  // solvable or affecting growth only) use a nonblinking yellow badge to preserve the warning signal.
  const cautionCount = l1Notifications.filter(isCautionNotification).length;
  const warningCount = l1Notifications.length - cautionCount;
  // The overlay blocks input itself; dimming the panel under it would dim the overlay too.
  const dimmed = epochExecuting && !progressVisible;
  // 時間を固定している間は周期も切り替えも無いので、名前だけを出す。
  const epochClockTitle = [
    t("taskbar.epochRemaining"),
    ...(holdNoon || intervalMinutes === null
      ? []
      : [
          `${t("settings.epochInterval.label")}: ${t("settings.epochInterval.minutes", { minutes: intervalMinutes })}`,
          t(stopped ? "taskbar.epochResume" : "taskbar.epochStop"),
        ]),
  ].join(" — ");

  return (
    <div
      ref={panelRef}
      className={`hud-panel cockpit ${mode === "bulldozer" ? "cockpit--bulldozer" : ""} ${dimmed ? "hud-disabled" : ""}`}
      onClick={handleCockpitClick}
    >
      {scheduledWorks + pendingWorks > 0 && (
        <button
          className="cockpit-unstarted"
          type="button"
          title={t("taskbar.menuConstructionProjects")}
          onClick={() => void openRegisteredWindow("construction_projects")}
        >
          {t("taskbar.cockpitUnstarted", { scheduled: scheduledWorks, pending: pendingWorks })}
        </button>
      )}
      {awaitingResidents && !isLocked && (
        <div className="cockpit-first-turn">
          <span className="cockpit-first-turn-balloon">{t("taskbar.cockpitFirstTurn")}</span>
        </div>
      )}
      <div className="cockpit-main">
        <div className="cockpit-tools">
          {TOOL_ICONS.map((icon) => {
            const active = icon.id === "bulldozer" && mode === "bulldozer";
            const bulldozerTooltipKey = scenarioMode
              ? (active ? "taskbar.bulldozerInstantOn" : "taskbar.bulldozerInstantOff")
              : (active ? "taskbar.bulldozerOn" : "taskbar.bulldozerOff");
            const tooltip = icon.id === "bulldozer" ? t(bulldozerTooltipKey) : t(icon.tooltipKey);
            return (
              <button
                key={icon.id}
                id={icon.id}
                className={`hud-icon-btn cockpit-tool${active ? " hud-icon-btn--active" : ""}`}
                type="button"
                title={tooltip}
                aria-pressed={icon.id === "bulldozer" ? active : undefined}
                style={{ padding: icon.padding }}
                onClick={() => void handleToolClick(icon)}
              >
                <img src={icon.src} alt={tooltip} className="hud-icon-img" draggable={false} />
              </button>
            );
          })}
        </div>

        <PublicServiceGauges
          apiBaseUrl={apiBaseUrl}
          epochExecuting={epochExecuting}
          onOpen={() => void openRegisteredWindow("public_facilities")}
        />

        <div className="cockpit-status">
          <button
            className="cockpit-city"
            type="button"
            title={t("cityGovernment.tooltip")}
            onClick={() => void openRegisteredWindow("city_government")}
          >
            {cityName || "—"}
          </button>
          <button type="button" className="cockpit-climate"
            disabled={isLocked || epochExecuting} data-guide="hud.climate"
            aria-label={t(scenarioMode ? "climateSettings.title" : "windowType.climate_effects")}
            title={t(scenarioMode ? "climateSettings.title" : "windowType.climate_effects")}
            onClick={() => void openRegisteredWindow(scenarioMode ? "climate_settings" : "climate_effects")}>
            {CLIMATE_ELEMENTS.map(({ key, label }) => <span key={key} className="cockpit-climate-row" title={t(label)}>
              <ClimateIcon element={key} />
              <span>{formatClimateValue(key, epochClimate[key], locale)}</span>
            </span>)}
          </button>
          <ScoreMiniMeter apiBaseUrl={apiBaseUrl} onOpen={() => void openRegisteredWindow("achievements")} />
          <div className="cockpit-date-weather" data-guide="hud.date">
            <span className="cockpit-date">{formattedDate}</span>
            <WeatherStatus weather={weather} failed={weatherFailed} onSelect={selectWeather} />
          </div>
          <BudgetMiniMeter
            apiBaseUrl={apiBaseUrl}
            onOpen={() => void openRegisteredWindow("city_budget")}
          />
        </div>

        <button
          id="notifications"
          className={`hud-icon-btn cockpit-alert${warningCount > 0 ? " cockpit-alert--active" : ""}`}
          type="button"
          title={t("notifications.trayTooltip")}
          onClick={() => void openRegisteredWindow("city_notifications")}
        >
          <img src={iconUrl("tray_notifications.png")} alt={t("notifications.trayTooltip")} className="hud-icon-img" draggable={false} />
          {warningCount > 0 && <span className="cockpit-alert-badge">{warningCount}</span>}
          {cautionCount > 0 && (
            <span className="cockpit-alert-badge cockpit-alert-badge--caution">{cautionCount}</span>
          )}
        </button>

        <div className="cockpit-epoch">
          <EpochCountdown
            clock={clock}
            stopped={stopped}
            disabled={isLocked}
            fixed={holdNoon}
            executing={epochExecuting}
            sfxVolume={sfxVolume}
            title={epochClockTitle}
            onToggle={toggleStopped}
          />
          <button
            id="execute"
            className="cockpit-epoch-btn"
            type="button"
            title={t("taskbar.menuExecute")}
            aria-label={t("taskbar.menuExecute")}
            disabled={isLocked}
            onClick={handleExecuteClick}
          >
            <img src={iconUrl("menu_execute.png")} alt="" className="cockpit-epoch-img" draggable={false} />
          </button>
        </div>
      </div>

      {progressVisible && <EpochProgressOverlay apiBaseUrl={apiBaseUrl} />}
    </div>
  );
}
