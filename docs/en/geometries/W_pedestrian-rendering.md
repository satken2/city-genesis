# W. Pedestrian rendering

Unity renders pedestrians only near the camera as visual effects without influence on simulation or persistent core data. Counts derive from the daily pedestrian passages in `path_traffic`. These are split by kind (commuters, shoppers, children, older people, tourists, and humanoid robots, under the keys in `PEDESTRIAN_VEHICLE_KEYS`), and the count uses their total.

As with ordinary [vehicles](O_vehicle-rendering.md), motion and count adjustment are separate. Pedestrians share `RoadsideAccess` entrances and the managed-range center with cars. Differences are bidirectional walking on `PATH_STREET` and `PATH_WALKWAY` sidewalk strips even on one-way roads, constant speeds averaging the core walking speed without travel-time retrieval, and no modeling of road intersection signals or collisions with people or vehicles. `PedestrianManager` implements this.

At [level crossings](N_track-meshes.md#level-crossings), pedestrians wait outside from the start of the warning until the arms open fully. Those already crossing continue walking. Their walking speed and remaining distance determine the exit time passed to the barrier controller.

Newly managed sections distribute people across their entire length once road-data scanning completes, rather than waiting for normal entrance or boundary inflow.

Road counts still follow traffic; only the entrances people come out of and go into are shared out by how much each building is in use. Use is the operation rate that the window lights follow multiplied by the floor area, so closed buildings and vacant ones have no one coming or going.

## Station and stop users

These are also visual pedestrians. Counts use daily `ridership` in line `stop_points`. Alighting is assumed equal to boarding because return journeys make daily totals approximately equal per stop. The same display multiplier and cap ratio as ordinary pedestrians apply. Individuals represent neither specific citizens nor persistent individuals across scenes.

Platform waiting counts equal boardings per second multiplied by time since the previous departure. They use the vehicle line clock. When a train stops, alighting passengers emerge from doors and waiting passengers enter them.

Underground platforms show passengers only while the camera is underground too. Bus stops and station entrances connect to road pedestrians. Passersby enter or queue with probability equal to boardings divided by road pedestrian traffic. Alighting and exiting people join road pedestrians. Normal count adjustment preserves total traffic density.

### Station plazas

Boardings at all stops served by a station building are summed and split equally between the ends that have an exit. This includes surface entrances to underground stations. The total number of walkers and people waiting in the plaza is the combined boarding and alighting rate per second at that exit times an estimated 20 seconds in the plaza, rounded to the nearest person. Any positive ridership shows at least one person. Zero ridership shows none. People fill walking and standing lines on the [station model](Q_station-building-meshes.md) alternately up to each line's capacity. Both building animations and pedestrians must be enabled.

Project the passage end onto the nearest pedestrian road and select the walking line whose plaza end is closest to that projection. Arriving pedestrians leave the sidewalk opposite that plaza end and follow the line to the entrance. Departing pedestrians follow the reverse route. A building without walking lines connects the center of its exclusive area to the sidewalk. Standalone stairs use the passage end.

## Looks and people on sites

Each pedestrian is drawn with one figure set (commuters, shoppers, children, older people, humanoid robots, people pulling a suitcase, people pushing a cart, and so on). The kind of a new pedestrian is drawn in proportion to the traffic of the road, and each kind has its own set. Tourists use the set pulling a suitcase. The look of commuters and shoppers may change with the building they use, as described below. People without a kind, such as those at stops and on building sites, use the set of ordinary people.

Shopping traffic is recorded per household, so no children appear as shoppers. Children appear only on routes to school, and humanoid robots only on routes to work.

A building's model can state what share of its visitors have each look. People coming out of a building choose their look by those shares, and people going in tend to choose a building where visitors look like them. People whose building is unknown (initial placement in newly managed sections, arrivals from beyond the managed range) take the look of a visitor to a building on their street. Visitor looks come from the models of buildings drawn in detail, so buildings drawn far away do not change anyone's look.

A building's model can also mark lines on its site where people walk, queue, or stand. A full line is the number of people at 100% operation, and the people drawn follow the operation rate. This is a small-thing motion of [building animations](Y_effects-and-building-animations.md): it moves only nearby, and poses come from the clock, so nothing is saved. It uses the same drawing as road pedestrians, so switching off either building animations or pedestrians hides it. The marker names in models are listed in [building meshes](F_building-meshes.md).

## Rendering and model names

Pedestrians have no GameObjects and use GPU instancing. A model holds one upright pose, without bones or animation. The vertex shader makes the walk by rotating the limbs around their joints according to distance walked. The model's vertices carry the joint positions and which joints each vertex follows; the header of the shader `Resources/Shaders/Pedestrian.shader` defines the layout. A model without this data moves along without changing pose. Step length is proportional to the model's height, so that a small child's feet also reach the ground.

Fixed-name models `pedestrian_{n}` live in `Assets/Models/Props/`. Unity reads consecutively from `pedestrian_0` until a number is missing, falling back to humanoid boxes if none exist. People of figure set `{set}` use `pedestrian_{set}_{n}`, read by the same rule; a set without models is drawn with the ordinary models. Originals are in `blender/props.blend`.

People right next to the camera are drawn with the model of the same name in `Assets/Models/Ground/person/` where it exists. It matches the build and clothing colors of the regular model and walks with the same shader and joint data.
