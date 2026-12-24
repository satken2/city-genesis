/**
 * Session state shared by HUD windows (icon panel, cockpit, system tray, display tray, citizen voice, epoch result card)
 *
 * Receive `session-state`, broadcast to all windows by Rust's session polling thread, and return visibility and
 * basic city information.
 * Rust (`set_hud_visible`) controls native window visibility: hidden without a city and during initial loading.
 * React also stops rendering through `visible` to avoid briefly showing the previous session's content on display.
 */
import { GAME_VERIFIED, MAX_UNVERIFIED_POPULATION, PLAY_MODE_NORMAL } from "../../constants";


import { useEffect, useMemo, useState } from "react";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { listen } from "@tauri-apps/api/event";
import { EPOCH_RESULT_EVENT, type EpochResultParams } from "../../utils/epochExecution";
import { IPC_EVENT_INTERIOR_STATE, type InteriorStateEvent } from "../../utils/ipc";

type SessionStatePayload = {
  current_save_id: string | null;
  session?: Record<string, unknown>;
  city?: Record<string, unknown>;
  apiBaseUrl: string;
  isLoading?: boolean;
};

export type HudSession = {
  /** Whether a session (city in play) exists and the HUD may render */
  visible: boolean;
  /** 読み込み中の都市のセッション識別子。都市が開いていない間は null。 */
  sessionId: string | null;
  apiBaseUrl: string;
  /** Play mode: normal, scenario authoring, or tutorial */
  playMode: number;
  /** Whether operations other than construction are locked because City Hall is missing (before founding the city) */
  isLocked: boolean;
  /** null while the city cannot be retrieved. */
  cityHallPlaced: boolean | null;
  /** Whether the core runs without Steam authentication (debug runs count as verified) */
  unverified: boolean;
  /** Whether epoch execution is blocked because population exceeds the limit without Steam authentication (the core rejects execution under the same condition) */
  populationLimitReached: boolean;
  /** Debug execution; show the scenario editor entry in normal mode too. */
  debugExecution: boolean;
  cityName: string;
  /**
   * null before retrieval. An epoch's result updates it at once, before the next poll, so that what follows from it
   * (the epoch clock's cycle) is settled by the sunrise.
   */
  population: number | null;
  /** Days since January 1, 1800; null before retrieval. */
  currentDate: number | null;
  /** Realized climate of the most recently started epoch. null before execution or retrieval. */
  epochTemperature: number | null;
  epochSunlight: number | null;
  epochPrecipitation: number | null;
  /** m/s */
  epochWindSpeed: number | null;
  /** Epoch execution in progress, until its result is on screen. Only viewing is available. */
  epochExecuting: boolean;
  /** Road and building placement is locked: during an epoch except while the cockpit opens it (`useEpochStage`). */
  placementLocked: boolean;
  /** エポック結果の受信ごとに増える単調増加カウンタ。実行後の人口更新と同じバッチで進める。 */
  epochSeq: number;
  /** City works planned but not started yet (waiting for the next epoch or for land). */
  scheduledWorks: number;
  /** City works on hold until the player orders construction to start. */
  pendingWorks: number;
  /** Whether the player is currently inside an in-game interior room (disables 3D world-editing HUD icons). */
  inInterior: boolean;
};

export function useHudSession(): HudSession {
  const appWindow = useMemo(() => getCurrentWindow(), []);
  const [visible, setVisible] = useState(false);
  const [sessionId, setSessionId] = useState<string | null>(null);
  const [apiBaseUrl, setApiBaseUrl] = useState("");
  const [playMode, setPlayMode] = useState<number>(PLAY_MODE_NORMAL);
  const [cityHallPlaced, setCityHallPlaced] = useState<boolean | null>(true);
  const [unverified, setUnverified] = useState(false);
  const [populationLimitReached, setPopulationLimitReached] = useState(false);
  const [debugExecution, setDebugExecution] = useState(false);
  const [cityName, setCityName] = useState("");
  const [population, setPopulation] = useState<number | null>(null);
  const [currentDate, setCurrentDate] = useState<number | null>(null);
  const [epochTemperature, setEpochTemperature] = useState<number | null>(null);
  const [epochSunlight, setEpochSunlight] = useState<number | null>(null);
  const [epochPrecipitation, setEpochPrecipitation] = useState<number | null>(null);
  const [epochWindSpeed, setEpochWindSpeed] = useState<number | null>(null);
  const [epochExecuting, setEpochExecuting] = useState(false);
  const [epochEditing, setEpochEditing] = useState(false);
  const [epochSeq, setEpochSeq] = useState(0);
  const [scheduledWorks, setScheduledWorks] = useState(0);
  const [pendingWorks, setPendingWorks] = useState(0);
  const [inInterior, setInInterior] = useState(false);

  useEffect(() => {
    let disposed = false;
    let lastSessionId: string | null = null;
    let unlistenSession: (() => void) | undefined;
    let unlistenRename: (() => void) | undefined;
    let unlistenEpoch: (() => void) | undefined;
    let unlistenEditing: (() => void) | undefined;
    let unlistenResult: (() => void) | undefined;
    let unlistenLoading: (() => void) | undefined;
    let unlistenInterior: (() => void) | undefined;
    let unlistenReconnect: (() => void) | undefined;

    listen("initial-loading:finished", () => {
      if (disposed) return;
      setVisible(true);
      appWindow.show().catch(console.error);
    }).then((fn) => { if (disposed) fn(); else unlistenLoading = fn; }).catch(console.error);

    listen<SessionStatePayload>("session-state", (event) => {
      if (disposed) return;
      const payload = event.payload;
      const inPlay = payload.current_save_id != null && !payload.isLoading;
      // Rust (`set_hud_visible`) also switches visibility at session start/end, but
      // reconciling with current state on each poll prevents a missed event from
      // leaving a window permanently hidden or visible.
      if (inPlay) {
        appWindow.show().catch(() => {});
      } else {
        appWindow.hide().catch(() => {});
      }
      setVisible(inPlay);
      const nextSessionId = typeof payload.session?.session_id === "string" ? payload.session.session_id : null;
      if (!inPlay || (lastSessionId !== null && nextSessionId !== lastSessionId)) {
        setInInterior(false);
      }
      lastSessionId = nextSessionId;
      setSessionId(nextSessionId);
      setApiBaseUrl(payload.apiBaseUrl);
      setPlayMode((payload.session?.play_mode as number) ?? PLAY_MODE_NORMAL);
      setDebugExecution((payload.session?.debug_execution as boolean) ?? false);

      const cityData = payload.city?.city as Record<string, unknown> | undefined;
      setCityName((cityData?.name as string) ?? "");
      setPopulation((cityData?.population as number) ?? null);
      setCurrentDate((cityData?.current_date as number) ?? null);
      setEpochTemperature((cityData?.epoch_temperature as number) ?? null);
      setEpochSunlight((cityData?.epoch_sunlight as number) ?? null);
      setEpochPrecipitation((cityData?.epoch_precipitation as number) ?? null);
      setEpochWindSpeed((cityData?.epoch_wind_speed as number) ?? null);
      setCityHallPlaced((cityData?.city_hall_placed as boolean | undefined) ?? null);
      const unstartedWorks = cityData?.unstarted_works as { scheduled: number; pending: number } | undefined;
      setScheduledWorks(unstartedWorks?.scheduled ?? 0);
      setPendingWorks(unstartedWorks?.pending ?? 0);
      const sessionUnverified = payload.session?.verification_status !== GAME_VERIFIED;
      setUnverified(sessionUnverified);
      setPopulationLimitReached(sessionUnverified && ((cityData?.population as number) ?? 0) > MAX_UNVERIFIED_POPULATION);
    })
      .then((fn) => {
        if (disposed) fn();
        else unlistenSession = fn;
      })
      .catch(console.error);

    // Apply city name changes without waiting for the next session poll.
    // (Sent by the city_government window, CityGovernmentWindow.tsx.)
    listen<{ name: string }>("city:renamed", (event) => {
      if (disposed) return;
      setCityName(event.payload.name);
    })
      .then((fn) => {
        if (disposed) fn();
        else unlistenRename = fn;
      })
      .catch(console.error);

    // Epoch execution start/end, sent by epoch_confirm (EpochConfirmWindow.tsx).
    appWindow
      .listen<{ executing: boolean }>("epoch:executing", (event) => {
        if (disposed) return;
        setEpochExecuting(event.payload.executing);
        setEpochEditing(false);
      })
      .then((fn) => {
        if (disposed) fn();
        else unlistenEpoch = fn;
      })
      .catch(console.error);

    listen<{ editing: boolean }>("epoch:editing", (event) => {
      if (!disposed) setEpochEditing(event.payload.editing);
    })
      .then((fn) => {
        if (disposed) fn();
        else unlistenEditing = fn;
      })
      .catch(console.error);

    listen<EpochResultParams>(EPOCH_RESULT_EVENT, (event) => {
      if (disposed) return;
      setPopulation(event.payload.report.population.after);
      setEpochSeq((seq) => seq + 1);
    })
      .then((fn) => {
        if (disposed) fn();
        else unlistenResult = fn;
      })
      .catch(console.error);

    listen<InteriorStateEvent>(IPC_EVENT_INTERIOR_STATE, (event) => {
      if (disposed || event.payload?.is_menu) return;
      setInInterior(Boolean(event.payload?.active && event.payload?.reason !== "leaving"));
    })
      .then((fn) => {
        if (disposed) fn();
        else unlistenInterior = fn;
      })
      .catch(console.error);

    listen("graphic-reconnected", () => {
      if (!disposed) setInInterior(false);
    })
      .then((fn) => {
        if (disposed) fn();
        else unlistenReconnect = fn;
      })
      .catch(console.error);

    return () => {
      disposed = true;
      unlistenSession?.();
      unlistenRename?.();
      unlistenEpoch?.();
      unlistenEditing?.();
      unlistenResult?.();
      unlistenLoading?.();
      unlistenInterior?.();
      unlistenReconnect?.();
    };
  }, [appWindow]);

  return {
    visible,
    sessionId,
    apiBaseUrl,
    playMode,
    isLocked: cityHallPlaced !== true && playMode === PLAY_MODE_NORMAL,
    cityHallPlaced,
    unverified,
    populationLimitReached,
    debugExecution,
    cityName,
    population,
    currentDate,
    epochTemperature,
    epochSunlight,
    epochPrecipitation,
    epochWindSpeed,
    epochExecuting,
    placementLocked: epochExecuting && !epochEditing,
    epochSeq,
    scheduledWorks,
    pendingWorks,
    inInterior,
  };
}

