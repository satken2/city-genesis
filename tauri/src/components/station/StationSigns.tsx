/**
 * Station signs (window_type="station_signs")
 *
 * Opens when someone on foot steps into a gate of a station in the 3D view: an exit, or the place on a platform where the station passage
 * arrives. Lists the other gates of the station; choosing one carries the walker there. Unity owns the state and sends it as `station:state`;
 * this panel resolves the names of lines and stops from the core. It is shown only while walking, when Unity hides every other window except
 * the vehicle panel, so there is no hint bar text.
 */

import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { listen } from "@tauri-apps/api/event";

import { resolveTransitColor } from "../../local-constants";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { goToStationGate, IPC_EVENT_STATION_STATE, queryStation, type StationState } from "../../utils/ipc";
import "./StationSigns.css";

/** Fields used here from GET /api/v1/transit/lines/{id}. */
type LineDetail = {
  line_agent_id: number;
  name: string | null;
  path_variant: number;
  line_color: string | null;
  stops: { node_id: number; name: string | null }[];
};

export function StationSigns({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const [station, setStation] = useState<StationState | null>(null);
  const [lines, setLines] = useState<Record<number, LineDetail>>({});

  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    // Subscribe before asking, so the reply is not missed.
    void listen<StationState>(IPC_EVENT_STATION_STATE, ({ payload }) => {
      if (!disposed) setStation(payload);
    }).then((stop) => {
      if (disposed) {
        stop();
        return;
      }
      unlisten = stop;
      return queryStation();
    }).catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, []);

  // Reload on every state, because lines may have been renamed or rerouted since the last visit.
  useEffect(() => {
    if (!station) return;
    const ids = new Set(station.gates.flatMap((gate) => gate.services.map((service) => service.line_id)));
    const controller = new AbortController();
    for (const id of ids) {
      fetchApi<LineDetail>(buildApiUrl(apiBaseUrl, `/api/v1/transit/lines/${id}`), { signal: controller.signal })
        .then((line) => {
          if (!controller.signal.aborted) setLines((current) => ({ ...current, [id]: line }));
        })
        .catch((error) => {
          if (!controller.signal.aborted) console.error("station signs fetch failed", error);
        });
    }
    return () => controller.abort();
  }, [apiBaseUrl, station]);

  if (!station) return null;

  const stopName = (line: LineDetail, id: number) => {
    const index = line.stops.findIndex((stop) => stop.node_id === id);
    return index < 0 ? null : line.stops[index].name || t("transit.stopFallbackName", { n: index + 1 });
  };

  return (
    <div className="station-signs">
      {station.name && <h2 className="station-signs__name">{station.name}</h2>}
      {station.gates.map((gate) => (
        <button
          key={gate.id}
          type="button"
          className="station-signs__gate"
          onClick={() => void goToStationGate(gate.id).catch(console.error)}
        >
          <span className="station-signs__number">{t(gate.kind === "platform" ? "station.signPlatform" : "station.signExit", { n: gate.number })}</span>
          {gate.services.map((service) => {
            const line = lines[service.line_id];
            if (!line) return null;
            const stop = stopName(line, service.stop_id);
            return (
              <span key={`${service.line_id}:${service.stop_id}`} className="station-signs__service">
                <span className="station-signs__line" style={{ background: line.line_color || resolveTransitColor(line.path_variant) }} />
                <span>{line.name || `#${line.line_agent_id}`}</span>
                {stop && <span className="station-signs__bound">{t("station.signBound", { stop })}</span>}
              </span>
            );
          })}
        </button>
      ))}
    </div>
  );
}
