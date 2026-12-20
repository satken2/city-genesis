/**
 * Combined construction project table and Gantt chart.
 *
 * The left columns show each work's visibility toggle, target name/type, status, remaining cost, and cost per turn
 * (stuck to the left while scrolling horizontally). Immediately to the right sits the Gantt chart, followed by the
 * undetermined column stuck to the right, and a per-turn cost total strip stuck to the bottom.
 *
 * - Bar width is the period and bar height is the construction cost per turn, so a bar's area stays equal to its
 *   remaining cost however it is stretched. Drag a bar to change when it starts; dragging a work under construction
 *   to the right stops it until then. Drag its right end to change when it ends, which sets the construction speed
 *   (whole turns between MIN_ and MAX_CONSTRUCTION_SPEED_FACTOR). Drop a bar on the undetermined column to hold it,
 *   or drag it out to schedule it.
 * - Each change is saved when the pointer is released; the draft stays shared across cards until the list reloads.
 * - Turns, durations, and speeds come from `utils/constructionGantt`; costs and turn counts at 100% speed come
 *   from the backend, so no cost formula is repeated here.
 * - Turns run left to right in every reading direction (a physical chart; see tauri/AGENTS.md).
 * - Bar heights share one scale fixed from the loaded rows, so stretching a bar visibly lowers it.
 * - The bottom-right corner provides zoom controls shared across project cards so long works fit on screen and
 *   their ends remain reachable.
 */
import { useLayoutEffect, useMemo, useRef, type PointerEvent as ReactPointerEvent } from "react";
import { useTranslation } from "react-i18next";

import type { TagProjectItem } from "../../utils/constructionTags";
import {
  runningTurns,
  speedForTurns,
  startDateOfTurn,
  startTurnOf,
  turnLimits,
  turnTotals,
} from "../../utils/constructionGantt";
import { formatEpochDateRange, formatEpochMonth } from "../../utils/date";
import { formatCompactAmount, formatExactAmount } from "../../utils/money";
import { StatusBadge } from "../common/StatusBadge";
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
/** Available horizontal zoom factors; 1 keeps the default per-turn width. */
export const GANTT_ZOOM_LEVELS = [0.05, 0.1, 0.25, 0.5, 1, 2] as const;
export const DEFAULT_GANTT_ZOOM_INDEX = GANTT_ZOOM_LEVELS.indexOf(1);

export type GanttDraft = { key: string; start: number | null; turns: number | null };

export type GanttSchedulePatch = { construction_start_date?: number; utilization_target?: number };

type Row = {
  item: TagProjectItem;
  key: string;
  /** Turn the work starts or resumes; null when completed or undetermined. */
  start: number | null;
  /** Turns to finish at the current speed; null when completed or when it cannot progress. */
  turns: number | null;
};

type DragState = {
  row: Row;
  mode: "move" | "end" | "place";
  originX: number;
  moved: boolean;
  /** Latest shape, read on release (the rendered draft state may not have caught up yet). */
  draft: GanttDraft | null;
};

/** Compute the visible turn span covering all scheduled works (including an active drag draft). */
export function computeGanttHorizon(
  items: TagProjectItem[],
  draft: GanttDraft | null,
  currentDate: number,
  simulationDays: number,
): number {
  const days = Math.max(1, simulationDays);
  const maxTurns = Math.ceil(MAX_SPAN_DAYS / days);
  const minTurns = Math.ceil(MIN_SPAN_DAYS / days);
  let horizon = minTurns;
  for (const item of items) {
    if (item.completed) continue;
    const key = `${item.kind}-${item.id}`;
    const baseStart = startTurnOf(item.start_date, currentDate, days);
    const baseTurns = item.full_speed_epochs == null || item.utilization_target == null
      ? null
      : runningTurns(item.full_speed_epochs, item.utilization_target);
    const start = draft && draft.key === key ? draft.start : baseStart;
    const turns = draft && draft.key === key ? draft.turns : baseTurns;
    if (start !== null && turns) {
      horizon = Math.max(horizon, Math.ceil(start + turns) + TRAILING_TURNS);
    }
  }
  return Math.min(maxTurns, horizon);
}

type ConstructionGanttProps = {
  items: TagProjectItem[];
  currentDate: number;
  simulationDays: number;
  /** Shared horizon across project cards so time axes align vertically. */
  sharedHorizon: number;
  /** Index into GANTT_ZOOM_LEVELS, shared across project cards so time axes stay aligned. */
  zoomIndex: number;
  onZoomIndexChange: (index: number) => void;
  locale: string;
  editable: boolean;
  saving: boolean;
  draft: GanttDraft | null;
  onDraftChange: (draft: GanttDraft | null) => void;
  onSchedule: (item: TagProjectItem, schedule: GanttSchedulePatch) => Promise<void>;
  variantName: (item: TagProjectItem) => string;
  isHidden: (kind: "agent" | "path", id: number) => boolean;
  onToggleVisibility: (kind: "agent" | "path", id: number) => void;
  onOpenItem: (item: TagProjectItem) => void;
};

export function ConstructionGantt({
  items,
  currentDate,
  simulationDays,
  sharedHorizon,
  zoomIndex,
  onZoomIndexChange,
  locale,
  editable,
  saving,
  draft,
  onDraftChange,
  onSchedule,
  variantName,
  isHidden,
  onToggleVisibility,
  onOpenItem,
}: ConstructionGanttProps) {
  const { t } = useTranslation();
  const dragRef = useRef<DragState | null>(null);
  const rootRef = useRef<HTMLDivElement>(null);
  const scrollRef = useRef<HTMLDivElement>(null);
  const scrollLeftRef = useRef(0);
  const timelineRef = useRef<HTMLDivElement>(null);
  const undeterminedRef = useRef<HTMLDivElement>(null);
  const days = Math.max(1, simulationDays);
  const clampedZoomIndex = Math.min(GANTT_ZOOM_LEVELS.length - 1, Math.max(0, zoomIndex));
  const zoom = GANTT_ZOOM_LEVELS[clampedZoomIndex];
  const prevZoomRef = useRef(zoom);
  const turnPx = (days >= 30 ? 24 : 10) * zoom;

  // Keep the visible turn at the left edge when zooming so a scrolled chart does not jump to a different period.
  useLayoutEffect(() => {
    const prev = prevZoomRef.current;
    prevZoomRef.current = zoom;
    if (prev === zoom || !scrollRef.current) return;
    scrollRef.current.scrollLeft = scrollLeftRef.current * (zoom / prev);
    scrollLeftRef.current = scrollRef.current.scrollLeft;
  }, [zoom]);

  const rows = useMemo<Row[]>(
    () => items.map((item) => ({
      item,
      key: `${item.kind}-${item.id}`,
      start: item.completed ? null : startTurnOf(item.start_date, currentDate, days),
      turns: item.completed || item.full_speed_epochs == null || item.utilization_target == null
        ? null
        : runningTurns(item.full_speed_epochs, item.utilization_target),
    })),
    [items, currentDate, days],
  );

  const shown = (row: Row): Row => (
    !row.item.completed && draft && draft.key === row.key
      ? { ...row, start: draft.start, turns: draft.turns }
      : row
  );
  const costPerTurn = (row: Row) => (row.turns ? row.item.remaining_cost / row.turns : 0);
  const bars = (list: Row[]) => list
    .filter((row) => !row.item.completed && row.start !== null && row.turns)
    .map((row) => ({ start: row.start as number, turns: row.turns as number, costPerTurn: costPerTurn(row) }));

  const maxTurns = Math.ceil(MAX_SPAN_DAYS / days);
  const localHorizon = computeGanttHorizon(items, draft, currentDate, days);
  const horizon = Math.min(maxTurns, Math.max(sharedHorizon, localHorizon));
  // Include unscheduled unfinished works in the bar height scale so placing one onto the timeline keeps a stable scale.
  const barScale = BAR_BASE_PX / Math.max(
    1,
    ...rows.filter((row) => !row.item.completed && row.turns).map(costPerTurn),
  );
  const hasUnfinished = rows.some((row) => !row.item.completed);
  const totals = turnTotals(bars(rows.map(shown)), horizon);
  const stripScale = STRIP_PX / Math.max(1, ...turnTotals(bars(rows), horizon), ...totals);
  const peak = Math.max(0, ...totals);
  const dayOf = (turn: number) => currentDate + turn * days;
  const dateOptions = { hideDay: true, simulationDays: days };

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
    if (!editable || saving || row.item.completed || row.turns === null || event.button !== 0) return;
    event.stopPropagation();
    // Capture on the chart root: the pressed bar or undetermined label is replaced while dragging between them.
    rootRef.current?.setPointerCapture(event.pointerId);
    dragRef.current = { row, mode, originX: event.clientX, moved: false, draft: null };
  }

  function updateDraft(drag: DragState, next: GanttDraft) {
    drag.draft = next;
    onDraftChange(next);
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
    const nextDraft = drag?.draft;
    if (!drag || !drag.moved || !nextDraft) {
      onDraftChange(null);
      return;
    }
    const { row } = drag;
    const schedule: GanttSchedulePatch = {};
    if (nextDraft.start !== row.start) {
      schedule.construction_start_date = startDateOfTurn(nextDraft.start, currentDate, days);
    }
    if (nextDraft.turns !== row.turns && nextDraft.turns !== null && row.item.full_speed_epochs != null) {
      schedule.utilization_target = speedForTurns(row.item.full_speed_epochs, nextDraft.turns);
    }
    if (Object.keys(schedule).length === 0) {
      onDraftChange(null);
      return;
    }
    await onSchedule(row.item, schedule);
  }

  function cancelDrag() {
    dragRef.current = null;
    onDraftChange(null);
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
    const { item } = row;
    const hidden = isHidden(item.kind, item.id);
    const cost = costPerTurn(row);
    const hasBar = !item.completed && row.start !== null && row.turns !== null;
    const barPx = hasBar ? Math.min(BAR_MAX_PX, Math.max(BAR_MIN_PX, cost * barScale)) : 0;
    const dragging = !item.completed && draft?.key === row.key;
    const displayName = item.name || t("constructionProjects.unnamed", { id: item.id });
    const variant = variantName(item);
    const nameTitle = variant ? `${displayName} (${variant})` : displayName;

    const rowClass = [
      "cpg-row",
      item.completed ? "cpg-row--done" : "",
      hidden ? "cpg-row--hidden" : "",
      dragging ? "cpg-row--dragging" : "",
    ].filter(Boolean).join(" ");

    return (
      <div
        className={rowClass}
        key={row.key}
        style={{ minHeight: `calc(${Math.max(barPx, 24)}px + 0.5rem)` }}
      >
        <div className="cpg-left">
          <div className="cpg-col-eye">
            <button
              type="button"
              className={`cp-eye${hidden ? " cp-eye--hidden" : ""}`}
              title={hidden ? t("constructionProjects.showObject") : t("constructionProjects.hideObject")}
              onClick={() => onToggleVisibility(item.kind, item.id)}
            >
              {hidden ? "🚫" : "👁"}
            </button>
          </div>
          <div className="cpg-col-name" title={nameTitle}>
            <button
              type="button"
              className="entity-link"
              onClick={() => onOpenItem(item)}
            >
              {displayName}
            </button>
            {variant && <span className="cpg-variant">{variant}</span>}
          </div>
          <div className="cpg-col-status">
            <StatusBadge status={item.status} />
          </div>
          <div
            className="cpg-col-cost"
            title={item.completed ? undefined : formatExactAmount(item.remaining_cost, locale, true)}
          >
            {item.completed ? "-" : formatCompactAmount(item.remaining_cost, locale, true)}
          </div>
          <div
            className="cpg-col-per-turn"
            title={item.completed ? undefined : formatExactAmount(item.cost_per_epoch, locale, true)}
          >
            {item.completed ? "-" : formatCompactAmount(item.cost_per_epoch, locale, true)}
          </div>
        </div>
        <div className="cpg-track" style={{ minWidth: horizon * turnPx }}>
          {hasBar && (
            <div
              className={`cpg-bar${editable ? " cpg-bar--editable" : ""}`}
              style={{ left: (row.start as number) * turnPx, width: Math.max(2, (row.turns as number) * turnPx), height: barPx }}
              title={barTitle(base, row, cost)}
              onPointerDown={(event) => beginDrag(event, base, "move")}
            >
              {editable && <span className="cpg-bar-end" onPointerDown={(event) => beginDrag(event, base, "end")} />}
            </div>
          )}
        </div>
        <div className="cpg-undetermined">
          {!item.completed && row.start === null && (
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

  const colName = t("constructionProjects.columns.name");
  const colStatus = t("constructionProjects.columns.status");
  const colCost = t("constructionProjects.columns.cost");
  const colPerTurn = t("constructionProjects.columns.costPerEpoch");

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
      <div
        className={`cpg-scroll${saving ? " cpg-scroll--saving" : ""}`}
        ref={scrollRef}
        onScroll={() => {
          if (scrollRef.current) scrollLeftRef.current = scrollRef.current.scrollLeft;
        }}
      >
        <div className="cpg-canvas">
          <div className="cpg-head">
            <div className="cpg-left">
              <span className="cpg-col-eye" />
              <span className="cpg-head-cell" title={colName}>{colName}</span>
              <span className="cpg-head-cell" title={colStatus}>{colStatus}</span>
              <span className="cpg-head-cell" title={colCost}>{colCost}</span>
              <span className="cpg-head-cell" title={colPerTurn}>{colPerTurn}</span>
            </div>
            <div className="cpg-track" ref={timelineRef} style={{ minWidth: horizon * turnPx }}>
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
          {rows.map(renderRow)}
          {hasUnfinished && (
            <div className="cpg-foot">
              <div className="cpg-left cpg-foot-label">
                <span>{t("constructionProjects.ganttTotal")}</span>
                <span className="cpg-peak">{t("constructionProjects.ganttPeak", { value: formatCompactAmount(peak, locale, true) })}</span>
              </div>
              <div className="cpg-track" style={{ minWidth: horizon * turnPx, height: STRIP_PX }}>
                {yearStarts.map((turn) => (
                  <span key={`y-${turn}`} className="cpg-foot-year" style={{ left: turn * turnPx }} aria-hidden="true" />
                ))}
                {totals.map((total, turn) => total > 0 && (
                  <span
                    key={turn}
                    className="cpg-total"
                    style={{ left: turn * turnPx, height: Math.max(1, total * stripScale) }}
                    title={`${formatEpochMonth(dayOf(turn), locale)}: ${formatCompactAmount(total, locale, true)}`}
                  />
                ))}
              </div>
              <div className="cpg-undetermined cpg-zoom">
                <div className="cpg-zoom-buttons">
                  <button
                    type="button"
                    className="cpg-zoom-btn"
                    disabled={clampedZoomIndex <= 0}
                    title={t("constructionProjects.zoomOut")}
                    aria-label={t("constructionProjects.zoomOut")}
                    onClick={() => onZoomIndexChange(clampedZoomIndex - 1)}
                  >
                    −
                  </button>
                  <button
                    type="button"
                    className="cpg-zoom-btn"
                    disabled={clampedZoomIndex >= GANTT_ZOOM_LEVELS.length - 1}
                    title={t("constructionProjects.zoomIn")}
                    aria-label={t("constructionProjects.zoomIn")}
                    onClick={() => onZoomIndexChange(clampedZoomIndex + 1)}
                  >
                    +
                  </button>
                </div>
                <span className="cpg-zoom-label">{Math.round(zoom * 100)}%</span>
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
