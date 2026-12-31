/** Progress of the running epoch. The cockpit owns this because it stays mounted and visible throughout play. */
import { useEffect, useState } from "react";
import { emit } from "@tauri-apps/api/event";
import { buildApiUrl, fetchApi } from "../../utils/api";

/** GET /api/v1/epochs/progress. Both are 0 while idle. */
export type EpochProgress = {
  index: number;
  count: number;
};

const PROGRESS_POLL_INTERVAL_MS = 300;

export function useEpochProgress(apiBaseUrl: string, executing: boolean): EpochProgress | null {
  const [progress, setProgress] = useState<EpochProgress | null>(null);

  useEffect(() => {
    if (!executing || !apiBaseUrl) return;
    let disposed = false;
    let previousIndex = 0;
    let timer: ReturnType<typeof setTimeout>;
    // The core answers this during the execution POST.
    const refresh = async () => {
      try {
        const value = await fetchApi<EpochProgress>(buildApiUrl(apiBaseUrl, "/api/v1/epochs/progress"));
        if (disposed) return;
        // 連続実行では、実行終了の通知より先に各エポック末の計画が確定する。
        if (value.index > 1 && value.index !== previousIndex) {
          void emit("epoch:advanced", { index: value.index }).catch(console.error);
        }
        previousIndex = value.index;
        setProgress(value);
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
