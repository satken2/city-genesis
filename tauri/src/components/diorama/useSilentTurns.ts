/**
 * Turns of a diorama pass in the background at a fixed interval: no countdown, sound, night, progress, or result, and
 * nothing is locked. The date and population on the HUD follow from the shared session state.
 */
import { useEffect, useRef } from "react";
import { useTranslation } from "react-i18next";
import { emit } from "@tauri-apps/api/event";
import { errorInfo } from "../../utils/errors";
import { showPopulationLimitNotice } from "../../utils/epochExecution";
import { sendTurnPassed } from "../../utils/ipc";
import { requestSave } from "../../utils/saves";
import { loadAppSettings } from "../../utils/settings";
import { runDioramaTurn } from "./dioramaApi";

const TURN_INTERVAL_MS = 30_000;
const TICK_MS = 1000;
/** Saving after every turn would show the saving indicator all the time. */
const AUTOSAVE_TURNS = 10;

export function useSilentTurns({ apiBaseUrl, sessionId, running }: {
  apiBaseUrl: string;
  sessionId: string | null;
  /** Whether time passes: false while the world is paused or no diorama is open. */
  running: boolean;
}) {
  const { t } = useTranslation();
  const tRef = useRef(t);
  tRef.current = t;
  const runningRef = useRef(running);
  runningRef.current = running;

  useEffect(() => {
    if (!apiBaseUrl || !sessionId) return;
    let disposed = false;
    let busy = false;
    let waited = 0;
    let turns = 0;
    // Report a limit or failure when it starts, not again on every turn it lasts.
    let blocked = false;
    let ticked = performance.now();

    const runTurn = async () => {
      busy = true;
      try {
        await runDioramaTurn(apiBaseUrl);
        blocked = false;
        if (disposed) return;
        turns += 1;
        await sendTurnPassed();
        // Open windows refresh on the end of a turn (useEpochExecuting).
        await emit("epoch:executing", { executing: false });
        if (turns % AUTOSAVE_TURNS === 0 && (await loadAppSettings()).autosave !== false) await requestSave({ kind: "autosave" });
      } catch (error) {
        console.error("failed to run a background turn", error);
        if (!disposed && !blocked && errorInfo(error).code === "UNVERIFIED_POPULATION_LIMIT") void showPopulationLimitNotice(tRef.current);
        blocked = true;
      } finally {
        waited = 0;
        busy = false;
      }
    };

    const timer = setInterval(() => {
      const now = performance.now();
      if (runningRef.current && !busy) {
        waited += now - ticked;
        if (waited >= TURN_INTERVAL_MS) void runTurn();
      }
      ticked = now;
    }, TICK_MS);
    return () => {
      disposed = true;
      clearInterval(timer);
    };
  }, [apiBaseUrl, sessionId]);
}
