import { useCallback, useEffect, useRef, useState, type AnimationEvent, type CSSProperties } from "react";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";
import { getInitialLoadingReady, getTipsState, startGameFromTips, type TipsState } from "../../utils/ipc";
import { iconUrl } from "../hud/hudCommon";
import "./TipsWindow.css";

/** Optional images placed at `assets/images/tips/<tip ID>.jpg`. Tips without one show only text. */
const tipImages = import.meta.glob<string>("../../assets/images/tips/*.jpg", { eager: true, import: "default" });

/*
 * Tips about real cityscapes. Text lives in `tips.items.<ID>` of tutorial.json. Categories only organize this source and
 * are not shown to players.
 *
 * Titles are plain names. Each description covers one topic for readers who have never been to the country: where and what
 * the place is, the unusual sight, its direct cause, then the background.
 */

/** Skylines and building heights. */
const SKYLINE_TIPS = [
  "hongKong",
  "kowloon",
  "paris",
  "london",
  "newYork",
  "washingtonDc",
  "vancouver",
  "kyoto",
  "fukuoka",
  "shanghai",
  "frankfurt",
  "auckland",
];

/** Streets and city blocks. */
const STREET_TIPS = [
  "barcelona",
  "sanFrancisco",
  "tokyoMainRoads",
  "tokyoWoodenDistricts",
  "shutoExpressway",
  "houston",
  "usDowntownParking",
  "tverskayaStreet",
  "fez",
  "hanoi",
  "hoChiMinhCity",
];

/** Housing. */
const HOUSING_TIPS = [
  "shenzhen",
  "chinaHousingEstates",
  "singapore",
  "gangnam",
  "sovietHousing",
  "rioDeJaneiro",
  "istanbul",
  "ulaanbaatar",
  "kibera",
];

/** Terrain and water. */
const TERRAIN_TIPS = [
  "chongqing",
  "laPaz",
  "mexicoCity",
  "amsterdam",
  "chicago",
  "tehran",
  "shibam",
  "yazd",
];

/** Boundaries and history. */
const HISTORY_TIPS = [
  "lasVegas",
  "berlin",
  "londonGreenBelt",
  "japanUtilityPoles",
  "districtSix",
  "bucharest",
];

/** Buildings shaped by the circumstances of their city. */
const BUILDING_TIPS = [
  "vancouverHouse",
  "whittier",
  "gateTower",
  "citigroupCenter",
  "lizibaStation",
  "leinsterGardens",
  "torontoSubstations",
  "sembaCenter",
  "newShimbashi",
  "shirahigeHigashi",
  "ohashiJunction",
  "tokyoStation",
  "tokyoSkytree",
  "hessTriangle",
  "berlinWallTreehouse",
  "baarle",
  "kowloonWalledCity",
  "ponteCity",
  "torreDavid",
  "sathornUnique",
];

/** Failures and miscalculations. */
const FAILURE_TIPS = [
  "johannesburg",
  "lasVegasTunnels",
  "seoulBanjiha",
  "detroit",
  "pruittIgoe",
  "bijlmermeer",
  "parisBanlieue",
  "southBronx",
  "mumbai",
  "cairoCityOfTheDead",
  "hongKongSubdividedFlats",
  "jakarta",
  "newOrleans",
  "venice",
  "ordos",
  "forestCity",
  "californiaCity",
  "centralia",
  "moynaq",
  "mirabel",
  "hopewell",
  "yuzawa",
  "yubari",
  "sakishima",
  "odaiba",
];

/** Planned cities. */
const PLANNED_CITY_TIPS = [
  "naypyidaw",
  "canberra",
  "brasilia",
  "chandigarh",
  "astana",
  "abuja",
  "sejong",
  "egyptNewCapital",
  "saintPetersburg",
  "palmanova",
  "karlsruhe",
  "jaipur",
  "savannah",
  "saltLakeCity",
  "miltonKeynes",
  "nowaHuta",
  "laGrandeMotte",
  "masdarCity",
  "fordlandia",
];

const TIP_IDS = [
  ...SKYLINE_TIPS,
  ...STREET_TIPS,
  ...HOUSING_TIPS,
  ...TERRAIN_TIPS,
  ...HISTORY_TIPS,
  ...BUILDING_TIPS,
  ...FAILURE_TIPS,
  ...PLANNED_CITY_TIPS,
];

function tipImage(id: string): string | undefined {
  return tipImages[`../../assets/images/tips/${id}.jpg`];
}

/** Pick a random tip other than the current one. */
function pickTip(currentId: string | null): string {
  const candidates = TIP_IDS.filter((id) => id !== currentId);
  return candidates[Math.floor(Math.random() * candidates.length)];
}

/** Time the loading indicator is shown alone, so players recognize the loading screen before reading. */
const TIP_DELAY_MS = 1800;

/**
 * Buildings of the loading skyline, left to right, in a 168x44 view box whose bottom edge is the ground. Outlines extend below
 * the ground so the overshoot of the rise never shows their base. `windows` is [x, top row y, width, rows].
 */
const SKYLINE_BUILDINGS: { outline: string; windows: [number, number, number, number] }[] = [
  { outline: "M3 54V32L11 25L19 32V54", windows: [8, 36, 7, 1] },
  { outline: "M23 54V19H39V54", windows: [27, 24, 9, 4] },
  { outline: "M43 54V12H47V7H55V12H59V54M51 7V1", windows: [47, 17, 9, 5] },
  { outline: "M63 54V27H81V54", windows: [67, 32, 11, 2] },
  { outline: "M85 54V14L97 8V54", windows: [88, 19, 7, 5] },
  { outline: "M101 54V23H105V19H113V23H117V54", windows: [105, 28, 9, 3] },
  { outline: "M121 54V5H133V54", windows: [124, 10, 7, 6] },
  { outline: "M137 54V24H151V54", windows: [140, 29, 9, 3] },
  { outline: "M154 54V34L160 29L166 34V54", windows: [159, 37, 3, 1] },
];

/** Buildings rise one after another, light their windows from the bottom, then sink again. Timing is in the CSS. */
function LoadingSkyline() {
  return (
    <svg className="tips-skyline" viewBox="0 0 168 44" aria-hidden="true">
      {SKYLINE_BUILDINGS.map(({ outline, windows: [x, top, width, rows] }, index) => (
        <g key={outline} className="tips-skyline-building" style={{ "--building": index } as CSSProperties}>
          <path className="tips-skyline-outline" d={outline} />
          {Array.from({ length: rows }, (_, row) => (
            <line
              key={row}
              className="tips-skyline-windows"
              style={{ "--floor": rows - 1 - row } as CSSProperties}
              x1={x}
              x2={x + width}
              y1={top + row * 5}
              y2={top + row * 5}
            />
          ))}
        </g>
      ))}
      <line className="tips-skyline-ground" x1={0} x2={168} y1={43.25} y2={43.25} />
    </svg>
  );
}

export function TipsWindow() {
  const { t } = useTranslation();
  const [visible, setVisible] = useState(false);
  const [shownId, setShownId] = useState<string | null>(null);
  const [fadePhase, setFadePhase] = useState<"waiting" | "visible" | "out" | "loading" | "in">("waiting");
  const [ready, setReady] = useState(false);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState(false);
  const [autoSwitchResetKey, setAutoSwitchResetKey] = useState(0);
  const startButtonRef = useRef<HTMLButtonElement>(null);
  const lastShowSeqRef = useRef(0);
  const currentIdRef = useRef<string | null>(null);

  const applyTipsState = useCallback((next: TipsState) => {
    if (!next.visible) {
      setVisible(false);
      setReady(false);
      setStarting(false);
      setError(false);
      return;
    }
    setVisible(true);
    setReady(next.ready);
    if (next.showSeq !== lastShowSeqRef.current) {
      lastShowSeqRef.current = next.showSeq;
      currentIdRef.current = pickTip(currentIdRef.current);
      setShownId(currentIdRef.current);
      setFadePhase("waiting");
      setStarting(false);
      setError(false);
      setAutoSwitchResetKey((key) => key + 1);
    }
  }, []);

  // Subscribe to persistent window visibility updates and catch up if opened before mount finished.
  useEffect(() => {
    let disposed = false;
    let received = false;
    const listener = getCurrentWindow().listen<TipsState>("tips:state", ({ payload }) => {
      received = true;
      if (!disposed) applyTipsState(payload);
    });
    void listener.then(() => getTipsState()).then((current) => {
      if (!disposed && !received) applyTipsState(current);
    }).catch((e) => {
      console.error("Failed to read tips state:", e);
    });
    return () => {
      disposed = true;
      void listener.then((unlisten) => unlisten());
    };
  }, [applyTipsState]);

  useEffect(() => {
    if (!visible || fadePhase !== "waiting") return;
    const timer = setTimeout(() => setFadePhase("in"), TIP_DELAY_MS);
    return () => clearTimeout(timer);
  }, [visible, fadePhase]);

  const handleReload = useCallback(() => {
    if (document.hidden) return;
    // Do not interrupt an active fade when automatic switching overlaps repeated clicks.
    setFadePhase((phase) => phase === "visible" ? "out" : phase);
  }, []);

  useEffect(() => {
    if (!visible) return;
    const timer = setInterval(handleReload, 30_000);
    return () => clearInterval(timer);
  }, [visible, handleReload, autoSwitchResetKey]);

  const handleReloadClick = () => {
    handleReload();
    setAutoSwitchResetKey((key) => key + 1);
  };

  const handleFadeEnd = (event: AnimationEvent<HTMLDivElement>) => {
    if (event.target !== event.currentTarget) return;
    if (fadePhase === "out") {
      const next = pickTip(currentIdRef.current);
      currentIdRef.current = next;
      setShownId(next);
      setFadePhase(tipImage(next) ? "loading" : "in");
    } else if (fadePhase === "in") {
      setFadePhase("visible");
    }
  };

  const handleImageReady = () => {
    // Fading in before the image loads would make only the background appear abruptly midway.
    setFadePhase((phase) => phase === "loading" ? "in" : phase);
  };

  // Keep checking whether rendering is ready while visible so the Start button appears.
  useEffect(() => {
    if (!visible) return;
    let disposed = false;
    let timer: ReturnType<typeof setTimeout>;
    const refresh = async () => {
      try {
        const value = await getInitialLoadingReady();
        if (!disposed) setReady(value);
      } catch (e) {
        console.error("Failed to read loading state:", e);
      } finally {
        if (!disposed) timer = setTimeout(refresh, 300);
      }
    };
    void refresh();
    return () => { disposed = true; clearTimeout(timer); };
  }, [visible]);

  const handleStart = async () => {
    if (!ready || starting) return;
    setStarting(true);
    setError(false);
    try {
      await startGameFromTips();
    } catch (e) {
      console.error("Failed to start game:", e);
      setError(true);
      setStarting(false);
    }
  };

  // Start on Enter or Space once ready while visible, capturing so a previously focused reload button does not fire instead.
  useEffect(() => {
    if (!visible) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.key !== "Enter" && event.key !== " ") || event.isComposing || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
      const button = startButtonRef.current;
      if (!button || button.closest("[inert]")) return;
      event.preventDefault();
      if (!event.repeat) button.click();
    };
    window.addEventListener("keydown", onKeyDown, true);
    return () => window.removeEventListener("keydown", onKeyDown, true);
  }, [visible]);

  if (!visible || !shownId) return null;

  const image = tipImage(shownId);

  return (
    <div className="tips-window" data-tauri-drag-region>
      <div
        className={`tips-content tips-content--${fadePhase}`}
        onAnimationEnd={handleFadeEnd}
        data-tauri-drag-region
      >
        {image && (
          <img
            key={shownId}
            className="tips-image"
            src={image}
            alt={shownId}
            draggable={false}
            onLoad={handleImageReady}
            onError={handleImageReady}
          />
        )}
        <span className="tips-heading" data-tauri-drag-region>
          {t("tips.heading")}
        </span>
        <div className="tips-text-container" data-tauri-drag-region>
          <h2 className="tips-title" data-tauri-drag-region>
            {t(`tips.items.${shownId}.title`)}
          </h2>
          <p className="tips-description" data-tauri-drag-region>
            {t(`tips.items.${shownId}.description`)}
          </p>
        </div>
      </div>

      <div className="tips-footer">
        {fadePhase !== "waiting" && (
          <button
            type="button"
            className="tips-reload-btn"
            onClick={handleReloadClick}
            title={t("tips.showAnother")}
          >
            <img src={iconUrl("tray_reload.png")} alt="" className="tips-reload-icon" draggable={false} />
          </button>
        )}
        <div className="tips-footer-right">
          {error && <span role="alert">{t("tips.startError")}</span>}
          {ready ? (
            <button ref={startButtonRef} className="tips-btn tips-btn--primary" onClick={handleStart} disabled={starting} type="button">
              {t("tips.startGame")}
            </button>
          ) : (
            <span className="tips-loading" role="status" aria-live="polite">
              <LoadingSkyline />
              {t("tips.nowLoading")}
            </span>
          )}
        </div>
      </div>
    </div>
  );
}
