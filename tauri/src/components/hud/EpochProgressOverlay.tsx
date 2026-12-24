/**
 * Shown over the countdown and start button from epoch start until the controls return: the stage the core is processing,
 * which epoch of a multi-epoch run it is in, and whether the run is waiting for the player to finish placing roads or buildings.
 */
import { useTranslation } from "react-i18next";
import type { EpochProgress } from "./useEpochStage";

export function EpochProgressOverlay({ progress }: { progress: EpochProgress | null }) {
  const { t } = useTranslation();
  const waiting = progress?.waiting_for_editing === true;
  const stepLabel = progress?.step ? t(`epochProgress.steps.${progress.step}`) : t("epochConfirm.executing");
  const label = waiting
    ? t("epochProgress.waitingForEditing")
    : progress && progress.count > 1
      ? t("epochProgress.counter", { step: stepLabel, index: progress.index, count: progress.count })
      : stepLabel;

  return (
    <div className={`cockpit-progress${waiting ? " cockpit-progress--waiting" : ""}`} role="status" aria-live="polite" title={label}>
      {!waiting && <span className="cockpit-progress-spinner" aria-hidden="true" />}
      <span className="cockpit-progress-text">{label}</span>
    </div>
  );
}
