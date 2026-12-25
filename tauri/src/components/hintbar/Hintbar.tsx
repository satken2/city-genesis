/**
 * 画面上部の常駐ヒントバー
 *
 * 開いているウィンドウの用途と操作を1〜2行で案内する。×ボタンは確認のうえで設定の「ヒントバー」を非表示にする。
 * 案内はウィンドウ(owner)ごとに受け取り、案内を出し始めたのが最も新しいウィンドウのものを表示する。文言の差し替えでは
 * 順番を変えないので、後ろのウィンドウの状態が変わっても手前の案内を奪わない。手前のウィンドウが閉じて取り下げられると、
 * その前のウィンドウの案内に戻る。
 *
 * 表示する条件: 都市を読み込み済み・設定で表示・チュートリアル中でない(チュートリアルのパネルを読んでもらうため)。
 * 文言が無くても条件を満たせば枠は出しておく。
 */

import { useEffect, useMemo, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";
import closeIcon from "../../assets/images/ui/close.png";
import { requestConfirm } from "../../utils/confirmDialog";
import { loadAppSettings, saveAppSettings, type AppSettings } from "../../utils/settings";
import "./Hintbar.css";

export type HintbarPayload = {
  /** 案内を出したウィンドウのラベル */
  owner: string;
  /** 空文字はそのウィンドウの案内の取り下げ */
  text: string;
};

type HintEntry = { owner: string; text: string };

type SessionStatePayload = {
  current_save_id: string | null;
  isLoading?: boolean;
  tutorialId?: string | null;
};

export function Hintbar() {
  const { t } = useTranslation();
  const appWindow = useMemo(() => getCurrentWindow(), []);
  const [sessionActive, setSessionActive] = useState(false);
  const [tutorialActive, setTutorialActive] = useState(false);
  const [enabled, setEnabled] = useState(true);
  const [entries, setEntries] = useState<HintEntry[]>([]);

  useEffect(() => {
    let unlistenText: (() => void) | undefined;
    let unlistenSession: (() => void) | undefined;
    let unlistenSettings: (() => void) | undefined;
    let unlistenLoading: (() => void) | undefined;

    listen("initial-loading:finished", () => setSessionActive(true))
      .then((fn) => { unlistenLoading = fn; }).catch(console.error);

    listen<HintbarPayload>("hintbar:set-text", (event) => {
      const { owner, text } = event.payload;
      setEntries((prev) => {
        if (!text) return prev.filter((entry) => entry.owner !== owner);
        if (!prev.some((entry) => entry.owner === owner)) return [...prev, { owner, text }];
        return prev.map((entry) => (entry.owner === owner ? { owner, text } : entry));
      });
    })
      .then((fn) => {
        unlistenText = fn;
      })
      .catch(console.error);

    appWindow
      .listen<SessionStatePayload>("session-state", (event) => {
        setSessionActive(event.payload.current_save_id != null && !event.payload.isLoading);
        setTutorialActive(event.payload.tutorialId != null);
      })
      .then((fn) => {
        unlistenSession = fn;
      })
      .catch(console.error);

    loadAppSettings()
      .then((settings) => {
        setEnabled(settings.hintbar_visible !== false);
      })
      .catch(console.error);

    listen<AppSettings>("settings-updated", (event) => {
      setEnabled(event.payload.hintbar_visible !== false);
    })
      .then((fn) => {
        unlistenSettings = fn;
      })
      .catch(console.error);

    return () => {
      unlistenText?.();
      unlistenSession?.();
      unlistenSettings?.();
      unlistenLoading?.();
    };
  }, [appWindow]);

  const visible = sessionActive && enabled && !tutorialActive;
  const text = entries.length > 0 ? entries[entries.length - 1].text : "";

  /**
   * Stopping React rendering leaves the transparent always-on-top window in place.
   * Show or hide the native window itself to match visibility conditions.
   */
  useEffect(() => {
    if (visible) {
      appWindow.show().catch(() => {});
    } else {
      appWindow.hide().catch(() => {});
    }
  }, [appWindow, visible]);

  /** バーは、保存で届く settings-updated を受けて消える。 */
  async function handleHide() {
    if (!(await requestConfirm({ message: t("settings.hintbar.hideConfirm") }))) return;
    try {
      await saveAppSettings({ ...(await loadAppSettings()), hintbar_visible: false });
    } catch (error) {
      console.error("failed to hide hint bar", error);
    }
  }

  if (!visible) {
    return null;
  }

  return (
    <div className="hintbar-root">
      <div className="hintbar-frame">
        <span className="hintbar-text">{text}</span>
        <button className="hintbar-close" onClick={() => void handleHide()} type="button" aria-label={t("common.close")}>
          <img src={closeIcon} alt="" />
        </button>
      </div>
    </div>
  );
}
