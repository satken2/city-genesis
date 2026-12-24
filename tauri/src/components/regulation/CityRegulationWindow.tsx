import { describeError } from "../../utils/errors";
/**
 * Regulations window component
 *
 * Manages citywide regulations and policies across six tabs: labor and social security, education, traffic
 * regulations, building regulations (including repair settings), immigration policy, and auto-approval of end-of-epoch
 * proposals.
 * This component handles data retrieval, draft values, saving, and tab switching; components under `tabs/`
 * render each tab as a stack of sections.
 *
 * A single shared Save button submits changes from all tabs together. Mark tabs with unsaved edits so changes in
 * hidden tabs remain noticeable.
 *
 * Two save destinations:
 * - PATCH /api/v1/city: speed limits (max_speed), repair thresholds (repair_threshold*), and rooftop beacon height.
 * - PATCH /api/v1/city/regulations: working hours, building regulations, immigration regulations, social
 *   security policies, education policy, and auto-approval settings.
 */

import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { sendRefreshCitySettings } from "../../utils/ipc";
import { playSound } from "../../utils/playSound";
import tabSound from "../../assets/sounds/object-5.opus";
import { useMasterData } from "../../contexts/MasterDataContext";
import { EpochLockedFields } from "../common/EpochLockedFields";
import type { PathMasterEntry } from "../../types";
import type {
  BuildingRegKey,
  CityData,
  ImmigrationRegulations,
  PathVariantInfo,
  ProposalModeRegulations,
  RegulationsData,
  SpeedMap,
  WelfareRegulations,
} from "./regulationTypes";
import { FALLBACK_SPEED_LIMIT, TrafficTab } from "./tabs/TrafficTab";
import { BUILDING_REG_KEYS, BuildingRegulationTab, type RepairTarget } from "./tabs/BuildingRegulationTab";
import { IMMIGRATION_SCALAR_KEYS, ImmigrationTab } from "./tabs/ImmigrationTab";
import { LaborTab, WELFARE_KEYS, type WelfareKey } from "./tabs/LaborTab";
import { AutomationTab } from "./tabs/AutomationTab";
import { EducationTab } from "./tabs/EducationTab";
import "./CityRegulationWindow.css";
import { useHintbarText } from "../../utils/hintbar";

const TABS = [
  { id: "labor", labelKey: "regulation.laborWelfareTitle" },
  { id: "education", labelKey: "regulation.educationTitle" },
  { id: "traffic", labelKey: "regulation.trafficTitle" },
  { id: "building", labelKey: "regulation.buildingRegulationTitle" },
  { id: "immigration", labelKey: "regulation.immigrationTitle" },
  { id: "automation", labelKey: "regulation.proposalTitle" },
] as const;

type TabId = (typeof TABS)[number]["id"];

/** Fields used here from GET /api/v1/parameters. */
type ParametersResponse = {
  parameters: { GENERAL_PARAMS: { HIGH_SKILL_BOUNDARY: number } };
};

export function CityRegulationWindow({
  apiBaseUrl,
  onClose,
  initialTab,
}: {
  apiBaseUrl: string;
  onClose: () => void;
  /** 政策立案から対象の設定へ直接案内するための初期タブ。 */
  initialTab?: string;
}) {
  const { t } = useTranslation();
  useHintbarText(t("hint.cityRegulation"));
  const masterData = useMasterData();

  const [activeTab, setActiveTab] = useState<TabId>(() => TABS.find(tab => tab.id === initialTab)?.id ?? "traffic");

  /** Saved and draft speed limits (keys are path_variant ID strings, values are km/h). */
  const [cityMaxSpeed, setCityMaxSpeed] = useState<SpeedMap>({});
  const [pendingSpeeds, setPendingSpeeds] = useState<SpeedMap>({});

  /**
   * Saved and draft repair thresholds (null for unedited targets).
   * building = public buildings; path = roads.
   * The API uses 0–1 ratios, while the UI stores 0–100 percentages.
   */
  const [cityRepair, setCityRepair] = useState<Record<RepairTarget, number>>({
    building: 30,
    path: 30,
  });
  const [pendingRepair, setPendingRepair] = useState<Record<RepairTarget, number | null>>({
    building: null,
    path: null,
  });

  const [cityLightHeight, setCityLightHeight] = useState(0);
  const [lightHeight, setLightHeight] = useState<number | "">(0);
  const lightHeightModified = lightHeight !== cityLightHeight;

  /** Saved and draft building regulations (drafts use API units; absent keys use saved values). */
  const [cityRegulations, setCityRegulations] = useState<RegulationsData | null>(null);
  const [pendingRegulations, setPendingRegulations] = useState<Partial<RegulationsData>>({});

  /**
   * Saved and draft immigration regulations.
   * Manage separately from building regulations because fields include bool/dict types.
   */
  const [cityImmigration, setCityImmigration] = useState<ImmigrationRegulations | null>(null);
  const [pendingImmigration, setPendingImmigration] = useState<Partial<ImmigrationRegulations>>({});
  /** The city's HIGH_SKILL_BOUNDARY, the top of the immigration skill requirement sliders. */
  const [highSkillBoundary, setHighSkillBoundary] = useState<number | null>(null);

  /** Saved and draft social security policies (API units; benefit rates are 0–1 ratios). */
  const [cityWelfare, setCityWelfare] = useState<WelfareRegulations | null>(null);
  const [pendingWelfare, setPendingWelfare] = useState<Partial<WelfareRegulations>>({});

  const [pendingWorkHours, setPendingWorkHours] = useState<number | null>(null);
  const [pendingGraduationAge, setPendingGraduationAge] = useState<number | null>(null);

  const [cityProposalModes, setCityProposalModes] = useState<ProposalModeRegulations | null>(null);
  const [pendingProposalModes, setPendingProposalModes] = useState<Partial<ProposalModeRegulations>>({});

  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  /**
   * All path variants from master data, in ID order.
   * Do not filter here because the save payload includes every variant, including excluded ones.
   */
  const pathVariants = useMemo<PathVariantInfo[]>(() => {
    if (!masterData?.paths) return [];
    return Object.entries(masterData.paths)
      .map(([id, entry]) => ({
        id: Number(id),
        display_name: (entry as PathMasterEntry).display_name,
        type: (entry as PathMasterEntry).type,
        default_speed_limit: (entry as PathMasterEntry).default_speed_limit ?? FALLBACK_SPEED_LIMIT,
      }))
      .sort((a, b) => a.id - b.id);
  }, [masterData?.paths]);

  /* ==== Initial data loading ==== */

  useEffect(() => {
    const controller = new AbortController();

    async function loadCityData() {
      try {
        const [cityRes, regulationsRes, parametersRes] = await Promise.all([
          fetchApi<CityData>(buildApiUrl(apiBaseUrl, "/api/v1/city/"), {
            signal: controller.signal,
          }),
          fetchApi<RegulationsData>(buildApiUrl(apiBaseUrl, "/api/v1/city/regulations"), {
            signal: controller.signal,
          }),
          fetchApi<ParametersResponse>(buildApiUrl(apiBaseUrl, "/api/v1/parameters"), {
            signal: controller.signal,
          }),
        ]);

        const maxSpeed: SpeedMap = {};
        for (const [k, v] of Object.entries(cityRes.city.max_speed)) {
          maxSpeed[k] = Number(v);
        }
        setCityMaxSpeed(maxSpeed);
        setPendingSpeeds(maxSpeed);
        setCityLightHeight(cityRes.city.obstruction_light_height);
        setLightHeight(cityRes.city.obstruction_light_height);

        // Convert repair thresholds from API ratios (0–1) to UI percentages (0–100).
        setCityRepair((prev) => ({
          building: cityRes.city.repair_threshold != null ? cityRes.city.repair_threshold * 100 : prev.building,
          path: cityRes.city.repair_threshold_path != null ? cityRes.city.repair_threshold_path * 100 : prev.path,
        }));
        setPendingRepair({ building: null, path: null });

        setCityRegulations(regulationsRes);
        setPendingRegulations({});

        // Keep immigration regulation fields in separate state.
        // The response is one RegulationsData object, but drafts are separate because they include bool/dict fields.
        setCityImmigration({
          immigration_age_min: regulationsRes.immigration_age_min,
          immigration_age_max: regulationsRes.immigration_age_max,
          immigration_enabled: regulationsRes.immigration_enabled,
          immigration_allow_single: regulationsRes.immigration_allow_single,
          immigration_allow_married_no_children: regulationsRes.immigration_allow_married_no_children,
          immigration_allow_with_children: regulationsRes.immigration_allow_with_children,
          immigration_gender_policy: regulationsRes.immigration_gender_policy,
          immigration_skill_thresholds: { ...regulationsRes.immigration_skill_thresholds },
          immigration_quota: regulationsRes.immigration_quota,
          immigration_max_unemployment_rate: regulationsRes.immigration_max_unemployment_rate,
        });
        setPendingImmigration({});
        setHighSkillBoundary(parametersRes.parameters.GENERAL_PARAMS.HIGH_SKILL_BOUNDARY);

        setCityWelfare({
          retirement_age: regulationsRes.retirement_age,
          unemployment_benefit_ratio: regulationsRes.unemployment_benefit_ratio,
          pension_benefit_ratio: regulationsRes.pension_benefit_ratio,
          cash_payment_ratio: regulationsRes.cash_payment_ratio,
          livelihood_assistance_ratio: regulationsRes.livelihood_assistance_ratio,
        });
        setPendingWelfare({});

        setCityProposalModes({
          expansion_proposal_mode: regulationsRes.expansion_proposal_mode,
          facility_proposal_modes: { ...regulationsRes.facility_proposal_modes },
        });
        setPendingProposalModes({});
      } catch (err) {
        if (!controller.signal.aborted) {
          setError(describeError(err));
        }
      }
    }

    loadCityData();
    return () => controller.abort();
  }, [apiBaseUrl]);

  /* ==== Change handlers ==== */

  const handleSpeedChange = useCallback((variantId: number, rawValue: string) => {
    const parsed = parseFloat(rawValue);
    if (isNaN(parsed) || parsed < 0) return;
    setPendingSpeeds((prev) => ({ ...prev, [String(variantId)]: parsed }));
  }, []);

  const handleRegulationChange = useCallback((key: BuildingRegKey, apiValue: number) => {
    setPendingRegulations((prev) => ({ ...prev, [key]: apiValue }));
  }, []);

  const handleRepairChange = useCallback((target: RepairTarget, value: number) => {
    setPendingRepair((prev) => ({ ...prev, [target]: value }));
  }, []);

  const handleImmNumberChange = useCallback(
    (
      key:
        | "immigration_age_min"
        | "immigration_age_max"
        | "immigration_gender_policy"
        | "immigration_quota"
        | "immigration_max_unemployment_rate",
      value: number,
    ) => {
      setPendingImmigration((prev) => ({ ...prev, [key]: value }));
    },
    [],
  );

  const handleImmBoolChange = useCallback(
    (
      key: "immigration_enabled" | "immigration_allow_single" | "immigration_allow_married_no_children" | "immigration_allow_with_children",
      value: boolean,
    ) => {
      setPendingImmigration((prev) => ({ ...prev, [key]: value }));
    },
    [],
  );

  /**
   * Handle skill requirement slider changes.
   * Copy and replace the existing dictionary because skill_thresholds is updated partially.
   */
  const handleSkillThresholdChange = useCallback(
    (skillId: number, value: number) => {
      setPendingImmigration((prev) => {
        const current =
          prev.immigration_skill_thresholds ?? cityImmigration?.immigration_skill_thresholds ?? {};
        return {
          ...prev,
          immigration_skill_thresholds: { ...current, [String(skillId)]: value },
        };
      });
    },
    [cityImmigration],
  );

  const handleWelfareChange = useCallback((key: WelfareKey, apiValue: number) => {
    setPendingWelfare((prev) => ({ ...prev, [key]: apiValue }));
  }, []);

  const handleExpansionProposalModeChange = useCallback((value: number) => {
    setPendingProposalModes((prev) => ({ ...prev, expansion_proposal_mode: value }));
  }, []);

  const handleFacilityProposalModeChange = useCallback(
    (category: string, value: number) => {
      setPendingProposalModes((prev) => {
        const current = prev.facility_proposal_modes ?? cityProposalModes?.facility_proposal_modes ?? {};
        return {
          ...prev,
          facility_proposal_modes: { ...current, [category]: value },
        };
      });
    },
    [cityProposalModes],
  );

  /* ==== Unsaved change detection ==== */

  /**
   * Whether each tab has unsaved changes.
   * With a single Save button, tab markers make edits in hidden tabs noticeable.
   */
  const dirtyTabs = useMemo<Record<TabId, boolean>>(() => {
    const speed = Object.entries(pendingSpeeds).some(([key, value]) => {
      if (key in cityMaxSpeed) return value !== cityMaxSpeed[key];
      // For variants without saved values, use master data's default speed as the current value.
      const variant = pathVariants.find((v) => String(v.id) === key);
      return value !== (variant?.default_speed_limit ?? FALLBACK_SPEED_LIMIT);
    });

    const building =
      cityRegulations != null &&
      BUILDING_REG_KEYS.some((key) => (pendingRegulations[key] ?? cityRegulations[key]) !== cityRegulations[key]);

    const repair = (["building", "path"] as RepairTarget[]).some(
      (target) => pendingRepair[target] != null && pendingRepair[target] !== cityRepair[target],
    );

    let immigration = false;
    if (cityImmigration) {
      immigration = IMMIGRATION_SCALAR_KEYS.some(
        (key) => (pendingImmigration[key] ?? cityImmigration[key]) !== cityImmigration[key],
      );
      // Skill requirements are dictionaries; compare values over the union of keys.
      const pendingSkills = pendingImmigration.immigration_skill_thresholds;
      if (!immigration && pendingSkills) {
        const citySkills = cityImmigration.immigration_skill_thresholds;
        const allKeys = new Set([...Object.keys(pendingSkills), ...Object.keys(citySkills)]);
        immigration = Array.from(allKeys).some((k) => (pendingSkills[k] ?? 0) !== (citySkills[k] ?? 0));
      }
    }

    const welfare =
      cityWelfare != null &&
      WELFARE_KEYS.some((key) => (pendingWelfare[key] ?? cityWelfare[key]) !== cityWelfare[key]);

    let automation = false;
    if (cityProposalModes) {
      automation =
        (pendingProposalModes.expansion_proposal_mode ?? cityProposalModes.expansion_proposal_mode) !==
        cityProposalModes.expansion_proposal_mode;
      const pendingFacilities = pendingProposalModes.facility_proposal_modes;
      if (!automation && pendingFacilities) {
        const cityFacilities = cityProposalModes.facility_proposal_modes;
        automation = Object.keys(pendingFacilities).some((k) => pendingFacilities[k] !== cityFacilities[k]);
      }
    }

    const workHours = pendingWorkHours != null && pendingWorkHours !== cityRegulations?.work_hours;
    const graduationAge = pendingGraduationAge != null && pendingGraduationAge !== cityRegulations?.school_graduation_age;
    return {
      labor: workHours || welfare,
      education: graduationAge,
      traffic: speed,
      building: building || repair || lightHeightModified,
      immigration,
      automation,
    };
  }, [
    pendingWorkHours,
    pendingGraduationAge,
    pendingSpeeds,
    cityMaxSpeed,
    lightHeightModified,
    pathVariants,
    pendingRegulations,
    cityRegulations,
    pendingRepair,
    cityRepair,
    pendingImmigration,
    cityImmigration,
    pendingWelfare,
    cityWelfare,
    pendingProposalModes,
    cityProposalModes,
  ]);

  const hasUnsavedChanges = TABS.some((tab) => dirtyTabs[tab.id]);

  /* ==== Save ==== */

  const handleSave = useCallback(async () => {
    setIsSaving(true);
    setError(null);

    try {
      // 制限速度の送信は既設道路の再計算を伴う。夜景だけの変更では経済や交通の設定に触れない。
      const cityPatchPayload: Record<string, unknown> = {};
      if (lightHeightModified) cityPatchPayload.obstruction_light_height = lightHeight;
      if (dirtyTabs.traffic) {
        const speedPayload: Record<string, number> = {};
        for (const variant of pathVariants) {
          const key = String(variant.id);
          speedPayload[key] = pendingSpeeds[key] ?? variant.default_speed_limit;
        }
        cityPatchPayload.max_speed = speedPayload;
      }
      if (pendingRepair.building != null) {
        cityPatchPayload.repair_threshold = pendingRepair.building / 100;
      }
      if (pendingRepair.path != null) {
        cityPatchPayload.repair_threshold_path = pendingRepair.path / 100;
      }

      // Payload for building and immigration regulations.
      // Immigration regulations include bool/dict fields, so store the JSON payload as
      // Record<string, unknown> rather than Partial<RegulationsData>.
      const regulationPayload: Record<string, unknown> = {};
      if (pendingWorkHours != null) regulationPayload.work_hours = pendingWorkHours;
      if (dirtyTabs.education) regulationPayload.school_graduation_age = pendingGraduationAge;
      if (cityRegulations) {
        for (const key of BUILDING_REG_KEYS) {
          if (pendingRegulations[key] != null) regulationPayload[key] = pendingRegulations[key];
        }
      }
      if (dirtyTabs.immigration && cityImmigration) {
        for (const key of IMMIGRATION_SCALAR_KEYS) {
          regulationPayload[key] = pendingImmigration[key] ?? cityImmigration[key];
        }
        regulationPayload.immigration_skill_thresholds =
          pendingImmigration.immigration_skill_thresholds ?? cityImmigration.immigration_skill_thresholds;
      }
      if (dirtyTabs.labor && cityWelfare) {
        for (const key of WELFARE_KEYS) {
          regulationPayload[key] = pendingWelfare[key] ?? cityWelfare[key];
        }
      }
      if (dirtyTabs.automation && cityProposalModes) {
        regulationPayload.expansion_proposal_mode =
          pendingProposalModes.expansion_proposal_mode ?? cityProposalModes.expansion_proposal_mode;
        regulationPayload.facility_proposal_modes =
          pendingProposalModes.facility_proposal_modes ?? cityProposalModes.facility_proposal_modes;
      }

      const patch = (path: string, payload: Record<string, unknown>) =>
        fetchApi(buildApiUrl(apiBaseUrl, path), {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(payload),
        });

      const requests: Promise<unknown>[] = [];
      if (Object.keys(cityPatchPayload).length > 0) {
        requests.push(patch("/api/v1/city/", cityPatchPayload).then(() => {
          if (lightHeightModified) return sendRefreshCitySettings();
        }));
      }
      if (Object.keys(regulationPayload).length > 0) {
        requests.push(patch("/api/v1/city/regulations", regulationPayload));
      }
      await Promise.all(requests);

      onClose();
    } catch (err) {
      setError(describeError(err));
    } finally {
      setIsSaving(false);
    }
  }, [
    apiBaseUrl,
    dirtyTabs,
    lightHeight,
    lightHeightModified,
    pendingWorkHours,
    pendingGraduationAge,
    pathVariants,
    pendingSpeeds,
    pendingRepair,
    cityRegulations,
    pendingRegulations,
    cityImmigration,
    pendingImmigration,
    cityWelfare,
    pendingWelfare,
    cityProposalModes,
    pendingProposalModes,
    onClose,
  ]);

  /* ==== Rendering ==== */

  if (error && Object.keys(cityMaxSpeed).length === 0 && !cityRegulations) {
    return <div className="regulation-window__error">{error}</div>;
  }

  if (pathVariants.length === 0 || !cityRegulations || !cityImmigration || !cityWelfare || !cityProposalModes || highSkillBoundary === null) {
    return <div className="regulation-window__loading">{t("common.loading")}</div>;
  }

  return (
    <div className="regulation-window">
      <nav className="regulation-window__tabs">
        {TABS.map((tab) => (
          <button
            key={tab.id}
            type="button"
            className={[
              "regulation-tab",
              tab.id === activeTab && "regulation-tab--active",
            ]
              .filter(Boolean)
              .join(" ")}
            onClick={() => {
              playSound(tabSound);
              setActiveTab(tab.id);
            }}
          >
            <span className="regulation-tab__label">{t(tab.labelKey)}</span>
            {dirtyTabs[tab.id] && (
              <span className="regulation-tab__dot" title={t("regulation.unsavedChanges")} />
            )}
          </button>
        ))}
      </nav>

      <div className="regulation-window__content">
        {activeTab === "traffic" && (
          <TrafficTab
            pathVariants={pathVariants}
            cityMaxSpeed={cityMaxSpeed}
            pendingSpeeds={pendingSpeeds}
            onChange={handleSpeedChange}
          />
        )}
        {/* TrafficTab locks only its inputs, since its groups fold for viewing. */}
        <EpochLockedFields>
        {activeTab === "labor" && (
          <LaborTab
            workHours={pendingWorkHours ?? cityRegulations.work_hours}
            onWorkHoursChange={setPendingWorkHours}
            cityWelfare={cityWelfare}
            pendingWelfare={pendingWelfare}
            onWelfareChange={handleWelfareChange}
          />
        )}
        {activeTab === "education" && (
          <EducationTab
            graduationAge={pendingGraduationAge ?? cityRegulations.school_graduation_age}
            seatsNeeded={cityRegulations.school_seats_needed}
            onGraduationAgeChange={setPendingGraduationAge}
          />
        )}
        {activeTab === "building" && (
          <BuildingRegulationTab
            cityRegulations={cityRegulations}
            pendingRegulations={pendingRegulations}
            onRegulationChange={handleRegulationChange}
            cityRepair={cityRepair}
            pendingRepair={pendingRepair}
            onRepairChange={handleRepairChange}
            lightHeight={lightHeight}
            lightHeightModified={lightHeightModified}
            onLightHeightChange={setLightHeight}
          />
        )}
        {activeTab === "immigration" && (
          <ImmigrationTab
            cityImmigration={cityImmigration}
            pendingImmigration={pendingImmigration}
            skillSliderMax={highSkillBoundary}
            onNumberChange={handleImmNumberChange}
            onBoolChange={handleImmBoolChange}
            onSkillThresholdChange={handleSkillThresholdChange}
          />
        )}
        {activeTab === "automation" && (
          <AutomationTab
            cityProposalModes={cityProposalModes}
            pendingProposalModes={pendingProposalModes}
            onExpansionChange={handleExpansionProposalModeChange}
            onFacilityCategoryChange={handleFacilityProposalModeChange}
          />
        )}
        </EpochLockedFields>
      </div>

      {error && <div className="regulation-window__error-inline">{error}</div>}

      <EpochLockedFields><div className="regulation-window__footer">
        {hasUnsavedChanges && (
          <span className="regulation-window__unsaved">{t("regulation.unsavedChanges")}</span>
        )}
        <button
          className="regulation-window__save-btn"
          onClick={handleSave}
          disabled={isSaving || lightHeight === ""}
          type="button"
        >
          {isSaving ? t("common.saving") : t("common.save")}
        </button>
      </div></EpochLockedFields>
    </div>
  );
}
