/**
 * New Game window component
 *
 * Popup opened from New Game in the top/system menu. No title bar (registry chromeless); close through the
 * lower-left button or Esc.
 *
 * The left hero shows a subheading and heading-sized Select Scenario / Find Scenarios / Select Terrain tabs.
 * Find Scenarios is disabled because shared scenario browsing is unavailable. Select Terrain lists the scenarios
 * the bundled catalog tags terrain (bare terrains). Select Scenario shows tutorials followed by all other
 * scenarios in one tile grid, in the order of GET /api/v1/scenarios (bundled scenarios first).
 * Development debug cities (source debug), included only when the core enables development debugging, appear
 * above them in a separate Debug section and start like scenarios. There is no direct terrain start: import
 * elevation files as scenarios in scenario management first. Tutorials start from core-bundled lesson cities by
 * sending only the tutorial ID. Every tutorial and scenario can start only when its list item from the core
 * reports it loadable; never assume compatibility when that is unknown.
 *
 * Tiles use full-surface images with names/source badges; descriptions and completion conditions belong in the
 * right column. Bundled scenarios ship without their contents: the image stays gray until they are downloaded.
 * Clicking such a tile starts the download, a pie on the tile shows the progress, and Start waits until it is done.
 * The core keeps downloading after the window closes, so opening the window picks the progress up again.
 * Add completion badge images to cleared tutorial/scenario tiles and details, using the
 * city-independent player profile (GET /api/v1/profile).
 * The fixed-width detail panel reaches the window's top/right/bottom edges. Its top image carries the title at
 * the lower edge, followed by description, map facts (size, ground cover, climate; scenarios only), completion
 * conditions, credits (only when written; a one-line toggle, closed by default), and Start at the bottom.
 * Descriptions/conditions are author-written free text; all map facts come from the scenario list item (city values).
 * The save format version is not shown; only missing packs and the reason a scenario cannot load appear.
 *
 * Start opens a settings confirmation overlay within the window, not a native popup. It lists only the start
 * settings chosen before loading: city language, simulation days per epoch, ground cover, asset pack, and the cheats
 * that lock achievements (diorama, construction skipping, free supply); with none left, it only asks whether to start.
 * During play, warn about unsaved changes here. Keep the current city and Unity view until final Start.
 *
 * Once a scenario city finishes loading, enter the 3D mayor's office introduction directly.
 *
 * Scenario introductions are author-written multilingual text resolved in the display language, falling back to
 * English; the core resolves the initial city name in the city language. City language defaults to the app language.
 * If it differs from the scenario, the core regenerates names within the city. Settings the author fixed
 * (scenario_fixed_options of the scenario or tutorial list item) are hidden and keep the scenario values, except a
 * fixed language, which starts in the app language. Others are selectable with scenario values as defaults.
 * The play mode is one of them: a cheat checkbox turns the economic simulation into a diorama. The core stores it in
 * the city.
 */
import { PLAY_MODE_DIORAMA, PLAY_MODE_NORMAL, PLAY_MODE_TUTORIAL } from "../../constants";


import { useState, useEffect, useCallback, useMemo, type CSSProperties, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import { loadAppSettings } from "../../utils/settings";
import { SUPPORTED_LANGUAGES, resolveIntlLocale, resolveLocalizedText, resolveSupportedLanguage } from "../../utils/locale";
import { TUTORIAL_SCENARIOS } from "../tutorial/tutorialSteps";
import { ScenarioThumbnail } from "../common/ScenarioThumbnail";
import { normalizeGroundCover } from "../terrain/terrainData";
import { formatMapSize } from "../../utils/mapSize";
import { scenarioGoalsText } from "../../utils/goals";
import { FlatTabs } from "../common/FlatTabs";
import { TerrainFacts } from "../common/TerrainFacts";
import { RequiredPacks, ScenarioOriginBadges } from "../common/ScenarioSource";
import { SaveDialogButton } from "./SaveDialog";
import { BackIcon, NewGameIcon, ScenarioIcon } from "./SaveIcons";
import clearedBadgeImage from "../../assets/images/ui/badge.png";
import newGameBgImage from "../../assets/images/quest_complete_bg.jpg";
import "./NewGameWindow.css";
import { describeError, errorInfo, fetchApi } from "../../utils/api";
import { AssetPackEntry, SaveCompatibility, ScenarioDownload, ScenarioEntry, ScenarioStartOption, fetchAssetPacks, fetchScenarioDownloads, prepareSaveLoad, saveError, scenarioDisplayTitle, startScenarioDownload } from "../../utils/saves";
import { ASSET_PACK_STANDARD, FREE_SUPPLY_OPTIONS, GROUND_COVER_TYPES, SIMULATION_DAYS_CHOICES, SKIP_CONSTRUCTION_OPTIONS } from "../../constants";
import { SaveCompatibilityReason } from "../common/SaveVersionInfo";
import type { ScenarioIntro } from "../common/InfoDialogWindow";

type NewGameWindowProps = {
  apiBaseUrl: string;
  onClose: () => void;
};

/** Fields used from the player profile (GET /api/v1/profile) */
type ProfileEntry = {
  /** Completed tutorial lesson IDs, matching tutorial_id in POST /api/v1/sessions */
  tutorials_cleared: string[];
  /** Completed scenario IDs, matching id in scenario list items */
  scenarios_cleared: string[];
};

type NewGameTab = "select" | "browse" | "terrain";

const DOWNLOAD_POLL_MS = 500;

/**
 * Selection displayed in the detail panel.
 * Set by clicking a list tile; this does not start the game yet.
 */
type Selection =
  | { kind: "tutorial"; id: string }
  | { kind: "scenario"; id: string };

/**
 * Display data normalized to the fields needed by the detail panel.
 * Tutorials and scenarios have different sources; the panel only needs this shared shape.
 */
type DetailView = {
  /** Thumbnail URL (e.g. tutorials), given highest display priority when provided. */
  thumbnailUrl: string | null;
  /** Scenario list item; null for tutorials. */
  scenario: ScenarioEntry | null;
  /** CSS modifier for the placeholder when no thumbnail exists */
  placeholderModifier: string;
  title: string;
  description: string;
  /**
   * Map facts, omitted for tutorials (null).
   * mapSize uses the form "7 × 6 km", or null if unknown. Normalize missing/unknown ground cover and climate to
   * the game's defaults.
   */
  terrain: { mapSize: string | null; groundCover: number; climate: string } | null;
  cleared: boolean;
  /** Free-text completion conditions. null if unset; still show the section with No Completion Conditions, since absence is informative. */
  objective: string | null;
  /** Attribution written in the city, shown verbatim. Empty when none; the section is then omitted. */
  credits: string;
  /** Loadability from the core's list item; null while unknown. Unreadable items show the reason in details and block only starting. */
  compatibility: SaveCompatibility | null;
  onStart: () => void;
};

/**
 * Selection state in settings confirmation.
 * Set scenarioId for scenarios, tutorialId for tutorials.
 */
type ConfirmSelection = {
  scenarioId: string | null;
  /** List item when starting a scenario (language, starting option values); null for tutorials. */
  scenario: ScenarioEntry | null;
  /** Start settings the author fixed, from the scenario or tutorial list item. */
  fixedOptions: ScenarioStartOption[];
  defaultLanguage: string;
  playMode: number;
  tutorialId?: string | null;
};

/** Start options chosen as any number of checkboxes. Choosing any of them locks achievements in that city. */
type AssistOption = Extract<ScenarioStartOption, "skip_construction" | "free_supply">;

/** Scenario starting options listed after the common fields (scenario starts only). */
type ExtraStartOption = Exclude<ScenarioStartOption, "play_mode" | "city_name" | "language" | "simulation_days" | AssistOption>;

/** Value lists and translation key prefixes for ExtraStartOption. */
const EXTRA_START_OPTIONS: { key: ExtraStartOption; values: number[]; labelKey: string }[] = [
  { key: "ground_cover", values: GROUND_COVER_TYPES, labelKey: "groundCover" },
];

/** Choices and translation key prefixes for AssistOption, in the order the core stores them. */
const ASSIST_OPTIONS: { key: AssistOption; values: string[]; labelKey: string }[] = [
  { key: "skip_construction", values: SKIP_CONSTRUCTION_OPTIONS, labelKey: "newGame.skipConstruction" },
  { key: "free_supply", values: FREE_SUPPLY_OPTIONS, labelKey: "newGame.freeSupply" },
];

const NO_ASSISTS: Record<AssistOption, string[]> = { skip_construction: [], free_supply: [] };

/** Assists the player may choose (scenario starts only). Free supply belongs to the economic simulation. */
function assistOptionsOf({ scenario, fixedOptions, playMode }: ConfirmSelection) {
  if (!scenario) return [];
  return ASSIST_OPTIONS.filter(({ key }) =>
    !fixedOptions.includes(key) && !(key === "free_supply" && playMode === PLAY_MODE_DIORAMA));
}

function startOptionValuesOf(scenario: ScenarioEntry | null): Record<ExtraStartOption, number> {
  return {
    ground_cover: normalizeGroundCover(scenario?.ground_cover),
  };
}

function scenarioIntroOf(scenario: ScenarioEntry): ScenarioIntro {
  const { id, content_revision, scenario_title, scenario_city_name, scenario_description, scenario_goals } = scenario;
  return { id, content_revision, scenario_title, scenario_city_name, scenario_description, scenario_goals };
}

/**
 * Languages supported by the game, matching Tauri's settings.
 */
const AVAILABLE_LANGUAGES = SUPPORTED_LANGUAGES;

/** Completion badge */
function ClearedBadge({ className }: { className: string }) {
  const { t } = useTranslation();
  return <img className={className} src={clearedBadgeImage} alt={t("newGame.cleared")} title={t("newGame.cleared")} draggable={false} />;
}

/** Tutorial badge styled identically to ScenarioOriginBadges. */
function TutorialBadge() {
  const { t } = useTranslation();
  return (
    <span className="scenario-badges">
      <span className="scenario-badge scenario-badge--tutorial ui-status">{t("newGame.tutorialBadge")}</span>
    </span>
  );
}

/** Pie over the tile image showing how much of the scenario has been downloaded. */
function DownloadPie({ received, total }: ScenarioDownload) {
  const { t, i18n } = useTranslation();
  const format = new Intl.NumberFormat(resolveIntlLocale(i18n.language), { maximumFractionDigits: 0 });
  const megabytes = (bytes: number) => `${format.format(Math.ceil(bytes / 1e6))}MB`;
  const label = t("newGame.downloading", { received: megabytes(received), total: megabytes(total) });
  return (
    <span
      className="new-game-tile-download"
      style={{ "--new-game-download": `${received / total * 100}%` } as CSSProperties}
      role="progressbar"
      aria-valuemin={0}
      aria-valuemax={total}
      aria-valuenow={received}
      aria-label={label}
      title={label}
    />
  );
}

/**
 * List tile with a full-surface image (children) and name overlaid at the bottom.
 * index staggers tile fade-ins when the list opens.
 */
function ScenarioTile({ title, selected, cleared, disabled, className, index, onSelect, children }: {
  title: string;
  selected: boolean;
  cleared: boolean;
  disabled: boolean;
  className?: string;
  index: number;
  onSelect: () => void;
  children: ReactNode;
}) {
  return (
    <button
      className={["new-game-tile", className, selected ? "selected" : ""].filter(Boolean).join(" ")}
      style={{ "--new-game-tile-index": index } as CSSProperties}
      onClick={onSelect}
      disabled={disabled}
      type="button"
      title={title}
      aria-pressed={selected}
    >
      {children}
      {cleared && <ClearedBadge className="new-game-tile-cleared" />}
      <span className="new-game-tile-name">{title}</span>
    </button>
  );
}

export function NewGameWindow({
  apiBaseUrl,
  onClose,
}: NewGameWindowProps) {
  const { t, i18n } = useTranslation();
  const [allScenarios, setAllScenarios] = useState<ScenarioEntry[]>([]);
  // Keyed by tutorial ID, matching tutorial_id in POST /api/v1/sessions
  const [tutorialEntries, setTutorialEntries] = useState<Record<string, ScenarioEntry>>({});
  const [loading, setLoading] = useState(true);
  const [downloads, setDownloads] = useState<Record<string, ScenarioDownload>>({});
  const [profile, setProfile] = useState<ProfileEntry | null>(null);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState("");
  const [hasCurrentGame, setHasCurrentGame] = useState<boolean | null>(null);
  const [tab, setTab] = useState<NewGameTab>("select");

  // Selection currently displayed in details
  const [selection, setSelection] = useState<Selection | null>(null);

  // Settings confirmation visibility
  const [confirmSelection, setConfirmSelection] = useState<ConfirmSelection | null>(null);

  // Input values in settings confirmation
  const [language, setLanguage] = useState("ja");
  const [simulationDays, setSimulationDays] = useState<number>(SIMULATION_DAYS_CHOICES[0]);
  const [startOptions, setStartOptions] = useState(() => startOptionValuesOf(null));
  const [assists, setAssists] = useState(NO_ASSISTS);
  // Available additional asset packs and selected pack. Default to the scenario pack, or standard if unavailable.
  const [assetPacks, setAssetPacks] = useState<AssetPackEntry[]>([]);
  const [assetPack, setAssetPack] = useState(ASSET_PACK_STANDARD);

  // Unsaved cities also have IDs; use session state rather than save-file existence to decide whether a warning is needed.
  useEffect(() => {
    if (!apiBaseUrl) return;
    const controller = new AbortController();
    let active = true;
    let receivedSessionState = false;
    const listener = listen<{ current_save_id: string | null; backendConnected: boolean }>("session-state", ({ payload }) => {
      if (!active || !payload.backendConnected) return;
      receivedSessionState = true;
      setHasCurrentGame(payload.current_save_id != null);
    });
    void fetchApi<{ current_save_id: string | null }>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/sessions`, {
      cache: "reload", signal: controller.signal,
    }).then(session => {
      if (active && !receivedSessionState) setHasCurrentGame(session.current_save_id != null);
    }).catch(() => {});
    return () => {
      active = false;
      controller.abort();
      void listener.then(unlisten => unlisten());
    };
  }, [apiBaseUrl]);

  /**
   * Fetch scenarios and tutorial loadability on window initialization. Failure leaves both empty, so nothing can start.
   * Refetch on scenarios:changed when scenario management adds/removes scenarios.
   */
  useEffect(() => {
    if (!apiBaseUrl) return;
    const base = apiBaseUrl.replace(/\/+$/, "");
    let active = true;
    const fetchScenarios = () => fetchApi<{ scenarios: Record<string, ScenarioEntry>; tutorials: Record<string, ScenarioEntry> }>(
      `${base}/api/v1/scenarios`, { cache: "reload" },
    ).then(data => {
      if (!active) return;
      setAllScenarios(Object.values(data.scenarios));
      setTutorialEntries(data.tutorials ?? {});
    });

    setLoading(true);
    void fetchScenarios().catch(() => {}).finally(() => { if (active) setLoading(false); });
    const listener = listen("scenarios:changed", () => { void fetchScenarios().catch(() => {}); });
    return () => { active = false; void listener.then(unlisten => unlisten()); };
  }, [apiBaseUrl]);

  // Poll only while something is downloading. The first fetch finds downloads started before the window opened.
  const downloading = Object.values(downloads).some((state) => state.status === "running");
  useEffect(() => {
    if (!apiBaseUrl) return;
    let active = true;
    const refresh = () => void fetchScenarioDownloads(apiBaseUrl).then(states => { if (active) setDownloads(current => ({ ...current, ...states })); }).catch(() => {});
    refresh();
    const timer = downloading ? setInterval(refresh, DOWNLOAD_POLL_MS) : undefined;
    return () => { active = false; clearInterval(timer); };
  }, [apiBaseUrl, downloading]);

  // The list still holds these as not downloaded; fetch it again.
  const finished = allScenarios.filter((entry) => entry.download_size != null && downloads[entry.id]?.status === "done")
    .map((entry) => entry.id).join();
  useEffect(() => { if (finished) void emit("scenarios:changed"); }, [finished]);

  /** Select a tile, and start downloading the scenario if it is not on this PC yet. */
  const handleSelectScenario = useCallback(async (entry: ScenarioEntry) => {
    setSelection({ kind: "scenario", id: entry.id });
    if (entry.download_size == null) return;
    const state = await startScenarioDownload(apiBaseUrl, entry.id).catch((error): ScenarioDownload => (
      { scenario_id: entry.id, status: "failed", received: 0, total: entry.download_size!, code: errorInfo(error).code }));
    setDownloads((current) => ({ ...current, [entry.id]: state }));
  }, [apiBaseUrl]);

  /** Fetch completion records on initialization. Failure still permits opening/selecting lessons. */
  useEffect(() => {
    if (!apiBaseUrl) return;
    let active = true;
    fetchApi<ProfileEntry>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/profile`, { cache: "reload" })
      .then(data => { if (active) setProfile(data); })
      .catch(() => { if (active) setProfile({ tutorials_cleared: [], scenarios_cleared: [] }); });
    return () => { active = false; };
  }, [apiBaseUrl]);

  const isTutorialCleared = useCallback((id: string) => profile?.tutorials_cleared.includes(id) ?? false, [profile]);
  const isScenarioCleared = useCallback((id: string) => profile?.scenarios_cleared.includes(id) ?? false, [profile]);

  /**
   * Start from a scenario.
   * Open settings confirmation with the scenario's existing values as defaults.
   */
  const handleStartScenario = useCallback(
    async (scenario: ScenarioEntry) => {
      const settings = await loadAppSettings();
      // Default the city language to the app language so players start in their own language without extra action.
      const defaultLang = resolveSupportedLanguage(settings.language || i18n.language);
      setLanguage(defaultLang);
      setSimulationDays(
        (SIMULATION_DAYS_CHOICES as readonly number[]).includes(scenario.simulation_days)
          ? scenario.simulation_days
          : SIMULATION_DAYS_CHOICES[0],
      );
      setStartOptions(startOptionValuesOf(scenario));
      setAssists(NO_ASSISTS);
      const packs = await fetchAssetPacks(apiBaseUrl).catch((): AssetPackEntry[] => []);
      setAssetPacks(packs);
      setAssetPack(packs.some(pack => pack.pack_id === scenario.asset_pack) ? scenario.asset_pack! : ASSET_PACK_STANDARD);
      setConfirmSelection({
        scenarioId: scenario.id,
        scenario,
        fixedOptions: scenario.scenario_fixed_options ?? [],
        defaultLanguage: defaultLang,
        playMode: scenario.play_mode ?? PLAY_MODE_NORMAL,
        tutorialId: null,
      });
    },
    [apiBaseUrl, i18n]
  );

  /**
   * Start a tutorial mission.
   * The core bundles the lesson city (terrain/initial layout), so send only its ID.
   * If the city language differs from the lesson, the core regenerates names as for scenarios.
   */
  const handleStartTutorial = useCallback(async (tutorialId: string) => {
    const settings = await loadAppSettings();
    const defaultLang = resolveSupportedLanguage(settings.language || i18n.language);
    setLanguage(defaultLang);
    setConfirmSelection({
      scenarioId: null,
      scenario: null,
      fixedOptions: tutorialEntries[tutorialId]?.scenario_fixed_options ?? [],
      defaultLanguage: defaultLang,
      playMode: PLAY_MODE_TUTORIAL,
      tutorialId,
    });
  }, [i18n, tutorialEntries]);

  /**
   * Normalize the current selection for the detail panel.
   * Return null if nothing is selected or the selection disappeared from the list.
   */
  const detail = useMemo<DetailView | null>(() => {
    if (!selection) return null;

    if (selection.kind === "tutorial") {
      const scenario = TUTORIAL_SCENARIOS.find((s) => s.id === selection.id);
      if (!scenario) return null;
      return {
        thumbnailUrl: scenario.image || null,
        scenario: null,
        placeholderModifier: `new-game-detail-image--tutorial new-game-detail-image--${scenario.id}`,
        title: t(scenario.titleKey),
        description: t(scenario.descriptionKey),
        terrain: null,
        cleared: isTutorialCleared(scenario.id),
        objective: t("newGame.tutorialObjective"),
        credits: tutorialEntries[scenario.id]?.scenario_credits ?? "",
        compatibility: tutorialEntries[scenario.id]?.compatibility ?? null,
        onStart: () => void handleStartTutorial(scenario.id),
      };
    }

    const entry = allScenarios.find((s) => s.id === selection.id);
    if (!entry) return null;
    return {
      thumbnailUrl: null,
      scenario: entry,
      placeholderModifier: "new-game-detail-image--scenario",
      title: scenarioDisplayTitle(entry, i18n.language),
      description: resolveLocalizedText(entry.scenario_description, i18n.language) || t("newGame.detailNoDescription"),
      terrain: {
        mapSize: formatMapSize(entry.map_width, entry.map_height, i18n.language),
        groundCover: normalizeGroundCover(entry.ground_cover),
        climate: entry.climate?.name ?? "",
      },
      cleared: isScenarioCleared(entry.id),
      objective: scenarioGoalsText(entry.scenario_goals, i18n.language) || null,
      credits: entry.scenario_credits ?? "",
      compatibility: entry.compatibility ?? null,
      onStart: () => void handleStartScenario(entry),
    };
  }, [
    selection,
    allScenarios,
    tutorialEntries,
    t,
    i18n.language,
    isTutorialCleared,
    isScenarioCleared,
    handleStartScenario,
    handleStartTutorial,
  ]);

  /**
   * Start handler in settings confirmation.
   * Call Rust's create_session: launch Unity → show LoadingWindow → backend POST → poll/wait → show HUD.
   * create_session closes all open popups.
   */
  const handleConfirmStart = useCallback(async () => {
    if (!confirmSelection || hasCurrentGame == null) return;

    setBusy(true);
    setFailure("");
    // Omit author-fixed options; the core starts with scenario values. A fixed language still sends the app language.
    const fixed = new Set(confirmSelection.fixedOptions);
    const chosen = (option: ScenarioStartOption, value: number) =>
      confirmSelection.scenario && !fixed.has(option) ? value : null;
    const choosableAssists = assistOptionsOf(confirmSelection).map(({ key }) => key);
    const chosenAssists = (option: AssistOption) =>
      choosableAssists.includes(option) && assists[option].length > 0 ? assists[option].join(",") : null;
    try {
      if (confirmSelection.scenarioId && !await prepareSaveLoad(apiBaseUrl, confirmSelection.scenarioId, true, t)) {
        setBusy(false);
        return;
      }
      await invoke("create_session", {
        acceptBalanceChange: true,
        scenarioId: confirmSelection.scenarioId,
        language,
        simulationDays: chosen("simulation_days", simulationDays),
        groundCover: chosen("ground_cover", startOptions.ground_cover),
        skipConstruction: chosenAssists("skip_construction"),
        freeSupply: chosenAssists("free_supply"),
        assetPack: confirmSelection.scenario ? assetPack : null,
        playMode: confirmSelection.playMode,
        tutorialId: confirmSelection.tutorialId || null,
        scenarioIntro: confirmSelection.scenario ? scenarioIntroOf(confirmSelection.scenario) : null,
      });
      onClose();
    } catch (error) {
      setFailure(saveError(error, t) || t("newGame.startFailed"));
      setBusy(false);
    }
  }, [apiBaseUrl, t, onClose, confirmSelection, hasCurrentGame, language, simulationDays, startOptions, assists, assetPack]);

  /**
   * Close settings confirmation and return to tile selection.
   */
  const handleCancelConfirm = useCallback(() => {
    setConfirmSelection(null);
    setFailure("");
  }, []);

  // Esc は開いている設定の確認を閉じ、開始中は何もしない。どちらでもなければ App がウィンドウを閉じる。
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== "Escape" || !(busy || confirmSelection)) return;
      event.stopPropagation();
      if (!busy) handleCancelConfirm();
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [busy, confirmSelection, handleCancelConfirm]);

  // Find Scenarios is reserved for shared scenario browsing and stays disabled.
  // Switching tabs clears the selection so details never show an item outside the visible list.
  const tabs = (
    <FlatTabs<NewGameTab>
      label={t("topmenu.newGame")}
      active={tab}
      onChange={(next) => { setTab(next); setSelection(null); }}
      tabs={[
        { id: "select", label: t("newGame.tabSelect") },
        { id: "browse", label: t("newGame.tabBrowse"), disabled: true },
        { id: "terrain", label: t("newGame.tabTerrain") },
      ]}
    />
  );

  const isSelected = (kind: Selection["kind"], id: string) => selection?.kind === kind && selection.id === id;
  const debugCities = allScenarios.filter((entry) => entry.origin === "debug");
  const terrains = allScenarios.filter((entry) => entry.tag === "terrain");
  const scenarios = allScenarios.filter((entry) => entry.origin !== "debug" && entry.tag !== "terrain");
  const scenarioTile = (entry: ScenarioEntry, index: number) => (
    <ScenarioTile
      key={entry.id}
      className={entry.download_size != null ? "new-game-tile--remote" : undefined}
      title={scenarioDisplayTitle(entry, i18n.language)}
      selected={isSelected("scenario", entry.id)}
      cleared={isScenarioCleared(entry.id)}
      disabled={busy}
      index={index}
      onSelect={() => void handleSelectScenario(entry)}
    >
      <ScenarioThumbnail apiBaseUrl={apiBaseUrl} scenarioId={entry.id} revision={entry.content_revision} />
      {downloads[entry.id]?.status === "running" && <DownloadPie {...downloads[entry.id]} />}
      <ScenarioOriginBadges entry={entry} />
    </ScenarioTile>
  );
  const tutorialTile = (scenario: (typeof TUTORIAL_SCENARIOS)[number], index: number) => (
    <ScenarioTile
      key={scenario.id}
      className="new-game-tile--tutorial"
      title={t(scenario.titleKey)}
      selected={isSelected("tutorial", scenario.id)}
      cleared={isTutorialCleared(scenario.id)}
      disabled={busy}
      index={index}
      onSelect={() => setSelection({ kind: "tutorial", id: scenario.id })}
    >
      {scenario.image ? (
        <img className="new-game-tile-image" src={scenario.image} alt="" draggable={false} />
      ) : (
        <div className={`new-game-tile-image new-game-tile-image--tutorial new-game-tile-image--${scenario.id}`} />
      )}
      <TutorialBadge />
    </ScenarioTile>
  );
  // Unreadable items can still be selected to inspect the reason in details.
  const tileList = (tiles: ReactNode[]) =>
    loading ? (
      <div className="new-game-empty">{t("newGame.loading")}</div>
    ) : tiles.length === 0 ? (
      <div className="new-game-empty">{t("newGame.noScenarios")}</div>
    ) : (
      <div className="new-game-tiles">{tiles}</div>
    );
  const selectTabTiles = tileList([
    ...TUTORIAL_SCENARIOS.map((scenario, index) => tutorialTile(scenario, debugCities.length + index)),
    ...scenarios.map((entry, index) => scenarioTile(entry, debugCities.length + TUTORIAL_SCENARIOS.length + index)),
  ]);

  const detailDownload = detail?.scenario ? downloads[detail.scenario.id] : undefined;
  const confirmScenario = confirmSelection?.scenario ?? null;
  const fixedOptions = new Set<ScenarioStartOption>(confirmSelection?.fixedOptions ?? []);
  const extraOptions = confirmScenario ? EXTRA_START_OPTIONS.filter(({ key }) => !fixedOptions.has(key)) : [];
  const assistOptions = confirmSelection ? assistOptionsOf(confirmSelection) : [];
  const canChooseDiorama = confirmScenario != null && !fixedOptions.has("play_mode");
  const diorama = confirmSelection?.playMode === PLAY_MODE_DIORAMA;
  const achievementsLocked = diorama || assistOptions.some(({ key }) => assists[key].length > 0);
  const toggleAssist = (key: AssistOption, value: string, checked: boolean) => setAssists({
    ...assists,
    [key]: ASSIST_OPTIONS.find(option => option.key === key)!.values
      .filter(choice => choice === value ? checked : assists[key].includes(choice)),
  });
  // Scenario starts always list the asset pack.
  const hasStartFields = confirmScenario != null || !fixedOptions.has("language");

  // Keep the selection screen rendered beneath the settings confirmation overlay.
  return (
    <div className="new-game">
      <div className="new-game-main">
        <img className="new-game-main-bg" src={newGameBgImage} alt="" aria-hidden="true" draggable={false} />
        <header className="new-game-hero">
          <span className="new-game-overline">{t("windowType.new_game")}</span>
          {tabs}
        </header>

        {tab === "terrain" ? (
          <div className="new-game-list">{tileList(terrains.map(scenarioTile))}</div>
        ) : (
          <div className="new-game-list">
            {debugCities.length > 0 ? (
              <>
                <section className="new-game-section">
                  <h3 className="new-game-section-title">{t("newGame.sectionDebug")}</h3>
                  <div className="new-game-tiles">{debugCities.map(scenarioTile)}</div>
                </section>

                <section className="new-game-section">
                  <h3 className="new-game-section-title">{t("newGame.sectionScenarios")}</h3>
                  {selectTabTiles}
                </section>
              </>
            ) : (
              selectTabTiles
            )}
          </div>
        )}

        <footer className="new-game-footer">
          <SaveDialogButton disabled={busy} onClick={onClose}>{t("common.close")}</SaveDialogButton>
        </footer>
      </div>

      {/* Detail panel: fixed width, flush with the window's right/top/bottom edges. */}
      <aside className="new-game-detail">
        {detail ? (
          // Recreate contents on selection changes to replay the transition each time.
          <div className="new-game-detail-scroll" key={`${selection?.kind}:${selection?.id}`}>
            {detail.thumbnailUrl ? (
              <img className="new-game-detail-image" src={detail.thumbnailUrl} alt="" draggable={false} />
            ) : detail.scenario ? (
              <ScenarioThumbnail
                apiBaseUrl={apiBaseUrl}
                scenarioId={detail.scenario.id}
                revision={detail.scenario.content_revision}
                className="new-game-detail-image"
                placeholderModifier={detail.placeholderModifier}
              />
            ) : (
              <div className={`new-game-detail-image ${detail.placeholderModifier}`} />
            )}

            {/* Overlay the title at the image's bottom edge. */}
            <div className="new-game-detail-head">
              <div className="new-game-detail-badges">
                {detail.scenario ? <ScenarioOriginBadges entry={detail.scenario} /> : <TutorialBadge />}
                {detail.cleared && <ClearedBadge className="new-game-detail-cleared" />}
              </div>
              <h2 className="new-game-detail-title">{detail.title}</h2>
            </div>

            <div className="new-game-detail-content">
              {detail.scenario && <RequiredPacks entry={detail.scenario} />}
              <SaveCompatibilityReason compatibility={detail.compatibility} />
              {detailDownload?.status === "failed" && (
                <p className="save-dialog-error" role="alert">{describeError(detailDownload, t)}</p>
              )}
              <p className="new-game-detail-desc">{detail.description}</p>

              {detail.terrain && <TerrainFacts {...detail.terrain} />}

              <section className="new-game-detail-block">
                <h3 className="new-game-detail-block-title">{t("newGame.detailObjectiveLabel")}</h3>
                <p className="new-game-detail-block-text">{detail.objective ?? t("newGame.detailNoObjective")}</p>
              </section>

              {detail.credits && (
                <details className="new-game-detail-credits">
                  <summary>
                    <span className="new-game-section-chevron rtl-mirror" aria-hidden="true" />
                    <span>{t("newGame.detailCreditsLabel")}</span>
                  </summary>
                  <p className="new-game-detail-block-text">{detail.credits}</p>
                </details>
              )}
            </div>
          </div>
        ) : (
          <div className="new-game-detail-placeholder">
            <ScenarioIcon className="new-game-detail-placeholder-icon" />
            <p>{t("newGame.detailPlaceholder")}</p>
          </div>
        )}

        <div className="new-game-detail-actions">
          <button
            className="new-game-start"
            onClick={detail?.onStart}
            disabled={busy || detail?.compatibility?.loadable !== true || detail.scenario?.download_size != null}
            type="button"
          >
            <span>{t("newGame.startScenarioButton")}</span>
            <BackIcon className="new-game-start-arrow" />
          </button>
        </div>
      </aside>

      {/* Settings confirmation overlays selection. Clicking the backdrop does not close it while starting. */}
      {confirmSelection && (
        <div className="new-game-confirm-overlay" onMouseDown={busy ? undefined : handleCancelConfirm}>
          <div
            className="new-game-confirm"
            role="dialog"
            aria-modal="true"
            aria-labelledby="new-game-confirm-title"
            aria-describedby={hasCurrentGame ? "new-game-confirm-warning" : undefined}
            onMouseDown={(e) => e.stopPropagation()}
          >
            <h2 id="new-game-confirm-title" className="new-game-confirm-title">
              <NewGameIcon />
              <span>{t(hasStartFields ? "newGame.confirmTitle" : "newGame.confirmStartTitle")}</span>
            </h2>

            {hasCurrentGame && (
              <p id="new-game-confirm-warning" className="new-game-confirm-warning">
                {t("newGame.unsavedChangesWarning")}
              </p>
            )}

            {hasStartFields && (
              <div className="new-game-confirm-fields">
                {/* City language */}
                {!fixedOptions.has("language") && (
                  <div className="new-game-confirm-field" data-option="language">
                    <label className="new-game-confirm-label">
                      {t("newGame.languageLabel")}
                    </label>
                    <div className="new-game-confirm-select-wrap">
                      <select
                        className="new-game-confirm-select"
                        value={language}
                        onChange={(e) => setLanguage(e.target.value)}
                        disabled={busy}
                      >
                        {AVAILABLE_LANGUAGES.map((lang) => (
                          <option key={lang} value={lang}>
                            {t(`settings.language.${lang}`)}
                          </option>
                        ))}
                      </select>
                    </div>
                    {confirmScenario && language !== confirmScenario.language && (
                      <span className="new-game-confirm-note new-game-confirm-relocalize">
                        {t("newGame.relocalizeNote", {
                          from: t(`settings.language.${confirmScenario.language}`, { defaultValue: confirmScenario.language }),
                          to: t(`settings.language.${language}`),
                        })}
                      </span>
                    )}
                  </div>
                )}

                {/* Simulation days per epoch (scenario starts only) */}
                {confirmScenario && !fixedOptions.has("simulation_days") && (
                  <div className="new-game-confirm-field" data-option="simulation_days">
                    <span className="new-game-confirm-label">{t("newGame.simulationDaysLabel")}</span>
                    <div className="new-game-confirm-days">
                      {SIMULATION_DAYS_CHOICES.map((days) => (
                        <button
                          key={days}
                          className={`new-game-confirm-days-btn ${simulationDays === days ? "active" : ""}`}
                          onClick={() => setSimulationDays(days)}
                          disabled={busy}
                          type="button"
                          aria-pressed={simulationDays === days}
                        >
                          {t("newGame.daysOption", { days })}
                        </button>
                      ))}
                    </div>
                    <span className="new-game-confirm-note">{t("newGame.simulationDaysNote")}</span>
                  </div>
                )}

                {/* Ground cover and asset pack (scenario starts only) */}
                {extraOptions.map(({ key, values, labelKey }) => (
                  <div className="new-game-confirm-field" key={key} data-option={key}>
                    <label className="new-game-confirm-label">{t(`${labelKey}.label`)}</label>
                    <div className="new-game-confirm-select-wrap">
                      <select
                        className="new-game-confirm-select"
                        value={startOptions[key]}
                        aria-label={t(`${labelKey}.label`)}
                        onChange={(e) => setStartOptions({ ...startOptions, [key]: Number(e.target.value) })}
                        disabled={busy}
                      >
                        {values.map((value) => (
                          <option key={value} value={value}>{t(`${labelKey}.${value}`)}</option>
                        ))}
                      </select>
                    </div>
                  </div>
                ))}
                {confirmScenario && (
                  <div className="new-game-confirm-field" data-option="asset_pack">
                    <label className="new-game-confirm-label">{t("assetPack.label")}</label>
                    <div className="new-game-confirm-select-wrap">
                      <select
                        className="new-game-confirm-select"
                        value={assetPack}
                        aria-label={t("assetPack.label")}
                        onChange={(e) => setAssetPack(e.target.value)}
                        disabled={busy}
                      >
                        <option value={ASSET_PACK_STANDARD}>{t("assetPack.standard")}</option>
                        {assetPacks.map((pack) => (
                          <option key={pack.pack_id} value={pack.pack_id}>{resolveLocalizedText(pack.display_name, i18n.language)}</option>
                        ))}
                      </select>
                    </div>
                  </div>
                )}
                {(canChooseDiorama || assistOptions.length > 0) && (
                  <fieldset className="new-game-confirm-cheat">
                    <legend className="new-game-confirm-cheat-title">{t("newGame.cheatModeTitle")}</legend>
                    {canChooseDiorama && (
                      <div className="new-game-confirm-field" data-option="play_mode">
                        <div className="new-game-confirm-checks">
                          <label>
                            <input
                              type="checkbox"
                              checked={diorama}
                              onChange={(e) => setConfirmSelection({
                                ...confirmSelection, playMode: e.target.checked ? PLAY_MODE_DIORAMA : PLAY_MODE_NORMAL,
                              })}
                              disabled={busy}
                            />
                            {t(`newGame.playMode.${PLAY_MODE_DIORAMA}`)}
                          </label>
                        </div>
                      </div>
                    )}
                    {assistOptions.map(({ key, values, labelKey }) => (
                      <div className="new-game-confirm-field" key={key} data-option={key}>
                        <span className="new-game-confirm-label">{t(`${labelKey}.label`)}</span>
                        <div className="new-game-confirm-checks">
                          {values.map((value) => (
                            <label key={value}>
                              <input
                                type="checkbox"
                                checked={assists[key].includes(value)}
                                onChange={(e) => toggleAssist(key, value, e.target.checked)}
                                disabled={busy}
                              />
                              {t(`${labelKey}.${value}`)}
                            </label>
                          ))}
                        </div>
                      </div>
                    ))}
                    <span className={`new-game-confirm-note${achievementsLocked ? " new-game-confirm-note--danger" : ""}`}>
                      {t("newGame.assistNote")}
                    </span>
                  </fieldset>
                )}
              </div>
            )}

            {/* Reason starting failed; use the button spinner while starting. */}
            {failure && <p className="save-dialog-error" role="alert">{failure}</p>}

            <div className="new-game-confirm-actions">
              <SaveDialogButton disabled={busy} onClick={handleCancelConfirm}>
                {t("newGame.backButton")}
              </SaveDialogButton>
              <SaveDialogButton kind={hasCurrentGame ? "danger" : "primary"} busy={busy} disabled={hasCurrentGame == null} onClick={() => void handleConfirmStart()}>
                {busy ? t("newGame.starting") : t("newGame.startButton")}
              </SaveDialogButton>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
