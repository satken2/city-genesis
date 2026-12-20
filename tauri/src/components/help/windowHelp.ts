import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { markWindowHelpSeen } from "../../utils/settings";

/**
 * ヘルプを持つウィンドウ種別。タイトルバーにヘルプボタンが付き、その種別を初めて開いたときにヘルプが自動で開く。
 * ヘルプは全画面の暗幕(`hud-guide` ウィンドウ)に出し、閉じるまでほかの操作を受け付けない。
 * 文言は i18n の `windowHelp.<種別>.title`・`body`、画像は `assets/images/help/<種別>.jpg` に置く(無ければ本文だけ)。
 * 画像は言語ごとに用意しないので、UI の文字を写さない。
 */
export const WINDOW_HELP_TYPES: ReadonlySet<string> = new Set([
  "grading", "path_build", "parcel_creation", "zone_edit", "building_construction", "transit_management",
  "prop_placement", "city_development", "construction_projects", "city_regulation", "city_statistics",
]);

const WINDOW_HELP_TARGET = "window-help:target";

const helpImages = import.meta.glob<string>("../../assets/images/help/*.jpg", { eager: true, import: "default" });

export function windowHelpImage(windowType: string): string | undefined {
  return helpImages[`../../assets/images/help/${windowType}.jpg`];
}

export function openWindowHelp(windowType: string): Promise<void> {
  return invoke("open_window_help", { target: windowType });
}

export function closeWindowHelp(): Promise<void> {
  return invoke("close_window_help");
}

/** 暗幕が出しているヘルプのウィンドウ種別。閉じていれば null。 */
export function useWindowHelpTarget(): string | null {
  const [target, setTarget] = useState<string | null>(null);
  useEffect(() => {
    let disposed = false, heard = false;
    let stop: (() => void) | undefined;
    void listen<string | null>(WINDOW_HELP_TARGET, ({ payload }) => { heard = true; setTarget(payload); }).then((fn) => {
      if (disposed) { fn(); return; }
      stop = fn;
      void invoke<string | null>("window_help_target")
        .then((value) => { if (!disposed && !heard) setTarget(value); })
        .catch(console.error);
    });
    return () => { disposed = true; stop?.(); };
  }, []);
  return target;
}

/** 見た記録の無い種別だけヘルプを開く。どこから開いたかによらず、その種別で一度だけ出す。 */
export async function presentWindowHelpOnce(windowType: string): Promise<void> {
  if (WINDOW_HELP_TYPES.has(windowType) && await markWindowHelpSeen(windowType)) await openWindowHelp(windowType);
}
