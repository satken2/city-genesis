import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { PRODUCT_EXERCISE, PRODUCT_MEDICAL_SERVICES } from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { useHintbarText } from "../../utils/hintbar";
import { resolveIntlLocale } from "../../utils/locale";
import { formatExactAmount } from "../../utils/money";
import "./HouseholdDemandPanel.css";

type Kind = "meals" | "chores" | "care" | "clothes" | "exercise" | "leisure" | "status" | "product";
type Choice = {
  product_id: number | null;
  order: number;
  amount: number;
  reason: string;
  source_id: number | null;
  price: number | null;
  hours: number | null;
  cost: number | null;
  saved: number | null;
  time: number | null;
  value: number | null;
  net: number | null;
};
type Need = {
  kind: Kind;
  product_id: number | null;
  required: number;
  minimum: number;
  total: number;
  choices: Choice[];
  previous: number;
  previous_hours: number;
  previous_reason: string | null;
};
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
  const product = (c: Choice) => c.product_id === null ? null : master?.products[c.product_id];
  const unitProduct = (n: Need) => n.kind === "exercise" ? PRODUCT_EXERCISE : n.product_id;
  const title = (n: Need) => {
    const id = unitProduct(n);
    return id == null ? label(n.kind) : master?.products[id]?.display_name ?? String(id);
  };
  const percent = (n: number) => n.toLocaleString(locale, { style: "percent", maximumFractionDigits: 1 });
  function amount(need: Need, n: number) {
    if (need.kind === "chores") return duration(n);
    if (need.kind === "leisure" || need.kind === "status") return percent(n);
    const id = unitProduct(need);
    if (id != null) return number(n) + " " + (master?.products[id]?.unit ?? "");
    return t("householdDemand." + need.kind + "Unit", { amount: number(n) });
  }
  function name(kind: Kind, c: Choice) {
    if (c.reason === "base" && kind !== "clothes") return label(kind + "Base");
    if (c.source_id != null) return master?.products[c.source_id]?.display_name ?? String(c.source_id);
    if (c.reason === "walk") return t("citizenTracking.legs.walk");
    return c.product_id == null ? label(c.reason) : product(c)?.display_name ?? String(c.product_id);
  }
  return { t, label, number, duration, money, amount, name, product, title, percent };
}

function color(c: Choice, i: number) {
  if (c.reason === "unused") return "transparent";
  return c.reason === "missing" ? "var(--ui-danger)" : "var(--flat-series-" + (i + 1) + ")";
}

function keyOf(n: Need) {
  return n.product_id == null ? n.kind : "product-" + n.product_id;
}

type Labels = ReturnType<typeof useDemandLabels>;

function Meter({ need, labels }: { need: Need; labels: Labels }) {
  const { t, label, title, duration, name, amount } = labels;
  const planned = need.choices.reduce((v, c) => v + (["unused", "missing"].includes(c.reason) ? 0 : c.amount), 0);
  const value = !need.total ? label("inactive") : planned < need.total * .999999
    ? amount(need, planned) + " / " + amount(need, need.total) : amount(need, need.total);
  return (
    <div className="hd-summary-item">
      <div className="hd-row">
        <strong>{t("householdDemand.summaryTitle", { need: title(need), amount: value })}</strong>
        {need.minimum > 0 && need.minimum < need.total && <span>{label("minimum")} <bdi>{amount(need, need.minimum)}</bdi></span>}
      </div>
      <div className="hd-bar" aria-hidden="true">
        {need.choices.map((c, i) => c.amount > 0 &&
          <span key={i} style={{ flex: c.amount, background: color(c, i) }} />)}
        {need.minimum > 0 && need.minimum < need.total &&
          <i className="hd-minimum" style={{ insetInlineStart: need.minimum / need.total * 100 + "%" }} />}
      </div>
      <div className="hd-legend">
        {need.choices.map((c, i) => c.reason !== "unused" && (c.amount > 0 || c.product_id != null || c.source_id != null) && (
          <span key={i}><i style={{ background: color(c, i) }} />
            {need.kind === "product" && c.product_id != null ? label("order") : name(need.kind, c)}{" "}
            <bdi>{amount(need, c.amount)}</bdi>
            {c.hours != null && c.hours > 0 && c.product_id == null && <> · {duration(c.hours)}</>}
          </span>
        ))}
      </div>
      {need.previous_reason && <div className="hd-previous">
        {label("previous")} · {label(need.previous_reason)} <bdi>{amount(need, need.previous)}</bdi>
        {need.previous_hours > 0 && <> · {duration(need.previous_hours)}</>}
      </div>}
    </div>
  );
}

function DemandView({ plan, agentId, detailed }: { plan: Plan; agentId: string; detailed?: boolean }) {
  const labels = useDemandLabels();
  const { label, duration } = labels;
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
      {plan.needs.map(need => <Meter key={keyOf(need)} need={need} labels={labels} />)}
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

function DemandGraph({ plan, labels }: { plan: Plan; labels: Labels }) {
  const { t, label, number, duration, money, amount, name, product, title, percent } = labels;
  const { needs } = plan;
  const [selected, setNeed] = useState("meals");
  const selectedNeed = Math.max(0, needs.findIndex(n => keyOf(n) === selected));
  const [factor, setFactor] = useState<number | null>(null);
  const [method, setMethod] = useState<number | null>(null);
  const need = needs[selectedNeed];
  const { kind } = need;
  const choices = need.choices.filter(c => c.reason !== "unused");
  // 開いたときは置き換え量の一番大きな手段を示す。全てゼロなら最初の候補で理由を説明する。
  const alternatives = choices.filter(c => c.reason !== "missing" && c.reason !== "base");
  const suggested = alternatives.reduce((best, c) => c.amount > best.amount ? c : best, alternatives[0] ?? choices[0]);
  const choice = method === null ? suggested : choices[method] ?? suggested;
  const factors = [
    { title: t("household.partySize"), value: number(plan.members), applies: () => true },
    { title: label("surplus"), value: money(plan.surplus), applies: () => true },
    { title: label("hourly"), value: money(plan.time_value) + " / " + duration(1), applies: (n: Need) => n.choices.some(c => c.saved) },
    { title: label("illness"), value: duration(plan.recovery_hours), applies: (n: Need) => n.kind === "care" },
  ];
  function select(i: number, source: number | null = null) {
    if (!needs[i]) return;
    setNeed(keyOf(needs[i]));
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
        <div className="hd-column hd-needs">
          {needs.map((n, i) => (
            <button key={keyOf(n)} aria-pressed={selectedNeed === i} data-linked={factor !== null && connected(i)}
              data-guide={"household-demand." + keyOf(n)} title={title(n)} onClick={() => select(i)}>
              <span>{title(n)}</span>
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
                <span className="hd-row"><strong>{name(kind, c)}</strong><bdi>{amount(need, c.amount)}</bdi></span>
                <span className="hd-row">
                  <span>{p && <>{kind === "meals" && !i ? p.display_name : label("order")} <bdi>{number(c.order)} {p.unit}</bdi></>}</span>
                  {kind !== "leisure" && kind !== "status" && <bdi>{percent(share)}</bdi>}
                </span>
                <span className="hd-bar"><span style={{ width: share * 100 + "%", background: color(c, i) }} /></span>
              </button>
            );
          })}
        </div>
      </div>
      <Meter need={need} labels={labels} />
      {["meals", "clothes", "care", "chores"].includes(kind) && <div className="hd-equation">
        <strong>{label(kind)}</strong>{" "}
        {kind === "care" ? <>
          {duration(plan.recovery_hours)}
          {need.required > 0 && <> ÷ {duration(plan.recovery_hours / need.required)}</>}
        </> : <>
          {t("household.partySize")} {number(plan.members)} × {duration(plan.days, "day")} × {amount(need, need.required / (plan.days * plan.members))}
        </>}
        {need.total - need.required > 0.00001 && <> + {amount(need, need.total - need.required)}</>}
        {" = "}{amount(need, need.total)}
      </div>}
      <section className="hd-reason panel" aria-live="polite">
        <div className="hd-row"><strong>{name(kind, choice)}{(choice.product_id != null || choice.source_id != null || choice.reason === "base") && <> · {label(choice.reason)}</>}</strong>
          {choice.cost != null && <span>{label(kind)} / {amount(need, 1)}</span>}
        </div>
        {choice.price != null && <span>{money(choice.price)} / {product(choice)?.unit} × {number(choice.order)} = {money(choice.price * choice.order)}</span>}
        {choice.hours != null && choice.hours > 0 && <span>{duration(choice.hours)}</span>}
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
