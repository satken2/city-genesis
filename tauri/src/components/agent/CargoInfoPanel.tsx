/**
 * 荷役情報コンポーネント
 *
 * 輸出入拠点(TYPE_TRADE)の詳細パネル内の荷役タブに表示する。
 * 能力・稼働率サマリーに続き、輸入(都市への販売)と輸出(都市からの買取)を
 * 「商品名・メーター・取扱量」の1行構成で並べる。
 * 能力と合計は重量(t)、個別品目は各商品の単位で表示する。
 *
 * 品目別データは SoA と行ストアに分散しており single_agent スキーマに含まれないため、
 * GET /api/v1/agents/{id}/cargo から取得する。
 * 各行のメーターは割当量そのものをバーの長さ(淡色)で表し、内部の濃色バーで実績取扱量を示す(FloorOccupancyBar と同じ視覚ルール)。
 */

import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import type { AgentData, MasterData } from "../../types";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useEpochPeriodUnit } from "../../hooks/useEpochPeriodUnit";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { DataList } from "../common/DataList";
import "./CargoInfoPanel.css";

type CargoProduct = {
  product_id: number;
  allocation: number;
  handled: number;
  price: number;
  lost?: number;
};

type CargoInfoResponse = {
  /** Capacity by direction (t/epoch). Hubs with raw materials use the smaller of the area limit and received-material capacity. */
  capacity_per_epoch: number;
  /** Capacity determined solely by floor area (t/epoch). */
  area_capacity_per_epoch: number;
  /** Throughput supported by received raw materials (t/epoch). For international freight stations, this is capacity delivered by international freight lines. Null for hubs whose raw materials do not limit throughput (hubs without raw materials, and ports connected to the ocean shipping lane). */
  material_capacity_per_epoch: number | null;
  /** Total actual throughput by direction (t). Item units differ, so receive the total in tonnes for comparison with capacity. */
  import_handled_tons: number;
  export_handled_tons: number;
  imports: CargoProduct[];
  exports: CargoProduct[];
};

type CargoInfoPanelProps = {
  agent: AgentData;
  apiBaseUrl: string;
};

/** Throughput formatting (thousands separators and up to one decimal place). */
function formatAmount(value: number): string {
  return value.toLocaleString(undefined, { maximumFractionDigits: 1 });
}

type CargoDirectionSectionProps = {
  direction: "import" | "export";
  products: CargoProduct[];
  masterData: MasterData | null;
};

/**
 * 片方向(輸入または輸出)の品目一覧。
 * ラッパークラス cargo--import / cargo--export で輸入を青、輸出を緑に切り替える。
 */
function CargoDirectionSection({ direction, products, masterData }: CargoDirectionSectionProps) {
  const { t } = useTranslation();
  const isImport = direction === "import";

  // 全品目中の最大値(割当量と実績取扱量の大きい方)をメーター幅100%の基準にする。
  // 品目ごとに単位は異なるため厳密な量比較ではなく、この拠点の主力品目を直感的に示す相対表示とする。
  const maxValue = products.reduce(
    (max, p) => Math.max(max, p.allocation, p.handled),
    0,
  );

  // 実績取扱量の降順(同値は割当量の降順)で主力品目を先頭に並べる。
  const rows = [...products].sort(
    (a, b) => b.handled - a.handled || b.allocation - a.allocation,
  );

  const handledLabel = isImport
    ? t("cargo.handledImport", "販売量")
    : t("cargo.handledExport", "買取量");

  return (
    <div className={`cargo--${direction}`}>
      <div className="cargo-section-head">
        <h4 className="cargo-products-title">
          {isImport
            ? t("cargo.importSectionTitle", "輸入")
            : t("cargo.exportSectionTitle", "輸出")}
        </h4>
        {rows.length > 0 && (
          <div className="cargo-legend">
            <span className="cargo-legend__item">
              <span className="cargo-legend__swatch cargo-legend__swatch--handled" />
              {handledLabel}
            </span>
            <span className="cargo-legend__item">
              <span className="cargo-legend__swatch cargo-legend__swatch--allocation" />
              {t("cargo.allocation", "割当量")}
            </span>
          </div>
        )}
      </div>

      {rows.length === 0 ? (
        <p className="agent-detail-muted">{t("cargo.noProducts", "取扱品目がありません")}</p>
      ) : (
        <div className="cargo-rows">
          {rows.map((row) => {
            const product = masterData?.products[row.product_id];
            const displayName = product?.display_name ?? String(row.product_id);
            const unit = product?.unit ?? "";
            const meterSpan = Math.max(row.allocation, row.handled);
            const allocPct = maxValue > 0 ? (meterSpan / maxValue) * 100 : 0;
            const handledPct =
              meterSpan > 0 ? Math.min((row.handled / meterSpan) * 100, 100) : 0;
            const handledText = unit
              ? `${formatAmount(row.handled)} ${unit}`
              : formatAmount(row.handled);

            return (
              <div key={row.product_id} className="cargo-row">
                <span className="cargo-row__name" title={displayName}>
                  {displayName}
                </span>
                <div className="cargo-row__meter">
                  {meterSpan > 0 && (
                    <div
                      className="cargo-row__allocation"
                      style={{ width: `${allocPct}%` }}
                    >
                      {row.handled > 0 && (
                        <div
                          className="cargo-row__handled"
                          style={{ width: `${handledPct}%` }}
                        />
                      )}
                    </div>
                  )}
                </div>
                <span className="cargo-row__value">{handledText}</span>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

export function CargoInfoPanel({ agent, apiBaseUrl }: CargoInfoPanelProps) {
  const { t } = useTranslation();
  const masterData = useMasterData();
  const [cargo, setCargo] = useState<CargoInfoResponse | null>(null);
  const [error, setError] = useState(false);
  const periodUnit = useEpochPeriodUnit(apiBaseUrl);

  // The agent reference changes whenever the detail panel refetches the agent,
  // so refetch cargo information as well to follow values updated after an epoch.
  useEffect(() => {
    const controller = new AbortController();
    setError(false);
    const url = buildApiUrl(apiBaseUrl, `/api/v1/agents/${agent.agent_id}/cargo`);
    fetchApi<CargoInfoResponse>(url, { signal: controller.signal })
      .then((res) => {
        if (!controller.signal.aborted) setCargo(res);
      })
      .catch((err: unknown) => {
        if (!controller.signal.aborted) {
          console.error("Failed to fetch cargo info:", err);
          setError(true);
        }
      });
    return () => controller.abort();
  }, [apiBaseUrl, agent]);

  if (error) {
    return (
      <section className="agent-detail-section">
        <h3 className="agent-detail-section-title">{t("cargo.title", "荷役情報")}</h3>
        <p className="agent-detail-muted">{t("common.fetchError")}</p>
      </section>
    );
  }

  if (!cargo) {
    return (
      <section className="agent-detail-section">
        <h3 className="agent-detail-section-title">{t("cargo.title", "荷役情報")}</h3>
        <p className="agent-detail-muted">{t("common.loading")}</p>
      </section>
    );
  }


  return (
    <section className="agent-detail-section cargo">
      <h3 className="agent-detail-section-title">{t("cargo.title", "荷役情報")}</h3>

      <div className="agent-detail-grid">
        <span className="agent-detail-label">{t("cargo.capacity", "取扱能力")}</span>
        <span className="agent-detail-value">
          {formatAmount(cargo.capacity_per_epoch)} t
          <span className="cargo-unit-suffix">
            {t("cargo.perPeriod", { context: periodUnit })}
          </span>
        </span>

        {cargo.material_capacity_per_epoch != null && (
          <>
            <span className="agent-detail-label">{t("cargo.materialCapacity", "原材料による上限")}</span>
            <span className="agent-detail-value">{formatAmount(cargo.material_capacity_per_epoch)} t</span>

            <span className="agent-detail-label">{t("cargo.areaCapacity", "面積による上限")}</span>
            <span className="agent-detail-value">{formatAmount(cargo.area_capacity_per_epoch)} t</span>
          </>
        )}

        <span className="agent-detail-label">{t("cargo.importHandled", "輸入取扱量")}</span>
        <span className="agent-detail-value">{formatAmount(cargo.import_handled_tons)} t</span>

        <span className="agent-detail-label">{t("cargo.exportHandled", "輸出取扱量")}</span>
        <span className="agent-detail-value">{formatAmount(cargo.export_handled_tons)} t</span>

        {agent.utilization != null && (
          <>
            <span className="agent-detail-label">{t("cargo.utilization", "稼働率")}</span>
            <span className="agent-detail-value">
              <DataList
                values={agent.utilization}
                formatter={(v) => `${(v * 100).toFixed(1)}%`}
                clampRange={[0, 1]}
              />
            </span>
          </>
        )}
      </div>

      <CargoDirectionSection direction="import" products={cargo.imports} masterData={masterData} />
      <CargoDirectionSection direction="export" products={cargo.exports} masterData={masterData} />
    </section>
  );
}
