/**
 * エポック結果カード(左上の常駐ウィンドウ)
 *
 * エポック実行後に、当月の季節イラストを背景にフェード表示しながら、年月と主要3指標(人口と増減・GDP・
 * 失業率)をアイコン付きで知らせ、SHOW_MS 後に自動で左へスライドアウトする。自動承認で登録した道路・公共施設は、
 * 結果より後に届く(`utils/epochProposals`)。届いたら指標の下に1行ずつ並べ、隠れていればもう一度出す。ホバー中はカウントを止め、
 * 離れると残り時間から再開する。クリックで同じ結果の全画面ウィンドウ(`epoch_result`)を開く。隅の×は、カードの裏にある
 * Unity の左上のボタンをすぐ押せるように、スライドを待たずに消す。
 * 判断を待っている提案のカード(`EpochProposalCards`)を同じ窓の下側に並べる。こちらは時間では消えない。
 *
 * - 結果は `utils/epochExecution` の EPOCH_RESULT_EVENT で届く。新しい結果が届くと表示中のカードを置き換える。
 * - セッション終了時はカードを破棄し、別の都市の結果を残さない。
 * - 実測した寸法は `resize_epoch_result_card` で Rust へ送る(カード無しは 0×0、`useCardWindowSize`)。
 */
import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

import { useMasterData } from "../../contexts/MasterDataContext";
import { useCurrencyUnit } from "../../hooks/useCurrencyUnit";
import { EPOCH_RESULT_EVENT, type EpochResultParams } from "../../utils/epochExecution";
import { EPOCH_AUTO_CONSTRUCTIONS_EVENT } from "../../utils/epochProposals";
import type { AutoConstruction } from "../taskbar/EpochResultWindow";
import { formatEpochMonth } from "../../utils/date";
import { resolveIntlLocale } from "../../utils/locale";
import { formatCompactAmount } from "../../utils/money";
import { seasonImageUrl } from "../../utils/season";
import populationIcon from "../../assets/images/stats/population.png";
import gdpIcon from "../../assets/images/stats/gdp.png";
import unemploymentIcon from "../../assets/images/stats/unemployment.png";
import { EpochProposalCards, usePendingProposals } from "./EpochProposalCards";
import { useHudSession } from "./useHudSession";
import { useCardWindowSize } from "./useCardWindowSize";
import "./hud.css";
import "./EpochResultCard.css";

const SHOW_MS = 15000;
/** 失業率の警告閾値。全画面の結果ウィンドウ(`EpochResultWindow`)と同じ基準を使う。 */
const UNEMPLOYMENT_WARN = 0.08;
const UNEMPLOYMENT_DANGER = 0.15;

type Card = { key: number; result: EpochResultParams };

let nextCardKey = 1;

export function EpochResultCard() {
  useCurrencyUnit();
  const { visible, epochExecuting } = useHudSession();
  const proposals = usePendingProposals(visible && !epochExecuting);
  const [card, setCard] = useState<Card | null>(null);
  const [leaving, setLeaving] = useState(false);
  const [hovered, setHovered] = useState(false);
  /** 直近の結果。自動承認の工事が届いたときに、隠したカードを同じ内容で出し直す。 */
  const latest = useRef<EpochResultParams | null>(null);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    let disposed = false;
    const unlisten: (() => void)[] = [];
    const keep = (fn: () => void) => { if (disposed) fn(); else unlisten.push(fn); };
    const show = (result: EpochResultParams) => {
      latest.current = result;
      setCard({ key: nextCardKey++, result });
      setLeaving(false);
      setHovered(false);
    };
    listen<EpochResultParams>(EPOCH_RESULT_EVENT, ({ payload }) => show(payload)).then(keep).catch(console.error);
    listen<AutoConstruction[]>(EPOCH_AUTO_CONSTRUCTIONS_EVENT, ({ payload }) => {
      const result = latest.current;
      if (result) show({ ...result, report: { ...result.report, auto_constructions: payload } });
    }).then(keep).catch(console.error);
    return () => {
      disposed = true;
      unlisten.forEach((fn) => fn());
    };
  }, []);

  useEffect(() => {
    if (visible) return;
    latest.current = null;
    setCard(null);
  }, [visible]);

  const cardKey = card?.key;
  /** 表示中カードの残り時間。カウント中だけ消費するので、ホバー解除で止まった位置から再開する。 */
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

  useCardWindowSize("resize_epoch_result_card", panelRef, card !== null || proposals.length > 0);

  if (!card && proposals.length === 0) return null;

  function open(result: EpochResultParams) {
    void invoke("open_registered_window", { windowType: "epoch_result", params: { extra: result } }).catch(console.error);
    setLeaving(true);
  }

  return (
    <div ref={panelRef} className="epoch-result-card-frame" onMouseEnter={() => setHovered(true)} onMouseLeave={() => setHovered(false)}>
      {card && (
        <ResultPanel
          key={card.key}
          result={card.result}
          leaving={leaving}
          onOpen={() => open(card.result)}
          onLeft={() => setCard(null)}
        />
      )}
      <EpochProposalCards proposals={proposals} />
    </div>
  );
}

type ResultPanelProps = {
  result: EpochResultParams;
  leaving: boolean;
  onOpen: () => void;
  /** 退場し終えた、または×で閉じた */
  onLeft: () => void;
};

function ResultPanel({ result, leaving, onOpen, onLeft }: ResultPanelProps) {
  const { t, i18n } = useTranslation();
  const masterData = useMasterData();
  const { report, epochCount, currentDate } = result;
  const locale = resolveIntlLocale(i18n.language);
  const backdrop = seasonImageUrl(currentDate);
  const populationAfter = report.population.after.toLocaleString(locale);
  const delta = report.population.after - report.population.before;
  const deltaText = delta.toLocaleString(locale, { signDisplay: "exceptZero" });
  const trend = delta > 0 ? "up" : delta < 0 ? "down" : "flat";
  const gdpText = formatCompactAmount(report.statistics.gdp, locale, true);
  const unemploymentRate = report.statistics.unemployment_rate;
  const unemploymentText = `${(unemploymentRate * 100).toFixed(1)}%`;
  const unemploymentTone = unemploymentRate >= UNEMPLOYMENT_DANGER ? "danger" : unemploymentRate >= UNEMPLOYMENT_WARN ? "warn" : "normal";
  const autoConstructions = report.auto_constructions ?? [];

  return (
    <div
      className={`epoch-result-card-slot${leaving ? " epoch-result-card-slot--leaving" : ""}`}
      onAnimationEnd={leaving ? (event) => { if (event.target === event.currentTarget) onLeft(); } : undefined}
    >
      <button type="button" className="hud-panel epoch-result-card" onClick={leaving ? undefined : onOpen}>
        {backdrop && (
          <img className="epoch-result-card-backdrop" src={backdrop} alt="" aria-hidden={true} draggable={false} />
        )}
        <span className="epoch-result-card-heading">
          <span className="epoch-result-card-date">{formatEpochMonth(currentDate, locale)}</span>
          {epochCount > 1 && (
            <span className="epoch-result-card-count">{t("epochResult.epochCountSuffix", { count: epochCount })}</span>
          )}
        </span>
        <span className="epoch-result-card-stats">
          <span className="epoch-result-card-stat" title={`${t("epochResult.statPopulation")}: ${populationAfter} (${deltaText})`}>
            <img className="epoch-result-card-stat-icon" src={populationIcon} alt={t("epochResult.statPopulation")} draggable={false} />
            <span className="epoch-result-card-stat-value">{populationAfter}</span>
            <span className={`epoch-result-card-delta epoch-result-card-delta--${trend}`}>{deltaText}</span>
          </span>
          <span className="epoch-result-card-stat" title={`${t("epochResult.statGdp")}: ${gdpText}`}>
            <img className="epoch-result-card-stat-icon" src={gdpIcon} alt={t("epochResult.statGdp")} draggable={false} />
            <span className="epoch-result-card-stat-value">{gdpText}</span>
          </span>
          <span className="epoch-result-card-stat" title={`${t("epochResult.statUnemployment")}: ${unemploymentText}`}>
            <img className="epoch-result-card-stat-icon" src={unemploymentIcon} alt={t("epochResult.statUnemployment")} draggable={false} />
            <span className={`epoch-result-card-stat-value epoch-result-card-stat-value--${unemploymentTone}`}>{unemploymentText}</span>
          </span>
        </span>
        {autoConstructions.length > 0 && (
          <span className="epoch-result-card-auto">
            {autoConstructions.map((entry, index) => (
              <span key={index} className="epoch-result-card-auto-item">
                {entry.kind === "road"
                  ? t("epochResult.autoRoad", { count: entry.count })
                  : t("epochResult.autoFacility", {
                    name: (entry.variant !== null && masterData?.agents?.[entry.variant]?.display_name) || `#${entry.variant}`,
                    count: entry.count,
                  })}
              </span>
            ))}
          </span>
        )}
      </button>
      <button type="button" className="epoch-result-card-close" aria-label={t("common.close")} onClick={onLeft}>
        ×
      </button>
    </div>
  );
}
