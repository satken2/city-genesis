import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { PRODUCT_MEDICAL_SERVICES } from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { useHintbarText } from "../../utils/hintbar";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import "./HouseholdDemandPanel.css";

type Kind = "meals" | "chores" | "care" | "clothes";
type Choice = {
  product_id: number | null;
  order: number;
  amount: number;
  reason: "base" | "chosen" | "free" | "cost" | "covered" | "limited" | "inactive" | "missing";
  cost: number | null;
  saved: number | null;
  time: number | null;
  value: number | null;
  net: number | null;
};
type Need = { kind: Kind; required: number; total: number; choices: Choice[] };
type Plan = {
  name: string;
  members: number;
  days: number;
  surplus: number;
  free_hours: number;
  time_value: number;
  recovery_hours: number;
  travel_hours: number;
  needs: Need[];
};
type Target = { apiBaseUrl: string; agentId: string };
type Props = Target & { refreshKey: number; executing: boolean; detailed?: boolean };

export function HouseholdDemandWindow(props: Target) {
  const { t } = useTranslation();
  useHintbarText(t("hint.householdDemand"));
  const [refreshKey, refresh] = useState(0);
  const executing = useEpochExecuting(() => refresh(k => k + 1));
  return <HouseholdDemandPanel {...props} refreshKey={refreshKey} executing={executing} detailed />;
}

export function HouseholdDemandPanel({ apiBaseUrl, agentId, refreshKey, executing, detailed }: Props) {
  const { t } = useTranslation();
  const [plan, setPlan] = useState<Plan | null>();
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    const url = buildApiUrl(apiBaseUrl, "/api/v1/agents/{id}/household-demand", agentId);
    setError("");
    setPlan(undefined);
    void fetchApi<Plan | null>(url, { signal: controller.signal }).then(result => {
      if (!controller.signal.aborted) setPlan(result);
    }).catch(err => {
      if (!controller.signal.aborted) setError(describeError(err));
    });
    return () => controller.abort();
  }, [apiBaseUrl, agentId, refreshKey]);

  if (executing) return <p className="agent-detail-muted">{t("common.processing")}</p>;
  if (error) return <div className="agent-detail-error">{error}</div>;
  if (!plan) return <p className="agent-detail-muted">{t(plan === null ? "householdDemand.noPlan" : "common.loading")}</p>;
  return <DemandView plan={plan} agentId={agentId} detailed={detailed} />;
}

function useDemandLabels() {
  const { t, i18n } = useTranslation();
  const master = useMasterData();
  const locale = resolveIntlLocale(i18n.language);
  const label = (key: string) => t("householdDemand." + key);
  const number = (n: number) => n.toLocaleString(locale, Math.abs(n) < 0.01
    ? { maximumSignificantDigits: 2 } : { maximumFractionDigits: 2 });
  const duration = (n: number, unit: "hour" | "day" | "minute" = "hour") =>
    n.toLocaleString(locale, { style: "unit", unit, maximumFractionDigits: 2 });
  const money = (n: number) => formatExactAmount(n, locale, true, { maximumFractionDigits: 2 });
  const amount = (kind: Kind, n: number) => kind === "chores" ? duration(n)
    : t("householdDemand." + kind + "Unit", { amount: number(n) });
  const product = (c: Choice) => c.product_id === null ? null : master?.products[c.product_id];
  function name(kind: Kind, c: Choice) {
    if (c.reason === "missing") return label("missing");
    if (c.reason === "base" && kind !== "clothes") return label(kind + "Base");
    return product(c)?.display_name ?? String(c.product_id);
  }
  return { t, label, number, duration, money, amount, name, product, locale };
}

function color(c: Choice, i: number) {
  return c.reason === "missing" ? "var(--ui-text-muted)" : "var(--flat-series-" + (i + 1) + ")";
}

function DemandView({ plan, agentId, detailed }: { plan: Plan; agentId: string; detailed?: boolean }) {
  const labels = useDemandLabels();
  const { t, label, duration, amount, name } = labels;
  const [openError, setOpenError] = useState("");
  function openDetails() {
    setOpenError("");
    void invoke("open_registered_window", { windowType: "household_demand", entityId: agentId })
      .catch(err => setOpenError(describeError(err)));
  }
  const period = label("plan") + " · " + duration(plan.days, "day");
  if (detailed) return (
    <section className="hd hd-detail">
      <header className="hd-row"><strong>{plan.name}</strong><span>{period}</span></header>
      <DemandGraph plan={plan} labels={labels} />
    </section>
  );
  return (
    <section className="hd hd-summary">
      <header className="hd-row">
        <span>{period}</span>
        <button className="agent-detail-back" data-guide="household-demand.open" onClick={openDetails}>{label("details")}</button>
      </header>
      {openError && <div className="agent-detail-error">{openError}</div>}
      {plan.needs.map(need => (
        <div className="hd-summary-item" key={need.kind}>
          <strong>{t("householdDemand.summaryTitle", { need: label(need.kind), amount: amount(need.kind, need.total) })}</strong>
          <div className="hd-bar" aria-hidden="true">
            {need.choices.map((c, i) => c.amount > 0 &&
              <span key={i} style={{ flex: c.amount, background: color(c, i) }} />)}
          </div>
          <div className="hd-legend">
            {need.choices.map((c, i) => c.amount > 0 && (
              <span key={i}><i style={{ background: color(c, i) }} />{name(need.kind, c)} <bdi>{amount(need.kind, c.amount)}</bdi></span>
            ))}
            {!need.total && <span>{label("inactive")}</span>}
          </div>
        </div>
      ))}
    </section>
  );
}

// 各列のボタンは等高の行に置く。接続点を行の中央に固定し、リサイズ時にDOMの寸法を読み取らずに追従させる。
function Links({ count, center, active, reverse = false, zero }: {
  count: number; center: number; active: number[]; reverse?: boolean; zero?: boolean[];
}) {
  return (
    <svg className="hd-links" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
      {Array.from({ length: count }, (_, i) => {
        if (!zero && !active.includes(i)) return null;
        const y = (i + 0.5) * 100 / count;
        const [a, b] = reverse ? [center, y] : [y, center];
        return <path key={i} d={"M0 " + a + " C50 " + a + " 50 " + b + " 100 " + b}
          className={active.includes(i) ? "hd-linked" : ""} strokeDasharray={zero?.[i] ? "4 4" : undefined}
          vectorEffect="non-scaling-stroke" />;
      })}
    </svg>
  );
}

function DemandGraph({ plan, labels }: { plan: Plan; labels: ReturnType<typeof useDemandLabels> }) {
  const { t, label, number, duration, money, amount, name, product, locale } = labels;
  const { needs } = plan;
  const [selectedNeed, setNeed] = useState(0);
  const [factor, setFactor] = useState<number | null>(null);
  const [method, setMethod] = useState<number | null>(null);
  const need = needs[selectedNeed];
  const { kind, choices } = need;
  // 開いたときは置き換え量の一番大きな手段を示す。全てゼロなら最初の候補で理由を説明する。
  const alternatives = choices.filter(c => c.reason !== "missing" && c.reason !== "base");
  const suggested = alternatives.reduce((best, c) => c.amount > best.amount ? c : best, alternatives[0] ?? choices[0]);
  const choice = method === null ? suggested : choices[method];
  const factors = [
    { title: t("household.partySize"), value: number(plan.members), applies: () => true },
    { title: label("surplus"), value: money(plan.surplus), applies: () => true },
    { title: label("hourly"), value: money(plan.time_value) + " / " + duration(1), applies: (n: Need) => n.choices.some(c => c.saved) },
    { title: label("illness"), value: duration(plan.recovery_hours), applies: (n: Need) => n.kind === "care" },
  ];
  function select(i: number, source: number | null = null) {
    setNeed(i);
    setFactor(source);
    setMethod(null);
  }
  const connected = (i: number) => factor === null ? factors[i].applies(need) : factors[factor].applies(needs[i]);
  const sourceCount = factor === null ? factors.length : needs.length;
  const linked = Array.from({ length: sourceCount }, (_, i) => i).filter(connected);
  const metrics = [
    ["", label("time"), choice.time],
    ["+", label("value"), choice.value],
    ["−", label("extraCost"), choice.cost],
    ["=", label("net"), choice.net],
  ] as const;
  return (
    <>
      <div className="hd-grid">
        <strong>{label("conditions")}</strong><strong>{label("needs")}</strong><strong>{label("choices")}</strong>
        <div className="hd-column">
          {factors.map((f, i) => (
            <button key={i} aria-pressed={factor === i} data-linked={factor === null && connected(i)}
              onClick={() => select(f.applies(need) ? selectedNeed : needs.findIndex(f.applies), i)}>
              <span>{f.title}</span><strong><bdi>{f.value}</bdi></strong>
              {i === 2 && <span>{t("wellbeing.leisure_hours")} <bdi>{duration(plan.free_hours)}</bdi></span>}
            </button>
          ))}
        </div>
        <Links count={sourceCount} center={factor === null ? (selectedNeed + .5) * 100 / needs.length : (factor + .5) * 100 / factors.length}
          reverse={factor !== null} active={linked} />
        <div className="hd-column">
          {needs.map((n, i) => (
            <button key={n.kind} aria-pressed={selectedNeed === i} data-linked={factor !== null && connected(i)}
              data-guide={"household-demand." + n.kind} onClick={() => select(i)}>
              <span>{label(n.kind)}</span><strong>{amount(n.kind, n.total)}</strong>
            </button>
          ))}
        </div>
        <Links count={choices.length} center={(selectedNeed + .5) * 100 / needs.length} reverse
          active={[choices.indexOf(choice)]} zero={choices.map(c => !c.amount)} />
        <div className="hd-column">
          {choices.map((c, i) => {
            const share = need.total ? c.amount / need.total : 0;
            const p = product(c);
            return (
              <button key={i} aria-pressed={choice === c} onClick={() => setMethod(i)}>
                <span className="hd-row"><strong>{name(kind, c)}</strong><bdi>{amount(kind, c.amount)}</bdi></span>
                <span className="hd-row">
                  <span>{p && <>{kind === "meals" && !i ? p.display_name : label("order")} <bdi>{number(c.order)} {p.unit}</bdi></>}</span>
                  <bdi>{share.toLocaleString(locale, { style: "percent", maximumFractionDigits: 1 })}</bdi>
                </span>
                <span className="hd-bar"><span style={{ width: share * 100 + "%", background: color(c, i) }} /></span>
              </button>
            );
          })}
        </div>
      </div>
      <div className="hd-equation">
        <strong>{label(kind)}</strong>{" "}
        {kind === "care" ? <>
          {duration(plan.recovery_hours)}
          {need.required > 0 && <> ÷ {duration(plan.recovery_hours / need.required)}</>}
        </> : <>
          {t("household.partySize")} {number(plan.members)} × {duration(plan.days, "day")} × {amount(kind, need.required / (plan.days * plan.members))}
        </>}
        {need.total - need.required > 0.00001 && <> + {amount(kind, need.total - need.required)}</>}
        {" = "}{amount(kind, need.total)}
      </div>
      <section className="hd-reason panel" aria-live="polite">
        <div className="hd-row"><strong>{name(kind, choice)} · {label(choice.reason)}</strong>
          {choice.cost != null && <span>{label(kind)} / {amount(kind, 1)}</span>}
        </div>
        {choice.net != null && <>
          <div className="hd-metrics">
            {metrics.map(([sign, title, value]) => (
              <div key={title}>
                {sign && <b aria-hidden="true">{sign}</b>}
                <span>{title}</span><strong>{money(value ?? 0)}</strong>
              </div>
            ))}
          </div>
          <div className="hd-row">
            <span>{label("saved")} <bdi>{duration((choice.saved ?? 0) * 60, "minute")}</bdi></span>
            {choice.product_id === PRODUCT_MEDICAL_SERVICES && <span>{label("travel")} <bdi>{duration(plan.travel_hours * 60, "minute")}</bdi></span>}
          </div>
        </>}
        {choice.reason === "base" && <span>{product(choice)?.display_name ?? name(kind, choice)} · {money(choice.cost ?? 0)}</span>}
      </section>
    </>
  );
}
