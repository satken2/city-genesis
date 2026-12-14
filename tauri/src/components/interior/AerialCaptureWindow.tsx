/**
 * Progress of the aerial photo capture. On opening it asks Unity to start for the save, shows how many shots are done, and
 * closes itself when Unity reports the end. Closing it any other way (the cancel button, the close button, Escape) cancels
 * the capture: the window close handler in Rust and the web shell sends aerial:cancel.
 */

import { useEffect, useRef, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";

import { Meter } from "../common/Meter";
import { showNotice } from "../../utils/confirmDialog";
import {
  IPC_EVENT_AERIAL_FINISHED,
  IPC_EVENT_AERIAL_PROGRESS,
  requestAerialCapture,
  type AerialFinished,
  type AerialProgress,
} from "../../utils/ipc";
import "./MayorOfficeLetterWindow.css";

type AerialCaptureWindowProps = {
  saveId: string;
  onClose: () => void;
};

export function AerialCaptureWindow({ saveId, onClose }: AerialCaptureWindowProps) {
  const { t } = useTranslation();
  const [progress, setProgress] = useState<AerialProgress | null>(null);
  // Only a new save starts a new capture; a rerender must never send aerial:capture again.
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  const tRef = useRef(t);
  tRef.current = t;

  useEffect(() => {
    let disposed = false;
    const unlisteners: (() => void)[] = [];
    const start = async () => {
      // Subscribe before asking so an immediate failure reply is not missed.
      const u1 = await listen<AerialProgress>(IPC_EVENT_AERIAL_PROGRESS, ({ payload }) => {
        if (!disposed) setProgress(payload);
      });
      if (disposed) { u1(); return; }
      unlisteners.push(u1);
      const u2 = await listen<AerialFinished>(IPC_EVENT_AERIAL_FINISHED, ({ payload }) => {
        if (disposed || payload?.save_id !== saveId) return;
        disposed = true;
        closeRef.current();
        if (payload.result === "failed") void showNotice({ message: tRef.current("aerialPhoto.failed") });
      });
      if (disposed) { u2(); return; }
      unlisteners.push(u2);
      await requestAerialCapture(saveId);
    };
    void start().catch(console.error);
    return () => {
      disposed = true;
      for (const unlisten of unlisteners) unlisten();
    };
  }, [saveId]);

  const ratio = progress && progress.total > 0 ? progress.done / progress.total : 0;
  return (
    <div className="mayor-name-dialog">
      <span className="mayor-name-dialog__label">{t("aerialPhoto.progress", { percent: Math.floor(ratio * 100) })}</span>
      <Meter value={ratio} color="var(--ui-accent)" />
      <div className="mayor-name-dialog__actions">
        <button type="button" className="mayor-name-dialog__btn" onClick={onClose}>
          {t("aerialPhoto.cancel")}
        </button>
      </div>
    </div>
  );
}
