import { useCallback, useEffect, useRef, useState, type AnimationEvent } from "react";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";
import { getInitialLoadingReady, getTipsState, startGameFromTips, type TipsState } from "../../utils/ipc";
import { iconUrl } from "../hud/hudCommon";
import "./TipsWindow.css";

import tip1 from "../../assets/images/tips/tip_1.jpg";
import tip2 from "../../assets/images/tips/tip_2.jpg";
import tip3 from "../../assets/images/tips/tip_3.jpg";
import tip5 from "../../assets/images/tips/tip_5.jpg";
import tip6 from "../../assets/images/tips/tip_6.jpg";
import tip7 from "../../assets/images/tips/tip_7.jpg";
import tip8 from "../../assets/images/tips/tip_8.jpg";
import tip9 from "../../assets/images/tips/tip_9.jpg";
import tip10 from "../../assets/images/tips/tip_10.jpg";
import tip11 from "../../assets/images/tips/tip_11.jpg";
import tip12 from "../../assets/images/tips/tip_12.jpg";
import tip13 from "../../assets/images/tips/tip_13.jpg";
import tip14 from "../../assets/images/tips/tip_14.jpg";
import tip15 from "../../assets/images/tips/tip_15.jpg";
import tip16 from "../../assets/images/tips/tip_16.jpg";
import tip17 from "../../assets/images/tips/tip_17.jpg";
import tip18 from "../../assets/images/tips/tip_18.jpg";
import tip19 from "../../assets/images/tips/tip_19.jpg";
import tip20 from "../../assets/images/tips/tip_20.jpg";
import tip21 from "../../assets/images/tips/tip_21.jpg";
import tip22 from "../../assets/images/tips/tip_22.jpg";
import tip23 from "../../assets/images/tips/tip_23.jpg";
import tip24 from "../../assets/images/tips/tip_24.jpg";
import tip25 from "../../assets/images/tips/tip_25.jpg";
import tip26 from "../../assets/images/tips/tip_26.jpg";
import tip27 from "../../assets/images/tips/tip_27.jpg";
import tip28 from "../../assets/images/tips/tip_28.jpg";
import tip29 from "../../assets/images/tips/tip_29.jpg";
import tip30 from "../../assets/images/tips/tip_30.jpg";
import tip31 from "../../assets/images/tips/tip_31.jpg";
import tip32 from "../../assets/images/tips/tip_32.jpg";
import tip33 from "../../assets/images/tips/tip_33.jpg";
import tip34 from "../../assets/images/tips/tip_34.jpg";
import tip35 from "../../assets/images/tips/tip_35.jpg";
import tip36 from "../../assets/images/tips/tip_36.jpg";
import tip37 from "../../assets/images/tips/tip_37.jpg";
import tip38 from "../../assets/images/tips/tip_38.jpg";
import tip39 from "../../assets/images/tips/tip_39.jpg";
import tip40 from "../../assets/images/tips/tip_40.jpg";
import tip41 from "../../assets/images/tips/tip_41.jpg";
import tip42 from "../../assets/images/tips/tip_42.jpg";
import tip43 from "../../assets/images/tips/tip_43.jpg";
import tip44 from "../../assets/images/tips/tip_44.jpg";

type TipItem = {
  id: string;
  image?: string;
};

// 待ち時間に読めるよう、街で気づくことと市長が試せる工夫を一つの話に絞り、見出しや語り口に遊び心を持たせる。
const TIPS_LIST = [
  { id: "tip1", image: tip1 },
  { id: "tip2", image: tip2 },
  { id: "tip3", image: tip3 },
  { id: "tip5", image: tip5 },
  { id: "tip6", image: tip6 },
  { id: "tip7", image: tip7 },
  { id: "tip8", image: tip8 },
  { id: "tip9", image: tip9 },
  { id: "tip10", image: tip10 },
  { id: "tip11", image: tip11 },
  { id: "tip12", image: tip12 },
  { id: "tip13", image: tip13 },
  { id: "tip14", image: tip14 },
  { id: "tip15", image: tip15 },
  { id: "tip16", image: tip16 },
  { id: "tip17", image: tip17 },
  { id: "tip18", image: tip18 },
  { id: "tip19", image: tip19 },
  { id: "tip20", image: tip20 },
  { id: "tip21", image: tip21 },
  { id: "tip22", image: tip22 },
  { id: "tip23", image: tip23 },
  { id: "tip24", image: tip24 },
  { id: "tip25", image: tip25 },
  { id: "tip26", image: tip26 },
  { id: "tip27", image: tip27 },
  { id: "tip28", image: tip28 },
  { id: "tip29", image: tip29 },
  { id: "tip30", image: tip30 },
  { id: "tip31", image: tip31 },
  { id: "tip32", image: tip32 },
  { id: "tip33", image: tip33 },
  { id: "tip34", image: tip34 },
  { id: "tip35", image: tip35 },
  { id: "tip36", image: tip36 },
  { id: "tip37", image: tip37 },
  { id: "tip38", image: tip38 },
  { id: "tip39", image: tip39 },
  { id: "tip40", image: tip40 },
  { id: "tip41", image: tip41 },
  { id: "tip42", image: tip42 },
  { id: "tip43", image: tip43 },
  { id: "tip44", image: tip44 },
] as const satisfies readonly TipItem[];

type TipId = (typeof TIPS_LIST)[number]["id"];

// 初めて遊ぶ人に見せる Tips を見せる順に並べる。1周するまではロードをまたいで続きから出し、その間はリロードボタンを隠す。
const INTRO_TIP_IDS: TipId[] = [
  "tip44",
  "tip21",
  "tip14",
  "tip16",
  "tip31",
  "tip30",
  "tip25",
  "tip22",
  "tip1",
  "tip24",
  "tip19",
  "tip20",
  "tip40",
  "tip6",
  "tip11",
  "tip10",
];
/** ラインナップのうち表示済みの件数を保存する localStorage のキー。 */
const INTRO_SHOWN_KEY = "tips_intro_shown";

type ShownTip = { index: number; introPos: number | null };

/** 次に出す Tips。ラインナップを見せ終えるまではその続き、以降は今の Tips 以外から無作為に選ぶ。 */
function pickTip(currentIndex: number | null): ShownTip {
  const introPos = Number(localStorage.getItem(INTRO_SHOWN_KEY)) || 0;
  if (introPos < INTRO_TIP_IDS.length) {
    return { index: TIPS_LIST.findIndex((tip) => tip.id === INTRO_TIP_IDS[introPos]), introPos };
  }
  const index = currentIndex === null
    ? Math.floor(Math.random() * TIPS_LIST.length)
    : (currentIndex + 1 + Math.floor(Math.random() * (TIPS_LIST.length - 1))) % TIPS_LIST.length;
  return { index, introPos: null };
}

export function TipsWindow() {
  const { t } = useTranslation();
  const [visible, setVisible] = useState(false);
  const [shown, setShown] = useState<ShownTip | null>(null);
  const [fadePhase, setFadePhase] = useState<"visible" | "out" | "loading" | "in">("visible");
  const [ready, setReady] = useState(false);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState(false);
  const [autoSwitchResetKey, setAutoSwitchResetKey] = useState(0);
  const startButtonRef = useRef<HTMLButtonElement>(null);
  const lastShowSeqRef = useRef(0);
  const currentIndexRef = useRef<number | null>(null);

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
      const picked = pickTip(currentIndexRef.current);
      currentIndexRef.current = picked.index;
      setShown(picked);
      setFadePhase("visible");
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

  const handleReload = useCallback(() => {
    if (TIPS_LIST.length <= 1 || document.hidden) return;
    // Do not interrupt an active fade when automatic switching overlaps repeated clicks.
    setFadePhase((phase) => phase === "visible" ? "out" : phase);
  }, []);

  useEffect(() => {
    if (!visible) return;
    const timer = setInterval(handleReload, 30_000);
    return () => clearInterval(timer);
  }, [visible, handleReload, autoSwitchResetKey]);

  useEffect(() => {
    if (shown && shown.introPos !== null) localStorage.setItem(INTRO_SHOWN_KEY, String(shown.introPos + 1));
  }, [shown]);

  const handleReloadClick = () => {
    handleReload();
    setAutoSwitchResetKey((key) => key + 1);
  };

  const handleFadeEnd = (event: AnimationEvent<HTMLDivElement>) => {
    if (event.target !== event.currentTarget || !shown) return;
    if (fadePhase === "out") {
      const next = pickTip(shown.index);
      currentIndexRef.current = next.index;
      setShown(next);
      setFadePhase(TIPS_LIST[next.index].image ? "loading" : "in");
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

  if (!visible || !shown) return null;

  const currentTip = TIPS_LIST[shown.index];

  return (
    <div className="tips-window" data-tauri-drag-region>
      <div className="tips-header" data-tauri-drag-region>
        <span className="tips-fixed-label" data-tauri-drag-region>
          {t("tips.todaysTips")}
        </span>
      </div>

      <div
        className={`tips-content tips-content--${fadePhase}`}
        onAnimationEnd={handleFadeEnd}
        data-tauri-drag-region
      >
        {currentTip.image && (
          <img
            key={currentTip.id}
            className="tips-image rtl-mirror"
            src={currentTip.image}
            alt={currentTip.id}
            draggable={false}
            onLoad={handleImageReady}
            onError={handleImageReady}
          />
        )}
        <div className="tips-text-container" data-tauri-drag-region>
          <h2 className="tips-title" data-tauri-drag-region>
            {t(`tips.items.${currentTip.id}.title`)}
          </h2>
          <p className="tips-description" data-tauri-drag-region>
            {t(`tips.items.${currentTip.id}.description`)}
          </p>
        </div>
      </div>

      <div className="tips-footer">
        {shown.introPos === null && (
          <button
            type="button"
            className="tips-reload-btn"
            onClick={handleReloadClick}
            title="別のTipsを表示"
          >
            <img src={iconUrl("tray_reload.png")} alt="Reload" className="tips-reload-icon" draggable={false} />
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
              <span className="tips-loading-spinner" aria-hidden="true" />
              <span className="tips-loading-text">{t("tips.nowLoading")}</span>
            </span>
          )}
        </div>
      </div>
    </div>
  );
}
