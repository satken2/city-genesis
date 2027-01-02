# Q. Station building meshes

`StationHousePath` renders variants with path master `type` equal to `PATH_STATION_HOUSE` and `model_type` equal to `station_house`. They consist of passages along waypoint polylines and exits (buildings or stairs) at the ends. See [stations](../economics/19_stations.md) for station meaning, platform membership, end exits, and passage modes.

## Passages

Per-path `passage_mode` (`PASSAGE_ELEVATED`, `PASSAGE_GROUND`, `PASSAGE_UNDER`, or `PASSAGE_PLATFORM`) selects the mode; the core decides it for a new path and saves it on the path. Placement previews work it out on the spot by the same rule as the core.

- Parts `passage_elevated` (over the tracks), `passage_ground` (on the ground), `passage_under` (just under the tracks), or `passage_platform` (at platform height) are searched in the same order as for roads ([road meshes](G_road-meshes.md)). The type folder (`Models/Paths/p{path_type}/`) is shared by all station buildings. Some variants use variant-specific `body` for supported modes.
- Passages over the tracks and on the ground use models with ground-level origins and actual dimensions. Deck height, supports, and parapets belong to models; code changes neither width nor height. Each start, waypoint, and end anchor is placed at the ground directly beneath it. Straight spans connect anchors using actual-length model tiles, without following intermediate terrain.
- A passage just under the tracks has a level floor a fixed height below the lowest elevated track it crosses. The model's origin is the top of the floor. When the floor does not rise above the ground (the tracks are on or under the ground), it is an underground passage with neither rendering nor a selection surface, and its station is selected through its exits.
- If the station building variant has a `concourse` part, a passage just under the tracks gets a hall as wide as the station beneath each elevated platform it crosses. A `concourse` in the platform path's own folder, including its appearance folder, takes precedence, so the hall can match the look of the station.
- A passage at platform height joins the platform's outer edge to the end of the line, separately for each end with an exit. It never crosses the tracks. A doorway (`platform_gate`) covers the platform's outer wall. A platform without an outer edge facing that end, such as an island platform, gets neither passage nor stairs; if no end faces a platform, the path draws as a ground passage.
- Path `width` applies only to occupancy and selection width.

## Exits

`start_exit` and `end_exit` (`STATION_EXIT_NONE`, `STATION_EXIT_STAIRS`, or `STATION_EXIT_HOUSE`) select the exit at each end.

Stairs occupy no land. When the passage is above the ground, stairs stand beside the passage end and descend at a right angle to it, so they never come down onto the road or track the passage crosses. A flight unit (`stairs`) is stacked along the slope and a landing (`stairs_top`) joins it to the passage end. Like building parts, both fall back from the variant's folder to the shared ones. An underground passage gets an opening leading underground (`exit_down`). Nothing is placed at the end of a ground passage. If a part has a `_foot` (such as `stairs_foot`), it is placed once where people step onto the part. It carries the sign with the station name and the tactile paving.

Buildings stand at ends whose exit is a building and occupy exclusive rectangles of master `house_width × house_depth`, falling back to `STATION_HOUSE_DEFAULT_WIDTH` and `STATION_HOUSE_DEFAULT_DEPTH`.

- Parts use `Models/Stations/{path_variant}/{part}`, then shared `Models/Stations/{part}`. `body` supplies the building; `floor` supplies ground material.
- `body` retains actual size. Its origin is the midpoint of the rectangle's inner edge nearest the line, coinciding with the path endpoint unless displaced to avoid tracks. Local +Z faces outward. Depth and lateral `house_offset` are built into the model; code neither recenters it nor adds the offset again. Buildings ground beneath their origins, requiring foundations extending underground and geometry fitting master occupancy.
- Missing `body` uses a placeholder box matching the exclusive rectangle.
- An available `floor` draws a terrain-following surface over that rectangle. Without any `floor`, no surface is created. The shared paving uses the building's origin and orientation and the same tile size as the level entrance floor. It reaches the edges of the exclusive area even when the station has no rotary.
- Clicking a building or stairs opens path details because the station is the station building path itself.

Each entrance can have walking lines (`crowd_walk`) and standing lines (`crowd_stand`) in the building's `body`. The children `a` and `b` mark the two ends. Place `a` of a walking line just outside the doors or stairs and `b` at the outer edge of the plaza. Place standing lines on the paving clear of walking routes and benches. The lines move and rotate with the building, so the same model works at either end of the passage even for side entrances. See [Pedestrian rendering](W_pedestrian-rendering.md) for counts and routes from the sidewalk.

## Models seen up close

Buildings, stairs, and underground entrances near a street-level camera give way to the model of the same name with `_close` added (`StationCloseModel`). Rooms, ticket gates, and ticket machines can be seen behind the glass. They are only for looks: neither the heights people walk at nor the workings of the station change. Overhead cameras keep the original models such as `body`.

- Models that lead underground have a box marked `cut`, where the terrain is not drawn, so that stairs really lead down. This is the mechanism of tunnel mouths (`TunnelCutVolume`). The paving of the exclusive area always leaves this space open.
- Boards that carry city data are marked by names starting with `face_`: platforms over the gates (`gates`), departures (`board`), a diagram of the lines (`lines`), a list of the lines (`routes`), and posters (`poster`). `PlatformSigns` paints them like the boards on platforms. Platforms and departures come from the platforms and trains that are drawn.

## Station names and lighting

At normal and close detail, each visible building displays the station path's `name` over its entrance. This keeps signs legible even when the entrance is far enough from the passage that the passage itself remains at normal detail. Buildings at opposite ends share the same name. Renaming updates just the sign when the [city copy](H_data-loading.md) changes. If the name is blank, sign text is disabled, or the text cannot yet be drawn, the sign shows a train icon and “STATION”.

Windows, station signs, and lights under the eaves and in the plaza light up as the sky darkens. Station buildings are paths, so lighting is independent of the power supply to buildings. Child objects of `body` whose names begin with `lamp_` mark the lights under the eaves. A narrow strip of `MAT_COVE_LIGHT` along the front edge of each plaza bench seat emits light.

## Exclusive-area placement

Positions are not saved; shared deterministic rules derive them from path shape and surrounding rail or monorail tracks. The core uses the same rules for occupancy, so changing one implementation alone misaligns land use and appearance. Adding or removing tracks can move areas.

Master `house_placement` selects `outside`, the default placing buildings outward beyond track and platform occupancy, or `inside`, aligning to the track boundary beneath elevated structures. `house_offset` shifts rectangles laterally; positive is right when looking outward, so opposite ends shift in opposite world directions.

## Other paths

Station building paths create no nodes and freely cross roads, tracks, and other paths, outside [intersection rules](J_path-intersections.md). Only the buildings' exclusive areas occupy land. Placement snaps only to the grid, not existing nodes or paths ([Unity input](../programs/unity-input.md)). Previews use the same generator and exclusive-area calculations as confirmed rendering.

