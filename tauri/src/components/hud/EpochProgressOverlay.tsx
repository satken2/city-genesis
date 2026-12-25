/**
 * Shown over the date and start button from epoch start until the controls return. Says only that the date is
 * advancing, plus which epoch of a multi-epoch run it is in, to keep players from having to think about turns.
 */
import { useTranslation } from "react-i18next";
import type { EpochProgress } from "./useEpochProgress";

export function EpochProgressOverlay({ progress }: { progress: EpochProgress | null }) {
  const { t } = useTranslation();
  const advancing = t("epochConfirm.executing");
  const label = progress && progress.count > 1
    ? t("epochProgress.counter", { label: advancing, index: progress.index, count: progress.count })
    : advancing;

  return (
    <div className="cockpit-progress" role="status" aria-live="polite" title={label}>
      <span className="cockpit-progress-spinner" aria-hidden="true" />
      <span className="cockpit-progress-text">{label}</span>
    </div>
  );
}
