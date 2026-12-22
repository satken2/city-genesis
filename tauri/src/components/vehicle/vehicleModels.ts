/**
 * Free-placement alias prop types of the vehicles running in 3D. The alias supplies the panel's name and thumbnail.
 * Cars are keyed by VEHICLE_* type and appearance number, aircraft and ships by Unity model name.
 * Public transport appearances are listed in data/transitVehicleModels.json instead.
 */
import { VEHICLE_COMMERCIAL, VEHICLE_STANDARD, VEHICLE_TRUCK } from "../../constants";

const ROAD_PROPS: Record<number, number[]> = {
  [VEHICLE_STANDARD]: [350, 351, 352, 353, 354, 355, 356, 357, 358, 359],
  [VEHICLE_TRUCK]: [360, 361, 362],
  [VEHICLE_COMMERCIAL]: [366, 367],
};

const AMBIENT_PROPS: Record<string, number> = {
  ambient_airliner: 301,
  ambient_propeller: 302,
  ambient_helicopter: 303,
  ambient_container_ship: 304,
  ambient_tanker: 305,
  ambient_cruise_ship: 306,
  ambient_fishing_boat: 307,
};

export function roadVehicleProp(vehicleType: number, variant: number): number | undefined {
  return ROAD_PROPS[vehicleType]?.[variant];
}

export function ambientVehicleProp(model: string): number | undefined {
  return AMBIENT_PROPS[model];
}
