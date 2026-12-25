/**
 * Scenario goals from top to bottom in the author's order: a check mark and the title. A line joins the marks so that the
 * goals read as one sequence.
 *
 * `detailed` adds the current and target values, progress bar, reward, and turn of completion. Built from spans so that the
 * display tray can place the short form inside a button.
 */
import { useTranslation } from "react-i18next";

import type { Goal } from "../../types";
import { goalFraction, goalProgressText } from "../../utils/goals";
import { resolveIntlLocale, resolveLocalizedText } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import { Meter } from "./Meter";
import "./GoalList.css";

export function GoalMark({ completed }: { completed: boolean }) {
  const { t } = useTranslation();
  return (
    <svg className={`goal-mark${completed ? " goal-mark--completed" : ""}`} viewBox="0 0 16 16" role="img"
      aria-label={t(`achievements.status.${completed ? "completed" : "active"}`)}>
      <rect x="1.25" y="1.25" width="13.5" height="13.5" />
      {completed && <path d="M4 8.4l2.8 2.8L12 5.2" />}
    </svg>
  );
}

export function GoalList({ goals, detailed = false }: { goals: Goal[]; detailed?: boolean }) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  return (
    <span className={`goal-list${detailed ? " goal-list--detailed" : ""}`} role="list">
      {goals.map((goal) => {
        const progress = detailed ? goalProgressText(goal, locale) : null;
        const fraction = detailed && !goal.completed ? goalFraction(goal) : null;
        return (
          <span key={goal.key} className={`goal-list__item${goal.completed ? " goal-list__item--completed" : ""}`} role="listitem">
            <GoalMark completed={goal.completed} />
            <span className="goal-list__title">{resolveLocalizedText(goal.title, i18n.language)}</span>
            {progress && <span className="goal-list__progress">{progress}</span>}
            {fraction !== null && (
              <span className="goal-list__detail"><Meter value={fraction} color="var(--ui-accent)" /></span>
            )}
            {detailed && (goal.reward > 0 || goal.completed_epoch !== null) && (
              <span className="goal-list__detail goal-list__meta">
                {goal.reward > 0 && <span>{t("achievements.rewardMoney", { amount: formatExactAmount(goal.reward, locale) })}</span>}
                {goal.completed_epoch !== null && <span>{t("achievements.epochLabel", { epoch: goal.completed_epoch })}</span>}
              </span>
            )}
          </span>
        );
      })}
    </span>
  );
}
