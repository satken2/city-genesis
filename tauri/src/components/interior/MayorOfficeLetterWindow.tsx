/**
 * Headless controller for the 3D mayor's office scenario introduction.
 *
 * The briefing itself is rendered onto the 3D standing whiteboard inside the room, so this component renders
 * no visible window of its own and stays cloaked along with the HUD while the player is in the room:
 * - On mount, fetches city metadata, Steam persona name, and optional scenario thumbnail, renders the
 *   wall city plaque, desk mayor nameplate, and whiteboard briefing PNGs, and sends `interior:enter`.
 * - Listens for `interior:hotspot_clicked` to open the city name dialog or the existing insignia editor,
 *   and closes itself when the player clicks the mayor's chair or exits from Unity.
 * - Listens for `city:renamed` to regenerate and push the wall city plaque PNG via `interior:update`.
 */

import { useCallback, useEffect, useRef } from "react";
import { invoke } from "@tauri-apps/api/core";
import { emit, listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";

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
import {
  renderCityPlaquePngBase64,
  renderMayorNameplatePngBase64,
  renderWhiteboardPngBase64,
} from "./nameplateDrawing";

const KEEP_WINDOW_TYPES = ["tips", "development_notice", "mayor_office_name", "city_insignia"];
export const EVENT_MAYOR_OFFICE_CLOSING = "mayor-office:closing";

type CityIntroMeta = {
  name: string;
  city_hall_placed?: boolean;
  city_agent_id?: number | null;
  scenario_fixed_options?: ScenarioStartOption[] | null;
};

type MayorOfficeLetterWindowProps = {
  apiBaseUrl: string;
  scenario: ScenarioIntro;
  onClose: () => void;
};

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
    const image = await new Promise<HTMLImageElement | null>((resolve) => {
      const img = new Image();
      img.onload = () => resolve(img);
      img.onerror = () => resolve(null);
      img.src = objectUrl;
    });
    if (!image || signal.aborted) {
      URL.revokeObjectURL(objectUrl);
      return null;
    }
    return { image, revoke: () => URL.revokeObjectURL(objectUrl) };
  } catch {
    return null;
  }
}

export function MayorOfficeLetterWindow({ apiBaseUrl, scenario, onClose }: MayorOfficeLetterWindowProps) {
  const { t, i18n } = useTranslation();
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

  const finishAndClose = useCallback(async (notifyUnity: boolean) => {
    if (exitingRef.current) return;
    exitingRef.current = true;
    await emit(EVENT_MAYOR_OFFICE_CLOSING).catch(() => {});
    if (notifyUnity && enteredRef.current) {
      await sendInteriorExit("mayor_office_letter").catch(() => {});
    }
    onClose();
  }, [onClose]);

  useEffect(() => {
    const controller = new AbortController();
    let disposed = false;
    // Silence city BGM immediately while preparing the mayor's office so Tips dismissal never causes a brief audio blip.
    void emit("bgm:request", { id: INTERIOR_BGM_REQUEST_ID, track: "none", priority: INTERIOR_BGM_PRIORITY }).catch(() => {});

    const startInterior = async () => {
      let loadedThumb: { image: HTMLImageElement; revoke: () => void } | null = null;
      try {
        const [{ city }, steamPersona, thumbResult] = await Promise.all([
          fetchApi<{ city: CityIntroMeta }>(
            buildApiUrl(apiBaseUrl, "/api/v1/city/"),
            { signal: controller.signal, cache: "reload" },
          ),
          invoke<string | null>("get_steam_persona_name").catch(() => null),
          loadScenarioThumbnail(apiBaseUrl, scenario, controller.signal),
        ]);
        loadedThumb = thumbResult;
        if (disposed || controller.signal.aborted) return;

        const fixed = new Set(city.scenario_fixed_options ?? []);
        const editable = !fixed.has("city_name");
        cityNameRef.current = city.name;
        personaNameRef.current = typeof steamPersona === "string" ? steamPersona.trim() || null : null;

        const hasCityHall = city.city_hall_placed === true && city.city_agent_id != null;
        const lang = langRef.current;
        const cityPlaquePng = renderCityPlaquePngBase64(city.name, dirRef.current);
        const mayorNameplatePng = renderMayorNameplatePngBase64(
          tRef.current("mayorOffice.mayorTitle"),
          personaNameRef.current,
          dirRef.current,
        );
        const whiteboardPng = renderWhiteboardPngBase64({
          headerTitle: tRef.current("mayorOffice.scenarioBriefingTitle"),
          title: scenarioDisplayTitle(scenario, lang),
          description: resolveLocalizedText(scenario.scenario_description, lang) || tRef.current("newGame.detailNoDescription"),
          objectiveLabel: tRef.current("newGame.detailObjectiveLabel"),
          objective: resolveLocalizedText(scenario.scenario_objective, lang) || tRef.current("newGame.detailNoObjective"),
          thumbnail: loadedThumb?.image ?? null,
          direction: dirRef.current,
        });

        enteredRef.current = true;
        await sendInteriorEnter({
          windowType: "mayor_office_letter",
          kind: "mayor_office",
          buildingId: hasCityHall ? city.city_agent_id! : null,
          variant: hasCityHall ? "windowed" : "windowless",
          floor: "top",
          keepWindowTypes: KEEP_WINDOW_TYPES,
          labels: {
            nameplate: tRef.current("newGame.cityNameLabel"),
            city_flag: tRef.current("newGame.insigniaLabel"),
            mayor_chair: tRef.current("mayorOffice.chairTooltip"),
          },
          payload: {
            city_name: city.name,
            nameplate_png_base64: cityPlaquePng,
            mayor_nameplate_png_base64: mayorNameplatePng,
            whiteboard_png_base64: whiteboardPng,
            nameplate_editable: editable,
          },
        });
      } catch (err) {
        if (!disposed && !controller.signal.aborted) {
          if (!enteredRef.current) {
            void emit("bgm:release", { id: INTERIOR_BGM_REQUEST_ID }).catch(() => {});
          }
          const message = `[MayorOfficeLetterWindow] Failed to enter mayor's office: ${err instanceof Error ? err.message : String(err)}`;
          console.error(message);
          void invoke("log_frontend_error", { message }).catch(() => {});
        }
      } finally {
        loadedThumb?.revoke();
      }
    };

    void startInterior();

    return () => {
      disposed = true;
      controller.abort();
      if (!enteredRef.current) {
        void emit("bgm:release", { id: INTERIOR_BGM_REQUEST_ID }).catch(() => {});
      }
      if (!exitingRef.current && enteredRef.current) {
        exitingRef.current = true;
        void emit(EVENT_MAYOR_OFFICE_CLOSING).catch(() => {});
        void sendInteriorExit("mayor_office_letter").catch(() => {});
      }
    };
  }, [apiBaseUrl, scenario]);

  useEffect(() => {
    let disposed = false;
    const unlisteners: (() => void)[] = [];

    const bind = async () => {
      const u1 = await listen<InteriorHotspotEvent>(IPC_EVENT_INTERIOR_HOTSPOT_CLICKED, ({ payload }) => {
        if (disposed || exitingRef.current || payload.kind !== "mayor_office") return;
        if (payload.hotspot === "nameplate") {
          void invoke("open_registered_window", {
            windowType: "mayor_office_name",
            params: { extra: { currentName: cityNameRef.current, openedAt: Date.now() } },
          }).catch(console.error);
        } else if (payload.hotspot === "city_flag") {
          void invoke("open_registered_window", { windowType: "city_insignia" }).catch(console.error);
        } else if (payload.hotspot === "mayor_chair") {
          // Unity already starts the exit transition when the chair is clicked.
          void finishAndClose(false);
        }
      });
      if (disposed) { u1(); return; }
      unlisteners.push(u1);

      const u2 = await listen<InteriorStateEvent>(IPC_EVENT_INTERIOR_STATE, ({ payload }) => {
        if (disposed || exitingRef.current || payload.kind !== "mayor_office") return;
        if (!payload.active) {
          void finishAndClose(false);
          return;
        }
        // Fallback for dev runs where Unity has Steam initialized while Tauri was built without the steam feature.
        const unityPersona = typeof payload.steam_persona_name === "string" ? payload.steam_persona_name.trim() || null : null;
        if (unityPersona && unityPersona !== personaNameRef.current) {
          personaNameRef.current = unityPersona;
          const png = renderMayorNameplatePngBase64(
            tRef.current("mayorOffice.mayorTitle"),
            unityPersona,
            dirRef.current,
          );
          void sendInteriorUpdate("mayor_office_letter", {
            mayor_nameplate_png_base64: png,
          }).catch(console.error);
        }
      });
      if (disposed) { u2(); return; }
      unlisteners.push(u2);

      const u3 = await listen<{ name: string }>("city:renamed", ({ payload }) => {
        if (disposed || exitingRef.current || !payload?.name) return;
        cityNameRef.current = payload.name;
        const png = renderCityPlaquePngBase64(payload.name, dirRef.current);
        void sendInteriorUpdate("mayor_office_letter", {
          city_name: payload.name,
          nameplate_png_base64: png,
        }).catch(console.error);
      });
      if (disposed) { u3(); return; }
      unlisteners.push(u3);

      // Mark inactive when closed externally so the hidden pooled window ignores future events.
      const u4 = await listen(EVENT_MAYOR_OFFICE_CLOSING, () => {
        exitingRef.current = true;
      });
      if (disposed) { u4(); return; }
      unlisteners.push(u4);
    };

    void bind();
    return () => {
      disposed = true;
      for (const unlisten of unlisteners) unlisten();
    };
  }, [finishAndClose]);

  return null;
}
