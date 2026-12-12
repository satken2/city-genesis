/**
 * Headless controller for the in-game 3D mayor's office (scenario/tutorial introduction, saved-game curtain reveal,
 * and revisiting from City Hall during gameplay).
 *
 * Runs in a headless popup window (`headless: true` in window-registry.json) that is never shown or focused:
 * - For startup intros (`scenario != null` or `tutorialId != null`), opens with closed curtains behind Tips, renders
 *   the whiteboard briefing, wall city plaque, and desk mayor nameplate, and starts the exit transition when the
 *   player finishes holding the chair.
 * - For saved-game loads (`mode === "load_reveal"`, or default when no scenario/tutorial/visit mode is set), opens
 *   in `load_reveal` mode so Unity animates the curtains open and automatically flies out through the window.
 * - For gameplay visits (`mode === "visit"`), asks Unity to cover the screen with its shared LoadingOverlay first
 *   so jumping from a distant camera and streaming cells around City Hall stay smooth, opens with curtains already
 *   open and no briefing whiteboard, and lets the player leave via either the chair or Esc.
 */

import { useCallback, useEffect, useRef } from "react";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";

import { achievementNameLabels } from "../../utils/achievements";
import { buildApiUrl, fetchApi } from "../../utils/api";
import {
  INTERIOR_BGM_PRIORITY,
  INTERIOR_BGM_REQUEST_ID,
  IPC_EVENT_INTERIOR_HOTSPOT_CLICKED,
  IPC_EVENT_INTERIOR_STATE,
  sendInteriorEnter,
  sendInteriorExit,
  sendInteriorUpdate,
  type InteriorHotspotEvent,
  type InteriorStateEvent,
} from "../../utils/ipc";
import { resolveLocalizedText, textDirection } from "../../utils/locale";
import { scenarioDisplayTitle, type ScenarioStartOption } from "../../utils/saves";
import type { ScenarioIntro } from "../common/InfoDialogWindow";
import { TUTORIAL_SCENARIOS } from "../tutorial/tutorialSteps";
import {
  renderCityPlaquePngBase64,
  renderMayorNameplatePngBase64,
  renderWhiteboardPngBase64,
} from "./nameplateDrawing";

const KEEP_WINDOW_TYPES = ["tips", "development_notice", "mayor_office_name", "city_insignia"];
const LOAD_REVEAL_KEEP_WINDOW_TYPES = ["tips"];
export const EVENT_MAYOR_OFFICE_CLOSING = "mayor-office:closing";

type CityIntroMeta = {
  name: string;
  city_hall_placed?: boolean;
  city_agent_id?: number | null;
  scenario_fixed_options?: ScenarioStartOption[] | null;
};

type MayorOfficeLetterWindowProps = {
  apiBaseUrl: string;
  mode?: "load_reveal" | "visit" | null;
  scenario?: ScenarioIntro | null;
  tutorialId?: string | null;
  onClose: () => void;
};

async function loadImageElement(src: string, signal: AbortSignal): Promise<HTMLImageElement | null> {
  if (!src || typeof Image === "undefined" || signal.aborted) return null;
  return await new Promise<HTMLImageElement | null>((resolve) => {
    const img = new Image();
    img.onload = () => resolve(signal.aborted ? null : img);
    img.onerror = () => resolve(null);
    img.src = src;
  });
}

async function loadImageUrl(
  url: string | undefined,
  signal: AbortSignal,
): Promise<{ image: HTMLImageElement; revoke: () => void } | null> {
  if (!url) return null;
  const image = await loadImageElement(url, signal);
  return image ? { image, revoke: () => {} } : null;
}

async function loadScenarioThumbnail(
  apiBaseUrl: string,
  scenario: ScenarioIntro,
  signal: AbortSignal,
): Promise<{ image: HTMLImageElement; revoke: () => void } | null> {
  if (!apiBaseUrl || !scenario?.id || typeof Image === "undefined" || typeof URL?.createObjectURL !== "function") {
    return null;
  }
  const revisionQuery = scenario.content_revision === undefined ? "" : `&revision=${scenario.content_revision}`;
  const url = `${apiBaseUrl.replace(/\/+$/, "")}/api/v1/saves/${encodeURIComponent(scenario.id)}/thumbnail?scenario=true${revisionQuery}`;
  try {
    const blob = await fetchApi<Blob | undefined>(url, { responseType: "blob", signal });
    if (!blob || signal.aborted) return null;
    const objectUrl = URL.createObjectURL(blob);
    const image = await loadImageElement(objectUrl, signal);
    if (!image) {
      URL.revokeObjectURL(objectUrl);
      return null;
    }
    return { image, revoke: () => URL.revokeObjectURL(objectUrl) };
  } catch {
    return null;
  }
}

export function MayorOfficeLetterWindow({
  apiBaseUrl,
  mode = null,
  scenario = null,
  tutorialId = null,
  onClose,
}: MayorOfficeLetterWindowProps) {
  const { t, i18n } = useTranslation();
  const tutorialScenario = tutorialId ? (TUTORIAL_SCENARIOS.find((s) => s.id === tutorialId) ?? null) : null;
  const isVisit = mode === "visit";
  const isLoadReveal = !isVisit && scenario == null && tutorialScenario == null;
  const isNewGame = !isLoadReveal && !isVisit;
  const cityNameRef = useRef("");
  const exitingRef = useRef(false);
  const enteredRef = useRef(false);
  const personaNameRef = useRef<string | null>(null);
  const dir = textDirection(i18n.language);
  const dirRef = useRef(dir);
  const langRef = useRef(i18n.language);
  const tRef = useRef(t);
  dirRef.current = dir;
  langRef.current = i18n.language;
  tRef.current = t;

  const finishAndClose = useCallback(async (takeOffice = false) => {
    if (exitingRef.current) return;
    exitingRef.current = true;
    if (takeOffice) {
      // ウィンドウを閉じると通常退出も届くため、先に着席を伴う退出を指定する。
      try {
        await sendInteriorExit("mayor_office_letter", "take_office");
      } catch (err) {
        exitingRef.current = false;
        console.error("Failed to take office", err);
        return;
      }
    }
    await emit(EVENT_MAYOR_OFFICE_CLOSING).catch(() => {});
    onClose();
  }, [onClose]);
  const finishAndCloseRef = useRef(finishAndClose);
  finishAndCloseRef.current = finishAndClose;

  useEffect(() => {
    const controller = new AbortController();
    let disposed = false;
    const unlisteners: (() => void)[] = [];
    // Silence city BGM immediately while preparing the mayor's office so Tips dismissal never causes a brief audio blip.
    void emit("bgm:request", { id: INTERIOR_BGM_REQUEST_ID, track: "none", priority: INTERIOR_BGM_PRIORITY }).catch(() => {});

    const bindListeners = async (): Promise<boolean> => {
      const u1 = await listen<InteriorHotspotEvent>(IPC_EVENT_INTERIOR_HOTSPOT_CLICKED, ({ payload }) => {
        if (disposed || exitingRef.current || isLoadReveal || payload.kind !== "mayor_office") return;
        if (isNewGame && payload.hotspot === "nameplate") {
          void invoke("open_registered_window", {
            windowType: "mayor_office_name",
            params: { extra: { currentName: cityNameRef.current, openedAt: Date.now() } },
          }).catch(console.error);
        } else if (payload.hotspot === "city_flag") {
          void invoke("open_registered_window", { windowType: "city_insignia" }).catch(console.error);
        } else if (payload.hotspot === "mayor_chair") {
          void finishAndCloseRef.current(true);
        }
      });
      if (disposed) { u1(); return false; }
      unlisteners.push(u1);

      const u2 = await listen<InteriorStateEvent>(IPC_EVENT_INTERIOR_STATE, ({ payload }) => {
        if (disposed || exitingRef.current || payload.kind !== "mayor_office" || payload.is_menu) return;
        if (!payload.active) {
          void finishAndCloseRef.current();
          return;
        }
        // Fallback for dev runs where Unity has Steam initialized while Tauri was built without the steam feature.
        const unityPersona = typeof payload.steam_persona_name === "string" ? payload.steam_persona_name.trim() || null : null;
        if (unityPersona && unityPersona !== personaNameRef.current) {
          personaNameRef.current = unityPersona;
          const desk = renderMayorNameplatePngBase64(
            tRef.current("mayorOffice.mayorTitle"),
            unityPersona,
            dirRef.current,
          );
          void sendInteriorUpdate("mayor_office_letter", { mayor_nameplate_png_base64: desk }).catch(console.error);
        }
      });
      if (disposed) { u2(); return false; }
      unlisteners.push(u2);

      const u3 = await listen<{ name: string }>("city:renamed", ({ payload }) => {
        if (disposed || exitingRef.current || !isNewGame || !payload?.name) return;
        cityNameRef.current = payload.name;
        const png = renderCityPlaquePngBase64(payload.name, dirRef.current);
        void sendInteriorUpdate("mayor_office_letter", {
          city_name: payload.name,
          nameplate_png_base64: png,
        }).catch(console.error);
      });
      if (disposed) { u3(); return false; }
      unlisteners.push(u3);

      // Mark inactive when closed externally so the hidden pooled window ignores future events.
      const u4 = await listen(EVENT_MAYOR_OFFICE_CLOSING, () => {
        exitingRef.current = true;
      });
      if (disposed) { u4(); return false; }
      unlisteners.push(u4);

      return true;
    };

    const startInterior = async () => {
      let loadedThumb: { image: HTMLImageElement; revoke: () => void } | null = null;
      try {
        // Subscribe before sending interior:enter so immediate failure/exit notifications from Unity are never missed.
        if (!(await bindListeners())) return;
        const [{ city }, steamPersona, thumbResult] = await Promise.all([
          fetchApi<{ city: CityIntroMeta }>(
            buildApiUrl(apiBaseUrl, "/api/v1/city/"),
            { signal: controller.signal, cache: "reload" },
          ),
          invoke<string | null>("get_steam_persona_name").catch(() => null),
          scenario
            ? loadScenarioThumbnail(apiBaseUrl, scenario, controller.signal)
            : tutorialScenario
              ? loadImageUrl(tutorialScenario.image, controller.signal)
              : Promise.resolve(null),
        ]);
        loadedThumb = thumbResult;
        if (disposed || controller.signal.aborted) return;

        personaNameRef.current = typeof steamPersona === "string" ? steamPersona.trim() || null : null;

        const hasCityHall = city.city_hall_placed === true && city.city_agent_id != null;
        const lang = langRef.current;
        const mayorNameplate = renderMayorNameplatePngBase64(
          tRef.current("mayorOffice.mayorTitle"),
          personaNameRef.current,
          dirRef.current,
        );
        const payload: Record<string, unknown> = {
          mayor_nameplate_png_base64: mayorNameplate,
          curtain_closed: !isVisit,
        };
        if (isNewGame) {
          cityNameRef.current = city.name;
          payload.city_name = city.name;
          payload.nameplate_png_base64 = renderCityPlaquePngBase64(city.name, dirRef.current);
          payload.nameplate_editable = !city.scenario_fixed_options?.includes("city_name");
        }
        if (scenario) {
          payload.whiteboard_png_base64 = renderWhiteboardPngBase64({
            headerTitle: tRef.current("mayorOffice.scenarioBriefingTitle"),
            title: scenarioDisplayTitle(scenario, lang),
            description: resolveLocalizedText(scenario.scenario_description, lang) || tRef.current("newGame.detailNoDescription"),
            objectiveLabel: tRef.current("newGame.detailObjectiveLabel"),
            objective: resolveLocalizedText(scenario.scenario_objective, lang) || tRef.current("newGame.detailNoObjective"),
            thumbnail: loadedThumb?.image ?? null,
            direction: dirRef.current,
          });
        } else if (tutorialScenario) {
          payload.whiteboard_png_base64 = renderWhiteboardPngBase64({
            headerTitle: tRef.current("tutorial.intro.windowTitle"),
            title: tRef.current(tutorialScenario.titleKey),
            description: tRef.current(tutorialScenario.introKey),
            objectiveLabel: tRef.current("newGame.detailObjectiveLabel"),
            objective: tRef.current("newGame.tutorialObjective"),
            thumbnail: loadedThumb?.image ?? null,
            direction: dirRef.current,
          });
        } else if (isVisit) {
          payload.use_loading_overlay = true;
          payload.allow_escape_exit = true;
        } else {
          payload.auto_exit_after_curtain = true;
          payload.return_to_saved_camera = true;
        }

        await sendInteriorEnter({
          windowType: "mayor_office_letter",
          kind: "mayor_office",
          buildingId: hasCityHall ? city.city_agent_id! : null,
          variant: isLoadReveal ? "load_reveal" : "windowed",
          floor: "top",
          keepWindowTypes: isLoadReveal ? LOAD_REVEAL_KEEP_WINDOW_TYPES : KEEP_WINDOW_TYPES,
          labels: isLoadReveal
            ? achievementNameLabels(tRef.current)
            : {
                ...achievementNameLabels(tRef.current),
                nameplate: tRef.current("newGame.cityNameLabel"),
                city_flag: tRef.current("newGame.insigniaLabel"),
                mayor_chair: tRef.current(isVisit ? "mayorOffice.leaveChairTooltip" : "mayorOffice.chairTooltip"),
              },
          payload,
        });
        enteredRef.current = true;
      } catch (err) {
        if (!disposed && !controller.signal.aborted) {
          if (!enteredRef.current) {
            void emit("bgm:release", { id: INTERIOR_BGM_REQUEST_ID }).catch(() => {});
          }
          const message = `[MayorOfficeLetterWindow] Failed to enter mayor's office: ${err instanceof Error ? err.message : String(err)}`;
          console.error(message);
          void invoke("log_frontend_error", { message }).catch(() => {});
          // Close the controller on entry failure so it does not linger and keep blocking post-intro guides.
          void finishAndCloseRef.current();
        }
      } finally {
        loadedThumb?.revoke();
      }
    };

    void startInterior();

    return () => {
      disposed = true;
      controller.abort();
      for (const unlisten of unlisteners) unlisten();
      if (!enteredRef.current) {
        void emit("bgm:release", { id: INTERIOR_BGM_REQUEST_ID }).catch(() => {});
      }
      if (!exitingRef.current && enteredRef.current) {
        exitingRef.current = true;
        void emit(EVENT_MAYOR_OFFICE_CLOSING).catch(() => {});
        void sendInteriorExit("mayor_office_letter").catch(() => {});
      }
    };
  }, [apiBaseUrl, isLoadReveal, isNewGame, isVisit, scenario, tutorialScenario]);

  return null;
}
