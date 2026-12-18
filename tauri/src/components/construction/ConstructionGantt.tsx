/**
 * Gantt chart of every unfinished city work, grouped by project tag.
 *
 * Width is the period and height the construction cost per turn, so a bar's area is its remaining cost and stays
 * the same however it is stretched. Drag a bar to change when it starts; dragging a work under construction to the
 * right stops it until then. Drag its right end to change when it ends, which sets the construction speed (whole
 * turns between MIN_ and MAX_CONSTRUCTION_SPEED_FACTOR). The undetermined column at the right end holds works whose
 * start date is undetermined: drop a bar there to hold the work, drag it out to schedule it. The strip at the
 * bottom sums the construction cost of each turn.
 *
 * - Each change is saved when the pointer is released; the dragged bar keeps its new shape until the list reloads.
 * - Turns, durations, and speeds come from `utils/constructionGantt`; costs and turn counts at 100% speed come
 *   from the backend, so no cost formula is repeated here.
 * - Turns run left to right in every reading direction (a physical chart; see tauri/AGENTS.md).
 * - Bar heights share one scale fixed when the list loads, so stretching a bar visibly lowers it.
 */
import { useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from "react";
import { useTranslation } from "react-i18next";

import { scheduleWork, type TagProjectItem } from "../../utils/constructionTags";
import {
  runningTurns,
  speedForTurns,
  startDateOfTurn,
  startTurnOf,
  turnLimits,
  turnTotals,
} from "../../utils/constructionGantt";
import { formatEpochDateRange, formatEpochMonth } from "../../utils/date";
import { formatCompactAmount } from "../../utils/money";
import "./ConstructionGantt.css";

/** Bar height for the costliest work per turn, and the limits that keep cheap works visible and rows bounded. */
const BAR_BASE_PX = 36;
const BAR_MIN_PX = 4;
const BAR_MAX_PX = 72;
const STRIP_PX = 72;
/** Turns shown past the last bar, and the chart's shortest and longest spans in days. */
const TRAILING_TURNS = 6;
const MIN_SPAN_DAYS = 3 * 360;
const MAX_SPAN_DAYS = 30 * 360;
/** Pointer travel (px) before a press counts as a drag. */
const DRAG_THRESHOLD_PX = 3;

type Row = {
  item: TagProjectItem;
  key: string;
  /** Turn the work starts or resumes; null when undetermined. */
  start: number | null;
  /** Turns to finish at the current speed; null when it cannot progress. */
  turns: number | null;
};

type Draft = { key: string; start: number | null; turns: number | null };

type DragState = {
  row: Row;
  mode: "move" | "end" | "place";
  originX: number;
  moved: boolean;
  /** Latest shape, read on release (the rendered draft state may not have caught up yet). */
  draft: Draft | null;
};

type ConstructionGanttProps = {
  apiBaseUrl: string;
  /** Unfinished city works (the "All" project). */
  items: TagProjectItem[];
  /** Tag order of the project cards; untagged works come last. */
  tagOrder: string[];
  currentDate: number;
  simulationDays: number;
  locale: string;
  editable: boolean;
  /** Reload the project list after a change. */
  onChanged: () => Promise<void>;
  onOpenItem: (item: TagProjectItem) => void;
};

export function ConstructionGantt({
  apiBaseUrl,
  items,
  tagOrder,
  currentDate,
  simulationDays,
  locale,
  editable,
  onChanged,
  onOpenItem,
}: ConstructionGanttProps) {
  const { t } = useTranslation();
  const [draft, setDraft] = useState<Draft | null>(null);
  const [saving, setSaving] = useState(false);
  const dragRef = useRef<DragState | null>(null);
  const rootRef = useRef<HTMLDivElement>(null);
  const timelineRef = useRef<HTMLDivElement>(null);
  const undeterminedRef = useRef<HTMLDivElement>(null);
  const turnPx = simulationDays >= 30 ? 24 : 10;

  const groups = useMemo(() => {
    const rows: Row[] = items
      .filter((item) => !item.completed)
      .map((item) => ({
        item,
        key: `${item.kind}-${item.id}`,
        start: startTurnOf(item.start_date, currentDate, simulationDays),
        turns: item.full_speed_epochs == null || item.utilization_target == null
          ? null
          : runningTurns(item.full_speed_epochs, item.utilization_target),
      }));
    rows.sort((a, b) => (a.start ?? Infinity) - (b.start ?? Infinity)
      || (a.start ?? 0) + (a.turns ?? 0) - ((b.start ?? 0) + (b.turns ?? 0))
      || a.key.localeCompare(b.key));
    const names = [...tagOrder.filter((tag) => rows.some((row) => row.item.tag === tag)), ""];
    return names
      .map((tag) => ({ tag, rows: rows.filter((row) => row.item.tag === tag) }))
      .filter((group) => group.rows.length > 0);
  }, [items, tagOrder, currentDate, simulationDays]);

  const allRows = useMemo(() => groups.flatMap((group) => group.rows), [groups]);
  const shown = (row: Row): Row => (draft && draft.key === row.key ? { ...row, start: draft.start, turns: draft.turns } : row);
  const costPerTurn = (row: Row) => (row.turns ? row.item.remaining_cost / row.turns : 0);
  const bars = (rows: Row[]) => rows
    .filter((row) => row.start !== null && row.turns)
    .map((row) => ({ start: row.start as number, turns: row.turns as number, costPerTurn: costPerTurn(row) }));

  const maxTurns = Math.ceil(MAX_SPAN_DAYS / simulationDays);
  const horizon = Math.min(maxTurns, Math.max(
    Math.ceil(MIN_SPAN_DAYS / simulationDays),
    ...bars(allRows.map(shown)).map((bar) => Math.ceil(bar.start + bar.turns) + TRAILING_TURNS),
  ));
  const barScale = BAR_BASE_PX / Math.max(1, ...bars(allRows).map((bar) => bar.costPerTurn));
  const totals = turnTotals(bars(allRows.map(shown)), horizon);
  const stripScale = STRIP_PX / Math.max(1, ...turnTotals(bars(allRows), horizon), ...totals);
  const peak = Math.max(0, ...totals);
  const dayOf = (turn: number) => currentDate + turn * simulationDays;
  const dateOptions = { hideDay: true, simulationDays };

  const yearStarts: number[] = [];
  for (let turn = 1; turn < horizon; turn++) {
    if (Math.floor(dayOf(turn) / 360) !== Math.floor(dayOf(turn - 1) / 360)) yearStarts.push(turn);
  }
  /** Year labels, skipping one that would collide with the label before it. */
  const labels: number[] = [0];
  for (const turn of yearStarts) {
    if ((turn - labels[labels.length - 1]) * turnPx >= 112) labels.push(turn);
  }

  function turnAt(clientX: number): number {
    const left = timelineRef.current?.getBoundingClientRect().left ?? 0;
    return (clientX - left) / turnPx;
  }

  function overUndetermined(clientX: number): boolean {
    const rect = undeterminedRef.current?.getBoundingClientRect();
    return !!rect && clientX >= rect.left;
  }

  function beginDrag(event: ReactPointerEvent<HTMLElement>, row: Row, mode: DragState["mode"]) {
    if (!editable || saving || row.turns === null || event.button !== 0) return;
    event.stopPropagation();
    // Capture on the chart root: the pressed bar or undetermined label is replaced while dragging between them.
    rootRef.current?.setPointerCapture(event.pointerId);
    dragRef.current = { row, mode, originX: event.clientX, moved: false, draft: null };
  }

  function updateDraft(drag: DragState, next: Draft) {
    drag.draft = next;
    setDraft(next);
  }

  function moveDrag(event: ReactPointerEvent<HTMLElement>) {
    const drag = dragRef.current;
    if (!drag || drag.row.turns === null) return;
    if (!drag.moved && Math.abs(event.clientX - drag.originX) < DRAG_THRESHOLD_PX) return;
    drag.moved = true;
    const { row } = drag;
    if (drag.mode === "end") {
      const full = row.item.full_speed_epochs ?? 0;
      const limits = turnLimits(full);
      const turns = Math.min(limits.max, Math.max(limits.min, Math.round(turnAt(event.clientX) - (row.start ?? 0))));
      updateDraft(drag, { key: row.key, start: row.start, turns });
      return;
    }
    if (overUndetermined(event.clientX)) {
      updateDraft(drag, { key: row.key, start: null, turns: row.turns });
      return;
    }
    const start = drag.mode === "move" && row.start !== null
      ? row.start + Math.round((event.clientX - drag.originX) / turnPx)
      : Math.floor(turnAt(event.clientX));
    updateDraft(drag, { key: row.key, start: Math.min(maxTurns, Math.max(0, start)), turns: row.turns });
  }

  async function endDrag() {
    const drag = dragRef.current;
    dragRef.current = null;
    const draft = drag?.draft;
    if (!drag || !drag.moved || !draft) {
      setDraft(null);
      return;
    }
    const { row } = drag;
    const schedule: { construction_start_date?: number; utilization_target?: number } = {};
    if (draft.start !== row.start) {
      schedule.construction_start_date = startDateOfTurn(draft.start, currentDate, simulationDays);
    }
    if (draft.turns !== row.turns && draft.turns !== null && row.item.full_speed_epochs != null) {
      schedule.utilization_target = speedForTurns(row.item.full_speed_epochs, draft.turns);
    }
    if (Object.keys(schedule).length === 0) {
      setDraft(null);
      return;
    }
    setSaving(true);
    try {
      await scheduleWork(apiBaseUrl, row.item.kind, row.item.id, schedule);
    } catch (error) {
      console.error("failed to reschedule construction", error);
    }
    try {
      await onChanged();
    } finally {
      setDraft(null);
      setSaving(false);
    }
  }

  function cancelDrag() {
    dragRef.current = null;
    setDraft(null);
  }

  /** Speed of a loaded row; while its end is dragged, the speed the new duration would set. */
  function speedOf(base: Row): number | null {
    const full = base.item.full_speed_epochs;
    if (draft?.key === base.key && draft.turns !== null && full != null && draft.turns !== base.turns) {
      return speedForTurns(full, draft.turns);
    }
    return base.item.utilization_target;
  }

  function barTitle(base: Row, row: Row, cost: number): string {
    const start = row.start ?? 0;
    const lastTurn = start + Math.max(1, Math.ceil((row.turns ?? 1) - 1e-9)) - 1;
    const speed = speedOf(base);
    return [
      row.item.name || t("constructionProjects.unnamed", { id: row.item.id }),
      formatEpochDateRange(dayOf(start), dayOf(lastTurn), locale, dateOptions),
      `${t("constructionProjects.columns.speed")}: ${speed == null ? "-" : `${Math.round(speed * 100)}%`}`,
      `${t("constructionProjects.columns.costPerEpoch")}: ${formatCompactAmount(cost, locale, true)}`,
    ].join("\n");
  }

  function renderRow(base: Row) {
    const row = shown(base);
    const cost = costPerTurn(row);
    const barPx = Math.min(BAR_MAX_PX, Math.max(BAR_MIN_PX, cost * barScale));
    const speed = speedOf(base);
    const dragging = draft?.key === row.key;
    return (
      <div className={`cpg-row${dragging ? " cpg-row--dragging" : ""}`} key={row.key}
        style={{ height: `calc(${Math.max(barPx, 22)}px + 0.5rem)` }}>
        <div className="cpg-label">
          <button type="button" className="entity-link cpg-name" onClick={() => onOpenItem(row.item)}>
            {row.item.name || t("constructionProjects.unnamed", { id: row.item.id })}
          </button>
          <span className="cpg-speed">{speed == null ? "-" : `${Math.round(speed * 100)}%`}</span>
        </div>
        <div className="cpg-track" style={{ width: horizon * turnPx }}>
          {row.start !== null && row.turns !== null && (
            <div
              className={`cpg-bar${editable ? " cpg-bar--editable" : ""}`}
              style={{ left: row.start * turnPx, width: Math.max(2, row.turns * turnPx), height: barPx }}
              title={barTitle(base, row, cost)}
              onPointerDown={(event) => beginDrag(event, base, "move")}
            >
              {editable && <span className="cpg-bar-end" onPointerDown={(event) => beginDrag(event, base, "end")} />}
            </div>
          )}
        </div>
        <div className="cpg-undetermined">
          {row.start === null && (
            <span
              className={`cpg-hold${editable && row.turns !== null ? " cpg-hold--editable" : ""}`}
              onPointerDown={(event) => beginDrag(event, base, "place")}
            >
              {t("constructionProjects.undetermined")}
            </span>
          )}
        </div>
      </div>
    );
  }

  if (allRows.length === 0) {
    return <p className="cp-empty">{t("constructionProjects.empty")}</p>;
  }

  return (
    <div
      className="cpg"
      dir="ltr"
      ref={rootRef}
      style={{ ["--cpg-turn" as string]: `${turnPx}px` }}
      onPointerMove={moveDrag}
      onPointerUp={() => void endDrag()}
      onPointerCancel={cancelDrag}
    >
      <div className={`cpg-scroll${saving ? " cpg-scroll--saving" : ""}`}>
        <div className="cpg-canvas">
          <div className="cpg-head">
            <div className="cpg-label" />
            <div className="cpg-track" ref={timelineRef} style={{ width: horizon * turnPx }}>
              {labels.map((turn) => (
                <span key={turn} className="cpg-tick" style={{ left: turn * turnPx }}>
                  {formatEpochMonth(dayOf(turn), locale)}
                </span>
              ))}
            </div>
            <div className="cpg-undetermined" ref={undeterminedRef}>{t("constructionProjects.undetermined")}</div>
          </div>
          <div className="cpg-years" style={{ width: horizon * turnPx }} aria-hidden="true">
            {yearStarts.map((turn) => <span key={turn} style={{ left: turn * turnPx }} />)}
          </div>
          {groups.map((group) => (
            <div className="cpg-group" key={group.tag || "\u0000"}>
              <div className="cpg-group-title">
                <span className="cpg-label">{group.tag || t("tag.none")}</span>
                <div className="cpg-track" style={{ width: horizon * turnPx }} />
                <div className="cpg-undetermined" />
              </div>
              {group.rows.map(renderRow)}
            </div>
          ))}
          <div className="cpg-foot">
            <div className="cpg-label cpg-foot-label">
              <span>{t("constructionProjects.ganttTotal")}</span>
              <span className="cpg-peak">{t("constructionProjects.ganttPeak", { value: formatCompactAmount(peak, locale, true) })}</span>
            </div>
            <div className="cpg-track" style={{ width: horizon * turnPx, height: STRIP_PX }}>
              {totals.map((total, turn) => total > 0 && (
                <span
                  key={turn}
                  className="cpg-total"
                  style={{ left: turn * turnPx, height: Math.max(1, total * stripScale) }}
                  title={`${formatEpochMonth(dayOf(turn), locale)}: ${formatCompactAmount(total, locale, true)}`}
                />
              ))}
            </div>
            <div className="cpg-undetermined" />
          </div>
        </div>
      </div>
    </div>
  );
}
