# V. Ambient vehicles

Unity alone renders aircraft crossing the sky and ships moving at sea. They are decorative, are not saved, and never write back to the economy.

Aircraft and offshore ships appear at fixed frequencies regardless of city state, allowing high-altitude airliners without nearby airports. Port calls and airport flights depend on city state. Ships travel from open sea to active ports, berth alongside quays, and remain for handling. Airliners land on a [runway](A_path-geometry.md) adjoining an active airport terminal, park on the apron, then return to the runway end for takeoff. They taxi along the parallel taxiway when present and along the runway otherwise. Aircraft choose the boarding bridge closest to the runway connection among stands that fit the aircraft. They follow the yellow guidance line and stop with the nose on the stop line and the forward door beside the bridge canopy. If no bridge is usable, they use a remote stand. No flight appears if the wingtips or tail would extend beyond the site. Departing aircraft push back along the connector before heading to the takeoff position. Each port or terminal draws once per epoch, changing when the epoch advances.

Ships use saved coastlines as authoritative land boundaries and navigate only open sea. Reclamation expands coastlines; a changed reloaded version redistributes offshore ships. Vehicles render every frame without GameObjects and advance on `TrafficClock`, stopping during traffic pause ([vehicle rendering](O_vehicle-rendering.md)). Ship wakes are transparent sea overlays sharing foam noise through `Assets/Shaders/WaterNoise.hlsl`.

Of the aircraft that share the airliner model, only airport flights report their position, velocity, and thrust to the [shared audio system](../programs/sound.md). They release their audio sources while parked.

Entry points are `AmbientVehicleManager` for spawning, movement, and rendering, `AmbientVehicleManager.PortCalls.cs` for port calls, `AmbientVehicleManager.AirportCalls.cs` for airport flights, `SeaRoute` for approach routes, and `ShipWake` for wakes.

## Model names

Fixed-name models live in `Assets/Models/Props/`. Airliners and ships use screen size to select `_close` and camera distance to select `_far`. Propeller aircraft and helicopters use only the base model. Numeric aliases of the same geometry support manual placement through `prop_master` ([terrain props](M_terrain-props.md)). Originals live in `blender/props.blend`.

At every level of detail, airliners use `MAT_CABIN_WINDOW` for cabin windows and `MAT_GEAR_*` for landing gear. The cabin windows glow as the sky darkens. Airliners passing overhead at cruising altitude hide their landing gear.

| Name | Vehicle |
| --- | --- |
| `ambient_airliner`, `ambient_propeller`, `ambient_helicopter` | Airliner, propeller aircraft, helicopter |
| `ambient_container_ship`, `ambient_tanker`, `ambient_cruise_ship`, `ambient_fishing_boat` | Offshore ships; all except fishing boats also serve matching ports |
| `ambient_bulk_carrier` | Bulk carrier used only for port calls, without an alias |

