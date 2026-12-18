/** 建設プロジェクトのガントチャートのターン計算(着工ターン・工期とスピードの換算・ターンごとの合計)を確かめる。 */
import { CONSTRUCTION_START_NEVER } from "../src/constants";
import {
  runningTurns,
  speedForTurns,
  startDateOfTurn,
  startTurnOf,
  turnLimits,
  turnTotals,
} from "../src/utils/constructionGantt";

function expectEqual(label: string, actual: unknown, expected: unknown) {
  if (typeof actual === "number" && typeof expected === "number" ? Math.abs(actual - expected) > 1e-9 : actual !== expected) {
    throw new Error(`${label}: ${String(actual)} (期待値 ${String(expected)})`);
  }
}

const today = 82530;
const days = 30;

// 着工日とターン: 0 と過去の日付は次のターン、未定は null。ターンから日付へ戻すと同じターンになる
expectEqual("すぐ", startTurnOf(0, today, days), 0);
expectEqual("過去の日付", startTurnOf(today - 10, today, days), 0);
expectEqual("2ターン後", startTurnOf(today + 2 * days, today, days), 2);
expectEqual("未定", startTurnOf(CONSTRUCTION_START_NEVER, today, days), null);
expectEqual("次のターンは0を送る", startDateOfTurn(0, today, days), 0);
expectEqual("往復", startTurnOf(startDateOfTurn(5, today, days), today, days), 5);
expectEqual("未定を送る", startDateOfTurn(null, today, days), CONSTRUCTION_START_NEVER);

// 工期とスピード: 100%で6ターンの工事を3ターンにすると200%、面積(1ターンの費用×ターン数)は変わらない
expectEqual("100%の工期", runningTurns(6, 1), 6);
expectEqual("3ターンにするスピード", speedForTurns(6, 3), 2);
expectEqual("端数は切り上げて足りなくならない", speedForTurns(1, 3) * 3 >= 1, true);
const limits = turnLimits(6);
expectEqual("500%が最短", limits.min, 2);
expectEqual("1%が最長", limits.max, 600);
expectEqual("1ターン未満の工事も最短は1ターン", turnLimits(0.3).min, 1);

// ターンごとの合計: 端数のターンは掛かった分だけ足す
const totals = turnTotals([{ start: 0, turns: 2.5, costPerTurn: 100 }, { start: 1, turns: 1, costPerTurn: 40 }], 4);
expectEqual("1ターン目", totals[0], 100);
expectEqual("2ターン目", totals[1], 140);
expectEqual("3ターン目は半分", totals[2], 50);
expectEqual("4ターン目", totals[3], 0);
expectEqual("合計は総工費", totals.reduce((sum, value) => sum + value, 0), 2.5 * 100 + 40);

console.log("建設のガントチャート: 着工ターン・工期とスピード・ターンごとの合計を確認");
