import { useCurrencyUnit } from "../../hooks/useCurrencyUnit";
import { describeError } from "../../utils/errors";
/**
 * Citizen detail panel
 *
 * Dedicated panel for the window_type="citizen_detail" popup.
 * Opens when clicking a household member (CitizenLink) in the household details (HouseholdInfoPanel in
 * AgentDetailPanel) or the driver in the vehicle panel, clicking a pedestrian in the 3D view (Unity selects a citizen and
 * opens via world:select_object), opening from the tracking list, or clicking a citizen voice card.
 *
 * The heading shows age, marital status, and gender above the name. Below it, a full-width speech bubble pointing at
 * the portrait holds the citizen's voice (`citizenVoiceRemark.ts`). Opened from a voice card, the bubble repeats that
 * card's remark (`params.extra.voice`), so both say the same words; otherwise a remark is composed from
 * `/api/v1/citizens/{id}/voice`. Citizens who cannot speak in the citizen voice (such as children) have no bubble.
 *
 * Action buttons below the bubble:
 * - Camera: follow this citizen's car or pedestrian in Unity; press again to stop. State follows
 *   `citizen:follow_state`.
 * - Track: add to or remove from the tracking list, which persists in save data.
 * - 名前を授ける: 共通ダイアログで入力し、既存の市民更新APIへ保存する。追跡一覧にも名前の更新を通知する。
 * - The mayor's actions (`citizenActions.ts`). Expelling closes the panel, since the citizen no longer exists.
 *
 * The Basic tab uses fields from /api/v1/citizens/{id} (the single_citizen schema in endpoints.yaml) and the
 * household's satisfaction from /api/v1/agents/{household id}.
 * - One list: household, workplace, commute time, school, major, higher education completion, and a criminal
 *   propensity meter.
 * - Household status: the household's car ownership, standard of living (income_tier, worded as in the household
 *   section of the agent detail), and meters for its nutrition, healthcare, and leisure satisfaction.
 * - Skills: radar chart of the six skill values.
 * The Activity tab contains a map of home, destinations, and outbound routes, with the destination list
 * (`CitizenActivityPanel`) below.
 *
 * Household, workplace, and school links open a separate agent detail window instead of navigating within this
 * panel (using open_registered_window, as in SearchWindow). The household and workplace also have a button moving
 * the 3D camera to them.
 */

import { Fragment, useCallback, useEffect, useState, type MouseEvent } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import {
  Radar,
  RadarChart,
  PolarGrid,
  PolarAngleAxis,
  PolarRadiusAxis,
  ResponsiveContainer,
} from "recharts";
import type { AgentData, AgentResponse, CitizenData, CitizenResponse } from "../../types";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { playSound } from "../../utils/playSound";
import okSound from "../../assets/sounds/ok.mp3";
import { requestText, showNotice } from "../../utils/confirmDialog";
import { MEMBER_MARRIED, PLAY_MODE_READ_ONLY } from "../../constants";
import { usePlayMode } from "../../hooks/usePlayMode";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { useMasterData } from "../../contexts/MasterDataContext";
import { InfoHeader } from "../common/InfoHeader";
import { CameraFocusButton } from "../common/CameraFocusButton";
import { Meter, type MeterPolarity } from "../common/Meter";
import { sendCameraFocus, sendCitizenFollow, sendCitizenUnfollow, sendFocusGraphic } from "../../utils/ipc";
import {
  TRACKED_CITIZENS_CHANGED_EVENT,
  fetchItinerary,
  fetchTrackedCitizens,
  trackCitizen,
  untrackCitizen,
  useFollowedCitizen,
  type CitizenItinerary,
} from "../../utils/citizenTracking";
import { CitizenActivityPanel } from "./CitizenActivityPanel";
import { CITIZEN_ACTIONS, runCitizenAction, type CitizenActionId } from "./citizenActions";
import { composeRemark, remarkText, type Voice, type VoiceRemark } from "./citizenVoiceRemark";
import { CameraIcon, RelationsIcon, TrackIcon } from "./CitizenTrackingIcons";
import { citizenFaceUrl, citySkinTone } from "../../utils/citizenFace";
import trafficPedestrian from "../../assets/images/traffics/traffic_pedestrian.png";
import trafficRoad from "../../assets/images/traffics/traffic_road.png";
import nameIcon from "../../assets/images/citizen-voice/name.svg";
import { useCitizenPortraitSettings } from "../../hooks/useCitizenPortraitSettings";
import "../agent/AgentDetailPanel.css";
import "../agent/AgentOperationPanel.css";
import "./CitizenDetailPanel.css";
import { useHintbarText } from "../../utils/hintbar";

/** Window type, also used as the sender label for IPC to Unity. */
const WINDOW_TYPE = "citizen_detail";

/**
 * Fields used here from GET /api/v1/parameters. HIGH_SKILL_BOUNDARY is the city's high-skill threshold: a citizen with
 * any skill at or above it has completed higher education, and higher education raises skills up to it. The skill
 * chart's radial maximum is fixed at it so every citizen is drawn on the same scale.
 */
type ParametersResponse = {
  parameters: { GENERAL_PARAMS: { HIGH_SKILL_BOUNDARY: number } };
};

type CitizenDetailPanelProps = {
  apiBaseUrl: string;
  pathTemplate: string;
  initialEntityId: string;
  /** Remark of the voice card the panel was opened from. */
  initialVoice?: VoiceRemark;
};

/**
 * Clickable agent name link.
 * Opens a new detail window for the agent. Supplying onFocusCamera adds the camera button at the right end.
 * Show a placeholder if there is no name or referenced agent (e.g. unemployed or not enrolled).
 */
function AgentWindowLink({
  agentName,
  agentId,
  placeholder,
  onFocusCamera,
}: {
  agentName: string | null | undefined;
  agentId: number;
  placeholder: string;
  onFocusCamera?: () => void;
}) {
  if (!agentName) {
    return <span className="agent-detail-muted">{placeholder}</span>;
  }

  function handleClick() {
    void invoke("open_registered_window", {
      windowType: "agent_detail",
      entityId: String(agentId),
    });
  }

  return (
    <>
      <button className="entity-link" onClick={handleClick} type="button">
        {agentName}
      </button>
      {onFocusCamera && <CameraFocusButton onClick={onFocusCamera} />}
    </>
  );
}

export function CitizenDetailPanel({
  apiBaseUrl,
  pathTemplate,
  initialEntityId,
  initialVoice,
}: CitizenDetailPanelProps) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.citizenDetail"));
  useCurrencyUnit();
  const masterData = useMasterData();
  const [citizenData, setCitizenData] = useState<CitizenData | null>(null);
  const [household, setHousehold] = useState<AgentData | null>(null);
  const [highSkillBoundary, setHighSkillBoundary] = useState<number | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  /** undefined while loading, null when the citizen has no voice. */
  const [remark, setRemark] = useState<VoiceRemark | null | undefined>(undefined);
  const [activeTab, setActiveTab] = useState<"basic" | "activity">("basic");
  const [itinerary, setItinerary] = useState<CitizenItinerary | null>(null);
  const [itineraryFailed, setItineraryFailed] = useState(false);
  const [tracked, setTracked] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);
  const followed = useFollowedCitizen();
  const playMode = usePlayMode(apiBaseUrl);
  const portraitSettings = useCitizenPortraitSettings(apiBaseUrl);
  const citizenId = Number(initialEntityId);

  const url = buildApiUrl(apiBaseUrl, pathTemplate, initialEntityId);

  const loadItinerary = useCallback(async (signal?: AbortSignal) => {
    try {
      const result = await fetchItinerary(apiBaseUrl, citizenId, signal);
      if (signal?.aborted) return;
      setItinerary(result);
      setItineraryFailed(false);
    } catch (err) {
      if (!signal?.aborted) {
        console.error("failed to load citizen itinerary", err);
        setItineraryFailed(true);
      }
    }
  }, [apiBaseUrl, citizenId]);

  const loadTracked = useCallback(async (signal?: AbortSignal) => {
    try {
      const list = await fetchTrackedCitizens(apiBaseUrl, signal);
      if (!signal?.aborted) setTracked(list.some((row) => row.id === citizenId));
    } catch (err) {
      if (!signal?.aborted) console.error("failed to load tracked citizens", err);
    }
  }, [apiBaseUrl, citizenId]);

  const epochExecuting = useEpochExecuting(() => {
    setRefreshKey((k) => k + 1);
    void loadItinerary();
  });
  const canEdit = playMode !== PLAY_MODE_READ_ONLY && !epochExecuting;

  useEffect(() => {
    if (!apiBaseUrl || !Number.isFinite(citizenId)) return;
    const controller = new AbortController();
    setItinerary(null);
    void loadItinerary(controller.signal);
    void loadTracked(controller.signal);
    return () => controller.abort();
  }, [apiBaseUrl, citizenId, loadItinerary, loadTracked]);

  useEffect(() => {
    if (initialVoice) {
      setRemark(initialVoice);
      return;
    }
    if (!apiBaseUrl || !Number.isFinite(citizenId)) return;
    const controller = new AbortController();
    setRemark(undefined);
    fetchApi<{ voice: Voice | null }>(buildApiUrl(apiBaseUrl, `/api/v1/citizens/${citizenId}/voice`), { signal: controller.signal })
      .then(({ voice }) => {
        if (!controller.signal.aborted) setRemark(voice && composeRemark(i18n, voice));
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return;
        console.error("failed to load citizen voice", err);
        setRemark(null);
      });
    return () => controller.abort();
  }, [apiBaseUrl, citizenId, initialVoice, i18n]);

  // Follow tracking changes in other windows (epoch completion is handled by useEpochExecuting).
  useEffect(() => {
    const unlistenTracked = listen(TRACKED_CITIZENS_CHANGED_EVENT, () => void loadTracked());
    return () => {
      void unlistenTracked.then((fn) => fn());
    };
  }, [loadTracked]);

  async function toggleFollow() {
    try {
      if (followed === citizenId) {
        await sendCitizenUnfollow(WINDOW_TYPE, citizenId);
      } else {
        await sendCitizenFollow(WINDOW_TYPE, citizenId);
        // Move keyboard focus to the 3D view so Esc can stop following and the wheel can zoom.
        await sendFocusGraphic();
      }
    } catch (err) {
      console.error("failed to toggle citizen follow", err);
    }
  }

  async function toggleTracked() {
    if (!canEdit) return;
    try {
      if (tracked) await untrackCitizen(apiBaseUrl, citizenId);
      else await trackCitizen(apiBaseUrl, citizenId);
      setTracked(!tracked);
      await emit(TRACKED_CITIZENS_CHANGED_EVENT, { citizen_id: citizenId });
    } catch (err) {
      console.error("failed to toggle tracked citizen", err);
    }
  }

  async function handleAction(citizen: CitizenData, action: CitizenActionId) {
    if (!canEdit) return;
    const target = { citizenId: citizen.citizen_id, name: citizen.name, householdAgentId: citizen.household_agent_id };
    const done = await runCitizenAction(apiBaseUrl, action, target, t, i18n.language);
    if (done && action === "expel") await invoke("close_current_window").catch(console.error);
  }

  async function giveName(citizen: CitizenData) {
    if (!canEdit) return;
    const name = await requestText({
      titleKey: "citizenAction.name.label",
      message: t("citizenAction.name.message", { name: citizen.name }),
      confirmLabel: t("citizenAction.name.confirm"),
      textInput: { initialValue: citizen.name, label: t("citizenAction.name.inputLabel") },
    });
    if (name === null || name === citizen.name) return;
    try {
      const result = await fetchApi<CitizenResponse>(
        buildApiUrl(apiBaseUrl, `/api/v1/citizens/${citizen.citizen_id}`),
        { method: "PATCH", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ name }) },
      );
      setCitizenData((current) => current?.citizen_id === citizen.citizen_id ? result.citizen : current);
      await emit(TRACKED_CITIZENS_CHANGED_EVENT, { citizen_id: citizen.citizen_id });
    } catch (err) {
      console.error("failed to name citizen", err);
      await showNotice({ titleKey: "citizenAction.name.label", message: describeError(err) });
    }
  }

  /** Agents have no geometry, so focus on their parcel (the containing building's parcel for tenants). */
  async function focusAgent(agentId: number) {
    const { economic_agent: agent } = await fetchApi<AgentResponse>(buildApiUrl(apiBaseUrl, `/api/v1/agents/${agentId}`));
    const parcelId = agent.parcel_id ?? 0;
    if (parcelId <= 0) return;
    const parcel = await fetchApi<{ polygon: number[][] }>(buildApiUrl(apiBaseUrl, `/api/v1/parcels/${parcelId}`));
    await sendCameraFocus(WINDOW_TYPE, parcel.polygon);
  }

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);

    Promise.all([
      fetchApi<CitizenResponse>(url, { signal: controller.signal }),
      fetchApi<ParametersResponse>(buildApiUrl(apiBaseUrl, "/api/v1/parameters"), { signal: controller.signal }),
    ])
      .then(async ([{ citizen }, { parameters }]) => {
        const householdData = citizen.household_agent_id > 0
          ? (await fetchApi<AgentResponse>(
              buildApiUrl(apiBaseUrl, `/api/v1/agents/${citizen.household_agent_id}`),
              { signal: controller.signal },
            )).economic_agent
          : null;
        if (!controller.signal.aborted) {
          setCitizenData(citizen);
          setHousehold(householdData);
          setHighSkillBoundary(parameters.GENERAL_PARAMS.HIGH_SKILL_BOUNDARY);
          setLoading(false);
        }
      })
      .catch((err: unknown) => {
        if (!controller.signal.aborted) {
          const message = describeError(err);
          setError(message);
          setLoading(false);
        }
      });

    return () => {
      controller.abort();
    };
  }, [apiBaseUrl, url, refreshKey]);

  // 肌色・服装と吹き出しが、画面を開いた直後に切り替わらないようにする。
  if (loading || !masterData || portraitSettings === undefined || remark === undefined) {
    return <p className="agent-detail-muted">{t("common.loading")}</p>;
  }

  if (error || !citizenData || highSkillBoundary === null) {
    return (
      <div className="agent-detail-error">
        <strong>{t("common.fetchError")}</strong>
        <p>{error}</p>
      </div>
    );
  }

  // Backend gender is 0 = male / 1 = female; citizen_type is MEMBER_SINGLE (single) / MEMBER_MARRIED (married).
  const profile = [
    t("citizen.ageValue", { age: citizenData.age }),
    citizenData.citizen_type === MEMBER_MARRIED ? t("citizen.married") : t("citizen.single"),
    citizenData.gender === 0 ? t("citizen.male") : t("citizen.female"),
  ].join(t("citizenVoice.separator"));

  // Show the higher education major only while enrolled and holding a valid skill ID.
  // (When not enrolled or in basic education, education_skill is VALUE_NONE and has no master entry.)
  const majorSkill = masterData.skills[citizenData.education_skill];

  // Determine higher education completion by skill (any skill at or above the high-skill threshold).
  const isHigherEducated = Object.values(citizenData.skills ?? {}).some(
    (value) => value >= highSkillBoundary,
  );

  const meterRows = (meters: { label: string; value: number | undefined; polarity?: MeterPolarity }[]) =>
    meters.map(({ label, value, polarity }) => value != null && (
      <Fragment key={label}>
        <span className="agent-detail-label">{label}</span>
        <span className="agent-detail-value">
          <Meter value={value} polarity={polarity} />
        </span>
      </Fragment>
    ));

  // Radar chart data in ascending skill ID order;
  // resolve display names from master data (display the ID itself for undefined IDs).
  const skillChartData = Object.entries(citizenData.skills ?? {})
    .map(([skillId, value]) => ({
      id: Number(skillId),
      subject: masterData.skills[Number(skillId)]?.display_name ?? skillId,
      value,
    }))
    .sort((a, b) => a.id - b.id);

  return (
    <div className="agent-detail citizen-detail">
      <InfoHeader
        iconSrc={citizenFaceUrl({
          citizenId: citizenData.citizen_id,
          gender: citizenData.gender,
          age: citizenData.age,
          ...citySkinTone(portraitSettings.climate),
          cityLanguage: portraitSettings.cityLanguage,
        })}
        showStatus={false}
        variantName={profile}
        name={citizenData.name}
      />

      {remark && <p className="citizen-detail-voice">{remarkText(remark, t, i18n.language)}</p>}

      <div
        className="operation-panel"
        onClick={(event: MouseEvent<HTMLDivElement>) => {
          const button = (event.target as HTMLElement).closest<HTMLButtonElement>(".operation-btn");
          if (button && !button.disabled) playSound(okSound);
        }}
      >
        <button
          className={`operation-btn${followed === citizenId ? " operation-btn--active" : ""}`}
          type="button"
          title={t(followed === citizenId ? "citizenTracking.unfollow" : "citizenTracking.follow")}
          aria-pressed={followed === citizenId}
          onClick={() => void toggleFollow()}
        >
          <CameraIcon />
        </button>
        <button
          className={`operation-btn${tracked ? " operation-btn--active" : ""}`}
          type="button"
          title={t(tracked ? "citizenTracking.untrack" : "citizenTracking.track")}
          aria-pressed={tracked}
          disabled={!canEdit}
          onClick={() => void toggleTracked()}
        >
          <TrackIcon />
        </button>
        <button
          className="operation-btn"
          type="button"
          title={t("citizenRelations.open")}
          data-guide="citizen.relations"
          onClick={() => void invoke("open_registered_window", {
            windowType: "citizen_relations",
            params: { extra: { citizenId: citizenData.citizen_id } },
          }).catch(console.error)}
        >
          <RelationsIcon />
        </button>
        <button
          className="operation-btn"
          type="button"
          title={t("citizenAction.name.label")}
          data-guide="citizen.action"
          data-guide-value="name"
          disabled={!canEdit}
          onClick={() => void giveName(citizenData)}
        >
          <img src={nameIcon} alt={t("citizenAction.name.label")} />
        </button>
        {CITIZEN_ACTIONS.map(({ id, icon }) => (
          <button
            key={id}
            className="operation-btn"
            type="button"
            title={t(`citizenAction.${id}.label`)}
            data-guide="citizen.action"
            data-guide-value={id}
            disabled={!canEdit}
            onClick={() => void handleAction(citizenData, id)}
          >
            <img src={icon} alt={t(`citizenAction.${id}.label`)} />
          </button>
        ))}
      </div>

      <div className="agent-detail-tabs">
        {(["basic", "activity"] as const).map((tab) => (
          <button
            key={tab}
            className={`agent-detail-tab${tab === activeTab ? " agent-detail-tab--active" : ""}`}
            type="button"
            onClick={() => setActiveTab(tab)}
          >
            {t(tab === "basic" ? "citizenTracking.tabBasic" : "citizenTracking.tabActivity")}
          </button>
        ))}
      </div>

      <div className="agent-detail-tab-content">
        {activeTab === "activity" ? (
          <CitizenActivityPanel apiBaseUrl={apiBaseUrl} itinerary={itinerary} failed={itineraryFailed} />
        ) : (
          <>
            <section className="agent-detail-section">
              <div className="agent-detail-grid">
                <span className="agent-detail-label">{t("citizen.household")}</span>
                <span className="agent-detail-value">
                  <AgentWindowLink
                    agentName={citizenData.household_agent_name}
                    agentId={citizenData.household_agent_id}
                    placeholder="-"
                    onFocusCamera={() => void focusAgent(citizenData.household_agent_id).catch(console.error)}
                  />
                </span>

                <span className="agent-detail-label">{t("citizen.employer")}</span>
                <span className="agent-detail-value">
                  <AgentWindowLink
                    agentName={citizenData.employer_agent_name}
                    agentId={citizenData.employer_agent_id}
                    placeholder={t("citizen.unemployed")}
                    onFocusCamera={() => void focusAgent(citizenData.employer_agent_id).catch(console.error)}
                  />
                </span>

                {citizenData.employer_agent_id > 0 && (
                  <>
                    <span className="agent-detail-label">{t("citizen.commuteTime")}</span>
                    <span className="agent-detail-value citizen-commute" style={{ display: "flex", alignItems: "center", gap: "8px" }}>
                      <div
                        className="citizen-commute-meter-container"
                        title={`${citizenData.commute_time.toFixed(1)} mins`}
                      >
                        <div
                          className="citizen-commute-meter-fill"
                          style={{
                            width: `${Math.min(100, (citizenData.commute_time / 120) * 100)}%`,
                            backgroundColor: `hsl(${Math.max(0, 120 - (citizenData.commute_time / 120) * 120)}, 80%, 50%)`,
                          }}
                        />
                      </div>
                      <span style={{ fontSize: "1rem", color: "var(--ui-text-body)" }}>
                        {`${citizenData.commute_time.toFixed(1)} ${t("common.minutes")}`}
                      </span>
                    </span>
                  </>
                )}

                <span className="agent-detail-label">{t("citizen.school")}</span>
                <span className="agent-detail-value">
                  <AgentWindowLink
                    agentName={citizenData.school_agent_name}
                    agentId={citizenData.school_agent_id}
                    placeholder={t("citizen.notEnrolled")}
                  />
                </span>

                {majorSkill && (
                  <>
                    <span className="agent-detail-label">{t("citizen.major")}</span>
                    <span className="agent-detail-value">
                      {majorSkill.display_name}
                    </span>
                  </>
                )}

                <span className="agent-detail-label">
                  {t("citizen.higherEducation")}
                </span>
                <span className="agent-detail-value">
                  {isHigherEducated
                    ? t("citizen.graduated")
                    : t("citizen.notGraduated")}
                </span>

                {meterRows([
                  { label: t("citizen.criminality"), value: citizenData.potential_criminality, polarity: "negative" },
                ])}
              </div>
            </section>

            {household && (
              <section className="agent-detail-section">
                <h3 className="agent-detail-section-title">{t("citizen.householdStatus")}</h3>
                <div className="agent-detail-grid">
                  <span className="agent-detail-label">{t("citizen.automobile")}</span>
                  <span className="agent-detail-value citizen-automobile">
                    <img
                      className="citizen-automobile-icon"
                      src={household.has_automobile ? trafficRoad : trafficPedestrian}
                      alt=""
                    />
                    {household.has_automobile ? t("citizen.automobileOwned") : t("citizen.automobileNone")}
                  </span>

                  {household.income_tier != null && (
                    <>
                      <span className="agent-detail-label">{t("household.livingStandard")}</span>
                      <span className="agent-detail-value">
                        {t(`household.livingStandardLevel.${household.income_tier}`)}
                      </span>
                    </>
                  )}

                  {meterRows([
                    { label: t("household.satisNutrition"), value: household.satis_nutrition },
                    { label: t("household.satisHealthcare"), value: household.satis_healthcare },
                    { label: t("household.satisLeisure"), value: household.satis_leisure },
                  ])}
                </div>
              </section>
            )}

            {skillChartData.length > 0 && (
              <section className="agent-detail-section">
                <h3 className="agent-detail-section-title">{t("citizen.skills")}</h3>
                <div className="citizen-skill-chart">
                  <ResponsiveContainer width="100%" height={260}>
                    <RadarChart
                      cx="50%"
                      cy="50%"
                      outerRadius="75%"
                      data={skillChartData}
                    >
                      <PolarGrid />
                      <PolarAngleAxis
                        dataKey="subject"
                        tick={{ fontSize: "1rem", fill: "var(--ui-text-body)" }}
                      />
                      <PolarRadiusAxis
                        angle={30}
                        domain={[0, highSkillBoundary]}
                        tick={false}
                        axisLine={false}
                      />
                      <Radar
                        name={t("citizen.skills")}
                        dataKey="value"
                        stroke="#4ea1ff"
                        fill="#4ea1ff"
                        fillOpacity={0.6}
                      />
                    </RadarChart>
                  </ResponsiveContainer>
                </div>
              </section>
            )}
          </>
        )}
      </div>
    </div>
  );
}
