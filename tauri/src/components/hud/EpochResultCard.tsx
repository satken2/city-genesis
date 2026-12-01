/**
 * Epoch result card (persistent top-left window)
 *
 * After an epoch run, slides in with the resulting year and month and the population change, and slides back out by
 * itself after SHOW_MS. Hovering holds the countdown, which resumes where it stopped on leaving. Clicking opens the
 * full results window (`epoch_result`) with the same results; that window opens only this way.
 *
 * - Results arrive through EPOCH_RESULT_EVENT from `utils/epochExecution`. A newer result replaces the card on screen.
 * - The card is dropped when the session ends, so it never shows another city's results.
 * - Report the measured size through `resize_epoch_result_card` (0×0 without a card; `useCardWindowSize`).
 */
import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

import { EPOCH_RESULT_EVENT, type EpochResultParams } from "../../utils/epochExecution";
import { formatEpochMonth } from "../../utils/date";
import { resolveIntlLocale } from "../../utils/locale";
import { useHudSession } from "./useHudSession";
import { useCardWindowSize } from "./useCardWindowSize";
import "./hud.css";
import "./EpochResultCard.css";

const SHOW_MS = 10000;

type Card = { key: number; result: EpochResultParams };

let nextCardKey = 1;

export function EpochResultCard() {
  const { t, i18n } = useTranslation();
  const { visible } = useHudSession();
  const [card, setCard] = useState<Card | null>(null);
  const [leaving, setLeaving] = useState(false);
  const [hovered, setHovered] = useState(false);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    listen<EpochResultParams>(EPOCH_RESULT_EVENT, ({ payload }) => {
      setCard({ key: nextCardKey++, result: payload });
      setLeaving(false);
      setHovered(false);
    })
      .then((fn) => (disposed ? fn() : (unlisten = fn)))
      .catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, []);

  useEffect(() => {
    if (!visible) setCard(null);
  }, [visible]);

  const cardKey = card?.key;
  /** Time left on the current card, consumed only while counting, so hovering resumes where it stopped. */
  const remaining = useRef(SHOW_MS);
  useEffect(() => {
    remaining.current = SHOW_MS;
  }, [cardKey]);
  const counting = cardKey !== undefined && !leaving && !hovered;
  useEffect(() => {
    if (!counting) return;
    const startedAt = performance.now();
    const timer = window.setTimeout(() => setLeaving(true), remaining.current);
    return () => {
      window.clearTimeout(timer);
      remaining.current = Math.max(0, remaining.current - (performance.now() - startedAt));
    };
  }, [counting, cardKey]);

  useCardWindowSize("resize_epoch_result_card", panelRef, card !== null);

  if (!card) return null;

  function open(result: EpochResultParams) {
    void invoke("open_registered_window", { windowType: "epoch_result", params: { extra: result } }).catch(console.error);
    setLeaving(true);
  }

  const { report, currentDate } = card.result;
  const locale = resolveIntlLocale(i18n.language);
  const delta = report.population.after - report.population.before;
  const trend = delta > 0 ? "up" : delta < 0 ? "down" : "flat";

  return (
    <div ref={panelRef} className="epoch-result-card-frame" onMouseEnter={() => setHovered(true)} onMouseLeave={() => setHovered(false)}>
      <button
        key={card.key}
        type="button"
        className={`hud-panel epoch-result-card${leaving ? " epoch-result-card--leaving" : ""}`}
        onClick={leaving ? undefined : () => open(card.result)}
        onAnimationEnd={leaving ? (event) => { if (event.target === event.currentTarget) setCard(null); } : undefined}
      >
        <span className="epoch-result-card-date">{formatEpochMonth(currentDate, locale)}</span>
        <span className="epoch-result-card-population">
          <span className="epoch-result-card-label">{t("epochResult.statPopulation")}</span>
          <span className={`epoch-result-card-delta epoch-result-card-delta--${trend}`}>
            {delta.toLocaleString(locale, { signDisplay: "exceptZero" })}
          </span>
        </span>
      </button>
    </div>
  );
}
