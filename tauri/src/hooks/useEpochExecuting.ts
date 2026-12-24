import { useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { getCurrentWindow } from "@tauri-apps/api/window";

export async function isCurrentWindowVisible(): Promise<boolean> {
  try {
    return await getCurrentWindow().isVisible();
  } catch {
    return true;
  }
}

/**
 * Track whether an epoch execution/presentation is in progress so detail panels can disable
 * mutations immediately—even when opened mid-epoch—and refresh once execution finishes.
 * Subscribes before querying initial status so an event arriving mid-query is never overwritten.
 */
export function useEpochExecuting(onFinished?: () => void): boolean {
  const [executing, setExecuting] = useState(false);
  const onFinishedRef = useRef(onFinished);
  onFinishedRef.current = onFinished;

  useEffect(() => {
    let disposed = false;
    let receivedEvent = false;
    let unlisten: (() => void) | undefined;

    void listen<{ executing?: boolean }>("epoch:executing", (event) => {
      if (disposed) return;
      receivedEvent = true;
      const next = Boolean(event.payload?.executing);
      setExecuting(next);
      if (!next && onFinishedRef.current) {
        // Hidden pooled popups remain mounted; refresh only while this window is visible.
        void isCurrentWindowVisible().then((visible) => {
          if (!disposed && visible) onFinishedRef.current?.();
        });
      }
    })
      .then((fn) => {
        if (disposed) fn();
        else unlisten = fn;
      })
      .catch(console.error);

    void invoke<{ epoch_executing?: boolean }>("get_connection_status")
      .then((status) => {
        if (!disposed && !receivedEvent) setExecuting(Boolean(status?.epoch_executing));
      })
      .catch(() => {});

    return () => {
      disposed = true;
      unlisten?.();
    };
  }, []);

  return executing;
}

/**
 * Whether the running epoch currently accepts road and building placement (opened by the cockpit, `hud/useEpochStage`).
 * Works that have not started can then be canceled too. False outside an epoch, when everything is editable anyway.
 */
export function useEpochEditing(): boolean {
  const [editing, setEditing] = useState(false);

  useEffect(() => {
    let disposed = false;
    let receivedEvent = false;
    const unlisten: (() => void)[] = [];
    const follow = <T,>(event: string, apply: (payload: T) => void) => {
      void listen<T>(event, ({ payload }) => {
        if (disposed) return;
        receivedEvent = true;
        apply(payload);
      })
        .then((fn) => { if (disposed) fn(); else unlisten.push(fn); })
        .catch(console.error);
    };
    follow<{ editing: boolean }>("epoch:editing", (payload) => setEditing(payload.editing));
    follow("epoch:executing", () => setEditing(false));
    void invoke<{ epoch_editing?: boolean }>("get_connection_status")
      .then((status) => {
        if (!disposed && !receivedEvent) setEditing(Boolean(status?.epoch_editing));
      })
      .catch(() => {});
    return () => {
      disposed = true;
      unlisten.forEach((fn) => fn());
    };
  }, []);

  return editing;
}
