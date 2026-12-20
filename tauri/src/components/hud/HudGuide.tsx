/**
 * Overlay for the first-time guide to the cockpit, icon panel, and display tray, and for window help
 *
 * Fills the HUD monitor with a dark overlay. Pages without a target appear as a centered card without a cutout;
 * targeted pages open a circular hole around the buttons and place a bubble on the side facing the screen center.
 * The window takes every click, so nothing underneath can be operated during the guide. Pages whose buttons the
 * HUD does not show are skipped. A window's help appears as a centered card when the guide is not running, with the
 * explained window showing through the hole.
 */
import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties } from "react";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";
import { HUD_GUIDE_ACTIVE, HUD_GUIDE_LOCATE, HUD_GUIDE_TARGET, type HudGuideRect } from "./useHudGuide";
import { WindowHelp } from "../help/WindowHelp";
import { closeWindowHelp, useWindowHelp, type WindowHelpState } from "../help/windowHelp";
import { IPC_EVENT_WORLD_CONFIRM_KEY } from "../../utils/ipc";
import "../common/InfoDialogWindow.css";
import "./HudGuide.css";

type Page =
  | { text: string }
  | { window: "cockpit" | "icon-panel" | "display-tray"; targets: string[]; text: string };

const PAGES: Page[] = [
  { text: "welcome" },
  { window: "cockpit", targets: ["hud.epochExtend", "hud.epochClock", "hud.execute"], text: "turnSystem" },
  { window: "cockpit", targets: ["hud.epochExtend", "hud.epochClock", "hud.execute"], text: "turnAdvance" },
  { window: "cockpit", targets: ["hud.epochExtend", "hud.epochClock"], text: "turnTimer" },
  { window: "cockpit", targets: ["hud.epochExtend", "hud.epochClock"], text: "turnTimerControl" },
  { window: "cockpit", targets: ["hud.execute"], text: "turnExecute" },
  { window: "cockpit", targets: ["hud.execute"], text: "turnExecuteActions" },
  { window: "cockpit", targets: ["hud.visibility"], text: "display" },
  { window: "cockpit", targets: ["hud.map"], text: "map" },
  { window: "cockpit", targets: ["hud.citizen_list"], text: "tracking" },
  { window: "cockpit", targets: ["hud.bulldozer"], text: "bulldozer" },
  { window: "cockpit", targets: ["hud.bulldozer"], text: "bulldozerLimits" },
  { window: "cockpit", targets: ["hud.publicServices"], text: "services" },
  { window: "cockpit", targets: ["hud.date"], text: "date" },
  { window: "cockpit", targets: ["hud.climate"], text: "climate" },
  { window: "cockpit", targets: ["hud.climate"], text: "climateEffects" },
  { window: "cockpit", targets: ["hud.score"], text: "score" },
  { window: "cockpit", targets: ["hud.budget"], text: "budget" },
  { window: "cockpit", targets: ["hud.budget"], text: "budgetShortage" },
  { window: "cockpit", targets: ["hud.budget"], text: "budgetSurplus" },
  { window: "cockpit", targets: ["hud.notifications"], text: "notifications" },
  { window: "cockpit", targets: ["hud.notifications"], text: "notificationActions" },
  { window: "icon-panel", targets: ["hud.grading"], text: "grading" },
  { window: "icon-panel", targets: ["hud.road"], text: "road" },
  { window: "icon-panel", targets: ["hud.land"], text: "land" },
  { window: "icon-panel", targets: ["hud.district"], text: "district" },
  { window: "icon-panel", targets: ["hud.construction"], text: "construction" },
  { window: "icon-panel", targets: ["hud.construction"], text: "constructionPublic" },
  { window: "icon-panel", targets: ["hud.transport"], text: "transport" },
  { window: "icon-panel", targets: ["hud.prop_placement"], text: "propPlacement" },
  { window: "icon-panel", targets: ["hud.city_development"], text: "cityDevelopment" },
  { window: "icon-panel", targets: ["hud.city_development"], text: "cityDevelopmentAuto" },
  { window: "icon-panel", targets: ["hud.construction_projects"], text: "constructionProjects" },
  { window: "icon-panel", targets: ["hud.regulation"], text: "regulation" },
  { window: "icon-panel", targets: ["hud.stat"], text: "stat" },
  { window: "display-tray", targets: ["hud.displayTray"], text: "displayTray" },
];

/** The hole is much larger than the buttons; its position only needs to be roughly right. */
const HOLE_MARGIN = 24;
const BUBBLE_GAP = 16;
const SCREEN_MARGIN = 8;
/** Radius of the window help hole for left-docked windows, as a multiple of the screen height. */
const LEFT_DOCKED_HOLE_RADIUS = 1.25;

type Hole = { x: number; y: number; r: number };
type Side = "left" | "right" | "above" | "below";

function holeAround({ x, y, width, height }: HudGuideRect): Hole {
  return { x: x + width / 2, y: y + height / 2, r: Math.hypot(width, height) / 2 + HOLE_MARGIN };
}

/**
 * Window help shows the explained window through the hole. A left-docked window gets a hole 2.5 times the screen height
 * across, centered far off the left edge with its rim just clearing the window's right corners; other windows get a
 * hole around the window.
 */
function windowHelpHole({ rect, left_docked }: WindowHelpState): Hole | null {
  if (!rect) return null;
  if (!left_docked) return holeAround(rect);
  const r = window.innerHeight * LEFT_DOCKED_HOLE_RADIUS, y = window.innerHeight / 2;
  const dy = Math.min(r, Math.max(Math.abs(rect.y - y), Math.abs(rect.y + rect.height - y)));
  return { x: rect.x + rect.width + HOLE_MARGIN - Math.sqrt(r * r - dy * dy), y, r };
}

function holeStyle(hole: Hole | null): CSSProperties | undefined {
  if (!hole) return undefined;
  return { "--hud-guide-x": `${hole.x}px`, "--hud-guide-y": `${hole.y}px`, "--hud-guide-r": `${hole.r}px` } as CSSProperties;
}

/** Place the bubble beside the hole, on the side facing the screen center, kept on screen. */
function placeBubble(hole: Hole, width: number, height: number): { x: number; y: number; side: Side } {
  const screenWidth = window.innerWidth, screenHeight = window.innerHeight;
  const dx = screenWidth / 2 - hole.x, dy = screenHeight / 2 - hole.y;
  const horizontal = Math.abs(dx) / screenWidth > Math.abs(dy) / screenHeight;
  const side: Side = horizontal ? (dx > 0 ? "right" : "left") : (dy > 0 ? "below" : "above");
  const offset = hole.r + BUBBLE_GAP;
  const x = side === "right" ? hole.x + offset : side === "left" ? hole.x - offset - width : hole.x - width / 2;
  const y = side === "below" ? hole.y + offset : side === "above" ? hole.y - offset - height : hole.y - height / 2;
  const clamp = (value: number, size: number, screen: number) => Math.min(Math.max(value, SCREEN_MARGIN), screen - size - SCREEN_MARGIN);
  return { x: clamp(x, width, screenWidth), y: clamp(y, height, screenHeight), side };
}

function finish() {
  void invoke("finish_hud_guide").catch(console.error);
}

/** Show the page at `from + step`, or finish past the end. */
function move(from: number, step: 1 | -1, setIndex: (index: number) => void) {
  const next = from + step;
  if (next < 0) return;
  if (next >= PAGES.length) { finish(); return; }
  setIndex(next);
}

export function HudGuide() {
  const { t } = useTranslation();
  const [index, setIndex] = useState<number | null>(null);
  const [hole, setHole] = useState<Hole | null>(null);
  const [bubble, setBubble] = useState<{ x: number; y: number; side: Side } | null>(null);
  const bubbleRef = useRef<HTMLDivElement>(null);
  const nextButtonRef = useRef<HTMLButtonElement>(null);
  const indexRef = useRef<number | null>(null);
  const stepRef = useRef<1 | -1>(1);
  const help = useWindowHelp();
  indexRef.current = index;
  const page = index === null ? null : PAGES[index];

  useEffect(() => {
    let disposed = false;
    let stop: (() => void) | undefined;
    void listen<boolean>(HUD_GUIDE_ACTIVE, ({ payload }) => {
      stepRef.current = 1;
      setIndex(payload ? 0 : null);
    }).then((fn) => {
      if (disposed) { fn(); return; }
      stop = fn;
      void invoke<boolean>("hud_guide_active").then((active) => { if (!disposed && active) setIndex((i) => i ?? 0); });
    });
    return () => { disposed = true; stop?.(); };
  }, []);

  useEffect(() => {
    if (index === null) return;
    setHole(null);
    setBubble(null);
    const current = PAGES[index];
    if (!("window" in current)) return;
    let disposed = false;
    let stop: (() => void) | undefined;
    void listen<{ page: number; rect: HudGuideRect | null }>(HUD_GUIDE_TARGET, ({ payload }) => {
      if (payload.page !== index) return;
      if (!payload.rect) { move(index, stepRef.current, setIndex); return; }
      setHole(holeAround(payload.rect));
    }).then((fn) => {
      if (disposed) { fn(); return; }
      stop = fn;
      void emit(HUD_GUIDE_LOCATE, { page: index, window: current.window, targets: current.targets });
    });
    return () => { disposed = true; stop?.(); };
  }, [index]);

  useLayoutEffect(() => {
    const element = bubbleRef.current;
    if (!hole || !element) return;
    const { width, height } = element.getBoundingClientRect();
    setBubble(placeBubble(hole, width, height));
  }, [hole, page]);

  // Advance on Enter/Space (and Unity's confirm key) and go back on Backspace, without altering button appearance.
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.isComposing || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
      if (event.key === "Enter" || event.key === " ") {
        if (event.target instanceof Element && event.target.closest(".hud-guide-skip")) return;
        const button = nextButtonRef.current;
        if (!button) return;
        event.preventDefault();
        if (!event.repeat) button.click();
        return;
      }
      if (event.key === "Backspace") {
        const current = indexRef.current;
        if (current === null || !nextButtonRef.current) return;
        event.preventDefault();
        if (!event.repeat && current > 0) {
          stepRef.current = -1;
          move(current, -1, setIndex);
        }
      }
    };
    window.addEventListener("keydown", onKeyDown, true);
    let disposed = false;
    let stop: (() => void) | undefined;
    void listen(IPC_EVENT_WORLD_CONFIRM_KEY, () => {
      nextButtonRef.current?.click();
    }).then((fn) => {
      if (disposed) { fn(); return; }
      stop = fn;
    });
    return () => {
      disposed = true;
      window.removeEventListener("keydown", onKeyDown, true);
      stop?.();
    };
  }, []);

  if (index === null || !page) {
    if (help === null) return null;
    return (
      <div className="hud-guide" style={holeStyle(windowHelpHole(help))}>
        <div className="hud-guide-bubble hud-guide-bubble--center hud-guide-bubble--wide">
          <WindowHelp target={help.target} />
          <div className="hud-guide-actions">
            <button ref={nextButtonRef} className="info-dialog-button" type="button" onClick={() => void closeWindowHelp().catch(console.error)}>
              {t("common.ok")}
            </button>
          </div>
        </div>
      </div>
    );
  }
  const centered = !("window" in page);
  return (
    <div className="hud-guide" style={holeStyle(hole)}>
      <button className="hud-guide-skip" type="button" onClick={finish}>
        {t("tutorial.hudGuideSkip")}
      </button>
      {(centered || hole) && (
        <div
          ref={bubbleRef}
          className={centered ? "hud-guide-bubble hud-guide-bubble--center" : "hud-guide-bubble"}
          data-side={centered ? undefined : bubble?.side}
          style={centered ? undefined : bubble ? { left: bubble.x, top: bubble.y } : { visibility: "hidden" }}
        >
          <p className="hud-guide-text">{t(`tutorial.hudGuide.${page.text}`)}</p>
          <div className="hud-guide-actions">
            <button
              ref={nextButtonRef}
              className="info-dialog-button"
              type="button"
              onClick={() => { stepRef.current = 1; move(index, 1, setIndex); }}
            >
              {t(index + 1 < PAGES.length ? "common.next" : "common.ok")}
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
