/**
 * First-time guide to the cockpit and icon panel (overlay window `hud-guide`, shown by `hud_guide.rs`).
 *
 * The overlay asks the HUD window that holds a page's buttons where they are (`hud-guide:locate`); that window
 * reports their area in its own CSS pixels and Rust converts it to the overlay's (`hud-guide:target`).
 */
import { useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { findGuideTargets } from "../../tutorial/dom";

export const HUD_GUIDE_ACTIVE = "hud-guide:active";
export const HUD_GUIDE_LOCATE = "hud-guide:locate";
export const HUD_GUIDE_TARGET = "hud-guide:target";

export type HudGuideLocate = { page: number; window: string; targets: string[] };
export type HudGuideRect = { x: number; y: number; width: number; height: number };

/** Whether the guide is showing. null until the shell answers. */
export function useHudGuideActive(): boolean | null {
  const [active, setActive] = useState<boolean | null>(null);
  useEffect(() => {
    let disposed = false, heard = false;
    let stop: (() => void) | undefined;
    void listen<boolean>(HUD_GUIDE_ACTIVE, ({ payload }) => { heard = true; setActive(payload); }).then((fn) => {
      if (disposed) { fn(); return; }
      stop = fn;
      void invoke<boolean>("hud_guide_active")
        .then((value) => { if (!disposed && !heard) setActive(value); })
        .catch(console.error);
    });
    return () => { disposed = true; stop?.(); };
  }, []);
  return active;
}

function reportTarget(payload: HudGuideLocate) {
  const rects = payload.targets.flatMap((name) => findGuideTargets(name))
    .map((element) => element.getBoundingClientRect())
    .filter((r) => r.width > 0 && r.height > 0);
  let rect: HudGuideRect | null = null;
  if (rects.length > 0) {
    const left = Math.min(...rects.map((r) => r.left)), top = Math.min(...rects.map((r) => r.top));
    const right = Math.max(...rects.map((r) => r.right)), bottom = Math.max(...rects.map((r) => r.bottom));
    rect = { x: left, y: top, width: right - left, height: bottom - top };
  }
  void invoke("report_hud_guide_target", { page: payload.page, rect }).catch(console.error);
}

/**
 * Report the area around this window's explained buttons, or null when it does not show them.
 * Wait until the HUD has rendered and submitted its initial resize after becoming visible; answering earlier
 * would report null for an empty DOM or use pre-resize window coordinates.
 */
export function useHudGuideTarget(visible: boolean) {
  const readyRef = useRef(false);
  const pendingRef = useRef<HudGuideLocate | null>(null);

  useEffect(() => {
    if (!visible) {
      readyRef.current = false;
      pendingRef.current = null;
      return;
    }
    // Two animation frames wait past the first frame's ResizeObserver callback (resize_cockpit / resize_icon_panel).
    let secondFrame = 0;
    const firstFrame = window.requestAnimationFrame(() => {
      secondFrame = window.requestAnimationFrame(() => {
        readyRef.current = true;
        const pending = pendingRef.current;
        pendingRef.current = null;
        if (pending) reportTarget(pending);
      });
    });
    return () => {
      window.cancelAnimationFrame(firstFrame);
      window.cancelAnimationFrame(secondFrame);
    };
  }, [visible]);

  useEffect(() => {
    const label = getCurrentWindow().label;
    let disposed = false;
    let stop: (() => void) | undefined;
    void listen<HudGuideLocate>(HUD_GUIDE_LOCATE, ({ payload }) => {
      if (payload.window !== label) return;
      if (!readyRef.current) {
        pendingRef.current = payload;
        return;
      }
      reportTarget(payload);
    }).then((fn) => { if (disposed) fn(); else stop = fn; });
    return () => { disposed = true; stop?.(); };
  }, []);
}
