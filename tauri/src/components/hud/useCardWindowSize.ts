/**
 * カード型のHUD窓(市民の声・エポック結果)の寸法を Rust へ知らせる
 *
 * カードがあるあいだは実測した寸法を、無いときは 0×0 を command で送る。透明な余白も Unity のクリックを奪うので、
 * 窓はカードと同じ大きさに保つ。文字の寸法で高さが小数になるため、デバイスピクセル単位に切り上げる。
 * 窓がわずかでも小さいとページのスクロールバーが出て、カードの右端と下端を隠す。
 */
import { useEffect, type RefObject } from "react";
import { invoke } from "@tauri-apps/api/core";

function ceilToDevicePixel(length: number): number {
  const ratio = window.devicePixelRatio || 1;
  return Math.ceil(length * ratio) / ratio;
}

export function useCardWindowSize(command: string, panelRef: RefObject<HTMLElement | null>, shown: boolean) {
  useEffect(() => {
    const element = panelRef.current;
    if (!shown || !element) {
      void invoke(command, { width: 0, height: 0 }).catch(console.error);
      return;
    }
    let lastSent = { width: 0, height: 0 };
    const observer = new ResizeObserver(() => {
      const rect = element.getBoundingClientRect();
      const width = ceilToDevicePixel(rect.width);
      const height = ceilToDevicePixel(rect.height);
      if (width <= 0 || height <= 0 || (width === lastSent.width && height === lastSent.height)) return;
      lastSent = { width, height };
      void invoke(command, { width, height }).catch(console.error);
    });
    observer.observe(element);
    return () => observer.disconnect();
  }, [command, panelRef, shown]);
}
