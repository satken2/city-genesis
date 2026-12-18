# W. Pedestrian rendering

Unity renders pedestrians only near the camera as visual effects without influence on simulation or persistent core data. Counts derive from daily passages in `path_traffic` under `VEHICLE_PEDESTRIAN`.

As with ordinary [vehicles](O_vehicle-rendering.md), motion and count adjustment are separate. Pedestrians share `RoadsideAccess` entrances and the managed-range center with cars. Differences are bidirectional walking on `PATH_STREET` and `PATH_WALKWAY` sidewalk strips even on one-way roads, constant speeds averaging the core walking speed without travel-time retrieval, and no modeling of road intersection signals or collisions with people or vehicles. `PedestrianManager` implements this.

At [level crossings](N_track-meshes.md#level-crossings), pedestrians wait outside from the start of the warning until the arms open fully. Those already crossing continue walking. Their walking speed and remaining distance determine the exit time passed to the barrier controller.

Newly managed sections distribute people across their entire length once road-data scanning completes, rather than waiting for normal entrance or boundary inflow.

## Station and stop users

These are also visual pedestrians. Counts use daily `ridership` in line `stop_points`. Alighting is assumed equal to boarding because return journeys make daily totals approximately equal per stop. The same display multiplier and cap ratio as ordinary pedestrians apply. Individuals represent neither specific citizens nor persistent individuals across scenes.

Platform waiting counts equal boardings per second multiplied by time since the previous departure. They use the vehicle line clock. When a train stops, alighting passengers emerge from doors and waiting passengers enter them.

Bus stops and station entrances connect to road pedestrians. Passersby enter or queue with probability equal to boardings divided by road pedestrian traffic. Alighting and exiting people join road pedestrians; normal count adjustment preserves total traffic density. Station entrances lie at perpendicular projections from the ends that have an exit to the nearest pedestrian road. Underground stops have no pedestrian rendering.

## Rendering and model names

Pedestrians have no GameObjects and use GPU instancing. A model holds one upright pose, without bones or animation. The vertex shader makes the walk by rotating the limbs around their joints according to distance walked. The model's vertices carry the joint positions and which joints each vertex follows; the header of the shader `Resources/Shaders/Pedestrian.shader` defines the layout. A model without this data moves along without changing pose.

Fixed-name models `pedestrian_{n}` live in `Assets/Models/Props/`. Unity reads consecutively from `pedestrian_0` until a number is missing, falling back to humanoid boxes if none exist. Originals are in `blender/props.blend`.
