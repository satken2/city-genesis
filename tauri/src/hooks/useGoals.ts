import { useEffect, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import type { Goals } from "../types";
import { buildApiUrl, fetchApi } from "../utils/api";
import { GOALS_CHANGED_EVENT } from "../utils/goals";

/**
 * Goals of the open city, null before retrieval. Fetches while `enabled` and again when the scenario editor saves them;
 * turn `enabled` off during an epoch run to refetch when it ends.
 */
export function useGoals(apiBaseUrl: string, enabled = true): { goals: Goals | null; error: unknown } {
  const [goals, setGoals] = useState<Goals | null>(null);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    if (!apiBaseUrl || !enabled) return;
    const controller = new AbortController();
    const load = () => fetchApi<Goals>(buildApiUrl(apiBaseUrl, "/api/v1/goals"), { signal: controller.signal })
      .then((value) => { setGoals(value); setError(null); })
      .catch((reason: unknown) => {
        if (controller.signal.aborted) return;
        console.error("failed to fetch goals", reason);
        setError(reason);
      });
    void load();
    const unlisten = listen(GOALS_CHANGED_EVENT, () => void load());
    return () => {
      controller.abort();
      void unlisten.then((off) => off());
    };
  }, [apiBaseUrl, enabled]);

  return { goals, error };
}
