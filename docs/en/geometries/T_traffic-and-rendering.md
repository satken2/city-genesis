# T. Traffic simulation and rendering

## Responsibilities

The core determines traffic volumes, running times, dwell times, and headways; Unity reproduces those results as movement on roads and tracks. The rendering clock is independent of economic time. Vehicles move during planning without changing city state. Camera position, rendering limits, and frame rate must not affect economic outcomes. Visual queues and positions never write back to the core.

Consistency is measured by passage counts and mean travel times over the same sections and time units, rather than instantaneous speed. Core mean times already include acceleration, curve slowing, following, and stops. Adding stops on top of movement at mean speed would count delay twice.

## Time and position contracts

Exchange time in seconds and distance in meters. Separate free-flow time, congestion delay, and stop dwell time. Passenger waiting and fare-to-time conversions are route-choice costs, not additions to vehicle motion.

Line `journeys` describes section direction, initial and final speed, travel time, and dwell time between stops. Travel times already include curves and gradients. Unity moves trains using the retrieved motion profiles and headways without recalculating travel times in rendering. Waiting to maintain headways uses the same clock as vehicle motion.

Positions use path ID, direction, and a fraction of horizontal centerline distance. Stops retain positions within paths rather than snapping to endpoints. Respect one-way rules, reversal constraints, and distinct outbound and return routes. Unity path geometry determines visual height; the core determines underlying routes.

## Flow and vehicle counts

In steady state, mean section occupancy equals arrivals per second multiplied by mean residence time. Flow, speed, and displayed counts must remain related. Convert daily traffic to per-second flow using core `active_hours`.

Rendering-limit thinning samples the display without changing economic traffic. Faster playback scales running, dwell, and departure intervals equally. Increasing counts alone and strengthening following would create congestion absent from the core.

## Rendering approximations

Ordinary cars and route buses share a queue for each road, direction, and lane. Each follows the vehicle ahead, accounting for its length. An ordinary car runs at the distance left on its road divided by what is left of the core's travel time. Delays from congestion and street parking therefore show in the running speed, and a car never stops on a road or at an intersection where nobody else is around. A car that lost time yielding to others runs faster, up to the mean free-flow speed, until it has caught up. Cars are never made to crawl on an open road, so passage times match the core on average rather than car by car.

Yielding is decided by `RoadYielding` per place, such as an intersection or a stretch narrowed by parked vehicles, rather than per pair of vehicles. Only when vehicles would reach the same spot at the same time do they go in order: those going straight along the main road first, then those that came first. Vehicles whose ways do not cross do not slow down. On roads with one lane per direction, vehicles without enough width to pass each other both move toward the edge and slow down. Vehicles yield only on roads near the camera, and a graphics setting turns it off. Far away or with the setting off, they keep only their lanes, the distance to the vehicle ahead, and the line around parked vehicles, and cross intersections regardless of others.

Yielding can close into a circle where nobody can move. A vehicle that has waited long goes first, and if the head of a queue still cannot move, it drives on through the others. Time spent waiting at crossings or behind stopped buses does not count.

Route buses follow the core's travel times including congestion. When a preceding vehicle or a crossing prevents progress, the individual bus clock falls behind. Boarding and alighting follow the same clock. Buses can recover delay from the difference between scheduled and free-flow running times and from slack between cycles, while preserving stop dwell times. At [level crossings](N_track-meshes.md#level-crossings), vehicles wait at the entrance from the start of the warning until the arms open fully, or whenever there is insufficient room for them at the exit. Vehicles already past the barrier continue across.

Boundary spawning and removal and following delays mean exact passage counts and mean times are not guaranteed. Railway block signaling and passing on single tracks are not rendered.

See [vehicle rendering](O_vehicle-rendering.md) for routes, trains, and clocks, and [public transport](../economics/18_public-transport.md) for economic operating conditions.

