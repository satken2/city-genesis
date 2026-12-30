/**
 * Suburban residential block detail panel (window_type="suburb_detail")
 *
 * Displays annexation status, annexation point balance vs unlock cost, road connection status,
 * resident profile and skill averages, and estimated daily infrastructure demand.
 * - Normal play: allows annexing an un-annexed block once connected to a road with enough points.
 *   Annexed blocks are read-only (except renaming) and cannot be abandoned or demolished.
 * - Scenario mode: additionally allows toggling STATUS_PAUSED / STATUS_ACTIVE, editing profile
 *   and target population, and deleting the block.
 */

import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import {
  PLAY_MODE_READ_ONLY,
  PLAY_MODE_SCENARIO,
  SKILL_BASE,
  SKILL_MEDICAL,
  SKILL_OFFICE,
  SKILL_PHYSICAL,
  SKILL_RETAIL,
  SKILL_TECHNOLOGY,
  STATUS_ACTIVE,
  STATUS_PAUSED,
  SUBURB_PROFILES,
} from "../../constants";
import { useMasterData } from "../../contexts/MasterDataContext";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { usePlayMode } from "../../hooks/usePlayMode";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { requestConfirm } from "../../utils/confirmDialog";
import { describeError } from "../../utils/errors";
import { useHintbarText } from "../../utils/hintbar";
import { sendSessionReload } from "../../utils/ipc";
import { resolveIntlLocale } from "../../utils/locale";
import { showNotification } from "../../utils/notification";
import { EditableLabel } from "../common/EditableLabel";
import "../common/SettingsForm.css";
import "./SuburbDetailPanel.css";

const SUBURB_NAME_MAX_LENGTH = 48;

type SkillKey = "base" | "physical" | "office" | "retail" | "technology" | "medical";

const SKILL_ITEMS: { key: SkillKey; skillId: number }[] = [
  { key: "base", skillId: SKILL_BASE },
  { key: "physical", skillId: SKILL_PHYSICAL },
  { key: "office", skillId: SKILL_OFFICE },
  { key: "retail", skillId: SKILL_RETAIL },
  { key: "technology", skillId: SKILL_TECHNOLOGY },
  { key: "medical", skillId: SKILL_MEDICAL },
];

type SuburbScenarioState = "provisional" | "unannexed" | "annexed";

type SuburbDetail = {
  agent_id: number;
  parcel_id: number;
  zone_id: number;
  name: string;
  status: number;
  is_provisional: boolean;
  is_annexed: boolean;
  profile: string;
  target_population: number;
  current_population: number;
  household_records: number;
  citizen_records: number;
  annexed_epoch: number | null;
  street_pattern: string;
  entrance_node_ids: number[];
  connected_entrance_node_ids: number[];
  road_connected: boolean;
  can_annex: boolean;
  skill_averages: Record<SkillKey, number>;
  estimated_infra: {
    electricity: number;
    water: number;
    sewage: number;
    waste: number;
  };
  area_m2: number;
  house_count: number;
  street_count: number;
  is_scenario_mode: boolean;
};

type SuburbDetailPanelProps = {
  apiBaseUrl: string;
  initialEntityId: string;
  onClose: () => void;
};

export function SuburbDetailPanel({ apiBaseUrl, initialEntityId, onClose }: SuburbDetailPanelProps) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.suburbDetail"));
  const locale = resolveIntlLocale(i18n.language);
  const masterData = useMasterData();
  const playMode = usePlayMode(apiBaseUrl);
  const [refreshKey, setRefreshKey] = useState(0);
  const epochExecuting = useEpochExecuting(() => setRefreshKey((k) => k + 1));

  const [detail, setDetail] = useState<SuburbDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  // Scenario editor form fields synchronized from fetched detail.
  const [editState, setEditState] = useState<SuburbScenarioState>("unannexed");
  const [editProfile, setEditProfile] = useState<string>("standard");
  const [editTargetPop, setEditTargetPop] = useState<string>("1000");

  const scenarioMode = playMode === PLAY_MODE_SCENARIO;
  const canEdit = playMode !== PLAY_MODE_READ_ONLY && !epochExecuting;

  const syncForm = useCallback((d: SuburbDetail) => {
    setEditState(d.is_provisional ? "provisional" : d.is_annexed ? "annexed" : "unannexed");
    setEditProfile(d.profile);
    setEditTargetPop(String(d.target_population));
  }, []);

  useEffect(() => {
    if (!initialEntityId) {
      setLoading(false);
      setError(t("common.fetchError"));
      return;
    }
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    fetchApi<SuburbDetail>(buildApiUrl(apiBaseUrl, `/api/v1/suburbs/${encodeURIComponent(initialEntityId)}`), {
      signal: controller.signal,
    })
      .then((data) => {
        if (controller.signal.aborted) return;
        setDetail(data);
        syncForm(data);
        setLoading(false);
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return;
        setError(describeError(err, t));
        setLoading(false);
      });
    return () => controller.abort();
  }, [apiBaseUrl, initialEntityId, refreshKey, syncForm, t]);

  const handleRename = useCallback(
    async (name: string) => {
      if (!detail) return;
      setActionError(null);
      const updated = await fetchApi<SuburbDetail>(buildApiUrl(apiBaseUrl, `/api/v1/suburbs/${detail.agent_id}`), {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name }),
      });
      setDetail(updated);
      syncForm(updated);
      await sendSessionReload();
    },
    [apiBaseUrl, detail, syncForm],
  );

  const handleAnnex = useCallback(async () => {
    if (!detail || !detail.can_annex || !canEdit || busy) return;
    const confirmed = await requestConfirm({
      titleKey: "suburb.annexConfirmTitle",
      message: t("suburb.annexConfirmMessage", {
        name: detail.name || t("suburb.defaultName"),
        population: detail.target_population.toLocaleString(locale),
      }),
      confirmLabel: t("suburb.annexButton"),
    });
    if (!confirmed) return;
    setBusy(true);
    setActionError(null);
    try {
      const updated = await fetchApi<SuburbDetail>(
        buildApiUrl(apiBaseUrl, `/api/v1/suburbs/${detail.agent_id}/annex`),
        { method: "POST" },
      );
      setDetail(updated);
      syncForm(updated);
      await sendSessionReload();
      await showNotification({
        message: t("suburb.annexSuccess", { name: updated.name || t("suburb.defaultName") }),
      });
    } catch (err: unknown) {
      setActionError(describeError(err, t));
    } finally {
      setBusy(false);
    }
  }, [apiBaseUrl, busy, canEdit, detail, locale, syncForm, t]);

  const submitScenarioUpdate = useCallback(
    async (targetState: SuburbScenarioState) => {
      if (!detail || !scenarioMode || !canEdit || busy) return;
      const parsedPop = Number.parseInt(editTargetPop, 10);
      if (!Number.isFinite(parsedPop) || parsedPop < 10 || parsedPop > 50000) {
        setActionError(t("suburb.invalidTargetPopulation"));
        return;
      }
      const finalizing = detail.is_provisional && targetState !== "provisional";
      if (finalizing) {
        const confirmed = await requestConfirm({
          titleKey: "suburb.finalizeConfirmTitle",
          message: t("suburb.finalizeConfirmMessage", {
            name: detail.name || t("suburb.defaultName"),
          }),
          confirmLabel: t("suburb.finalizeButton"),
        });
        if (!confirmed) return;
      }
      setBusy(true);
      setActionError(null);
      try {
        const payload: Record<string, unknown> = {
          status: targetState === "annexed" ? STATUS_ACTIVE : STATUS_PAUSED,
          profile: editProfile,
          target_population: parsedPop,
        };
        if (finalizing) {
          payload.provisional = false;
        }
        const updated = await fetchApi<SuburbDetail>(buildApiUrl(apiBaseUrl, `/api/v1/suburbs/${detail.agent_id}`), {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(payload),
        });
        setDetail(updated);
        syncForm(updated);
        await sendSessionReload();
        await showNotification({ message: t(finalizing ? "suburb.finalizeSuccess" : "suburb.scenarioSaved") });
      } catch (err: unknown) {
        setActionError(describeError(err, t));
      } finally {
        setBusy(false);
      }
    },
    [apiBaseUrl, busy, canEdit, detail, editProfile, editTargetPop, scenarioMode, syncForm, t],
  );

  const handleScenarioSave = useCallback(() => submitScenarioUpdate(editState), [editState, submitScenarioUpdate]);

  const handleFinalize = useCallback(
    () => submitScenarioUpdate(editState === "annexed" ? "annexed" : "unannexed"),
    [editState, submitScenarioUpdate],
  );

  const handleDelete = useCallback(async () => {
    if (!detail || !scenarioMode || !canEdit || busy) return;
    const confirmed = await requestConfirm({
      titleKey: "suburb.deleteConfirmTitle",
      message: t("suburb.deleteConfirmMessage", { name: detail.name || t("suburb.defaultName") }),
      confirmLabel: t("suburb.deleteButton"),
      tone: "danger",
    });
    if (!confirmed) return;
    setBusy(true);
    setActionError(null);
    try {
      await fetchApi(buildApiUrl(apiBaseUrl, `/api/v1/suburbs/${detail.agent_id}`), {
        method: "DELETE",
      });
      await sendSessionReload();
      await showNotification({ message: t("suburb.deleteSuccess") });
      onClose();
    } catch (err: unknown) {
      setActionError(describeError(err, t));
      setBusy(false);
    }
  }, [apiBaseUrl, busy, canEdit, detail, onClose, scenarioMode, t]);

  if (loading && !detail) {
    return <div className="suburb-detail__message">{t("common.loading")}</div>;
  }
  if (error || !detail) {
    return <div className="suburb-detail__message suburb-detail__message--error">{error ?? t("common.fetchError")}</div>;
  }

  const currentScenarioState: SuburbScenarioState = detail.is_provisional
    ? "provisional"
    : detail.is_annexed
      ? "annexed"
      : "unannexed";

  const scenarioDirty =
    editState !== currentScenarioState ||
    editProfile !== detail.profile ||
    Number.parseInt(editTargetPop, 10) !== detail.target_population;

  const formatNum = (v: number, digits = 0) =>
    v.toLocaleString(locale, { minimumFractionDigits: digits, maximumFractionDigits: digits });

  return (
    <div className="suburb-detail">
      <header className="suburb-detail__header">
        <span
          className={`suburb-detail__badge ${
            detail.is_provisional
              ? "suburb-detail__badge--provisional"
              : detail.is_annexed
                ? "suburb-detail__badge--annexed"
                : "suburb-detail__badge--locked"
          }`}
        >
          {detail.is_provisional
            ? t("suburb.statusProvisional")
            : detail.is_annexed
              ? t("suburb.statusAnnexed")
              : t("suburb.statusUnannexed")}
        </span>
        {canEdit ? (
          <EditableLabel
            value={detail.name || t("suburb.defaultName")}
            maxLength={SUBURB_NAME_MAX_LENGTH}
            textClassName="suburb-detail__title"
            onSave={handleRename}
          />
        ) : (
          <span className="suburb-detail__title">{detail.name || t("suburb.defaultName")}</span>
        )}
      </header>

      {actionError && (
        <div className="suburb-detail__alert suburb-detail__alert--danger" role="alert">
          {actionError}
        </div>
      )}

      <section className="suburb-detail__card">
        <h3 className="suburb-detail__heading">{t("suburb.sectionOverview")}</h3>
        <dl className="suburb-detail__grid">
          <div className="suburb-detail__row">
            <dt>{t("suburb.profile")}</dt>
            <dd>{t(`suburb.profiles.${detail.profile}`)}</dd>
          </div>
          <div className="suburb-detail__row">
            <dt>{detail.is_annexed ? t("suburb.currentPopulation") : t("suburb.estimatedPopulation")}</dt>
            <dd>
              {formatNum(detail.is_annexed ? detail.current_population : detail.target_population)}{" "}
              {t("suburb.unitPeople")}
            </dd>
          </div>
          <div className="suburb-detail__row">
            <dt>{t("suburb.roadConnection")}</dt>
            <dd className={detail.road_connected ? "suburb-detail__ok" : "suburb-detail__warn"}>
              {detail.road_connected ? t("suburb.connected") : t("suburb.disconnected")} (
              {detail.connected_entrance_node_ids.length} / {detail.entrance_node_ids.length})
            </dd>
          </div>
          <div className="suburb-detail__row">
            <dt>{t("suburb.scaleLayout")}</dt>
            <dd>
              {t("suburb.scaleSummary", {
                area: formatNum(Math.round(detail.area_m2)),
                houses: formatNum(detail.house_count),
                streets: formatNum(detail.street_count),
              })}
            </dd>
          </div>
          {scenarioMode && detail.is_annexed && (
            <div className="suburb-detail__row">
              <dt>{t("suburb.simulationRecords")}</dt>
              <dd>
                {t("suburb.recordSummary", {
                  households: formatNum(detail.household_records),
                  citizens: formatNum(detail.citizen_records),
                })}
              </dd>
            </div>
          )}
        </dl>
      </section>

      {!detail.is_annexed && !scenarioMode && (
        <section className="suburb-detail__card suburb-detail__annex-card">
          <h3 className="suburb-detail__heading">{t("suburb.sectionAnnexation")}</h3>
          {detail.is_provisional ? (
            <p className="suburb-detail__note suburb-detail__note--warn">{t("suburb.provisionalCannotAnnex")}</p>
          ) : (
            !detail.road_connected && (
              <p className="suburb-detail__note suburb-detail__note--warn">{t("suburb.needRoadConnection")}</p>
            )
          )}
          <button
            type="button"
            className="suburb-detail__btn suburb-detail__btn--primary"
            disabled={!detail.can_annex || !canEdit || busy}
            data-guide="suburb.annex"
            data-enter-confirm={detail.can_annex && canEdit && !busy ? "" : undefined}
            onClick={() => void handleAnnex()}
          >
            {t("suburb.annexButton")}
          </button>
        </section>
      )}

      {detail.is_annexed && !scenarioMode && (
        <p className="suburb-detail__note">{t("suburb.annexedReadOnlyNote")}</p>
      )}

      <section className="suburb-detail__card">
        <h3 className="suburb-detail__heading">{t("suburb.sectionSkills")}</h3>
        <div className="suburb-detail__skills">
          {SKILL_ITEMS.map(({ key, skillId }) => {
            const val = detail.skill_averages[key] ?? 0;
            const pct = Math.max(0, Math.min(100, (val / 2.0) * 100));
            const label = masterData?.skills[skillId]?.display_name ?? t(`suburb.skills.${key}`);
            return (
              <div key={key} className="suburb-detail__skill-row">
                <span className="suburb-detail__skill-label">{label}</span>
                <div className="suburb-detail__meter" aria-hidden="true">
                  <div className="suburb-detail__meter-fill" style={{ width: `${pct}%` }} />
                </div>
                <span className="suburb-detail__skill-val">{formatNum(val, 2)}</span>
              </div>
            );
          })}
        </div>
      </section>

      <section className="suburb-detail__card">
        <h3 className="suburb-detail__heading">{t("suburb.sectionInfra")}</h3>
        <dl className="suburb-detail__grid">
          <div className="suburb-detail__row">
            <dt>{t("suburb.infraElectricity")}</dt>
            <dd>{t("suburb.perDay", { value: formatNum(detail.estimated_infra.electricity, 1) })}</dd>
          </div>
          <div className="suburb-detail__row">
            <dt>{t("suburb.infraWater")}</dt>
            <dd>{t("suburb.perDay", { value: formatNum(detail.estimated_infra.water, 1) })}</dd>
          </div>
          <div className="suburb-detail__row">
            <dt>{t("suburb.infraSewage")}</dt>
            <dd>{t("suburb.perDay", { value: formatNum(detail.estimated_infra.sewage, 1) })}</dd>
          </div>
          <div className="suburb-detail__row">
            <dt>{t("suburb.infraWaste")}</dt>
            <dd>{t("suburb.perDay", { value: formatNum(detail.estimated_infra.waste, 1) })}</dd>
          </div>
        </dl>
      </section>

      {scenarioMode && (
        <section className="suburb-detail__card suburb-detail__scenario">
          <h3 className="suburb-detail__heading">{t("suburb.sectionScenario")}</h3>
          {detail.is_provisional && (
            <p className="suburb-detail__note suburb-detail__note--warn">{t("suburb.provisionalNote")}</p>
          )}
          <div className="suburb-detail__field">
            <label htmlFor="suburb-edit-status">{t("suburb.fieldStatus")}</label>
            <div className="settings-select-wrap suburb-detail__select-wrap">
              <select
                id="suburb-edit-status"
                className="settings-select suburb-detail__select"
                disabled={!canEdit || busy}
                value={editState}
                onChange={(e) => setEditState(e.currentTarget.value as SuburbScenarioState)}
              >
                {detail.is_provisional && <option value="provisional">{t("suburb.statusProvisional")}</option>}
                <option value="unannexed">
                  {detail.is_provisional ? t("suburb.statusUnannexedGraded") : t("suburb.statusUnannexed")}
                </option>
                <option value="annexed">
                  {detail.is_provisional ? t("suburb.statusAnnexedGraded") : t("suburb.statusAnnexed")}
                </option>
              </select>
            </div>
          </div>
          <div className="suburb-detail__field">
            <label htmlFor="suburb-edit-profile">{t("suburb.profile")}</label>
            <div className="settings-select-wrap suburb-detail__select-wrap">
              <select
                id="suburb-edit-profile"
                className="settings-select suburb-detail__select"
                disabled={!canEdit || busy}
                value={editProfile}
                onChange={(e) => setEditProfile(e.currentTarget.value)}
              >
                {SUBURB_PROFILES.map((p) => (
                  <option key={p} value={p}>
                    {t(`suburb.profiles.${p}`)}
                  </option>
                ))}
              </select>
            </div>
          </div>
          <div className="suburb-detail__field">
            <label htmlFor="suburb-edit-pop">{t("suburb.fieldTargetPopulation")}</label>
            <input
              id="suburb-edit-pop"
              type="number"
              min={10}
              max={50000}
              step={50}
              disabled={!canEdit || busy}
              value={editTargetPop}
              onChange={(e) => setEditTargetPop(e.currentTarget.value)}
            />
          </div>
          {detail.is_provisional && (
            <button
              type="button"
              className="suburb-detail__btn suburb-detail__btn--primary"
              disabled={!canEdit || busy}
              onClick={() => void handleFinalize()}
            >
              {t("suburb.finalizeButton")}
            </button>
          )}
          <div className="suburb-detail__actions">
            <button
              type="button"
              className={`suburb-detail__btn ${detail.is_provisional ? "" : "suburb-detail__btn--primary"}`}
              disabled={!canEdit || busy || !scenarioDirty}
              onClick={() => void handleScenarioSave()}
            >
              {t("suburb.saveButton")}
            </button>
            <button
              type="button"
              className="suburb-detail__btn suburb-detail__btn--danger"
              disabled={!canEdit || busy}
              onClick={() => void handleDelete()}
            >
              {t("suburb.deleteButton")}
            </button>
          </div>
        </section>
      )}
    </div>
  );
}
