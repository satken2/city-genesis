/**
 * Vehicle panel (window_type="vehicle_detail")
 *
 * Opens when clicking any vehicle in the 3D view and follows whichever was clicked last. Unity owns the state and sends it as
 * `vehicle:state`; this panel resolves names from the core. Rows without a source are omitted instead of filled with a guess:
 * - Public transport: line, next stop, terminal, and passengers (freight: cargo) of the section being traveled.
 * - Private cars: the driver and the destination. Vans and trucks have neither.
 * - Airport and port calls: the facility, and passengers for airliners. Other aircraft and ships are scenery.
 *
 * The buttons board the vehicle and switch between the driver's seat, passenger seats, and the outside view. While riding, Unity hides every
 * other window, so names are plain text instead of links.
 */

import { useEffect, useState, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";

import { useMasterData } from "../../contexts/MasterDataContext";
import type { AgentResponse, CitizenResponse } from "../../types";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { useHintbarText } from "../../utils/hintbar";
import {
  IPC_EVENT_VEHICLE_STATE,
  leaveVehicle,
  queryVehicle,
  rideVehicle,
  setVehicleManual,
  type VehicleState,
  type VehicleView,
} from "../../utils/ipc";
import { resolveTransitIcon } from "../../utils/pathIcon";
import { resolvePropThumbnail } from "../../utils/propThumbnail";
import { InfoHeader } from "../common/InfoHeader";
import { transitVehicleOptions } from "../transit/TransitVehicleSelector";
import { ambientVehicleProp, roadVehicleProp } from "./vehicleModels";
import trafficRoad from "../../assets/images/traffics/traffic_road.png";
import "../agent/AgentDetailPanel.css";
import "./VehiclePanel.css";

/** Fields used here from GET /api/v1/transit/lines/{id}. */
type LineDetail = {
  line_agent_id: number;
  name: string | null;
  path_variant: number;
  vehicle_model: number;
  stops: { node_id: number; name: string | null }[];
};

/** Fetch a value for the current key, returning null while loading, on failure, or without a key. */
function useFetched<T>(apiBaseUrl: string, path: string | null): T | null {
  const [result, setResult] = useState<{ path: string; data: T } | null>(null);
  useEffect(() => {
    if (!path) return;
    const controller = new AbortController();
    fetchApi<T>(buildApiUrl(apiBaseUrl, path), { signal: controller.signal })
      .then((data) => {
        if (!controller.signal.aborted) setResult({ path, data });
      })
      .catch((error) => {
        if (!controller.signal.aborted) console.error("vehicle panel fetch failed", error);
      });
    return () => controller.abort();
  }, [apiBaseUrl, path]);
  return result && result.path === path ? result.data : null;
}

export function VehiclePanel({ apiBaseUrl }: { apiBaseUrl: string }) {
  const { t } = useTranslation();
  const masterData = useMasterData();
  const [vehicle, setVehicle] = useState<VehicleState | null>(null);
  useHintbarText(t("hint.vehicleDetail"));

  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    // Subscribe before asking, so the reply is not missed.
    void listen<VehicleState>(IPC_EVENT_VEHICLE_STATE, ({ payload }) => {
      if (!disposed) setVehicle(payload);
    }).then((stop) => {
      if (disposed) {
        stop();
        return;
      }
      unlisten = stop;
      return queryVehicle();
    }).catch(console.error);
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, []);

  const transit = vehicle?.kind === "transit" ? vehicle : null;
  const road = vehicle?.kind === "road" ? vehicle : null;
  const ambient = vehicle?.kind === "ambient" ? vehicle : null;
  const line = useFetched<LineDetail>(apiBaseUrl, transit && `/api/v1/transit/lines/${transit.line_id}`);
  const driver = useFetched<CitizenResponse>(apiBaseUrl, road?.citizen_id ? `/api/v1/citizens/${road.citizen_id}` : null)?.citizen;
  const placeId = road?.destination_id ?? ambient?.facility_id ?? null;
  const place = useFetched<AgentResponse>(apiBaseUrl, placeId ? `/api/v1/agents/${placeId}` : null)?.economic_agent;

  if (!vehicle || !masterData) return null;

  const riding = vehicle.view != null;
  const link = (name: string, windowType: string, id: number): ReactNode =>
    riding ? name : (
      <button
        className="entity-link"
        type="button"
        onClick={() => void invoke("open_registered_window", { windowType, entityId: String(id) }).catch(console.error)}
      >
        {name}
      </button>
    );
  const placeLink = place && placeId ? link(place.name, "agent_detail", placeId) : null;

  let icon: string | undefined;
  let name = "";
  const rows: [label: string, value: ReactNode][] = [];

  if (road) {
    const prop = roadVehicleProp(road.vehicle_type, road.variant);
    icon = prop ? resolvePropThumbnail(prop) : undefined;
    name = (prop ? masterData.prop_types[prop] : masterData.vehicle_types[road.vehicle_type])?.display_name ?? "";
    if (driver) rows.push([t("vehicle.driver"), link(driver.name, "citizen_detail", driver.citizen_id)]);
    if (placeLink) rows.push([t("vehicle.destination"), placeLink]);
  } else if (transit && line) {
    const entry = Object.values(masterData.transit).find((item) => item.transit_path_id === line.path_variant);
    const prop = transitVehicleOptions(line.path_variant).find((option) => option.variant === line.vehicle_model)?.prop;
    icon = (prop ? resolvePropThumbnail(prop) : undefined) ?? resolveTransitIcon(line.path_variant);
    name = (entry?.vehicle_type ? masterData.vehicle_types[entry.vehicle_type]?.display_name : undefined)
      ?? masterData.paths[line.path_variant]?.display_name ?? "";
    const stopName = (id: number) => {
      const index = line.stops.findIndex((stop) => stop.node_id === id);
      return index < 0 ? null : line.stops[index].name || t("transit.stopFallbackName", { n: index + 1 });
    };
    rows.push([t("transit.colName"), link(line.name || `#${line.line_agent_id}`, "transit_detail", line.line_agent_id)]);
    const terminal = transit.terminal_stop_id === null ? null : stopName(transit.terminal_stop_id);
    if (terminal) rows.push([t("vehicle.destination"), terminal]);
    const stop = stopName(transit.next_stop_id);
    if (stop) rows.push([t(transit.stopped ? "vehicle.stoppedAt" : "vehicle.nextStop"), stop]);
    if (transit.load !== null) {
      const values = { amount: transit.load, capacity: transit.capacity };
      rows.push(entry?.freight
        ? [t("vehicle.cargo"), t("vehicle.cargoLoad", values)]
        : [t("vehicle.passengers"), t("vehicle.passengerLoad", values)]);
    }
  } else if (ambient) {
    const prop = ambientVehicleProp(ambient.model);
    icon = resolvePropThumbnail(prop ?? ambient.model);
    name = prop ? masterData.prop_types[prop]?.display_name ?? "" : t("vehicle.bulkCarrier");
    if (ambient.phase === "departing") rows.push([t("vehicle.destination"), t("vehicle.outsideCity")]);
    else if (placeLink) rows.push([t(ambient.phase === "stopped" ? "vehicle.stoppedAt" : "vehicle.destination"), placeLink]);
    if (ambient.load !== null) rows.push([t("vehicle.passengers"), t("vehicle.passengerCount", { amount: ambient.load })]);
  }

  const views: VehicleView[] = vehicle.seats ? ["driver", "left", "right", "outside"] : ["driver", "outside"];
  const manual = vehicle.manual === true;
  const controlKind = vehicle.control_kind ?? "path";

  return (
    <div className="agent-detail">
      {name && <InfoHeader iconSrc={icon ?? trafficRoad} name={name} showStatus={false} />}
      {rows.length > 0 && (
        <div className="agent-detail-grid vehicle-panel__rows">
          {rows.map(([label, value]) => (
            <div key={label} className="vehicle-panel__row">
              <span className="agent-detail-label">{label}</span>
              <span className="agent-detail-value">{value}</span>
            </div>
          ))}
        </div>
      )}
      {riding && (
        <>
          <div className="agent-detail-tabs vehicle-panel__views">
            {views.map((view) => (
              <button
                key={view}
                type="button"
                className={`agent-detail-tab${view === vehicle.view ? " agent-detail-tab--active" : ""}`}
                aria-pressed={view === vehicle.view}
                onClick={() => void rideVehicle(view).catch(console.error)}
              >
                {t(`vehicle.view.${view}`)}
              </button>
            ))}
          </div>
          <div className="agent-detail-tabs vehicle-panel__mode">
            <button
              type="button"
              className={`agent-detail-tab${!manual ? " agent-detail-tab--active" : ""}`}
              aria-pressed={!manual}
              onClick={() => void setVehicleManual(false).catch(console.error)}
            >
              {t("vehicle.mode.auto")}
            </button>
            <button
              type="button"
              className={`agent-detail-tab${manual ? " agent-detail-tab--active" : ""}`}
              aria-pressed={manual}
              onClick={() => void setVehicleManual(true).catch(console.error)}
            >
              {t("vehicle.mode.manual")}
            </button>
          </div>
          {manual && (
            <p className="vehicle-panel__controls">{t(`vehicle.controls.${controlKind}`)}</p>
          )}
        </>
      )}
      {vehicle.alive ? (
        <button
          type="button"
          className={`vehicle-panel__board${riding ? "" : " vehicle-panel__board--primary"}`}
          onClick={() => void (riding ? leaveVehicle() : rideVehicle("driver")).catch(console.error)}
        >
          {t(riding ? "vehicle.leave" : "vehicle.board")}
        </button>
      ) : (
        <p className="vehicle-panel__gone">{t("vehicle.gone")}</p>
      )}
    </div>
  );
}
