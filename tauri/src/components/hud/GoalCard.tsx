/**
 * Checklist of the scenario's goals above the display tray, opening the achievements window on click. Shows nothing for a
 * city without goals or once the scenario is cleared. Goals are judged at the end of each epoch, so refetch them then.
 */
import { useTranslation } from "react-i18next";

import { useGoals } from "../../hooks/useGoals";
import { GoalList } from "../common/GoalList";
import { openRegisteredWindow } from "./hudCommon";

export function GoalCard({ apiBaseUrl, epochExecuting }: { apiBaseUrl: string; epochExecuting: boolean }) {
  const { t } = useTranslation();
  const { goals } = useGoals(apiBaseUrl, !epochExecuting);
  if (!goals || goals.cleared || goals.goals.length === 0) return null;
  return (
    <button type="button" className="display-tray-goals" title={t("achievements.title")} onClick={() => void openRegisteredWindow("achievements")}>
      <GoalList goals={goals.goals} />
    </button>
  );
}
