/// <reference lib="es2022.intl" />
import { useEffect, useMemo, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";
import { resolveIntlLocale, resolveSupportedLanguage } from "../../utils/locale";
import { showNotice } from "../../utils/confirmDialog";
import { describeError } from "../../utils/errors";
import "./OpeningCaption.css";

// 同じ場面の字幕は Tauri 内で送り、最後の一枚を読み終えたときだけ次の景色を要求する。
const captionsByStage = [
  ["opening.welcome"],
  ["opening.plain", "opening.firstRoad"],
  ["opening.village", "opening.cityChoice"],
  ["opening.city", "opening.ready"],
];

export function OpeningCaption() {
  const [stage, setStage] = useState<number | null>(null);
  useEffect(() => {
    let disposed = false;
    let received = false;
    const listener = getCurrentWindow().listen<number>("opening-stage", ({ payload }) => {
      received = true;
      if (!disposed) setStage(payload);
    });
    // 初回の通知が WebView の準備より早く届いたときは、購読後に現在の場面を受け取る。
    void listener.then(() => invoke<number | null>("get_opening_stage")).then(current => {
      if (!disposed && !received) setStage(current);
    }).catch(console.error);
    return () => {
      disposed = true;
      void listener.then(stop => stop());
    };
  }, []);
  if (stage === null || !captionsByStage[stage]) return null;
  return <CaptionStage key={stage} stage={stage} />;
}

function CaptionStage({ stage }: { stage: number }) {
  const [page, setPage] = useState(0);
  const captions = captionsByStage[stage];
  return <CaptionPage
    key={page}
    stage={stage}
    captionKey={captions[page]}
    nextPage={page + 1 < captions.length ? () => setPage(page + 1) : undefined}
  />;
}

function CaptionPage({ stage, captionKey, nextPage }: { stage: number; captionKey: string; nextPage?: () => void }) {
  const { t, i18n } = useTranslation();
  const line = t(captionKey);
  const ends = useMemo(() => {
    if (!Intl.Segmenter) return [line.length];
    const segmenter = new Intl.Segmenter(resolveIntlLocale(i18n.language), { granularity: "grapheme" });
    return Array.from(segmenter.segment(line), part => part.index + part.segment.length);
  }, [line, i18n.language]);
  const [count, setCount] = useState(0);
  const [revealed, setRevealed] = useState(false);
  const [leaving, setLeaving] = useState(false);
  const complete = revealed || count >= ends.length;
  const startsGame = stage === captionsByStage.length - 1 && !nextPage;
  useEffect(() => {
    if (revealed) return;
    const start = performance.now();
    let frame: number;
    function tick(now: number) {
      const visible = Math.min(ends.length, 1 + Math.floor((now - start) / 30));
      setCount(visible);
      if (visible < ends.length) frame = window.requestAnimationFrame(tick);
    }
    frame = window.requestAnimationFrame(tick);
    return () => window.cancelAnimationFrame(frame);
  }, [ends, revealed]);

  async function advance(skip: boolean) {
    if (leaving) return;
    if (!skip && !complete) { setRevealed(true); return; }
    if (!skip && nextPage) { nextPage(); return; }
    if (startsGame || skip) setLeaving(true);
    try {
      if (startsGame && !skip) {
        await invoke("create_session", {
          scenarioId: "bundled~starting_village",
          language: resolveSupportedLanguage(i18n.language),
        });
      } else {
        await invoke("advance_opening", { stage, skip });
      }
    } catch (error) {
      setLeaving(false);
      await showNotice({ message: describeError(error, t) });
    }
  }

  return (
    <section className="opening-caption">
      <p className="opening-caption-text" aria-label={line}>
        <span aria-hidden="true">{complete ? line : line.slice(0, ends[count - 1] ?? 0)}</span>
      </p>
      <div className="opening-caption-actions">
        <button type="button" className="opening-skip" disabled={leaving} onClick={() => advance(true)}>{t("opening.skip")}</button>
        <button type="button" className="opening-next" disabled={leaving} onClick={() => advance(false)}>
          {t(startsGame && complete ? "opening.start" : "common.next")} {complete && !startsGame && <span aria-hidden="true">▼</span>}
        </button>
      </div>
    </section>
  );
}
