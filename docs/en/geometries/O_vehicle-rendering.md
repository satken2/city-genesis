# O. Vehicle rendering

Unity renders ordinary road traffic, street parking, line-operated buses and trains, and ropeway cabins only around the camera. These are visual objects and never write back to the economy, persistent core data, or saves. The core owns traffic, travel times, and operations; Unity reproduces them as motion on roads and tracks. See [traffic and rendering](T_traffic-and-rendering.md) for time and flow contracts.

## Ordinary vehicles

Inputs are path `path_traffic` and the free-flow and congested passage seconds and `length_m` from `POST /api/v1/paths/motion`. `path_traffic` gives passages per day by vehicle ID using string keys, without directional or turning breakdowns. `length_m` is horizontal centerline length for the same journey as the two times, rather than endpoint distance.

Target vehicle counts approximate daily traffic divided by activity hours, multiplied by passage time within the managed range. Round the total across roads, rather than rounding up each road. Newly managed sections from initial display, camera motion, or added roads receive vehicles already dispersed at target density. Existing managed vehicles are retained. New sections are populated even while the traffic clock is paused, with body creation following the frame budget.

Movement and count adjustment are separate. Vehicles continue through intersections; ordinary count differences are corrected through building entrances and managed-range boundaries. Rendering-only entrances (`RoadsideAccess`, shared with pedestrians) come from road-facing parcel edges, rather than model doors.

The managed area is a circle around the camera focus, or the ride position when aboard, or the followed target when tracking a citizen. Parking and pedestrians use the same center. Lane boundaries and road markings share `RoadLaneLayout`. Parking positions follow the carriageway edge. Moving vehicles normally keep their lanes, swing out only where vehicles are parked, and return to the lane afterwards. The line around them (`CurbsideObstacles`) is built once per road from the parked vehicles and shared by ordinary cars, buses, and people walking on roads without sidewalks. At intersections, next roads are sampled by same-type traffic volume. Ordinary cars and route buses [queue together](T_traffic-and-rendering.md) behind preceding vehicles and stop at [level crossing](N_track-meshes.md#level-crossings) warnings. Near the camera, vehicles [yield to each other](T_traffic-and-rendering.md) at intersections and on stretches narrowed by parked vehicles. Traffic signals are decoration that vehicles do not obey. These visual rules do not alter routing or core travel times.

Road traffic volumes count trucks but not what they carry. A truck therefore takes its body from the goods handled by the building it leaves, and enters and leaves only buildings that handle goods. `Resources/Config/truck_bodies.json` maps goods to appearances.

Ordinary vehicles and pedestrians represent traffic rather than individual citizens one-to-one. Selection requests a core estimate; tracking visualizes that itinerary. Neither estimation nor tracking changes city state.

## Street parking

`parked_cars` is the simultaneous parked count, including legal and excess parking, and needs no daily-traffic conversion. `ParkedVehicleManager` places stationary cars on streets with positive `street_parking_capacity`. The number of available slots limits how many cars are drawn. Road-ID-based layouts remain stable as the camera moves.

On a street under repair (`under_maintenance` at 1), no cars are drawn, and the same slots hold roadworks: stripped pavement (`construction_patch`), materials (`construction_material`), cones (`construction_cones`), and paving machines. Only the display is swapped; `parked_cars` does not change.

On unsafe streets, rusted wrecks (`derelict_car_{n}`) take some of the slots. They are not part of `parked_cars`. Litter (`litter_{n}`) lies on the sidewalks and building sites of those streets, and garbage bags (`garbage_pile_{n}`) pile up at the curb in front of parcels with poor sanitation (the parcel's `sanitation_load`), both drawn by `StreetLitterManager`. All of them are fixed-name models in `Assets/Models/Props/`. Their spots come from the roads and parcels, and fill up or clear in place as the values change.

## Line-operated vehicles

`TransitVehicleManager` renders only trains that active lines can form from procured vehicles. Displayed train count is integer `vehicle_count / cars_per_train`, rather than `train_count`, the number required for operation. Time-indexed core `journeys` profiles and dwell times determine positions, advancing off-screen on the same clock. Each route bus accounts for delays behind other vehicles or at crossings within the rendered area. Boarding and alighting use its adjusted time. Stop positions refer to train centers. Track choice and lateral position share [track mesh](N_track-meshes.md) definitions. A train is hidden if any required route geometry is unloaded; gaps are not bridged with straight lines.

Player-selected `vehicle_model` affects appearance and running sound only. `line_color` colors body bands and similar parts. `Resources/Config/` files map line types, vehicle types, appearance choices, colored parts, and running sounds. Appearance IDs match `tauri/src/data/transitVehicleModels.json`.

Depots hold stabled trains of the lines that use their vehicles, in the same vehicle type, appearance, and line color. The sidings fill up to the depot's operation rate, the share of its vehicles leased out. These trains are decoration apart from the running ones, and clicking them does not select a line.

Public transport highlights use the same running geometry rather than straight lines between stops.

## Model names

Models live in `Assets/Models/Vehicles/{vehicle_type}/`, with originals in `blender/vehicles.blend`. Unity searches `{vehicle_type}/{appearance}`, then `{vehicle_type}`, passenger car `VEHICLE_STANDARD`, then a box, so missing models do not prevent operation.

| Name | Role |
| --- | --- |
| `0`, `1`, … | Appearance-specific bodies; train leading cars, reversed for the last car |
| `middle`, `middle_{appearance}` | Intermediate train cars; appearance zero uses `middle` |
| `wagon`, `wagon_{n}` | Freight wagons |
| `{model}_close`, `{model}_far` | Optional Close and Far models |

On passenger lines, all appearances of a vehicle type share one cabin model at `Assets/Models/Interiors/vehicle/{vehicle_type}.fbx`. The original is in `blender/interiors.blend`. Unity replaces the leading vehicle’s body with this model only while the camera is inside. The cabin shares the body’s origin and length scale. Markers in the cabin model position the camera and passengers. Optional light markers allow separate rooms on different levels, such as the decks of a ferry, to have their own lighting.

Moving vehicles use a `LODGroup` to switch between Close, Normal, and Far. Ordinary traffic and cars parked along streets use only Normal and Far at Low quality or when close-up models are disabled. Standard and High share the same Close model, with High extending its range. At a given quality and field of view, the transition to Close occurs at roughly the same distance regardless of vehicle length. Disabling detailed models limits all quality levels to Far or its equivalent. Public transport vehicles switch by projected size. Keep the origin and placement dimensions consistent across levels so transitions preserve spacing and ground contact.

Street parking batches vehicles by type, appearance, detail level, and paint. Changes in camera position, field of view, or graphics quality trigger a new detail selection without moving parked vehicles.

Body colors of ordinary and parked vehicles are chosen per vehicle, by weight, from the colors in `Resources/Config/vehicle_paint.json`, even within one appearance. Only materials whose names start with `SLOT_CAR_PAINT` are recolored, so use a material of that name for body paint and for nothing else. Models without such a material keep their own colors.

Numeric aliases of the same geometry are registered as [terrain props](M_terrain-props.md) for free placement.

## Traffic clock

Ordinary vehicles, public transport, ropeways, aircraft, ships, and pedestrians use `TrafficClock`, rather than Unity-wide `Time.timeScale`. Traffic pause stops this clock and [visual time](U_weather-and-lighting.md). Vehicles report positions and speeds to shared audio management instead of playing independent sounds ([sound](../programs/sound.md)).

## Riding and manual control

Players can click any moving car, bus, train, aircraft, or ship to board it (`VehicleRide`) and switch between watching its automatic motion and driving it manually. It reuses existing visual vehicles and moves the managed-area center to the ride position. Cars and public transport stay on roads or tracks while the player controls speed and picks the next branch; aircraft use the same controls as fly mode, and ships steer over open water. Ride state is neither core data nor saved. The vehicle panel coordinates boarding and control mode over [IPC](../programs/ipc.md).

## Ropeway circulation

`RopewayCabinManager` circulates cabins on completed `PATH_CONVEYOR` sections connecting at least two stations. This visual effect has no headway, vehicle procurement, or capacity and is independent of traffic volume and epochs. Cabin and terminal models live in `Models/Paths/`.

Stations, cables, and cabin routes share the same rendering heights. Unity keeps the station floor level and clear of sloping terrain, then aligns the connecting cable ends and cabin suspension points with the station. This adjustment leaves the saved path heights unchanged.

On sections where the ropeway itself is rendered at Normal or Close, each cabin uses the vehicle screen thresholds to select `p601/cabin_close`, `p601/cabin`, or `p601/cabin_far`. All three models share the cable suspension point as their origin. Projected size uses the center of the complete model, including the passenger compartment.

