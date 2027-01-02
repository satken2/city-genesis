import { PEDESTRIAN_VEHICLE_KEYS } from "../constants";

/** Daily pedestrians on a path, all kinds together. path_traffic is keyed by kind and omits kinds without traffic. */
export function pedestrianTraffic(pathTraffic: Record<string, number> | null | undefined): number {
  return PEDESTRIAN_VEHICLE_KEYS.reduce((sum, kind) => sum + (pathTraffic?.[String(kind)] ?? 0), 0);
}
