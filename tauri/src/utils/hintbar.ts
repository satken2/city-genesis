/**
 * ヒントバーへ、呼び出したウィンドウの案内を出す。
 *
 * 案内はウィンドウごとに持ち、ヒントバーは案内を出し始めたのが最も新しいウィンドウのものを表示する。
 * ポップアップを閉じたときはシェルがそのウィンドウの案内を取り下げる(閉じても React はアンマウントされないため)。
 */

import { useEffect } from "react";
import { emit } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";

/** このウィンドウの案内を出す(すでに出していれば文言だけ差し替える)。空文字は取り下げ。 */
async function setHintbarText(text: string): Promise<void> {
  await emit("hintbar:set-text", { owner: getCurrentWindow().label, text });
}

/**
 * このウィンドウの案内として text を出す。閉じて隠れているあいだに文言が変わっても(言語の切り替えなど)出さない。
 */
export function useHintbarText(text: string): void {
  useEffect(() => {
    const appWindow = getCurrentWindow();
    void appWindow.isVisible()
      .then((visible) => (visible ? setHintbarText(text) : undefined))
      .catch(console.error);
  }, [text]);
  useEffect(() => () => {
    void setHintbarText("").catch(console.error);
  }, []);
}
