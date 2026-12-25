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
 *   open, restores the wall city plaque/emblem and whiteboard briefing from the active city, and lets the player
 *   leave via either the chair or Esc.
 * Every city room hangs the save's aerial photo on the right-wall map (Unity reads it by `aerial_save_id`); clicking the
 * map opens `mayor_office_map`.
 */

import { useCallback, useEffect, useRef } from "react";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";

import { PLAY_MODE_TUTORIAL } from "../../constants";
import { achievementNameLabels } from "../../utils/achievements";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { requestConfirm, showNotice } from "../../utils/confirmDialog";
import { describeError } from "../../utils/errors";
import { scenarioGoalsText } from "../../utils/goals";
import {
  IPC_EVENT_INTERIOR_HOTSPOT_CLICKED,
  IPC_EVENT_INTERIOR_STATE,
  sendInteriorEnter,
  sendInteriorExit,
  sendInteriorUpdate,
  type InteriorHotspotEvent,
  type InteriorStateEvent,
} from "../../utils/ipc";
import { resolveLocalizedText, textDirection, type LocalizedText } from "../../utils/locale";
import { scenarioDisplayTitle, type ScenarioStartOption } from "../../utils/saves";
import type { Goals } from "../../types";
import type { ScenarioIntro } from "../common/InfoDialogWindow";
import { TUTORIAL_SCENARIOS } from "../tutorial/tutorialSteps";
import {
  renderCityPlaquePngBase64,
  renderMayorNameplatePngBase64,
  renderWhiteboardPngBase64,
} from "./nameplateDrawing";

const KEEP_WINDOW_TYPES = ["tips", "mayor_office_name", "city_insignia", "confirm_dialog", "mayor_office_map", "aerial_capture", "city_map"];
const LOAD_REVEAL_KEEP_WINDOW_TYPES = ["tips"];
export const EVENT_MAYOR_OFFICE_CLOSING = "mayor-office:closing";

type CityIntroMeta = {
  name: string;
  city_hall_placed?: boolean;
  city_agent_id?: number | null;
  scenario_title?: LocalizedText | null;
  scenario_description?: LocalizedText | null;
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

async function loadBlobImage(
  url: string,
  signal: AbortSignal,
): Promise<{ image: HTMLImageElement; revoke: () => void } | null> {
  if (!url || typeof Image === "undefined" || typeof URL?.createObjectURL !== "function") {
    return null;
  }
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

async function loadScenarioThumbnail(
  apiBaseUrl: string,
  scenario: ScenarioIntro,
  signal: AbortSignal,
): Promise<{ image: HTMLImageElement; revoke: () => void } | null> {
  if (!apiBaseUrl || !scenario?.id) return null;
  const revisionQuery = scenario.content_revision === undefined ? "" : `&revision=${scenario.content_revision}`;
  const url = `${apiBaseUrl.replace(/\/+$/, "")}/api/v1/saves/${encodeURIComponent(scenario.id)}/thumbnail?scenario=true${revisionQuery}`;
  return await loadBlobImage(url, signal);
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
        await sendInteriorExit("mayor_office_letter", "take_office", "mayor_office");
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

    const confirmReturnToTop = async () => {
      const confirmed = await requestConfirm({
        titleKey: "saveLoad.returnToTop",
        message: tRef.current("saveLoad.confirmReturnToTop"),
        confirmLabel: tRef.current("saveLoad.returnToTop"),
        tone: "danger",
      });
      // 確認中に椅子や Esc で退出した場合は、その後の都市に操作を持ち越さない。
      if (!confirmed || disposed || exitingRef.current) return;
      try {
        await invoke("end_session");
      } catch (error) {
        if (!disposed && !exitingRef.current) await showNotice({ message: describeError(error, tRef.current) });
      }
    };

    const bindListeners = async (): Promise<boolean> => {
      const u1 = await listen<InteriorHotspotEvent>(IPC_EVENT_INTERIOR_HOTSPOT_CLICKED, ({ payload }) => {
        if (disposed || exitingRef.current || isLoadReveal || payload.kind !== "mayor_office") return;
        if (payload.hotspot === "nameplate") {
          void invoke("open_registered_window", {
            windowType: "mayor_office_name",
            params: { extra: { currentName: cityNameRef.current, openedAt: Date.now() } },
          }).catch(console.error);
        } else if (payload.hotspot === "city_flag") {
          void invoke("open_registered_window", { windowType: "city_insignia" }).catch(console.error);
        } else if (payload.hotspot === "city_map") {
          void invoke("open_registered_window", { windowType: "mayor_office_map" }).catch(console.error);
        } else if (payload.hotspot === "mayor_chair") {
          void finishAndCloseRef.current(true);
        } else if (payload.hotspot === "return_to_top") {
          void confirmReturnToTop().catch(console.error);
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
        if (disposed || exitingRef.current || isLoadReveal || !payload?.name) return;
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
        const [{ city }, steamPersona, sessionMeta, initialThumb, cityGoals] = await Promise.all([
          fetchApi<{ city: CityIntroMeta }>(
            buildApiUrl(apiBaseUrl, "/api/v1/city/"),
            { signal: controller.signal, cache: "reload" },
          ),
          invoke<string | null>("get_steam_persona_name").catch(() => null),
          fetchApi<{ play_mode?: number; current_save_id?: string | null }>(
            buildApiUrl(apiBaseUrl, "/api/v1/sessions"), { signal: controller.signal },
          ).catch(() => null),
          scenario
            ? loadScenarioThumbnail(apiBaseUrl, scenario, controller.signal)
            : tutorialScenario
              ? loadImageUrl(tutorialScenario.image, controller.signal)
              : Promise.resolve(null),
          isVisit
            ? fetchApi<Goals>(buildApiUrl(apiBaseUrl, "/api/v1/goals"), { signal: controller.signal }).catch(() => null)
            : Promise.resolve(null),
        ]);
        loadedThumb = initialThumb;
        if (disposed || controller.signal.aborted) return;

        const activeTutorial = tutorialScenario
          ?? (isVisit && sessionMeta?.play_mode === PLAY_MODE_TUTORIAL
            ? (TUTORIAL_SCENARIOS.find((s) => city.scenario_title?.en === `Tutorial ${s.id}`) ?? null)
            : null);
        if (isVisit && !loadedThumb) {
          loadedThumb = activeTutorial
            ? await loadImageUrl(activeTutorial.image, controller.signal)
            : await loadBlobImage(buildApiUrl(apiBaseUrl, "/api/v1/scenario-tools/thumbnail"), controller.signal);
          if (disposed || controller.signal.aborted) return;
        }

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
          aerial_save_id: sessionMeta?.current_save_id ?? null,
        };
        if (!isLoadReveal) {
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
            objective: scenarioGoalsText(scenario.scenario_goals, lang) || tRef.current("newGame.detailNoObjective"),
            thumbnail: loadedThumb?.image ?? null,
            direction: dirRef.current,
          });
        } else if (activeTutorial) {
          payload.whiteboard_png_base64 = renderWhiteboardPngBase64({
            headerTitle: tRef.current("tutorial.intro.windowTitle"),
            title: tRef.current(activeTutorial.titleKey),
            description: tRef.current(activeTutorial.introKey),
            objectiveLabel: tRef.current("newGame.detailObjectiveLabel"),
            objective: tRef.current("newGame.tutorialObjective"),
            thumbnail: loadedThumb?.image ?? null,
            direction: dirRef.current,
          });
        } else if (isVisit) {
          payload.whiteboard_png_base64 = renderWhiteboardPngBase64({
            headerTitle: tRef.current("mayorOffice.scenarioBriefingTitle"),
            title: resolveLocalizedText(city.scenario_title ?? undefined, lang) || city.name,
            description: resolveLocalizedText(city.scenario_description ?? undefined, lang) || tRef.current("newGame.detailNoDescription"),
            objectiveLabel: tRef.current("newGame.detailObjectiveLabel"),
            objective: scenarioGoalsText(cityGoals?.goals.map((goal) => goal.title), lang) || tRef.current("newGame.detailNoObjective"),
            thumbnail: loadedThumb?.image ?? null,
            direction: dirRef.current,
          });
        } else {
          payload.auto_exit_after_curtain = true;
          payload.return_to_saved_camera = true;
        }
        if (isVisit) {
          payload.use_loading_overlay = true;
          payload.allow_escape_exit = true;
          payload.allow_gameplay_ui = true;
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
                city_map: tRef.current("mayorOffice.cityMap"),
                mayor_chair: tRef.current(isVisit ? "mayorOffice.leaveChairTooltip" : "mayorOffice.chairTooltip"),
                return_to_top: tRef.current("saveLoad.returnToTop"),
              },
          payload,
        });
        enteredRef.current = true;
      } catch (err) {
        if (!disposed && !controller.signal.aborted) {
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
      if (!exitingRef.current && enteredRef.current) {
        exitingRef.current = true;
        void emit(EVENT_MAYOR_OFFICE_CLOSING).catch(() => {});
        void sendInteriorExit("mayor_office_letter", undefined, "mayor_office").catch(() => {});
      }
    };
  }, [apiBaseUrl, isLoadReveal, isVisit, scenario, tutorialScenario]);

  return null;
}
