/** Progress of the running epoch. The cockpit owns this because it stays mounted and visible throughout play. */
import { useEffect, useState } from "react";
import { buildApiUrl, fetchApi } from "../../utils/api";

/** GET /api/v1/epochs/progress. step is empty while idle. */
export type EpochProgress = {
  index: number;
  count: number;
  step: string;
};

const PROGRESS_POLL_INTERVAL_MS = 300;

export function useEpochProgress(apiBaseUrl: string, executing: boolean): EpochProgress | null {
  const [progress, setProgress] = useState<EpochProgress | null>(null);

  useEffect(() => {
    if (!executing || !apiBaseUrl) return;
    let disposed = false;
    let timer: ReturnType<typeof setTimeout>;
    // The core answers this during the execution POST.
    const refresh = async () => {
      try {
        const value = await fetchApi<EpochProgress>(buildApiUrl(apiBaseUrl, "/api/v1/epochs/progress"));
        if (!disposed) setProgress(value);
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
