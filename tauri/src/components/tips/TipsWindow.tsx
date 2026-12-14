import { useCallback, useEffect, useRef, useState, type AnimationEvent, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { getInitialLoadingReady, startGameFromTips } from "../../utils/ipc";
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

/** 初回のロードで Tips の代わりに見せる必須研修のページ。よくある都市開発ゲームに慣れた人が戸惑う前提を先に伝える。 */
const TRAINING_PAGES = ["turnBased", "permanent", "moneyConserved"] as const;
/** 必須研修からゲームを開始したかを保存する localStorage のキー。 */
const TRAINING_DONE_KEY = "tips_training_done";

type FooterEnd = (canStart: boolean) => ReactNode;

export function TipsWindow() {
  const { t } = useTranslation();
  const [training] = useState(() => localStorage.getItem(TRAINING_DONE_KEY) === null);
  const [ready, setReady] = useState(false);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState(false);
  const startButtonRef = useRef<HTMLButtonElement>(null);

  // Keep checking whether rendering is ready so the Start button appears.
  useEffect(() => {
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
  }, []);

  const handleStart = async () => {
    if (!ready || starting) return;
    setStarting(true);
    setError(false);
    localStorage.setItem(TRAINING_DONE_KEY, "1");
    try {
      await startGameFromTips();
    } catch (e) {
      console.error("Failed to start game:", e);
      setError(true);
      setStarting(false);
    }
  };

  // Start on Enter or Space once ready, capturing so a previously focused reload button does not fire instead.
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.key !== "Enter" && event.key !== " ") || event.isComposing || event.altKey || event.ctrlKey || event.shiftKey || event.metaKey) return;
      const button = startButtonRef.current;
      if (!button || button.closest("[inert]")) return;
      event.preventDefault();
      if (!event.repeat) button.click();
    };
    window.addEventListener("keydown", onKeyDown, true);
    return () => window.removeEventListener("keydown", onKeyDown, true);
  }, []);

  /** 読み込み中はどのページでも Now Loading を出し、読み込み後は開始できるページだけ開始ボタンを出す。 */
  const footerEnd: FooterEnd = (canStart) => (
    <div className="tips-footer-right">
      {error && <span role="alert">{t("tips.startError")}</span>}
      {!ready ? (
        <span className="tips-loading" role="status" aria-live="polite">
          <span className="tips-loading-spinner" aria-hidden="true" />
          <span className="tips-loading-text">{t("tips.nowLoading")}</span>
        </span>
      ) : canStart && (
        <button ref={startButtonRef} className="tips-btn tips-btn--primary" onClick={handleStart} disabled={starting} type="button">
          {t("tips.startGame")}
        </button>
      )}
    </div>
  );

  return (
    <div className="tips-window" data-tauri-drag-region>
      <div className="tips-header" data-tauri-drag-region>
        <span className="tips-fixed-label" data-tauri-drag-region>
          {t(training ? "tips.training.label" : "tips.todaysTips")}
        </span>
      </div>
      {training ? <TrainingPages footerEnd={footerEnd} /> : <TipsCarousel footerEnd={footerEnd} />}
    </div>
  );
}

/** 必須研修。プレイヤーが自分でページをめくり、最後のページでだけゲームを開始できる。 */
function TrainingPages({ footerEnd }: { footerEnd: FooterEnd }) {
  const { t } = useTranslation();
  const [page, setPage] = useState(0);
  const lastPage = TRAINING_PAGES.length - 1;
  const pageId = TRAINING_PAGES[page];

  return (
    <>
      <div className="tips-content" data-tauri-drag-region>
        <div className="tips-text-container" data-tauri-drag-region>
          <h2 className="tips-title" data-tauri-drag-region>
            {t(`tips.training.pages.${pageId}.title`)}
          </h2>
          <p className="tips-description" data-tauri-drag-region>
            {t(`tips.training.pages.${pageId}.description`)}
          </p>
        </div>
      </div>

      <div className="tips-footer">
        <div className="tips-pager">
          <button type="button" className="tips-btn tips-btn--secondary" onClick={() => setPage(page - 1)} disabled={page === 0}>
            {t("tips.training.prev")}
          </button>
          <span className="tips-page-count">{page + 1} / {TRAINING_PAGES.length}</span>
          <button type="button" className="tips-btn tips-btn--secondary" onClick={() => setPage(page + 1)} disabled={page === lastPage}>
            {t("common.next")}
          </button>
        </div>
        {footerEnd(page === lastPage)}
      </div>
    </>
  );
}

/** 2回目以降のロードで見せる Tips。一定時間ごとに次の Tips へ切り替わる。 */
function TipsCarousel({ footerEnd }: { footerEnd: FooterEnd }) {
  const { t } = useTranslation();
  const [shown, setShown] = useState(() => pickTip(null));
  const [fadePhase, setFadePhase] = useState<"visible" | "out" | "loading" | "in">("visible");
  const [autoSwitchResetKey, setAutoSwitchResetKey] = useState(0);

  const handleReload = useCallback(() => {
    if (TIPS_LIST.length <= 1 || document.hidden) return;
    // Do not interrupt an active fade when automatic switching overlaps repeated clicks.
    setFadePhase((phase) => phase === "visible" ? "out" : phase);
  }, []);

  useEffect(() => {
    const timer = setInterval(handleReload, 30_000);
    return () => clearInterval(timer);
  }, [handleReload, autoSwitchResetKey]);

  useEffect(() => {
    if (shown.introPos !== null) localStorage.setItem(INTRO_SHOWN_KEY, String(shown.introPos + 1));
  }, [shown]);

  const handleReloadClick = () => {
    handleReload();
    setAutoSwitchResetKey((key) => key + 1);
  };

  const handleFadeEnd = (event: AnimationEvent<HTMLDivElement>) => {
    if (event.target !== event.currentTarget) return;
    if (fadePhase === "out") {
      const next = pickTip(shown.index);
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

  const currentTip = TIPS_LIST[shown.index];

  return (
    <>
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
        {footerEnd(true)}
      </div>
    </>
  );
}
