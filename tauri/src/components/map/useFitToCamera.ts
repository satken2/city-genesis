import { useEffect, useRef, type RefObject } from "react";
import { listen } from "@tauri-apps/api/event";
import { IPC_EVENT_CAMERA_STATE, sendCameraQueryState } from "../../utils/ipc";
import type { CityMapCanvasHandle } from "./CityMapCanvas";

const CAMERA_HALF_EXTENT_M = 600;

/**
 * Open a map window around the current 3D camera position, once. Set the returned ref to true when the window fits
 * something else first, so a late camera reply does not move the map away.
 */
export function useFitToCamera(mapRef: RefObject<CityMapCanvasHandle | null>) {
  const fittedRef = useRef(false);
  useEffect(() => {
    let disposed = false;
    const subscription = listen<{ position?: number[] }>(IPC_EVENT_CAMERA_STATE, ({ payload }) => {
      const pos = payload?.position;
      if (disposed || fittedRef.current || !pos || pos.length < 3) return;
      fittedRef.current = true;
      mapRef.current?.fitBounds({
        x1: pos[0] - CAMERA_HALF_EXTENT_M,
        z1: pos[2] - CAMERA_HALF_EXTENT_M,
        x2: pos[0] + CAMERA_HALF_EXTENT_M,
        z2: pos[2] + CAMERA_HALF_EXTENT_M,
      });
    });
    void subscription.then(() => {
      if (!disposed) return sendCameraQueryState();
    }).catch(console.error);
    return () => {
      disposed = true;
      void subscription.then((unlisten) => unlisten()).catch(console.error);
    };
  }, [mapRef]);
  return fittedRef;
}
