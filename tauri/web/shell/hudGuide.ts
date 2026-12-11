/**
 * First-time guide to the cockpit and icon panel (port of `src-tauri/src/hud_guide.rs`).
 * The development map page does not create this window, so it never shows the guide.
 */
import { emit, emitTo } from "./events";
import * as host from "./host";
import { loadSettings, saveSettings } from "./settings";
import { state } from "./state";

export const LABEL = "hud-guide";
const STARTUP_WINDOW_TYPES = ["development_notice", "scenario_start", "mayor_office_letter"];

export type GuideRect = { x: number; y: number; width: number; height: number };

export function createHudGuideWindow(url: string): void {
  host.createWindow(LABEL, { url, placement: host.monitor(), visible: false, title: "Guide" });
}

export function armHudGuide(): void {
  if (host.hasWindow(LABEL) && !loadSettings().hud_guide_presented) state.hudGuide = "waiting";
}

export function startHudGuideIfDue(): void {
  if (state.hudGuide !== "waiting") return;
  if ([...state.openWindows.values()].some((w) => !w.hidden && STARTUP_WINDOW_TYPES.includes(w.windowType))) return;
  state.hudGuide = "showing";
  emit("hud-guide:active", true);
  host.place(LABEL, host.monitor());
  host.show(LABEL);
  host.focus(LABEL);
}

export function closeHudGuide(): void {
  const wasShowing = state.hudGuide === "showing";
  state.hudGuide = "idle";
  host.hide(LABEL);
  if (wasShowing) emit("hud-guide:active", false);
}

export function finishHudGuide(): void {
  if (state.hudGuide !== "showing") return;
  saveSettings({ ...loadSettings(), hud_guide_presented: true });
  closeHudGuide();
}

/** Convert the caller iframe's CSS pixels to the overlay's. */
export function reportHudGuideTarget(caller: string, page: number, rect: GuideRect | null): void {
  const from = host.rect(caller), to = host.rect(LABEL);
  const converted = rect && from && to ? { ...rect, x: from.x + rect.x - to.x, y: from.y + rect.y - to.y } : null;
  emitTo(LABEL, "hud-guide:target", { page, rect: converted });
}
