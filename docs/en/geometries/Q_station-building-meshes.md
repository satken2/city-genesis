# Q. Station building meshes

`StationHousePath` renders variants with path master `type` equal to `PATH_STATION_HOUSE` and `model_type` equal to `station_house`. They consist of passages along waypoint polylines and exits (buildings or stairs) at the ends. See [stations](../economics/19_stations.md) for station meaning, platform membership, end exits, and passage modes.

## Passages

Per-path `passage_mode` (`PASSAGE_ELEVATED`, `PASSAGE_GROUND`, or `PASSAGE_UNDER`) selects the mode; the core decides it for a new path and saves it on the path. Placement previews work it out on the spot by the same rule as the core.

- Parts `passage_elevated` (over the tracks), `passage_ground` (on the ground), or `passage_under` (just under the tracks) are searched in the same order as for roads ([road meshes](G_road-meshes.md)). The type folder (`Models/Paths/p{path_type}/`) is shared by all station buildings. Some variants use variant-specific `body` for supported modes.
- Passages over the tracks and on the ground use models with ground-level origins and actual dimensions. Deck height, supports, and parapets belong to models; code changes neither width nor height. Each start, waypoint, and end anchor is placed at the ground directly beneath it. Straight spans connect anchors using actual-length model tiles, without following intermediate terrain.
- A passage just under the tracks has a level floor a fixed height below the lowest elevated track it crosses. The model's origin is the top of the floor. When the floor does not rise above the ground (the tracks are on or under the ground), it is an underground passage with neither rendering nor a selection surface, and its station is selected through its exits.
- Path `width` applies only to occupancy and selection width.

## Exits

`start_exit` and `end_exit` (`STATION_EXIT_NONE`, `STATION_EXIT_STAIRS`, or `STATION_EXIT_HOUSE`) select the exit at each end.

Stairs occupy no land. When the passage is above the ground, stairs stand beside the passage end and descend at a right angle to it, so they never come down onto the road or track the passage crosses. A shared flight unit (`Models/Stations/stairs`) is stacked along the slope and a landing (`stairs_top`) joins it to the passage end. An underground passage gets an opening leading underground (`exit_down`). Nothing is placed at the end of a ground passage.

Buildings stand at ends whose exit is a building and occupy exclusive rectangles of master `house_width × house_depth`, falling back to `STATION_HOUSE_DEFAULT_WIDTH` and `STATION_HOUSE_DEFAULT_DEPTH`.

- Parts use `Models/Stations/{path_variant}/{part}`, then shared `Models/Stations/{part}`. `body` supplies the building; `floor` supplies ground material.
- `body` retains actual size. Its origin is the midpoint of the rectangle's inner edge nearest the line, coinciding with the path endpoint unless displaced to avoid tracks. Local +Z faces outward. Depth and lateral `house_offset` are built into the model; code neither recenters it nor adds the offset again. Buildings ground beneath their origins, requiring foundations extending underground and geometry fitting master occupancy.
- Missing `body` uses a placeholder box matching the exclusive rectangle.
- An available `floor` draws a terrain-following surface over that rectangle. Without any `floor`, no surface is created.
- Clicking a building or stairs opens path details because the station is the station building path itself.

## Exclusive-area placement

Positions are not saved; shared deterministic rules derive them from path shape and surrounding rail or monorail tracks. The core uses the same rules for occupancy, so changing one implementation alone misaligns land use and appearance. Adding or removing tracks can move areas.

Master `house_placement` selects `outside`, the default placing buildings outward beyond track and platform occupancy, or `inside`, aligning to the track boundary beneath elevated structures. `house_offset` shifts rectangles laterally; positive is right when looking outward, so opposite ends shift in opposite world directions.

## Other paths

Station building paths create no nodes and freely cross roads, tracks, and other paths, outside [intersection rules](J_path-intersections.md). Only the buildings' exclusive areas occupy land. Placement snaps only to the grid, not existing nodes or paths ([Unity input](../programs/unity-input.md)). Previews use the same generator and exclusive-area calculations as confirmed rendering.

