import { resolveIntlLocale } from "../../../utils/locale";
import { formatExactAmount } from "../../../utils/money";
/**
 * Economy tab component.
 *
 * Content of the statistics window's "Economy" tab.
 * Shows the latest completed epoch of GET /api/v1/stats/market_price (the history the trend overlay also uses):
 * average prices, production, consumption, exports, and imports for each unregulated good in the product master.
 * Splits the table into retail products and industrial materials; omits goods in neither category
 * (services, infrastructure, transport, etc.). Bars in quantity cells scale with monetary value
 * (quantity × average price), relative to the active tab's maximum amount and colored by column.
 * Displayed values remain quantities. Clicking a row opens that good's economic trends over the tab.
 */

import { useState } from "react";
import { useTranslation } from "react-i18next";
import { useMasterData } from "../../../contexts/MasterDataContext";
import { GOODS_MATERIAL, GOODS_RETAIL } from "../../../constants";
import { FlatTabs } from "../../common/FlatTabs";
import { useEpochCachedStats } from "../useEpochCache";
import { EconomyTrendOverlay, type MarketPriceStats } from "./EconomyTrendOverlay";
import "./EconomyTab.css";

const latest = (values: number[] | undefined): number => values?.[values.length - 1] ?? 0;

type GoodsTab = "retail" | "material";

const GOODS_TABS: { id: GoodsTab; goodsType: number; labelKey: string }[] = [
  { id: "retail", goodsType: GOODS_RETAIL, labelKey: "statistics.economyRetail" },
  { id: "material", goodsType: GOODS_MATERIAL, labelKey: "statistics.economyMaterial" },
];

export function EconomyTab({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t, i18n } = useTranslation();
  const locale = resolveIntlLocale(i18n.language);
  const masterData = useMasterData();
  const [activeTab, setActiveTab] = useState<GoodsTab>("retail");
  const [trendProduct, setTrendProduct] = useState<{ id: number; name: string } | null>(null);
  const { data, loading, error } = useEpochCachedStats<MarketPriceStats>(apiBaseUrl, "/api/v1/stats/market_price");

  if (loading) {
    return <div className="econ-tab__loading">{t("common.loading")}</div>;
  }

  if (error || !data || !masterData) {
    return <div className="econ-tab__error">{t("common.fetchError")}: {error || "No data"}</div>;
  }

  const series = new Map(data.products.map((product) => [product.product_id, product]));

  // Exclude regulated products with controlled prices from economic scale comparisons.
  const goodsType = GOODS_TABS.find((tab) => tab.id === activeTab)!.goodsType;
  const products = Object.entries(masterData.products)
    .filter(([, product]) => product.type === goodsType && !product.regulated)
    .map(([id, product]) => ({
      id: Number(id),
      displayName: product.display_name,
      unit: product.unit,
      type: product.type,
    }))
    .sort((a, b) => a.id - b.id);

  // Build cell data and calculate the maximum within the tab (exclude rows with zero production, consumption, exports, and imports).
  let maxValue = 0;
  const tableRows = products
    .map((p) => {
      const history = series.get(p.id);
      return {
        ...p,
        price: latest(history?.average_prices),
        production: latest(history?.total_production),
        consumption: latest(history?.total_consumption),
        exports: latest(history?.total_exports),
        imports: latest(history?.total_imports),
      };
    })
    .filter(
      (row) =>
        !(
          row.production === 0 &&
          row.consumption === 0 &&
          row.exports === 0 &&
          row.imports === 0
        )
    );

  tableRows.forEach((row) => {
    maxValue = Math.max(
      maxValue,
      row.production * row.price,
      row.consumption * row.price,
      row.exports * row.price,
      row.imports * row.price,
    );
  });

  return (
    <div className="econ-tab">
      <h2 className="agent-detail-section-title econ-tab__title">{t("statistics.economyTitle")}</h2>
      <div className="econ-tab__body">
        <FlatTabs<GoodsTab>
          tabs={GOODS_TABS.map((tab) => ({ id: tab.id, label: t(tab.labelKey) }))}
          active={activeTab}
          onChange={setActiveTab}
        />
        <div className="econ-tab__table-container">
          <table className="econ-table">
            <thead>
              <tr>
                <th className="econ-table__header">{t("statistics.colProduct")}</th>
                <th className="econ-table__header econ-table__header--right">{t("statistics.colPrice")}</th>
                <th className="econ-table__header">{t("statistics.colProduction")}</th>
                <th className="econ-table__header">{t("statistics.colConsumption")}</th>
                <th className="econ-table__header">{t("statistics.colExport")}</th>
                <th className="econ-table__header">{t("statistics.colImport")}</th>
              </tr>
            </thead>
            <tbody>
              {tableRows.map((row) => {
                const prodWidth = maxValue > 0 ? (row.production * row.price / maxValue) * 100 : 0;
                const consWidth = maxValue > 0 ? (row.consumption * row.price / maxValue) * 100 : 0;
                const expWidth = maxValue > 0 ? (row.exports * row.price / maxValue) * 100 : 0;
                const impWidth = maxValue > 0 ? (row.imports * row.price / maxValue) * 100 : 0;
  
                return (
                  <tr
                    key={row.id}
                    className="econ-table__row"
                    onClick={() => setTrendProduct({ id: row.id, name: row.displayName })}
                  >
                    <td className="econ-table__cell econ-table__cell--product">
                      {row.displayName} <span className="econ-table__id">({row.id})</span>
                    </td>
                    <td className="econ-table__cell econ-table__cell--price econ-table__cell--right">
                      {row.price > 0
                        ? formatExactAmount(row.price, locale, false, { maximumFractionDigits: 1 })
                        : "-"}
                    </td>
                    <td className="econ-table__cell econ-table__cell--bar econ-table__cell--production">
                      <div
                        className="econ-table__bar econ-table__bar--production"
                        style={{ width: `${prodWidth}%` }}
                      />
                      <span className="econ-table__value">
                        {row.production > 0
                          ? `${row.production.toLocaleString(undefined, {
                              minimumFractionDigits: 1,
                              maximumFractionDigits: 1,
                            })} ${row.unit}`
                          : "-"}
                      </span>
                    </td>
                    <td className="econ-table__cell econ-table__cell--bar econ-table__cell--consumption">
                      <div
                        className="econ-table__bar econ-table__bar--consumption"
                        style={{ width: `${consWidth}%` }}
                      />
                      <span className="econ-table__value">
                        {row.consumption > 0
                          ? `${row.consumption.toLocaleString(undefined, {
                              minimumFractionDigits: 1,
                              maximumFractionDigits: 1,
                            })} ${row.unit}`
                          : "-"}
                      </span>
                    </td>
                    <td className="econ-table__cell econ-table__cell--bar econ-table__cell--export">
                      <div
                        className="econ-table__bar econ-table__bar--export"
                        style={{ width: `${expWidth}%` }}
                      />
                      <span className="econ-table__value">
                        {row.exports > 0
                          ? `${row.exports.toLocaleString(undefined, {
                              minimumFractionDigits: 1,
                              maximumFractionDigits: 1,
                            })} ${row.unit}`
                          : "-"}
                      </span>
                    </td>
                    <td className="econ-table__cell econ-table__cell--bar econ-table__cell--import">
                      <div
                        className="econ-table__bar econ-table__bar--import"
                        style={{ width: `${impWidth}%` }}
                      />
                      <span className="econ-table__value">
                        {row.imports > 0
                          ? `${row.imports.toLocaleString(undefined, {
                              minimumFractionDigits: 1,
                              maximumFractionDigits: 1,
                            })} ${row.unit}`
                          : "-"}
                      </span>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>
      {trendProduct && (
        <EconomyTrendOverlay
          apiBaseUrl={apiBaseUrl}
          productId={trendProduct.id}
          productName={trendProduct.name}
          onClose={() => setTrendProduct(null)}
        />
      )}
    </div>
  );
}
