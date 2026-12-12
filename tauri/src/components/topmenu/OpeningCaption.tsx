/// <reference lib="es2022.intl" />
import { useEffect, useMemo, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";
import { PLAY_MODE_TUTORIAL } from "../../constants";
import { resolveIntlLocale, resolveSupportedLanguage } from "../../utils/locale";
import { requestConfirm, showNotice } from "../../utils/confirmDialog";
import { describeError } from "../../utils/errors";
import "./OpeningCaption.css";

// Captions within the same stage advance inside Tauri; only the last caption of a stage asks Unity for the next step.
const captionsByStage = [
  ["opening.welcome"],
  ["opening.mayorOffice", "opening.trophies"],
];

export function OpeningCaption() {
  const [stage, setStage] = useState<number | null>(null);
  useEffect(() => {
    let disposed = false;
    let received = false;
    const listener = getCurrentWindow().listen<number | null>("opening-stage", ({ payload }) => {
      received = true;
      if (!disposed) setStage(payload);
    });
    // Catch up if the initial event arrived before this WebView finished subscribing.
    void listener.then(() => invoke<number | null>("get_opening_stage")).then(current => {
      if (!disposed && !received) setStage(current);
    }).catch(console.error);
    return () => {
      disposed = true;
      void listener.then(stop => stop());
    };
  }, []);
  if (stage === null || stage < 0 || !captionsByStage[stage]) return null;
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
  // "next" waits for Unity to lift the blackout; "leave" finishes the introduction. Skip remains available while waiting.
  const [pending, setPending] = useState<"next" | "leave" | null>(null);
  const complete = revealed || count >= ends.length;
  const isFinalPage = stage === captionsByStage.length - 1 && !nextPage;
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
    if (pending === "leave" || (pending === "next" && !skip)) return;
    if (!skip && !complete) { setRevealed(true); return; }
    if (!skip && nextPage) { nextPage(); return; }
    setPending(isFinalPage || skip ? "leave" : "next");
    try {
      if (isFinalPage && !skip) await finish();
      else await invoke("advance_opening", { stage, skip });
    } catch (error) {
      setPending(null);
      await showNotice({ message: describeError(error, t) });
    }
  }

  // 字幕は初回起動だけなので、この確認も一度しか出ない。断ったら最後の場面の advance_opening でメインメニューへ進む。
  async function finish() {
    const tutorial = await requestConfirm({
      message: t("opening.tutorialConfirm"),
      confirmLabel: t("opening.yes"),
      cancelLabel: t("opening.no"),
    });
    if (!tutorial) {
      await invoke("advance_opening", { stage, skip: false });
      return;
    }
    await invoke("create_session", {
      playMode: PLAY_MODE_TUTORIAL,
      tutorialId: "controls",
      language: resolveSupportedLanguage(i18n.language),
    });
  }

  return (
    <section className="popup-shell opening-caption">
      <p className="opening-caption-text" aria-label={line}>
        <span aria-hidden="true">{complete ? line : line.slice(0, ends[count - 1] ?? 0)}</span>
      </p>
      <div className="opening-caption-actions">
        <button type="button" className="opening-skip" disabled={pending === "leave"} onClick={() => advance(true)}>{t("opening.skip")}</button>
        <button type="button" className="opening-next" disabled={pending !== null} onClick={() => advance(false)}>
          {pending === "next" ? t("common.loading") : <>
            {t(isFinalPage && complete ? "opening.start" : "common.next")} {complete && !isFinalPage && <span aria-hidden="true">▼</span>}
          </>}
        </button>
      </div>
    </section>
  );
}
