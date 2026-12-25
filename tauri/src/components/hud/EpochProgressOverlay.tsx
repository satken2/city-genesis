/**
 * Shown over the countdown and start button from epoch start until the controls return: the stage the core is processing,
 * and which epoch of a multi-epoch run it is in.
 */
import { useTranslation } from "react-i18next";
import type { EpochProgress } from "./useEpochProgress";

export function EpochProgressOverlay({ progress }: { progress: EpochProgress | null }) {
  const { t } = useTranslation();
  const stepLabel = progress?.step ? t(`epochProgress.steps.${progress.step}`) : t("epochConfirm.executing");
  const label = progress && progress.count > 1
    ? t("epochProgress.counter", { step: stepLabel, index: progress.index, count: progress.count })
    : stepLabel;

  return (
    <div className="cockpit-progress" role="status" aria-live="polite" title={label}>
      <span className="cockpit-progress-spinner" aria-hidden="true" />
      <span className="cockpit-progress-text">{label}</span>
    </div>
  );
}
