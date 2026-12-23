/**
 * System statistics window.
 *
 * A window_type="system_stats" popup opened from the system tray.
 * Combines the core's `GET /api/v1/stats/system` with local PC measurements from Tauri
 * (`get_client_system_stats`) in two columns, without tabs. The core may run on another machine,
 * so 3D and PC-wide values do not depend on the core.
 *   - Processing load: a single stacked bar showing the latest Epoch's processing time by major
 *     operation, with a table of the breakdown.
 *   - Entity counts: counts of entities that increase during play, with a button to redraw 3D.
 *   - System status: hardware information, core and 3D memory usage, and horizontal bars for
 *     PC-wide and game RAM/VRAM usage.
 *   - Simulation approximations: how many candidates are compared and how many samples are used for
 *     estimates. These are city settings, saved as soon as each one is changed.
 *
 * Processing times come directly from the core's recorded per-phase timings; the total is their sum.
 * Measurements are not saved, so display "No data" immediately after loading or before running an Epoch.
 * Problem size is an order-of-magnitude estimate of the main comparison combinations, based on entity counts.
 */

import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

import { buildApiUrl, describeError, fetchApi } from "../../utils/api";
import { sendSessionForceReload } from "../../utils/ipc";
import { resolveIntlLocale } from "../../utils/locale";
import { SettingsRow } from "../common/SettingsRow";
import "./SystemStatsWindow.css";
import { useHintbarText } from "../../utils/hintbar";

type GroupKey =
  | "market" | "realestate" | "labor" | "building_spawn" | "agent_spawn"
  | "routing" | "transit" | "environment" | "other";

type EpochGroup = {
  key: GroupKey;
  phase?: string | null; // The phase name when other is split by phase, only while the core's debugging features are enabled.
  ms: number;
  workload: number | null;
  terms: Record<string, number>;
};

/** The core's `GET /api/v1/stats/system`. Memory values refer to the core process. */
type CoreSystemStats = {
  epoch: { number: number; simulation_days: number; total_ms: number; groups: EpochGroup[] } | null;
  entities: {
    agents: number;
    citizens: number;
    zones: number;
    parcels: number;
    paths: number;
    nodes: number;
  };
  memory: { current_bytes: number | null; peak_bytes: number | null };
  environment: { cpu_count: number | null; os: string; device: string };
};

type ApproximationSetting = {
  value: number | boolean;
  default: number | boolean;
  minimum: number | boolean;
  maximum: number | boolean;
};

/** Keyed by setting, in display order. */
type Approximation = Record<string, ApproximationSetting>;

/** The core's `/api/v1/city/`. Only the approximation settings are used here. */
type CityResponse = { city: { approximation: Approximation } };

/** Tauri's `get_client_system_stats`. Each value is null on platforms other than Windows. */
type ClientSystemStats = {
  memory: {
    system_total_bytes: number | null;
    used_bytes: number | null;
    graphic: { current_bytes: number; peak_bytes: number | null } | null;
  };
  vram: { used_bytes: number; graphic_bytes: number | null } | null;
  environment: { cpu_name: string | null; gpu_name: string | null; gpu_memory_bytes: number | null };
};

type SystemStats = {
  epoch: CoreSystemStats["epoch"];
  entities: CoreSystemStats["entities"];
  memory: CoreSystemStats["memory"] & ClientSystemStats["memory"];
  vram: ClientSystemStats["vram"];
  environment: CoreSystemStats["environment"] & ClientSystemStats["environment"];
};

/**
 * Category colors. Assign dataviz's default categorical colors (for dark surfaces) in a fixed order.
 * Color vision accessibility and contrast have been verified against --flat-surface (#16202e).
 * Colors belong to categories, so changes in ordering or count do not reassign them.
 */
const GROUP_COLORS: Record<GroupKey, string> = {
  market: "#3987e5",
  realestate: "#d95926",
  labor: "#199e70",
  building_spawn: "#c98500",
  agent_spawn: "#d55181",
  routing: "#008300",
  transit: "#9085e9",
  environment: "#e66767",
  other: "#4b5b6e",
};

type SystemStatsWindowProps = {
  apiBaseUrl: string;
};

export function SystemStatsWindow({ apiBaseUrl }: SystemStatsWindowProps) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.systemStats"));
  const [stats, setStats] = useState<SystemStats | null>(null);
  const [approximation, setApproximation] = useState<Approximation>({});
  const [error, setError] = useState(false);
  const [epochExecuting, setEpochExecuting] = useState(false);

  const reload = useCallback(async (signal?: AbortSignal) => {
    try {
      const [core, { city }, client] = await Promise.all([
        fetchApi<CoreSystemStats>(buildApiUrl(apiBaseUrl, "/api/v1/stats/system"), { signal }),
        fetchApi<CityResponse>(buildApiUrl(apiBaseUrl, "/api/v1/city/"), { signal }),
        invoke<ClientSystemStats>("get_client_system_stats"),
      ]);
      if (signal?.aborted) return;
      setApproximation(city.approximation);
      setStats({
        epoch: core.epoch,
        entities: core.entities,
        memory: { ...core.memory, ...client.memory },
        vram: client.vram,
        environment: { ...core.environment, ...client.environment },
      });
      setError(false);
    } catch (err) {
      if (signal?.aborted) return;
      console.error("[SystemStats] failed to fetch", err);
      setError(true);
    }
  }, [apiBaseUrl]);

  useEffect(() => {
    const controller = new AbortController();
    void reload(controller.signal);
    return () => controller.abort();
  }, [reload]);

  useEffect(() => {
    const unlisten = listen<{ executing: boolean }>("epoch:executing", (event) => {
      setEpochExecuting(event.payload.executing);
      if (!event.payload.executing) void reload();
    });
    return () => {
      void unlisten.then((fn) => fn());
    };
  }, [reload]);

  const locale = resolveIntlLocale(i18n.language);
  const formatters = useMemo(() => ({
    count: new Intl.NumberFormat(locale),
    ms: new Intl.NumberFormat(locale, { maximumFractionDigits: 0 }),
    seconds: new Intl.NumberFormat(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 }),
    percent: new Intl.NumberFormat(locale, { style: "percent", minimumFractionDigits: 1, maximumFractionDigits: 1 }),
  }), [locale]);

  if (error && !stats) {
    return <div className="system-stats system-stats--message">{t("common.fetchError")}</div>;
  }
  if (!stats) {
    return <div className="system-stats system-stats--message">{t("common.loading")}</div>;
  }

  return (
    <div className="system-stats-frame">
      <div className="system-stats">
        <div className="system-stats-analysis">
          <div className="system-stats-overview">
            <SystemStatusSection stats={stats} formatters={formatters} />
            <EntitySection stats={stats} formatters={formatters} epochExecuting={epochExecuting} />
          </div>
          <EpochLoadSection stats={stats} formatters={formatters} />
        </div>
        <aside className="system-stats-sidebar" aria-label={t("systemStats.approximation.title")}>
          <ApproximationSection
            apiBaseUrl={apiBaseUrl}
            approximation={approximation}
            onChange={setApproximation}
            epochExecuting={epochExecuting}
          />
        </aside>
      </div>
    </div>
  );
}

type Formatters = {
  count: Intl.NumberFormat;
  ms: Intl.NumberFormat;
  seconds: Intl.NumberFormat;
  percent: Intl.NumberFormat;
};

type SectionProps = {
  stats: SystemStats;
  formatters: Formatters;
};

function EpochLoadSection({ stats, formatters }: SectionProps) {
  const { t } = useTranslation();
  const [hovered, setHovered] = useState<string | null>(null);
  const epoch = stats.epoch;

  if (!epoch || epoch.total_ms <= 0) {
    return (
      <section className="system-stats-section">
        <h3 className="system-stats-section-title">{t("systemStats.load.title")}</h3>
        <p className="system-stats-empty">{t("systemStats.load.noData")}</p>
      </section>
    );
  }

  const share = (ms: number) => ms / epoch.total_ms;
  const rowId = (group: EpochGroup) => group.phase ?? group.key;
  const label = (group: EpochGroup) => group.phase ?? t(`systemStats.group.${group.key}`);
  const describe = (group: EpochGroup) =>
    `${label(group)}: ${t("systemStats.load.ms", { value: formatters.ms.format(group.ms) })} (${formatters.percent.format(share(group.ms))})`;
  const formula = (group: EpochGroup) => {
    const terms = Object.fromEntries(Object.entries(group.terms).map(([key, value]) => [key, formatters.count.format(value)]));
    return t(`systemStats.workload.${group.key}`, terms);
  };

  return (
    <section className="system-stats-section">
      <h3 className="system-stats-section-title">{t("systemStats.load.title")}</h3>
      <div className="system-stats-headline">
        <span className="system-stats-headline-label">{t("systemStats.load.heading", { days: epoch.simulation_days })}</span>
        <span className="system-stats-headline-value">
          {t("systemStats.load.seconds", { value: formatters.seconds.format(epoch.total_ms / 1000) })}
        </span>
      </div>

      <div className="system-stats-bar" role="img" aria-label={epoch.groups.map(describe).join(", ")}>
        {epoch.groups.filter((group) => group.ms > 0).map((group) => (
          <div
            key={rowId(group)}
            className={`system-stats-bar-segment${hovered && hovered !== rowId(group) ? " is-dimmed" : ""}`}
            style={{ flexGrow: share(group.ms) * 100, backgroundColor: GROUP_COLORS[group.key] }}
            title={describe(group)}
            onMouseEnter={() => setHovered(rowId(group))}
            onMouseLeave={() => setHovered(null)}
          />
        ))}
      </div>

      <table className="system-stats-table">
        <thead>
          <tr>
            <th scope="col">{t("systemStats.load.colGroup")}</th>
            <th scope="col" className="is-number">{t("systemStats.load.colTime")}</th>
            <th scope="col" className="is-number" title={t("systemStats.load.workloadHint")}>{t("systemStats.load.colWorkload")}</th>
          </tr>
        </thead>
        <tbody>
          {epoch.groups.map((group) => (
            <tr
              key={rowId(group)}
              className={hovered === rowId(group) ? "is-hovered" : undefined}
              onMouseEnter={() => setHovered(rowId(group))}
              onMouseLeave={() => setHovered(null)}
            >
              <td>
                <span className="system-stats-swatch" style={{ backgroundColor: GROUP_COLORS[group.key] }} aria-hidden="true" />
                {label(group)}
              </td>
              <td className="is-number">{t("systemStats.load.ms", { value: formatters.ms.format(group.ms) })}</td>
              <td className="is-number" title={group.workload != null ? formula(group) : undefined}>
                {group.workload != null ? formatters.count.format(group.workload) : "—"}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

function EntitySection({ stats, formatters, epochExecuting }: SectionProps & { epochExecuting: boolean }) {
  const { t } = useTranslation();
  const { entities } = stats;
  const fmt = (value: number) => formatters.count.format(value);

  const rows: { key: string; value: number }[] = [
    { key: "agents", value: entities.agents },
    { key: "citizens", value: entities.citizens },
    { key: "zones", value: entities.zones },
    { key: "parcels", value: entities.parcels },
    { key: "paths", value: entities.paths },
    { key: "nodes", value: entities.nodes },
  ];

  return (
    <section className="system-stats-section">
      <h3 className="system-stats-section-title">{t("systemStats.entities.title")}</h3>
      <table className="system-stats-table system-stats-entities">
        <thead>
          <tr>
            <th scope="col">{t("systemStats.entities.colMetric")}</th>
            <th scope="col" className="is-number">{t("systemStats.entities.colCount")}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.key}>
              <th scope="row">{t(`systemStats.entities.${row.key}`)}</th>
              <td className="is-number system-stats-entity-count">{fmt(row.value)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <button
        type="button"
        className="system-stats-btn"
        disabled={epochExecuting}
        onClick={() => void sendSessionForceReload().catch(console.error)}
      >
        {t("systemStats.entities.redraw3d")}
      </button>
    </section>
  );
}

/** Formats bytes as GB (at least 1 GB) or MB. Unit symbols are shared across languages. */
function formatBytes(bytes: number | null, formatters: Formatters): string {
  if (bytes == null) return "—";
  if (bytes >= 1e9) return `${formatters.seconds.format(bytes / 1e9)}GB`;
  return `${formatters.ms.format(bytes / 1e6)}MB`;
}

/** Shows the usable capacity reported by the driver or OS in integer GB, close to the product's advertised capacity. */
function formatCapacity(bytes: number, formatters: Formatters): string {
  return `${formatters.ms.format(bytes / 1024 ** 3)}GB`;
}

/**
 * A horizontal bar whose full length is installed capacity. Gray shows total PC usage, and green
 * shows this game's usage (overlaid). Keep green within gray even if measurement timing differences
 * or pages shared across processes make it larger, preserving the meaning of the bar.
 */
function UsageBar({ label, total, pcUsed, game, formatters }: {
  label: string;
  total: number;
  pcUsed: number | null;
  game: number;
  formatters: Formatters;
}) {
  const { t } = useTranslation();
  const used = pcUsed ?? game;
  const ratio = (bytes: number) => `${Math.min(1, Math.max(0, bytes / total)) * 100}%`;
  const tooltip = t("systemStats.status.usageTooltip", {
    pc: formatBytes(used, formatters),
    game: formatBytes(game, formatters),
    total: formatCapacity(total, formatters),
  });
  return (
    <div className="system-stats-usage" title={tooltip}>
      <div className="system-stats-usage-head">
        <span className="system-stats-core-label">{label}</span>
        <span>{formatBytes(used, formatters)} / {formatCapacity(total, formatters)}</span>
      </div>
      <div className="system-stats-usage-bar" role="img" aria-label={`${label} ${tooltip}`}>
        <div className="system-stats-usage-pc" style={{ width: ratio(used) }} />
        <div className="system-stats-usage-game" style={{ width: ratio(Math.min(game, used)) }} />
      </div>
    </div>
  );
}

function SystemStatusSection({ stats, formatters }: SectionProps) {
  const { t } = useTranslation();
  const { current_bytes: current, peak_bytes: peak, system_total_bytes: total, used_bytes: pcUsed, graphic } = stats.memory;
  const { vram } = stats;
  const env = stats.environment;
  const gameMemory = (current ?? 0) + (graphic?.current_bytes ?? 0);
  const ramBar = total && current != null ? { total, pcUsed: pcUsed ?? null, game: gameMemory } : null;
  const vramBar = vram && env.gpu_memory_bytes
    ? { total: env.gpu_memory_bytes, pcUsed: vram.used_bytes, game: vram.graphic_bytes ?? 0 }
    : null;

  return (
    <section className="system-stats-section">
      <h3 className="system-stats-section-title">{t("systemStats.status.title")}</h3>
      <div className="system-stats-status-text">
        <p>{env.cpu_name || "—"}</p>
        {env.gpu_name && <p>{env.gpu_name}{env.gpu_memory_bytes != null ? ` ${formatCapacity(env.gpu_memory_bytes, formatters)}` : ""}</p>}
        <p>{total != null ? formatCapacity(total, formatters) : "—"} RAM</p>
        <p>{t("systemStats.status.gpuDisabled")}</p>
      </div>
      <div className="system-stats-status-text system-stats-core-status">
        <p className="system-stats-core-label">[{t("systemStats.status.coreSimulator")}]</p>
        <p>{t("systemStats.status.currentMemory", { value: formatBytes(current, formatters) })}</p>
        <p>{t("systemStats.status.peakMemory", { value: formatBytes(peak, formatters) })}</p>
      </div>
      {graphic && <div className="system-stats-status-text system-stats-core-status">
        <p className="system-stats-core-label">[{t("systemStats.status.graphic")}]</p>
        <p>{t("systemStats.status.currentMemory", { value: formatBytes(graphic.current_bytes, formatters) })}</p>
        <p>{t("systemStats.status.peakMemory", { value: formatBytes(graphic.peak_bytes, formatters) })}</p>
        {vram?.graphic_bytes != null && <p>{t("systemStats.status.currentVram", { value: formatBytes(vram.graphic_bytes, formatters) })}</p>}
      </div>}
      {(ramBar || vramBar) && <div className="system-stats-usage-group">
        {ramBar && <UsageBar label="RAM" {...ramBar} formatters={formatters} />}
        {vramBar && <UsageBar label="VRAM" {...vramBar} formatters={formatters} />}
        <div className="system-stats-usage-legend">
          <span><i className="system-stats-usage-swatch is-pc" aria-hidden="true" />{t("systemStats.status.legendPc")}</span>
          <span><i className="system-stats-usage-swatch is-game" aria-hidden="true" />{t("systemStats.status.legendGame")}</span>
        </div>
      </div>}
    </section>
  );
}

type ApproximationSectionProps = {
  apiBaseUrl: string;
  approximation: Approximation;
  onChange: (approximation: Approximation) => void;
  epochExecuting: boolean;
};

/**
 * Simulation approximations. Rows follow the core's list of settings: on/off settings use a segmented
 * control and the rest use a number field. Changes apply from the next Epoch; the core rejects city
 * changes while an Epoch is running. Rows use shared settings form components, so only this section has
 * text dimensions fixed in px (SettingsForm.css).
 */
function ApproximationSection({ apiBaseUrl, approximation, onChange, epochExecuting }: ApproximationSectionProps) {
  const { t } = useTranslation();
  const [error, setError] = useState<string | null>(null);
  const settings = Object.entries(approximation);

  /** null returns a setting to its default. */
  async function save(changes: Record<string, number | boolean | null>) {
    setError(null);
    try {
      const { city } = await fetchApi<CityResponse>(buildApiUrl(apiBaseUrl, "/api/v1/city/"), {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ approximation: changes }),
      });
      onChange(city.approximation);
    } catch (err) {
      setError(describeError(err));
    }
  }

  return (
    <section className="system-stats-section system-stats-approximation">
      <h3 className="system-stats-section-title">{t("systemStats.approximation.title")}</h3>
      <p className="system-stats-approximation-text">{t("systemStats.approximation.description")}</p>
      <div className="system-stats-warning" role="note">
        <strong>{t("systemStats.approximation.warning")}</strong>
      </div>
      <div className="settings-card">
        {settings.map(([key, setting]) => {
          const label = t(`systemStats.approximation.item.${key}`);
          return (
            <SettingsRow key={key} label={label}>
              {typeof setting.value === "boolean" ? (
                <div className="settings-seg" role="group" aria-label={label}>
                  {[false, true].map((enabled) => (
                    <button
                      key={String(enabled)}
                      className={`settings-seg-btn ${setting.value === enabled ? "active" : ""}`}
                      type="button"
                      aria-pressed={setting.value === enabled}
                      disabled={epochExecuting}
                      onClick={() => setting.value !== enabled && void save({ [key]: enabled })}
                    >
                      {t(`systemStats.approximation.${enabled ? "on" : "off"}`)}
                    </button>
                  ))}
                </div>
              ) : (
                <ApproximationNumber
                  label={label}
                  value={setting.value}
                  minimum={Number(setting.minimum)}
                  maximum={Number(setting.maximum)}
                  disabled={epochExecuting}
                  onCommit={(value) => save({ [key]: value })}
                />
              )}
              {key.endsWith("_percent") && <span className="settings-unit">%</span>}
            </SettingsRow>
          );
        })}
      </div>
      {error && <p className="system-stats-error" role="alert">{error}</p>}
      <button
        className="system-stats-btn"
        type="button"
        disabled={epochExecuting || settings.every(([, setting]) => setting.value === setting.default)}
        onClick={() => void save(Object.fromEntries(settings.map(([key]) => [key, null])))}
      >
        {t("systemStats.approximation.reset")}
      </button>
    </section>
  );
}

type ApproximationNumberProps = {
  label: string;
  value: number;
  minimum: number;
  maximum: number;
  disabled: boolean;
  onCommit: (value: number) => Promise<void>;
};

/** Number field saved on blur or Enter, limited to the allowed range. It shows the saved value except while editing. */
function ApproximationNumber({ label, value, minimum, maximum, disabled, onCommit }: ApproximationNumberProps) {
  const [draft, setDraft] = useState<string | null>(null);

  async function commit() {
    if (draft === null) return;
    const next = draft === "" ? value : Math.min(maximum, Math.max(minimum, Math.round(Number(draft))));
    if (next !== value) {
      setDraft(String(next));
      await onCommit(next);
    }
    setDraft(null);
  }

  return (
    <input
      className="settings-number"
      type="number"
      min={minimum}
      max={maximum}
      step={1}
      aria-label={label}
      value={draft ?? value}
      disabled={disabled}
      onChange={(event) => setDraft(event.target.value)}
      onBlur={() => void commit()}
      onKeyDown={(event) => {
        if (event.key === "Enter") event.currentTarget.blur();
      }}
    />
  );
}
