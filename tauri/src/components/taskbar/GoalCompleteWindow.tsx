/**
 * Goal completion notification window
 *
 * Celebration popup shown after an epoch run completes goals, and at the end of a tutorial.
 * Play fanfare.opus with a confetti animation.
 *
 * No title bar (registry chromeless). Show simultaneous completions one per page, using Next and Close on the
 * last page; clicking outside the card content also advances.
 * Each page displays the author's completion text, the measured value against the target, and the reward.
 *
 * Receive the completed goals from the parent and call onClose after all pages have been viewed and
 * closed.
 */

import { formatExactAmount } from "../../utils/money";
import { useEffect, useMemo, useRef, useState, type CSSProperties } from "react";
import { useTranslation } from "react-i18next";
import type { Goal } from "../../types";
// Always reference audio through imports. Passing a literal path directly to Audio excludes it from the bundle,
// leaving the file missing and playback silent in production builds.
import fanfareSound from "../../assets/sounds/fanfare.opus";
import completionBg from "../../assets/images/quest_complete_bg.jpg";
import congratulationsImage from "../../assets/images/congratulations.png";
import { formatGoalValue, goalCompareSymbol } from "../../utils/goals";
import { logInfoToFile } from "../../utils/log";
import { resolveIntlLocale, resolveLocalizedText } from "../../utils/locale";
import "./GoalCompleteWindow.css";

/** What one page shows. A finished tutorial has only the texts. */
export type CelebratedGoal = Pick<Goal, "title" | "completion_text" | "reward" | "current" | "target" | "compare">;

type GoalCompleteWindowProps = {
  goals: CelebratedGoal[];
  onClose: () => void;
  /**
   * Opening timestamp. Reopening a visible window does not remount it,
   * so replay the fanfare whenever this value changes.
   */
  openedAt?: number;
};

/** Number of confetti pieces, each a decorative element falling through CSS animation */
const CONFETTI_COUNT = 40;

/** Confetti color palette */
const CONFETTI_COLORS = ["#f0c040", "#f5d060", "#ffe9a0", "#e8a020"];

type ConfettiPiece = {
  left: number;
  width: number;
  height: number;
  color: string;
  delay: number;
  duration: number;
  sway: number;
  spin: number;
};

/** Randomize every piece so the confetti flutters irregularly instead of falling in rows. */
function scatterConfetti(): ConfettiPiece[] {
  const between = (min: number, max: number) => min + Math.random() * (max - min);
  return Array.from({ length: CONFETTI_COUNT }, (_, i) => ({
    left: between(0, 100),
    width: between(6, 10),
    height: between(9, 15),
    color: CONFETTI_COLORS[i % CONFETTI_COLORS.length],
    delay: between(0, 1.5),
    duration: between(4, 6.5),
    sway: between(10, 30) * (Math.random() < 0.5 ? -1 : 1),
    spin: Math.round(between(2, 5)) * 360,
  }));
}

/** Log playback success/failure to tauri.log so silence can be diagnosed from device logs. */
function playFanfare(audio: HTMLAudioElement): void {
  audio.currentTime = 0;
  audio.play()
    .then(() => logInfoToFile("goal_complete: fanfare started"))
    .catch((e: unknown) => {
      const error = e instanceof Error ? e : null;
      console.error("[goal_complete] fanfare failed:", error?.name, error?.message ?? String(e));
    });
}

export function GoalCompleteWindow({ goals, onClose, openedAt }: GoalCompleteWindowProps) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  const audioRef = useRef<HTMLAudioElement | null>(null);
  const [pageIndex, setPageIndex] = useState(0);

  // Fixed per opening and page; rerolling on other rerenders would restyle pieces mid-flight.
  const confetti = useMemo(() => scatterConfetti(), [openedAt, pageIndex]);

  useEffect(() => {
    const audio = new Audio(fanfareSound);
    audioRef.current = audio;
    playFanfare(audio);
    return () => {
      audio.pause();
      if (audioRef.current === audio) audioRef.current = null;
    };
  }, [openedAt]);

  if (goals.length === 0) {
    return null;
  }

  const goal = goals[Math.min(pageIndex, goals.length - 1)];
  const isLastPage = pageIndex >= goals.length - 1;
  const completionText = resolveLocalizedText(goal.completion_text, i18n.language);

  function handleNext() {
    if (isLastPage) {
      onClose();
    } else {
      setPageIndex((i) => i + 1);
      // Replay fanfare on each page change.
      if (audioRef.current) playFanfare(audioRef.current);
    }
  }

  return (
    <div
      className="goal-complete-overlay"
      style={{
        backgroundImage: `linear-gradient(to bottom, rgba(10, 18, 32, 0.35) 0%, rgba(8, 14, 26, 0.68) 100%), url(${completionBg})`,
      }}
      onClick={handleNext}
    >
      {/* Confetti: include openedAt and pageIndex in keys to replay animations along with the fanfare. */}
      <div className="goal-complete-confetti" aria-hidden={true}>
        {confetti.map((piece, i) => (
          <span
            key={`${openedAt}-${pageIndex}-${i}`}
            className="goal-complete-confetti-piece"
            style={{
              left: `${piece.left}%`,
              width: piece.width,
              height: piece.height,
              backgroundColor: piece.color,
              animationDelay: `${piece.delay}s`,
              animationDuration: `${piece.duration}s`,
              "--sway": `${piece.sway}px`,
              "--spin": `${piece.spin}deg`,
            } as CSSProperties}
          />
        ))}
      </div>

      <div className="goal-complete-card" onClick={(e) => e.stopPropagation()}>
        <div className="goal-complete-header">
          <img
            src={congratulationsImage}
            alt="Congratulations!"
            className="goal-complete-caption"
            draggable={false}
          />
        </div>

        <div className="goal-complete-content">

        <div className="goal-complete-item">
          <span className="goal-complete-item-name">{resolveLocalizedText(goal.title, i18n.language)}</span>
          {completionText && <span className="goal-complete-item-desc">{completionText}</span>}

          {goal.compare !== null && (
            <span className="goal-complete-values">
              <span className="goal-complete-value-current">{formatGoalValue(goal.current, locale)}</span>
              <span className="goal-complete-value-sep">{goalCompareSymbol(goal.compare)}</span>
              <span className="goal-complete-value-target">{formatGoalValue(goal.target, locale)}</span>
            </span>
          )}

          {/* Completion reward (grant) */}
          {goal.reward > 0 && (
            <div className="goal-complete-reward">
              <span className="goal-complete-reward-label">{t("goalComplete.reward")}</span>
              <span className="goal-complete-reward-value">
                {formatExactAmount(goal.reward, locale)}
              </span>
            </div>
          )}
        </div>

        {/* Page position indicator for multiple completions */}
        {goals.length > 1 && (
          <span className="goal-complete-pager">
            {pageIndex + 1} / {goals.length}
          </span>
        )}

        </div>

        <div className="goal-complete-footer">
          <button className="goal-complete-close" onClick={handleNext} type="button">
            {isLastPage ? t("goalComplete.close") : t("goalComplete.next")}
          </button>
        </div>
      </div>
    </div>
  );
}
