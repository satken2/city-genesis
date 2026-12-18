/**
 * Turn arithmetic for the construction projects Gantt chart. Positions are in turns counted from the next turn
 * (turn 0 starts at the city's current date). The backend supplies each work's remaining cost and the epochs it
 * needs at 100% speed; duration is that divided by the speed, so a bar's area (cost per turn × turns) stays the
 * remaining cost however it is stretched.
 */
import {
  CONSTRUCTION_START_NEVER,
  MAX_CONSTRUCTION_SPEED_FACTOR,
  MIN_CONSTRUCTION_SPEED_FACTOR,
} from "../constants";

/** Turn a work starts or resumes. 0 means it runs from the next turn; null means undetermined. */
export function startTurnOf(startDate: number, currentDate: number, simulationDays: number): number | null {
  if (startDate >= CONSTRUCTION_START_NEVER) return null;
  if (startDate <= currentDate) return 0;
  return Math.ceil((startDate - currentDate) / simulationDays);
}

/** Start date sent to the backend for a turn. 0 starts or resumes now. */
export function startDateOfTurn(turn: number | null, currentDate: number, simulationDays: number): number {
  if (turn === null) return CONSTRUCTION_START_NEVER;
  return turn <= 0 ? 0 : currentDate + turn * simulationDays;
}

/** Turns (fractional) to finish at a speed. */
export function runningTurns(fullSpeedEpochs: number, speed: number): number {
  return fullSpeedEpochs / Math.max(speed, MIN_CONSTRUCTION_SPEED_FACTOR);
}

/** Whole-turn durations the speed limits allow. */
export function turnLimits(fullSpeedEpochs: number): { min: number; max: number } {
  const min = Math.max(1, Math.ceil(fullSpeedEpochs / MAX_CONSTRUCTION_SPEED_FACTOR - 1e-9));
  return { min, max: Math.max(min, Math.floor(fullSpeedEpochs / MIN_CONSTRUCTION_SPEED_FACTOR)) };
}

/**
 * Speed that finishes in the given whole turns. Rounded up to 0.01% so the stored value never falls just short and
 * spills a sliver of work into one more turn.
 */
export function speedForTurns(fullSpeedEpochs: number, turns: number): number {
  const speed = Math.ceil((fullSpeedEpochs / turns) * 10000) / 10000;
  return Math.min(MAX_CONSTRUCTION_SPEED_FACTOR, Math.max(MIN_CONSTRUCTION_SPEED_FACTOR, speed));
}

export type GanttBar = { start: number; turns: number; costPerTurn: number };

/** Construction cost of each turn summed over all bars. A bar covering part of a turn adds that part. */
export function turnTotals(bars: GanttBar[], horizon: number): number[] {
  const totals = new Array<number>(horizon).fill(0);
  for (const bar of bars) {
    const end = bar.start + bar.turns;
    for (let turn = Math.max(0, Math.floor(bar.start)); turn < Math.min(horizon, Math.ceil(end)); turn++) {
      const covered = Math.min(end, turn + 1) - Math.max(bar.start, turn);
      if (covered > 0) totals[turn] += bar.costPerTurn * covered;
    }
  }
  return totals;
}
