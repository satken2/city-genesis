import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { openUrl } from "@tauri-apps/plugin-opener";
import { useTranslation } from "react-i18next";

import exitIcon from "../../assets/images/exit.png";
import assetManagerIcon from "../../assets/images/menu/display-building.svg";
import settingIcon from "../../assets/images/setting.png";
import "./TopMenu.css";
import { achievementNameLabels } from "../../utils/achievements";
import { requestConfirm } from "../../utils/confirmDialog";
import { guideTopUrl } from "../../utils/guideSite";
import {
  IPC_EVENT_INTERIOR_HOTSPOT_CLICKED,
  IPC_EVENT_INTERIOR_STATE,
  sendInteriorEnter,
  sendInteriorUpdate,
  type InteriorHotspotEvent,
  type InteriorStateEvent,
} from "../../utils/ipc";
import { textDirection } from "../../utils/locale";
import { CoreVersion } from "../../utils/version";
import {
  renderHotspotBillboardPngBase64,
  renderMayorPlates,
} from "../interior/nameplateDrawing";

type SessionStatePayload = {
  session: Record<string, unknown> | null;
  coreVersion: string | null;
  backendConnected: boolean;
};

type TopMenuStatePayload = {
  apiBaseUrl?: string;
  active?: boolean;
  openingStage?: number | null;
  graphicConnected?: boolean;
};

/**
 * Compact bottom-right action tray (Asset Manager, Options, Exit) and 3D mayor's office controller for the main menu.
 *
 * The 3D mayor's office replaces the legacy splash-screen menu: clicking the city diorama opens New Game, the desk books
 * open Load, and the bookshelf opens Scenario Manager, while this small transparent window stays anchored at the
 * bottom-right corner without blocking clicks on the 3D scene.
 */
export function TopMenu({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t, i18n } = useTranslation();
  const appWindow = useMemo(() => getCurrentWindow(), []);
  const [coreVersion, setCoreVersion] = useState<string | null>(null);
  const [backendConnected, setBackendConnected] = useState(false);
  const [menuActive, setMenuActive] = useState(false);
  const [openingActive, setOpeningActive] = useState(false);
  const [quitting, setQuitting] = useState(false);

  const coreAvailable = backendConnected && !!coreVersion;
  const menuDisabled = !coreAvailable;
  const coreAvailableRef = useRef(coreAvailable);
  coreAvailableRef.current = coreAvailable;

  const menuActiveRef = useRef(menuActive);
  menuActiveRef.current = menuActive;
  const openingActiveRef = useRef(openingActive);
  openingActiveRef.current = openingActive;
  const personaNameRef = useRef<string | null>(null);
  const enteredRoomRef = useRef(false);
  const enterGenerationRef = useRef(0);
  const dir = textDirection(i18n.language);
  const dirRef = useRef(dir);
  const langRef = useRef(i18n.language);
  const tRef = useRef(t);
  dirRef.current = dir;
  langRef.current = i18n.language;
  tRef.current = t;

  const buildMenuLabels = useCallback(() => ({
    ...achievementNameLabels(tRef.current),
    new_game: tRef.current("topmenu.newGame"),
    load_game: tRef.current("topmenu.load"),
    guide_site: tRef.current("topmenu.guide"),
    scenario_manager: tRef.current("scenarios.manage"),
    quit_game: tRef.current("saveLoad.quitGame"),
  }), []);

  const buildMenuPayload = useCallback((persona: string | null) => ({
    ...renderMayorPlates(
      tRef.current("mayorOffice.mayorTitle"),
      persona,
      dirRef.current,
    ),
    new_game_label_png_base64: renderHotspotBillboardPngBase64(tRef.current("topmenu.newGame"), dirRef.current),
    load_game_label_png_base64: renderHotspotBillboardPngBase64(tRef.current("topmenu.load"), dirRef.current),
    guide_site_label_png_base64: renderHotspotBillboardPngBase64(tRef.current("topmenu.guide"), dirRef.current),
    curtain_closed: true,
    menu_mode: true,
  }), []);

  const enterMenuOffice = useCallback(async (force = false) => {
    if (!force && enteredRoomRef.current) return;
    const generation = ++enterGenerationRef.current;
    try {
      const steamPersona = await invoke<string | null>("get_steam_persona_name").catch(() => null);
      if ((!menuActiveRef.current && !openingActiveRef.current) || generation !== enterGenerationRef.current) return;
      const persona = typeof steamPersona === "string" ? steamPersona.trim() || null : personaNameRef.current;
      personaNameRef.current = persona;
      enteredRoomRef.current = true;
      await sendInteriorEnter({
        windowType: "topmenu",
        kind: "mayor_office",
        buildingId: null,
        variant: "menu",
        floor: "top",
        labels: buildMenuLabels(),
        payload: buildMenuPayload(persona),
      });
    } catch (error) {
      if (generation === enterGenerationRef.current) enteredRoomRef.current = false;
      console.error("[TopMenu] Failed to enter main-menu mayor's office:", error);
    }
  }, [buildMenuLabels, buildMenuPayload]);

  const handleQuit = useCallback(async () => {
    setQuitting(true);
    try {
      await invoke("exit_app");
    } catch (error) {
      setQuitting(false);
      console.error("[TopMenu] handleQuit error:", error);
    }
  }, []);

  useEffect(() => {
    if (!apiBaseUrl) return;
    let active = true;
    void invoke<CoreVersion>("get_core_version").then((value) => {
      if (!active) return;
      setCoreVersion(value.core_version);
    }).catch(() => {
      if (!active) return;
      setCoreVersion(null);
    });
    return () => { active = false; };
  }, [apiBaseUrl]);

  useEffect(() => {
    let disposed = false;
    const unlisteners: (() => void)[] = [];

    const confirmDoorExit = async () => {
      const generation = enterGenerationRef.current;
      const confirmed = await requestConfirm({
        titleKey: "saveLoad.quitGame",
        message: tRef.current("topmenu.confirmQuit"),
        confirmLabel: tRef.current("topmenu.quit"),
        tone: "danger",
      });
      if (confirmed && !disposed && menuActiveRef.current && generation === enterGenerationRef.current)
        await handleQuit();
    };

    const confirmOpenGuide = async () => {
      const generation = enterGenerationRef.current;
      const confirmed = await requestConfirm({
        titleKey: "topmenu.guide",
        message: tRef.current("topmenu.confirmOpenGuide"),
        confirmLabel: tRef.current("topmenu.openExternal"),
      });
      if (confirmed && !disposed && menuActiveRef.current && generation === enterGenerationRef.current)
        await openUrl(guideTopUrl(langRef.current));
    };

    const bind = async () => {
      const uConn = await appWindow.listen<{ connected: boolean }>("backend-connection", (event) => {
        if (!disposed) setBackendConnected(event.payload.connected);
      });
      if (disposed) { uConn(); return; }
      unlisteners.push(uConn);

      const uSession = await appWindow.listen<SessionStatePayload>("session-state", (event) => {
        if (disposed) return;
        setCoreVersion(event.payload.coreVersion);
        setBackendConnected(event.payload.backendConnected);
      });
      if (disposed) { uSession(); return; }
      unlisteners.push(uSession);

      const uVis = await listen<boolean>("topmenu:visibility", (event) => {
        if (disposed) return;
        const visible = event.payload === true;
        menuActiveRef.current = visible;
        setMenuActive(visible);
        if (visible) {
          void enterMenuOffice();
        } else {
          enteredRoomRef.current = false;
        }
      });
      if (disposed) { uVis(); return; }
      unlisteners.push(uVis);

      // Prepare the 3D mayor's office behind the post-splash and first-launch blackout so fade-in starts as soon as it is ready.
      const uOpening = await listen<number | null>("opening-stage", (event) => {
        if (disposed) return;
        const active = event.payload !== null;
        openingActiveRef.current = active;
        setOpeningActive(active);
        if (active) {
          void enterMenuOffice();
        }
      });
      if (disposed) { uOpening(); return; }
      unlisteners.push(uOpening);

      const uReconnect = await listen("graphic-reconnected", () => {
        if (!disposed && (menuActiveRef.current || openingActiveRef.current)) {
          void enterMenuOffice(true);
        }
      });
      if (disposed) { uReconnect(); return; }
      unlisteners.push(uReconnect);

      const uHotspot = await listen<InteriorHotspotEvent>(IPC_EVENT_INTERIOR_HOTSPOT_CLICKED, ({ payload }) => {
        if (disposed || !menuActiveRef.current || payload.kind !== "mayor_office") return;
        if (payload.hotspot === "quit_game") {
          void confirmDoorExit().catch(console.error);
          return;
        }
        if (payload.hotspot === "guide_site") {
          void confirmOpenGuide().catch(console.error);
          return;
        }
        if (!coreAvailableRef.current) return;
        if (payload.hotspot === "new_game") {
          void invoke("open_registered_window", { windowType: "new_game" }).catch(console.error);
        } else if (payload.hotspot === "load_game") {
          void invoke("open_registered_window", { windowType: "save_list" }).catch(console.error);
        } else if (payload.hotspot === "scenario_manager") {
          void invoke("open_registered_window", { windowType: "scenario_manager" }).catch(console.error);
        }
      });
      if (disposed) { uHotspot(); return; }
      unlisteners.push(uHotspot);

      const uState = await listen<InteriorStateEvent>(IPC_EVENT_INTERIOR_STATE, ({ payload }) => {
        if (disposed || payload.kind !== "mayor_office" || !payload.is_menu) return;
        if (!payload.active) {
          enteredRoomRef.current = false;
          return;
        }
        if (!menuActiveRef.current && !openingActiveRef.current) return;
        // Fallback for dev runs where Unity has Steam initialized while Tauri was built without the steam feature.
        const unityPersona = typeof payload.steam_persona_name === "string" ? payload.steam_persona_name.trim() || null : null;
        if (unityPersona && unityPersona !== personaNameRef.current) {
          personaNameRef.current = unityPersona;
          const plates = renderMayorPlates(
            tRef.current("mayorOffice.mayorTitle"),
            unityPersona,
            dirRef.current,
          );
          void sendInteriorUpdate("topmenu", plates).catch(console.error);
        }
      });
      if (disposed) { uState(); return; }
      unlisteners.push(uState);

      // Catch up if the shell already connected or entered the menu phase before this WebView finished binding listeners.
      const [status, initial] = await Promise.all([
        invoke<{ backend_connected?: boolean }>("get_connection_status").catch(() => null),
        invoke<TopMenuStatePayload>("get_topmenu_state").catch(() => null),
      ]);
      if (!disposed && typeof status?.backend_connected === "boolean") {
        setBackendConnected(status.backend_connected);
      }
      const initialMenu = initial?.active === true;
      const initialOpening = initial?.openingStage !== null && initial?.openingStage !== undefined;
      if (!disposed && initialMenu) {
        menuActiveRef.current = true;
        setMenuActive(true);
      }
      if (!disposed && initialOpening) {
        openingActiveRef.current = true;
        setOpeningActive(true);
      }
      if (!disposed && (initialMenu || initialOpening) && initial?.graphicConnected !== false) {
        void enterMenuOffice();
      }
    };

    void bind();
    return () => {
      disposed = true;
      for (const unlisten of unlisteners) unlisten();
    };
  }, [appWindow, enterMenuOffice, handleQuit]);

  // Retry entering the 3D mayor's office once backend connectivity comes up (send_window_action requires it).
  useEffect(() => {
    if (backendConnected && (menuActive || openingActive) && !enteredRoomRef.current) {
      void enterMenuOffice();
    }
  }, [backendConnected, menuActive, openingActive, enterMenuOffice]);

  // Refresh the desk nameplate title and hotspot tooltips when the display language changes.
  useEffect(() => {
    if ((!menuActive && !openingActive) || !enteredRoomRef.current) return;
    void sendInteriorUpdate("topmenu", buildMenuPayload(personaNameRef.current), buildMenuLabels()).catch(() => {});
  }, [i18n.language, menuActive, openingActive, buildMenuLabels, buildMenuPayload]);

  async function handleAssetManager() {
    try {
      await invoke("open_registered_window", { windowType: "asset_manager" });
    } catch (error) {
      console.error("[TopMenu] failed to open asset manager", error);
    }
  }

  async function handleOptions() {
    try {
      await invoke("open_registered_window", { windowType: "settings" });
    } catch (error) {
      console.error("[TopMenu] failed to open settings", error);
    }
  }

  return (
    <div className="topmenu" data-ui-theme="signage" data-ui-mode="dark">
      <button
        className="topmenu-btn topmenu-btn-asset-manager"
        onClick={handleAssetManager}
        disabled={menuDisabled}
        aria-label={t("topmenu.assetManager")}
        title={t("topmenu.assetManager")}
        type="button"
      >
        <img src={assetManagerIcon} alt={t("topmenu.assetManager")} className="topmenu-asset-manager-icon" />
      </button>

      <button
        className="topmenu-btn topmenu-btn-options"
        onClick={handleOptions}
        aria-label={t("topmenu.options")}
        title={t("topmenu.options")}
        type="button"
      >
        <img src={settingIcon} alt={t("topmenu.options")} className="topmenu-options-icon" />
      </button>

      <button
        className="topmenu-btn topmenu-btn-quit"
        onClick={handleQuit}
        disabled={quitting}
        aria-label={quitting ? t("topmenu.quitting") : t("topmenu.quit")}
        title={quitting ? t("topmenu.quitting") : t("topmenu.quit")}
        type="button"
      >
        <img src={exitIcon} alt={quitting ? t("topmenu.quitting") : t("topmenu.quit")} className="topmenu-quit-icon" />
      </button>
    </div>
  );
}
