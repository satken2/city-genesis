import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { PATH_AUTO_MAX_POINT_DISTANCE, PATH_SMOOTHNESS_DEFAULT } from "../../constants";
import { fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { sendEditPathShapeCommand } from "../../utils/ipc";
import { describeMaxSpanViolations } from "./pathValidation";

type Settings = {
  apiBaseUrl?: string;
  /** Selected variant while automatic placement is active, otherwise null. */
  variant: number | null;
  /** Points reported by Unity: the clicked ones while placing, the resulting anchors afterwards. */
  points: number[][];
  placing: boolean;
  lateralOffsets: number[];
};

/**
 * Automatic placement (PATH_BUILD_METHOD_AUTO): asks the core for a route through the clicked points and hands it to Unity,
 * which then edits it like a hand-drawn shape. The clicked points are kept so the route can be drawn again with another
 * smoothness. Results are dropped once the points, variant, or session they were requested for have changed.
 */
export function useAutoRoute({ apiBaseUrl, variant, points, placing, lateralOffsets }: Settings) {
  const { t } = useTranslation();
  const [smoothness, setSmoothness] = useState(PATH_SMOOTHNESS_DEFAULT);
  const [searching, setSearching] = useState(false);
  const [message, setMessage] = useState("");
  const request = useRef<AbortController | null>(null);
  const clicked = useRef<number[][]>([]);

  const cancel = useCallback(() => {
    request.current?.abort();
    request.current = null;
    setSearching(false);
  }, []);

  const pointsKey = placing ? JSON.stringify(points) : "";
  useEffect(() => {
    if (variant === null) clicked.current = [];
    else if (placing) clicked.current = points;
    else return;
    cancel();
    setMessage("");
    // Anchors arriving after a route was applied must not replace the clicked points, so follow only the placing phase.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [variant, placing, pointsKey, cancel]);
  useEffect(() => () => request.current?.abort(), []);

  const propose = useCallback(async () => {
    const source = clicked.current;
    if (!apiBaseUrl || variant === null || source.length < 2 || request.current) return;
    const tooFar = source.slice(1).map((p, i) => ({
      segment_index: i, distance: Math.hypot(p[0] - source[i][0], p[2] - source[i][2]), limit: PATH_AUTO_MAX_POINT_DISTANCE,
    })).filter(({ distance, limit }) => distance > limit);
    if (tooFar.length > 0) {
      setMessage(describeMaxSpanViolations(tooFar, t).join("\n"));
      return;
    }
    const controller = new AbortController();
    request.current = controller;
    setSearching(true);
    setMessage("");
    try {
      const { status, route } = await fetchApi<{ status: string; route: unknown }>(`${apiBaseUrl.replace(/\/+$/, "")}/api/v1/paths/auto-route`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        signal: controller.signal,
        body: JSON.stringify({ path_variant: variant, points: source, smoothness, lateral_offsets: lateralOffsets }),
      });
      if (controller.signal.aborted) return;
      if (status === "ok") await sendEditPathShapeCommand({ op: "apply_route", route_json: JSON.stringify(route) });
      else setMessage(t("path_construction.auto.notFound"));
    } catch (error) {
      if (!controller.signal.aborted) setMessage(describeError(error, t));
    } finally {
      if (request.current === controller) {
        request.current = null;
        setSearching(false);
      }
    }
  }, [apiBaseUrl, variant, smoothness, lateralOffsets, t]);

  return { smoothness, setSmoothness, searching, message, propose, cancel, canPropose: variant !== null && (placing ? points.length >= 2 : clicked.current.length >= 2) };
}

export type AutoRouteState = ReturnType<typeof useAutoRoute>;
