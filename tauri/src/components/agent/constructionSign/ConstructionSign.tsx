/**
 * Construction sign shown in the agent detail panel, in place of the tabs, while a building is planned or
 * under construction. The sign stands in the city, so its wording and design follow the city's naming language
 * rather than the UI language. It only rearranges data the panel already has.
 */
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import type { TFunction } from "i18next";
import type { AgentData } from "../../../types";
import { useBuildingConstructionEstimate } from "../../../hooks/useBuildingConstructionEstimate";
import { useCitizenPortraitSettings } from "../../../hooks/useCitizenPortraitSettings";
import { buildApiUrl, fetchApi } from "../../../utils/api";
import {
  resolveIntlLocale,
  resolveSupportedLanguage,
  textDirection,
  type SupportedLanguage,
} from "../../../utils/locale";
import { SIGN_DESIGNS } from "./signDesigns";
import "./ConstructionSign.css";

type AgentNames = Record<string, { display_name?: string | null }>;

/** Agent master names per core and language. Master names do not change during play, so fetch once per window. */
const agentNameCache = new Map<string, Promise<AgentNames>>();

function fetchAgentNames(apiBaseUrl: string, language: SupportedLanguage): Promise<AgentNames> {
  const key = `${apiBaseUrl}|${language}`;
  let names = agentNameCache.get(key);
  if (!names) {
    const url = buildApiUrl(apiBaseUrl, `/api/v1/master/agents?language=${language}`);
    names = fetchApi<{ agents: AgentNames }>(url).then((response) => response.agents);
    names.catch(() => agentNameCache.delete(key));
    agentNameCache.set(key, names);
  }
  return names;
}

/** Translator for another language than the UI's. Returns null until that language's resources load. */
function useFixedTranslation(language: SupportedLanguage): TFunction | null {
  const { i18n } = useTranslation();
  const [loaded, setLoaded] = useState<SupportedLanguage | null>(null);
  useEffect(() => {
    let active = true;
    void i18n.loadLanguages(language).then(() => {
      if (active) setLoaded(language);
    });
    return () => {
      active = false;
    };
  }, [i18n, language]);
  return loaded === language ? i18n.getFixedT(language) : null;
}

type ConstructionSignProps = {
  agent: AgentData;
  apiBaseUrl: string;
  refreshKey: number;
};

export function ConstructionSign({ agent, apiBaseUrl, refreshKey }: ConstructionSignProps) {
  const { i18n } = useTranslation();
  const citySettings = useCitizenPortraitSettings(apiBaseUrl);
  const language = resolveSupportedLanguage(citySettings?.cityLanguage ?? i18n.language);
  const t = useFixedTranslation(language);
  const { estimate } = useBuildingConstructionEstimate(agent, apiBaseUrl, refreshKey);
  const [useName, setUseName] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    setUseName(null);
    fetchAgentNames(apiBaseUrl, language)
      .then((names) => {
        if (active) setUseName(names[agent.variant]?.display_name ?? null);
      })
      .catch((err) => console.error("Failed to fetch agent names for the construction sign:", err));
    return () => {
      active = false;
    };
  }, [apiBaseUrl, language, agent.variant]);

  // Wait for the city language so the sign does not flash in the UI language's design first.
  if (!citySettings || !t) return null;

  const Design = SIGN_DESIGNS[language];
  const duration = estimate?.estimated_duration_days;
  return (
    <div className="construction-sign" lang={language} dir={textDirection(language)}>
      <Design
        content={{
          t,
          locale: resolveIntlLocale(language),
          permitId: agent.agent_id,
          name: agent.name,
          use: useName ?? "",
          site: agent.zone_name,
          owner: agent.public_facility ? t("constructionSign.cityOwner") : agent.name,
          floors: agent.floors ?? null,
          height: agent.height ?? null,
          buildingArea: agent.base_area ?? null,
          floorArea: agent.floor_area ?? null,
          startDay: agent.status_from,
          endDay: duration == null ? null : agent.status_from + Math.round(duration),
        }}
      />
    </div>
  );
}
