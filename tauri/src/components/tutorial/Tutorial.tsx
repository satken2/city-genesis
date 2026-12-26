/// <reference lib="es2022.intl" />
/**
 * Tutorial window component
 *
 * Step-based tutorial shown in a full-width top cinema subtitle bar matching the first-launch
 * mayor's office captions. The dedicated `useTutorialGuide` manages instructions and completion checks.
 *
 * - Full-width black subtitle bar pinned to the top edge of the monitor so it never interferes with the cockpit.
 * - Step number and title sit quietly on the start side; centered white body text reveals one grapheme at a time
 *   (clicking the text or Next reveals the full line immediately); the Next button sits on the end side and
 *   pulses slowly while available.
 * - Progress persists in localStorage per save ID.
 * - A small exit button at the bottom-end corner lets the player end the tutorial at any time via confirmation,
 *   switching the city back to normal play without recording tutorial completion.
 * - After all steps, show completion. Finish exits tutorial mode and hides this window, preserving the city for
 *   normal play.
 *
 * Visibility:
 * - Rust controls display through tutorial.show() and tutorial:show after the mayor's office introduction finishes.
 * - On game exit or when any city starts loading, Rust calls hide() and emits tutorial:hide.
 * - session-state supplies only API URL/save ID; repeated polling events with the same save ID do not restore
 *   progress.
 * - Guidance waits while the first-time HUD guide is showing, which covers this window.
 */
import { PLAY_MODE_NORMAL } from "../../constants";

import { useEffect, useMemo, useState, useCallback, useRef } from "react";
import { useTranslation } from "react-i18next";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { invoke } from "@tauri-apps/api/core";
import { TUTORIAL_SCENARIOS } from "./tutorialSteps";
import { useTutorialGuide } from "../../tutorial/useTutorialGuide";
import { useHudGuideActive } from "../hud/useHudGuide";
import type { CelebratedGoal } from "../taskbar/GoalCompleteWindow";
import type { Goal } from "../../types";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { requestConfirm } from "../../utils/confirmDialog";
import { resolveIntlLocale } from "../../utils/locale";
import { showNotification } from "../../utils/notification";
import "./Tutorial.css";

/** localStorage key prefix for tutorial progress */
const TUTORIAL_STORAGE_KEY_PREFIX = "tutorial_step_";

/**
 * Return the localStorage key for a save ID.
 */
function getStorageKey(saveId: string, tutorialId: string): string {
  return `${TUTORIAL_STORAGE_KEY_PREFIX}${tutorialId}_${saveId}`;
}

/**
 * Read tutorial progress from localStorage.
 * Return step 0 before the save ID is known.
 */
function loadProgress(saveId: string | null, tutorialId: string, totalSteps: number): number {
  if (!saveId) return 0;
  const stored = localStorage.getItem(getStorageKey(saveId, tutorialId));
  if (stored !== null) {
    const parsed = parseInt(stored, 10);
    if (!isNaN(parsed) && parsed >= 0 && parsed < totalSteps) {
      return parsed;
    }
  }
  return 0;
}

/**
 * Save tutorial progress to localStorage.
 */
function saveProgress(saveId: string | null, tutorialId: string, step: number): void {
  if (!saveId) return;
  localStorage.setItem(getStorageKey(saveId, tutorialId), String(step));
}

/**
 * Remove tutorial progress from localStorage on completion.
 */
function clearProgress(saveId: string | null, tutorialId: string): void {
  if (!saveId) return;
  localStorage.removeItem(getStorageKey(saveId, tutorialId));
}

/** Session state event payload type */
type SessionStatePayload = {
  current_save_id: string | null;
  apiBaseUrl?: string;
  isLoading?: boolean;
  tutorialId?: string | null;
  tutorialPending?: boolean;
};

/** Completion button validation state */
type CheckState = "idle" | "checking" | "failed" | "success";

/** Short lines match OpeningCaption's 30ms/grapheme cadence; longer tutorial instructions cap total reveal time. */
const MAX_CHAR_INTERVAL_MS = 30;
const MAX_REVEAL_DURATION_MS = 2400;

type TutorialCaptionProps = {
  stepNumber?: string;
  stepTitle: string;
  descriptionKey: string;
  descriptionText: string;
  language?: string;
  statusKind?: "error" | "success" | null;
  statusText?: string;
  leaveHomeText?: string;
  retryLabel?: string;
  onRetry?: () => void;
  primaryLabel?: string;
  primaryDisabled?: boolean;
  primaryBlink?: boolean;
  onPrimary?: () => void;
  exitLabel?: string;
  exitDisabled?: boolean;
  onExit?: () => void;
  debugText?: string;
};

function TutorialCaption({
  stepNumber,
  stepTitle,
  descriptionKey,
  descriptionText,
  language,
  statusKind = null,
  statusText,
  leaveHomeText,
  retryLabel,
  onRetry,
  primaryLabel,
  primaryDisabled = false,
  primaryBlink = false,
  onPrimary,
  exitLabel,
  exitDisabled = false,
  onExit,
  debugText,
}: TutorialCaptionProps) {
  const effectiveKey = `${descriptionKey}\0${descriptionText}`;
  const ends = useMemo(() => {
    if (!descriptionText) return [];
    if (typeof Intl === "undefined" || !Intl.Segmenter) return [descriptionText.length];
    const segmenter = new Intl.Segmenter(resolveIntlLocale(language), { granularity: "grapheme" });
    return Array.from(segmenter.segment(descriptionText), (part) => part.index + part.segment.length);
  }, [descriptionText, language]);
  const reducedMotion = typeof window !== "undefined" && window.matchMedia?.("(prefers-reduced-motion: reduce)").matches === true;
  const [revealState, setRevealState] = useState(() => ({
    key: effectiveKey,
    count: ends.length > 0 ? 1 : 0,
    revealed: reducedMotion,
  }));
  const isCurrent = revealState.key === effectiveKey;
  const count = isCurrent ? revealState.count : (ends.length > 0 ? 1 : 0);
  const revealed = isCurrent ? revealState.revealed : reducedMotion;

  useEffect(() => {
    if (revealed || ends.length <= 1) return;
    const msPerGrapheme = Math.min(MAX_CHAR_INTERVAL_MS, MAX_REVEAL_DURATION_MS / ends.length);
    const start = performance.now();
    const timer = window.setInterval(() => {
      const visible = Math.min(ends.length, 1 + Math.floor((performance.now() - start) / msPerGrapheme));
      setRevealState((prev) =>
        prev.key === effectiveKey && (prev.revealed || prev.count === visible)
          ? prev
          : { key: effectiveKey, count: visible, revealed: false }
      );
      if (visible >= ends.length) window.clearInterval(timer);
    }, msPerGrapheme);
    return () => window.clearInterval(timer);
  }, [ends, revealed, effectiveKey]);

  const textComplete = revealed || count >= ends.length;
  const displayedText = textComplete ? descriptionText : descriptionText.slice(0, ends[count - 1] ?? 0);
  const revealAll = useCallback(() => {
    setRevealState({ key: effectiveKey, count: ends.length, revealed: true });
  }, [effectiveKey, ends.length]);

  return (
    <section className="tutorial-caption">
      <div className="tutorial-step-meta">
        {stepNumber && <div className="tutorial-step-number">{stepNumber}</div>}
        <div className="tutorial-step-title">{stepTitle}</div>
      </div>
      <div className="tutorial-caption-body">
        <p
          className={`tutorial-step-description${textComplete ? "" : " tutorial-step-description--revealing"}`}
          aria-label={descriptionText}
          onClick={textComplete ? undefined : revealAll}
        >
          <span aria-hidden="true">{displayedText}</span>
        </p>
        {statusKind && statusText && (
          <span className={`tutorial-status tutorial-status--${statusKind}`} role="status">
            {statusText}
          </span>
        )}
      </div>
      <div className="tutorial-actions">
        <div className="tutorial-primary-actions">
          {leaveHomeText ? (
            <div className="tutorial-leave-hint">
              <kbd className="tutorial-kbd">Esc</kbd> {leaveHomeText}
            </div>
          ) : (
            <>
              {retryLabel && onRetry && (
                <button className="tutorial-retry-button" type="button" onClick={onRetry}>
                  {retryLabel}
                </button>
              )}
              {primaryLabel && onPrimary && (
                <button
                  className={`tutorial-next-button${primaryBlink && !primaryDisabled ? " tutorial-next-button--blink" : ""}`}
                  onClick={() => {
                    if (!textComplete) {
                      revealAll();
                      return;
                    }
                    onPrimary();
                  }}
                  disabled={primaryDisabled}
                  type="button"
                >
                  {primaryLabel}
                </button>
              )}
            </>
          )}
        </div>
        {exitLabel && onExit && (
          <button
            className="tutorial-exit-button"
            type="button"
            disabled={exitDisabled}
            onClick={onExit}
          >
            {exitLabel}
          </button>
        )}
      </div>
      {import.meta.env.DEV && debugText && (
        <details className="tutorial-guide-debug"><summary>Guide</summary>{debugText}</details>
      )}
    </section>
  );
}

export function Tutorial() {
  const { t, i18n } = useTranslation();
  const appWindow = useMemo(() => getCurrentWindow(), []);
  const [tutorialId, setTutorialId] = useState<string>("controls");
  const [currentStep, setCurrentStep] = useState(0);
  const [checkState, setCheckState] = useState<CheckState>("idle");
  const [apiBaseUrl, setApiBaseUrl] = useState("");
  const [saveId, setSaveId] = useState<string | null>(null);
  const [completed, setCompleted] = useState(false);
  const [visible, setVisible] = useState(false);
  /** Whether the completion message is shown after all steps */
  const [showComplete, setShowComplete] = useState(false);
  /** Whether Finish is being sent to exit tutorial mode */
  const [finishing, setFinishing] = useState(false);
  /** Whether the early-exit confirmation dialog is open */
  const [confirmingExit, setConfirmingExit] = useState(false);

  const currentScenario = useMemo(() => {
    return TUTORIAL_SCENARIOS.find((s) => s.id === tutorialId) || TUTORIAL_SCENARIOS[0];
  }, [tutorialId]);

  const steps = currentScenario.steps;
  const totalSteps = steps.length;
  const hudGuideDone = useHudGuideActive() === false;
  const guide = useTutorialGuide(visible && hudGuideDone && !completed && !showComplete, tutorialId, currentStep + 1, saveId, apiBaseUrl);

  /**
   * Ref holding the previous save ID.
   * Polling repeatedly emits session-state with the same ID; restore progress only when the ID actually changes.
   */
  const prevSaveIdRef = useRef<string | null>(null);

  useEffect(() => {
    let unlistenSession: (() => void) | undefined;

    // Get API URL and save ID from the session state event.
    // Events arrive periodically through polling; restore progress only when the save ID changes,
    // retaining existing UI state for repeated events with the same ID.
    appWindow
      .listen<SessionStatePayload>("session-state", (event) => {
        const { current_save_id, tutorialId: nextTutorialId, isLoading, tutorialPending } = event.payload;

        let activeTutorialId = tutorialId;
        if (nextTutorialId) {
          setTutorialId(nextTutorialId);
          activeTutorialId = nextTutorialId;
        }

        const scenario = TUTORIAL_SCENARIOS.find((s) => s.id === activeTutorialId) || TUTORIAL_SCENARIOS[0];
        const activeTotalSteps = scenario.steps.length;

        if (current_save_id) {
          setSaveId(current_save_id);

          // Restore progress only when the save ID changes.
          if (current_save_id !== prevSaveIdRef.current) {
            prevSaveIdRef.current = current_save_id;
            setFinishing(false);
            setConfirmingExit(false);
            setCheckState("idle");
            const storedStep = loadProgress(current_save_id, activeTutorialId, activeTotalSteps);
            if (storedStep >= activeTotalSteps) {
              // Hide immediately if already completed.
              setCompleted(true);
              setVisible(false);
              appWindow.hide().catch(() => {});
            } else {
              setCurrentStep(storedStep);
              setCompleted(false);
              setShowComplete(false);
              // Restore visibility after a WebView reload while a tutorial session is already active.
              if (nextTutorialId && !isLoading && !tutorialPending) {
                setVisible(true);
              }
            }
          }
        } else {
          prevSaveIdRef.current = null;
          setSaveId(null);
          setVisible(false);
          setFinishing(false);
          setConfirmingExit(false);
          setCheckState("idle");
        }

        // Get API URL from the session payload.
        const url = (event.payload as Record<string, unknown>).apiBaseUrl;
        if (typeof url === "string" && url) {
          setApiBaseUrl(url.replace(/\/+$/, ""));
        }
      })
      .then((fn) => {
        unlistenSession = fn;
      })
      .catch(console.error);

    // Receive visibility changes through Tauri's tutorial:show / tutorial:hide events.
    // Besides Rust directly calling show() / hide(),
    // also allow event-based visibility control.
    let unlistenShow: (() => void) | undefined;
    let unlistenHide: (() => void) | undefined;

    appWindow
      .listen<string>("tutorial:show", (event) => {
        if (event.payload) {
          setTutorialId(event.payload);
        }
        if (!completed) {
          setVisible(true);
        } else {
          // Hide the completed tutorial again so its transparent window cannot intercept clicks at the top of the screen.
          appWindow.hide().catch(() => {});
        }
      })
      .then((fn) => {
        unlistenShow = fn;
      })
      .catch(console.error);

    appWindow
      .listen("tutorial:hide", () => {
        setVisible(false);
      })
      .then((fn) => {
        unlistenHide = fn;
      })
      .catch(console.error);

    return () => {
      unlistenSession?.();
      unlistenShow?.();
      unlistenHide?.();
    };
  }, [appWindow, completed]);

  /** Next validation. The progression manager checks conditions and performs delegated actions such as skipping construction time. */
  const handleComplete = useCallback(async () => {
    if (checkState === "checking" || !apiBaseUrl || !guide.ready) return;

    const step = steps[currentStep];
    if (!step) return;

    setCheckState("checking");
    try {
      // During page transitions, advance only to the next phase without completing the step.
      if (await guide.advance()) {
        setCheckState("idle");
        return;
      }
      const passed = await guide.check();
      if (passed) {
        setCheckState("success");
        const nextStep = currentStep + 1;

        if (nextStep >= totalSteps) {
          // All steps complete → show the completion message.
          clearProgress(saveId, tutorialId);

          // Record the clear in the player profile and celebrate the first completion in this city.
          try {
            const { completion } = await fetchApi<{ completion: Pick<Goal, "title" | "completion_text"> | null }>(
              buildApiUrl(apiBaseUrl, "/api/v1/tutorials/complete"),
              {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ save_id: saveId, scenario: tutorialId }),
              },
            );
            if (completion) {
              const goal: CelebratedGoal = { ...completion, reward: 0, current: null, target: null, compare: null };
              await invoke("open_registered_window", {
                windowType: "goal_complete",
                params: { extra: { goals: [goal], openedAt: Date.now() } },
              });
            }
          } catch (e) {
            console.error("Failed to record the tutorial completion:", e);
          }

          setCompleted(true);
          setShowComplete(true);
        } else {
          // Advance to the next step.
          saveProgress(saveId, tutorialId, nextStep);
          setCurrentStep(nextStep);
          setCheckState("idle");
        }
      } else {
        setCheckState("failed");
        // Show the failure message for three seconds, then reset.
        setTimeout(() => setCheckState("idle"), 3000);
      }
    } catch {
      setCheckState("failed");
      setTimeout(() => setCheckState("idle"), 3000);
    }
  }, [checkState, apiBaseUrl, currentStep, saveId, guide, steps, tutorialId, totalSteps]);

  /**
   * Exit tutorial mode and return the city to normal play.
   * Shared by the completion screen and early exit; early exit omits the completion API so no clear is recorded.
   */
  const handleFinish = useCallback(async () => {
    if (finishing || !apiBaseUrl) return;
    setFinishing(true);
    try {
      await fetchApi(`${apiBaseUrl}/api/v1/sessions`, {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ play_mode: PLAY_MODE_NORMAL }),
      });
      clearProgress(saveId, tutorialId);
      setCompleted(true);
      setVisible(false);
      await appWindow.hide().catch(() => {});
    } catch {
      void showNotification({ message: t("tutorial.guide.finishFailed") });
    } finally {
      setFinishing(false);
    }
  }, [finishing, apiBaseUrl, saveId, tutorialId, appWindow, t]);

  /** Ask for confirmation before leaving an in-progress tutorial. */
  const handleRequestExit = useCallback(async () => {
    if (finishing || confirmingExit || !apiBaseUrl) return;
    const targetSaveId = prevSaveIdRef.current;
    setConfirmingExit(true);
    let confirmed = false;
    try {
      confirmed = await requestConfirm({
        titleKey: "tutorial.exit.title",
        message: t("tutorial.exit.confirm"),
        confirmLabel: t("tutorial.exit.confirmButton"),
      });
    } finally {
      setConfirmingExit(false);
    }
    if (!confirmed || prevSaveIdRef.current !== targetSaveId) return;
    await handleFinish();
  }, [finishing, confirmingExit, apiBaseUrl, t, handleFinish]);

  if (!visible || !hudGuideDone) {
    return null;
  }

  // Completion message after all steps
  if (showComplete) {
    return (
      <TutorialCaption
        stepTitle={t("tutorial.complete.title")}
        descriptionKey="complete"
        descriptionText={t("tutorial.complete.description")}
        language={i18n?.language}
        primaryLabel={t("tutorial.complete.button")}
        primaryDisabled={finishing}
        primaryBlink={!finishing}
        onPrimary={() => void handleFinish()}
      />
    );
  }

  const step = steps[currentStep];
  const descriptionKey = guide.visit
    ? (guide.visit.powered ? "visit:lit" : "visit:dark")
    : guide.failed
      ? "failed"
      : `${currentStep}:${guide.textKey || step?.descriptionKey || ""}`;
  const descriptionText = guide.visit
    ? t(guide.visit.powered ? "tutorial.guide.homeLit" : "tutorial.guide.homeDark")
    : guide.failed
      ? t("tutorial.guide.failed")
      : guide.textKey
        ? t(guide.textKey)
        : step
          ? t(step.descriptionKey)
          : "";

  return (
    <TutorialCaption
      stepNumber={t("tutorial.stepProgress", { current: step?.id ?? 0, total: totalSteps })}
      stepTitle={step ? t(step.titleKey) : ""}
      descriptionKey={descriptionKey}
      descriptionText={descriptionText}
      language={i18n?.language}
      statusKind={checkState === "failed" ? "error" : checkState === "success" ? "success" : null}
      statusText={checkState === "failed" ? t("tutorial.failed") : checkState === "success" ? t("tutorial.completed") : undefined}
      leaveHomeText={guide.visit ? t("tutorial.guide.leaveHome") : undefined}
      retryLabel={guide.failed ? t("tutorial.guide.retry") : undefined}
      onRetry={guide.failed ? guide.retry : undefined}
      primaryLabel={checkState === "checking" ? t("tutorial.checking") : t("tutorial.nextButton")}
      primaryDisabled={checkState === "checking" || !guide.ready}
      primaryBlink={checkState !== "checking" && guide.ready}
      onPrimary={() => void handleComplete()}
      exitLabel={t("tutorial.exit.button")}
      exitDisabled={finishing || confirmingExit || !apiBaseUrl}
      onExit={() => void handleRequestExit()}
      debugText={import.meta.env.DEV && guide.managed && !guide.visit ? guide.debug : undefined}
    />
  );
}
