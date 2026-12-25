import assert from "node:assert/strict";
import { goalFraction, goalProgressText, scenarioGoalsText } from "../src/utils/goals";
import type { GoalState } from "../src/types";

const goal = (change: Partial<GoalState>): GoalState =>
  ({ key: "g", keep: false, completed: false, current: 3, target: 5, compare: ">=", ...change });

assert.equal(goalProgressText(goal({}), "en-US"), "3 / 5");
assert.equal(goalProgressText(goal({ current: 52.34, target: 40, compare: "<=" }), "en-US"), "52.3 / ≤ 40");
assert.equal(goalProgressText(goal({ current: null }), "en-US"), "— / 5");
assert.equal(goalProgressText(goal({ compare: null, current: null, target: null }), "en-US"), null);
assert.equal(goalProgressText(goal({ completed: true, current: 6 }), "en-US"), null, "a settled goal needs no values");
assert.equal(goalProgressText(goal({ completed: true, current: 6, keep: true }), "en-US"), "6 / 5", "a kept goal can still drop");

assert.equal(goalFraction(goal({})), 0.6);
assert.equal(goalFraction(goal({ completed: true, current: 0 })), 1);
assert.equal(goalFraction(goal({ compare: "<=" })), null);
assert.equal(goalFraction(goal({ target: 0, compare: ">" })), null);
assert.equal(goalFraction(goal({ current: null })), null);

assert.equal(scenarioGoalsText([{ en: "First", ja: "一つ目" }, { en: "Second" }], "ja"), "一つ目\nSecond");
assert.equal(scenarioGoalsText(undefined, "ja"), "");
console.log("PASS: goals");
