/**
 * Windows that edit the city without an editing state in the 3D view (district editor, unsaved regulation changes, etc.).
 *
 * While any of them reports an edit, the next epoch waits just as it does for edits in the 3D view: the cockpit passes this
 * to Unity with the clock settings, and Unity holds the cycle's end. Closing a popup does not unmount React, so the shell
 * withdraws that window's report.
 */
import { useEffect, useState } from "react";
import { emit, listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";

const WINDOW_EDITING_EVENT = "window:editing";

type WindowEditing = { owner: string; editing: boolean };

/** Report that this window is editing the city while `editing` is true. */
export function useReportEditing(editing: boolean): void {
  useEffect(() => {
    if (!editing) return;
    const report = (value: boolean) =>
      void emit(WINDOW_EDITING_EVENT, { owner: getCurrentWindow().label, editing: value }).catch(console.error);
    report(true);
    return () => report(false);
  }, [editing]);
}

/** Whether any window is editing the city. For the cockpit, which receives the reports. */
export function useAnyWindowEditing(): boolean {
  const [owners, setOwners] = useState<readonly string[]>([]);
  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    listen<WindowEditing>(WINDOW_EDITING_EVENT, ({ payload }) => {
      setOwners((current) => [
        ...current.filter((owner) => owner !== payload.owner),
        ...(payload.editing ? [payload.owner] : []),
      ]);
    })
      .then((fn) => (disposed ? fn() : (unlisten = fn)))
      .catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, []);
  return owners.length > 0;
}
