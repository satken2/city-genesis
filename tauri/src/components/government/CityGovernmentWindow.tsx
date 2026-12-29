/**
 * City government window
 *
 * Popup with window_type="city_government", opened by clicking the city name in the cockpit.
 * Shows city overview (name, population, unemployment rate, average wage, average rent, city score) and
 * `/city/records` on the left, and all public agents grouped by building category (`bd_category`) on the
 * right. Categories with at least one facility appear as tabs in `BD_CATEGORY_*` order, reusing construction
 * panel labels. Columns display metrics present in the active category's rows.
 *
 * Change the city name through `name` in `PATCH /api/v1/city/`, then emit the global `city:renamed` event.
 * Rust's session polling updates the HUD name every few seconds; this notification applies it immediately.
 *
 * The emblem and city flag above the name open the emblem and flag editor (CityInsigniaButton).
 */

import { useCurrencyUnit } from "../../hooks/useCurrencyUnit";
import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { emit } from "@tauri-apps/api/event";

import { PLAY_MODE_READ_ONLY } from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { usePlayMode } from "../../hooks/usePlayMode";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import type { GovernmentAgent } from "../../types";
import { EditableLabel } from "../common/EditableLabel";
import { FlatTabs } from "../common/FlatTabs";
import { SortableAgentTable, type SortableAgentColumn } from "../common/SortableAgentTable";
import { StatusBadge } from "../common/StatusBadge";
import { CityInsigniaButton } from "./CityInsigniaButton";
import { CityRecords, type CityRecordsData } from "./CityRecords";
import "./CityGovernmentWindow.css";
import { useHintbarText } from "../../utils/hintbar";

/** Maximum city name length, limited to fit the cockpit UI and remain practical as a save name. */
const CITY_NAME_MAX_LENGTH = 40;

type CityOverview = {
  name: string;
  population: number;
  unemployment_rate: number;
  average_wage: number;
  average_rent: number;
  city_score: number;
};

type MetricKey = Exclude<keyof GovernmentAgent, "agent_id" | "name" | "variant" | "status">;

// Canonical metric column order; each category tab displays only the metrics present in its rows.
const METRIC_ORDER: MetricKey[] = [
  "enrolled",
  "max_students",
  "enrollment_rate",
  "supply_floor",
  "occupancy_rate",
  "rent",
  "capacity",
  "import_handling",
  "export_handling",
  "production",
  "sold_amount",
  "price",
  "balance",
  "utilization_rate",
];

type Format = "integer" | "decimal" | "percent" | "tons" | "money" | "price";

const METRICS: Record<MetricKey, { labelKey: string; format: Format }> = {
  enrolled: { labelKey: "cityGovernment.enrolled", format: "integer" },
  max_students: { labelKey: "cityGovernment.maxStudents", format: "integer" },
  enrollment_rate: { labelKey: "cityGovernment.enrollmentRate", format: "percent" },
  supply_floor: { labelKey: "cityGovernment.supplyFloor", format: "integer" },
  occupancy_rate: { labelKey: "cityGovernment.occupancyRate", format: "percent" },
  rent: { labelKey: "cityGovernment.rent", format: "money" },
  capacity: { labelKey: "cityGovernment.capacity", format: "tons" },
  import_handling: { labelKey: "cityGovernment.importHandling", format: "tons" },
  export_handling: { labelKey: "cityGovernment.exportHandling", format: "tons" },
  production: { labelKey: "cityGovernment.production", format: "decimal" },
  sold_amount: { labelKey: "cityGovernment.soldAmount", format: "decimal" },
  price: { labelKey: "cityGovernment.price", format: "price" },
  balance: { labelKey: "publicFacilities.balance", format: "money" },
  utilization_rate: { labelKey: "publicFacilities.utilizationRate", format: "percent" },
};

function formatMetric(value: number, format: Format, locale: string): string {
  switch (format) {
    case "money":
      return formatExactAmount(value, locale, false, { maximumFractionDigits: 0 });
    case "price":
      return formatExactAmount(value, locale, false, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
    case "percent":
      return `${Math.round(value * 100)}%`;
    case "decimal":
      return value.toLocaleString(locale, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
    case "tons":
      return `${value.toLocaleString(locale, { maximumFractionDigits: 0 })} t`;
    default:
      return value.toLocaleString(locale, { maximumFractionDigits: 0 });
  }
}

function variantName(masterData: ReturnType<typeof useMasterData>, variant: number): string {
  return masterData?.agents?.[variant]?.display_name ?? String(variant);
}

/** List columns: status, name, and variant shared across categories, followed by metrics present in the active tab. */
function buildColumns(
  metrics: MetricKey[],
  t: ReturnType<typeof useTranslation>["t"],
  locale: string,
  masterData: ReturnType<typeof useMasterData>,
): SortableAgentColumn<GovernmentAgent>[] {
  return [
    {
      key: "status",
      label: t("agentList.colStatus"),
      align: "center",
      render: (a) => <StatusBadge status={a.status} />,
      sortValue: (a) => a.status,
    },
    {
      key: "name",
      label: t("agentList.colName"),
      render: (a) => a.name,
      sortValue: (a) => a.name,
    },
    {
      key: "variant",
      label: t("agentList.colVariant"),
      render: (a) => variantName(masterData, a.variant),
      sortValue: (a) => variantName(masterData, a.variant),
    },
    ...metrics.map((key) => ({
      key,
      label: t(METRICS[key].labelKey),
      align: "right" as const,
      render: (a: GovernmentAgent) => {
        const value = a[key];
        return value == null ? "—" : formatMetric(value, METRICS[key].format, locale);
      },
      sortValue: (a: GovernmentAgent) => a[key] ?? 0,
    })),
  ];
}

export function CityGovernmentWindow({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.cityGovernment"));
  useCurrencyUnit();
  const masterData = useMasterData();
  const locale = resolveIntlLocale(i18n.language);
  const [refreshKey, setRefreshKey] = useState(0);
  const epochExecuting = useEpochExecuting(() => setRefreshKey((key) => key + 1));
  const readOnly = usePlayMode(apiBaseUrl) === PLAY_MODE_READ_ONLY || epochExecuting;

  const [overview, setOverview] = useState<CityOverview | null>(null);
  const [records, setRecords] = useState<CityRecordsData | null>(null);
  const [groups, setGroups] = useState<Record<string, GovernmentAgent[]>>({});
  const [activeCategory, setActiveCategory] = useState<string | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    (async () => {
      try {
        const [cityRes, agentsRes, recordsRes] = await Promise.all([
          fetchApi<{ city: CityOverview }>(buildApiUrl(apiBaseUrl, "/api/v1/city/"), {
            signal: controller.signal,
          }),
          fetchApi<{ groups: Record<string, GovernmentAgent[]> }>(
            buildApiUrl(apiBaseUrl, "/api/v1/city/government-agents"),
            { signal: controller.signal },
          ),
          fetchApi<CityRecordsData>(buildApiUrl(apiBaseUrl, "/api/v1/city/records"), { signal: controller.signal }),
        ]);
        if (controller.signal.aborted) return;
        setOverview(cityRes.city);
        setGroups(agentsRes.groups);
        setRecords(recordsRes);
      } catch (err) {
        if (controller.signal.aborted) return;
        console.error("[CityGovernment] failed to fetch", err);
        setError(t("common.fetchError"));
      }
    })();
    return () => {
      controller.abort();
    };
  }, [apiBaseUrl, t, refreshKey]);

  const handleRename = useCallback(
    async (name: string) => {
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city/"), {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name }),
      });
      setOverview((prev) => (prev ? { ...prev, name } : prev));
      await emit("city:renamed", { name });
    },
    [apiBaseUrl],
  );

  const categoryKeys = useMemo(
    () =>
      Object.entries(groups)
        .filter(([, rows]) => rows.length > 0)
        .map(([key]) => key)
        .sort((a, b) => Number(a) - Number(b)),
    [groups],
  );
  const selectedCategory =
    activeCategory !== null && categoryKeys.includes(activeCategory)
      ? activeCategory
      : (categoryKeys[0] ?? null);
  const activeRows = useMemo(
    () => (selectedCategory !== null ? (groups[selectedCategory] ?? []) : []),
    [groups, selectedCategory],
  );
  const visibleMetrics = useMemo(
    () => METRIC_ORDER.filter((key) => activeRows.some((row) => row[key] != null)),
    [activeRows],
  );
  const columns = useMemo(
    () => buildColumns(visibleMetrics, t, locale, masterData),
    [visibleMetrics, t, locale, masterData],
  );
  const tabs = useMemo(
    () => categoryKeys.map((key) => ({ id: key, label: t(`building_construction.category.${key}`) })),
    [categoryKeys, t],
  );

  if (error) {
    return <div className="city-gov__message city-gov__message--error">{error}</div>;
  }
  if (!overview) {
    return <div className="city-gov__message">{t("common.loading")}</div>;
  }

  const stats: { key: string; label: string; value: string; unit?: string }[] = [
    {
      key: "population",
      label: t("cityGovernment.population"),
      value: overview.population.toLocaleString(locale),
      unit: t("cityGovernment.unitPeople"),
    },
    {
      key: "unemployment",
      label: t("cityGovernment.unemploymentRate"),
      value: `${(overview.unemployment_rate * 100).toFixed(1)}%`,
    },
    {
      key: "wage",
      label: t("cityGovernment.averageWage"),
      value: formatExactAmount(Math.round(overview.average_wage), locale, true),
      unit: t("cityGovernment.unitPerPersonDay"),
    },
    {
      key: "rent",
      label: t("cityGovernment.averageRent"),
      value: formatExactAmount(Math.round(overview.average_rent), locale, true),
      unit: t("cityGovernment.unitPerAreaDay"),
    },
    {
      key: "score",
      label: t("cityGovernment.cityScore"),
      value: overview.city_score.toLocaleString(locale, { maximumFractionDigits: 1 }),
    },
  ];

  return (
    <div className="city-gov">
      <section className="city-gov__overview">
        <CityInsigniaButton apiBaseUrl={apiBaseUrl} disabled={readOnly} />
        {readOnly ? (
          <span className="city-gov__name">{overview.name}</span>
        ) : (
          <EditableLabel
            value={overview.name}
            maxLength={CITY_NAME_MAX_LENGTH}
            textClassName="city-gov__name"
            onSave={handleRename}
          />
        )}
        <dl className="city-gov__stats">
          {stats.map((stat) => (
            <div key={stat.key} className="city-gov__stat">
              <dt>{stat.label}</dt>
              <dd>
                {stat.value}
                {stat.unit && <span className="city-gov__unit">{stat.unit}</span>}
              </dd>
            </div>
          ))}
        </dl>
        {records && <CityRecords records={records} />}
      </section>

      <section className="city-gov__agents">
        {tabs.length > 0 && selectedCategory !== null && (
          <FlatTabs<string>
            tabs={tabs}
            active={selectedCategory}
            onChange={setActiveCategory}
            label={t("cityGovernment.categories")}
          />
        )}
        <SortableAgentTable
          key={selectedCategory ?? "empty"}
          columns={columns}
          rows={activeRows}
          emptyText={t("cityGovernment.empty")}
        />
      </section>
    </div>
  );
}
