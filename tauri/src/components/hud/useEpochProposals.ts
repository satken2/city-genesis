/**
 * Starts what follows an epoch in the background (`utils/epochProposals`). The cockpit owns this because it stays mounted, while
 * the window that started the epoch closes.
 */
import { useEffect, useRef } from "react";
import { listen } from "@tauri-apps/api/event";
import { EPOCH_FINISHED_EVENT } from "../../utils/epochExecution";
import { followEpoch } from "../../utils/epochProposals";

export function useEpochProposals(apiBaseUrl: string, sessionId: string | null, executing: boolean): void {
  const latest = useRef({ sessionId, executing });
  latest.current = { sessionId, executing };

  useEffect(() => {
    if (!apiBaseUrl) return;
    let disposed = false;
    const unlisten = listen(EPOCH_FINISHED_EVENT, () => {
      const startedIn = latest.current.sessionId;
      void followEpoch(
        apiBaseUrl,
        () => !disposed && latest.current.sessionId === startedIn,
        () => !latest.current.executing,
      ).catch(console.error);
    });
    return () => {
      disposed = true;
      void unlisten.then((fn) => fn());
    };
  }, [apiBaseUrl]);
}
