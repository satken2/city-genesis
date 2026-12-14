/**
 * Choices opened by clicking the city map on the right wall of the 3D mayor's office: open the 2D city map, or retake the
 * aerial photo after a confirmation. The retake opens the aerial_capture progress window, which asks Unity to start.
 */

import { useEffect } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";

import { buildApiUrl, fetchApi } from "../../utils/api";
import { requestConfirm } from "../../utils/confirmDialog";
import { EVENT_MAYOR_OFFICE_CLOSING } from "./MayorOfficeLetterWindow";
import "./MayorOfficeLetterWindow.css";

type MayorOfficeMapWindowProps = {
  apiBaseUrl: string;
  onClose: () => void;
};

export function MayorOfficeMapWindow({ apiBaseUrl, onClose }: MayorOfficeMapWindowProps) {
  const { t } = useTranslation();

  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    listen(EVENT_MAYOR_OFFICE_CLOSING, () => {
      if (!disposed) onClose();
    }).then((fn) => {
      if (disposed) fn();
      else unlisten = fn;
    }).catch(() => {});
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, [onClose]);

  async function openMap() {
    await invoke("open_registered_window", { windowType: "city_map" }).catch(console.error);
    onClose();
  }

  async function retakePhoto() {
    const confirmed = await requestConfirm({
      message: t("aerialPhoto.confirm"),
      confirmLabel: t("aerialPhoto.continue"),
    });
    onClose();
    if (!confirmed) return;
    // The photo is stored per save, so it goes to the save that is open now.
    const session = await fetchApi<{ current_save_id: string | null }>(buildApiUrl(apiBaseUrl, "/api/v1/sessions")).catch(() => null);
    if (!session?.current_save_id) return;
    await invoke("open_registered_window", {
      windowType: "aerial_capture",
      params: { extra: { saveId: session.current_save_id, openedAt: Date.now() } },
    }).catch(console.error);
  }

  return (
    <div className="mayor-map-dialog">
      <button type="button" className="mayor-name-dialog__btn mayor-name-dialog__btn--primary" onClick={() => void openMap()}>
        {t("aerialPhoto.viewMap")}
      </button>
      <button type="button" className="mayor-name-dialog__btn" onClick={() => void retakePhoto()}>
        {t("aerialPhoto.update")}
      </button>
    </div>
  );
}
