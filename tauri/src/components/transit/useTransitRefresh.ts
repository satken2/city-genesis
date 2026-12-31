import { useEffect, useRef } from "react";
import { listen } from "@tauri-apps/api/event";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";

/** 連続実行の途中では稼働待ちを表示している場合だけ路線を読み直す。 */
export function useTransitRefresh(refresh: () => void, hasPending: boolean): boolean {
  const executing = useEpochExecuting(refresh);
  const current = useRef({ refresh, hasPending });
  current.current = { refresh, hasPending };

  useEffect(() => {
    const changed = listen("transit:lines_changed", () => current.current.refresh());
    const advanced = listen("epoch:advanced", () => {
      if (current.current.hasPending) current.current.refresh();
    });
    return () => {
      for (const subscription of [changed, advanced]) {
        void subscription.then((unlisten) => unlisten()).catch(console.error);
      }
    };
  }, []);

  return executing;
}
