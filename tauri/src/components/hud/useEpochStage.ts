/**
 * Progress of the running epoch, and the placement of roads and buildings during it. The cockpit owns this because it stays
 * mounted and visible throughout play.
 *
 * The shapes of roads and terrain change only at the start of an epoch and from the completion of works to its end. Between
 * them (the core's `main` stage) the player may place roads and buildings, as long as the 3D view shows what the start changed;
 * otherwise a road snapped to an outdated display would not meet the city it is registered in.
 * 1. When the core enters `main`, have Unity redraw, then open placement in the core and in the windows.
 * 2. When the core waits to leave `main`, close placement. While a placement window is open it does not close, and the core
 *    keeps waiting.
 * Runs of several epochs never open it: every epoch would need its own redraw.
 */
import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { redrawForEpoch } from "../../utils/epochPresentation";

/** GET /api/v1/epochs/progress. step and stage are empty while idle. */
export type EpochProgress = {
  index: number;
  count: number;
  step: string;
  stage: "" | "start" | "main" | "finish";
  waiting_for_editing: boolean;
};

const PROGRESS_POLL_INTERVAL_MS = 300;

/** Tell the core to accept placement, or to go on. Returns whether placement is open in the core. */
async function setCoreEditing(apiBaseUrl: string, editing: boolean): Promise<boolean> {
  const response = await fetchApi<{ editing: boolean }>(buildApiUrl(apiBaseUrl, "/api/v1/epochs/editing"), {
    method: "PUT", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ editing }),
  });
  return response.editing;
}

async function openEditing(apiBaseUrl: string): Promise<void> {
  if (!await redrawForEpoch(true)) return;
  // The core refuses when the redraw outlasted the stage, and outside normal play.
  if (!await setCoreEditing(apiBaseUrl, true)) return;
  if (!await invoke<boolean>("set_epoch_editing", { editing: true })) await setCoreEditing(apiBaseUrl, false);
}

async function closeEditing(apiBaseUrl: string): Promise<void> {
  if (await invoke<boolean>("set_epoch_editing", { editing: false })) await setCoreEditing(apiBaseUrl, false);
}

export function useEpochStage(apiBaseUrl: string, executing: boolean): EpochProgress | null {
  const [progress, setProgress] = useState<EpochProgress | null>(null);

  useEffect(() => {
    if (!executing || !apiBaseUrl) return;
    let disposed = false;
    let timer: ReturnType<typeof setTimeout>;
    let opening: Promise<void> | null = null;
    let settled = true;
    // The core answers this during the execution POST.
    const refresh = async () => {
      try {
        const value = await fetchApi<EpochProgress>(buildApiUrl(apiBaseUrl, "/api/v1/epochs/progress"));
        if (disposed) return;
        setProgress(value);
        if (value.stage === "main" && value.count === 1 && opening === null) {
          settled = false;
          opening = openEditing(apiBaseUrl).catch(console.error).finally(() => { settled = true; });
        }
        if (value.waiting_for_editing && settled) await closeEditing(apiBaseUrl);
      } catch (error) {
        console.error("Failed to read epoch progress:", error);
      } finally {
        if (!disposed) timer = setTimeout(refresh, PROGRESS_POLL_INTERVAL_MS);
      }
    };
    void refresh();
    return () => {
      disposed = true;
      clearTimeout(timer);
      setProgress(null);
    };
  }, [apiBaseUrl, executing]);

  return progress;
}
