import type { GoalState } from "../types";
import { resolveLocalizedText, type LocalizedText } from "./locale";

/** Broadcast after the scenario editor saves the goal script, so open windows reload the goals. */
export const GOALS_CHANGED_EVENT = "goals:changed";

export function formatGoalValue(value: number | null, locale: string): string {
  return value === null ? "—" : value.toLocaleString(locale, { maximumFractionDigits: 1 });
}

const COMPARE_SYMBOLS = { ">=": "≥", ">": ">", "<=": "≤", "<": "<" } as const;

export function goalCompareSymbol(compare: NonNullable<GoalState["compare"]>): string {
  return COMPARE_SYMBOLS[compare];
}

/** "3 / 5", or "52 / ≤ 40" for an upper limit. Null when the condition has no progress to show or has been settled. */
export function goalProgressText(goal: GoalState, locale: string): string | null {
  if (goal.compare === null || (goal.completed && !goal.keep)) return null;
  const limit = goal.compare.startsWith("<") ? `${goalCompareSymbol(goal.compare)} ` : "";
  return `${formatGoalValue(goal.current, locale)} / ${limit}${formatGoalValue(goal.target, locale)}`;
}

/** Fraction of the way to a target to reach (0–1). Null for upper limits and other conditions, which have no starting point. */
export function goalFraction(goal: GoalState): number | null {
  if (goal.completed) return 1;
  if ((goal.compare !== ">=" && goal.compare !== ">") || goal.current === null || !goal.target || goal.target < 0) return null;
  return Math.max(0, Math.min(1, goal.current / goal.target));
}

/** Goal titles of a scenario that is not open, one per line in the author's order. */
export function scenarioGoalsText(goals: LocalizedText[] | undefined, language: string): string {
  return (goals ?? []).map((title) => resolveLocalizedText(title, language)).join("\n");
}
