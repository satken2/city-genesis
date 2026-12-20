/**
 * ウィンドウのヘルプ。暗幕(`hud/HudGuide.tsx`)の中央のカードに置き、閉じるまでほかの操作を受け付けない。
 *
 * タイトルバーにヘルプボタンを出し、対象の種別を初めて開いたときに自動で開く。
 * 上の段にヘルプアイコンと題、下の段に本文と画像を並べる。
 * 文言は i18n の `windowHelp.<種別>.title`・`body`、画像は `assets/images/help/<種別>.jpg` に置く(無ければ本文だけ)。
 * 画像は言語ごとに用意しないので、UI の文字を写さない。
 */
import { useEffect, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";
import helpIcon from "../../assets/images/ui/help.png";
import { markWindowHelpSeen } from "../../utils/settings";
import type { HudGuideRect } from "../hud/useHudGuide";
import "./WindowHelp.css";

/** ヘルプを持つウィンドウ種別。 */
export const WINDOW_HELP_TYPES: ReadonlySet<string> = new Set([
  "grading", "path_build", "parcel_creation", "zone_edit", "building_construction", "transit_management",
  "prop_placement", "city_development", "construction_projects", "city_regulation", "city_statistics",
]);

const WINDOW_HELP_TARGET = "window-help:target";

/** 暗幕が出しているヘルプ。説明するウィンドウの範囲は暗幕の CSS ピクセル、`left_docked` はアイコンパネルの右に寄せる配置か。 */
export type WindowHelpState = { target: string; rect: HudGuideRect | null; left_docked: boolean };

const helpImages = import.meta.glob<string>("../../assets/images/help/*.jpg", { eager: true, import: "default" });

function windowHelpImage(windowType: string): string | undefined {
  return helpImages[`../../assets/images/help/${windowType}.jpg`];
}

/** 説明するウィンドウ自身から呼ぶ。呼んだウィンドウの範囲が暗幕の穴になる。 */
export function openWindowHelp(windowType: string): Promise<void> {
  return invoke("open_window_help", { target: windowType });
}

export function closeWindowHelp(): Promise<void> {
  return invoke("close_window_help");
}

/** 暗幕が出しているヘルプ。閉じていれば null。 */
export function useWindowHelp(): WindowHelpState | null {
  const [help, setHelp] = useState<WindowHelpState | null>(null);
  useEffect(() => {
    let disposed = false, heard = false;
    let stop: (() => void) | undefined;
    void listen<WindowHelpState | null>(WINDOW_HELP_TARGET, ({ payload }) => { heard = true; setHelp(payload); }).then((fn) => {
      if (disposed) { fn(); return; }
      stop = fn;
      void invoke<WindowHelpState | null>("window_help_target")
        .then((value) => { if (!disposed && !heard) setHelp(value); })
        .catch(console.error);
    });
    return () => { disposed = true; stop?.(); };
  }, []);
  return help;
}

/** 見た記録の無い種別だけヘルプを開く。どこから開いたかによらず、その種別で一度だけ出す。 */
export async function presentWindowHelpOnce(windowType: string): Promise<void> {
  if (WINDOW_HELP_TYPES.has(windowType) && await markWindowHelpSeen(windowType)) await openWindowHelp(windowType);
}

export function WindowHelp({ target }: { target: string }) {
  const { t } = useTranslation();
  const image = windowHelpImage(target);

  return (
    <div className="window-help">
      <header className="window-help-header">
        <img className="window-help-icon" src={helpIcon} alt="" draggable={false} />
        <h2 className="window-help-title">{t(`windowHelp.${target}.title`)}</h2>
      </header>
      <div className="window-help-content">
        <p className="window-help-body">{t(`windowHelp.${target}.body`)}</p>
        {image && <img className="window-help-image" src={image} alt="" draggable={false} />}
      </div>
    </div>
  );
}
