# Road meshes

Unity assembles path models for roads, tracks, power lines, ropeways, and similar structures from API data and master dimensions. This page uses roads to explain shared mechanisms. See [track meshes](N_track-meshes.md), [station building meshes](Q_station-building-meshes.md), and [path geometry](A_path-geometry.md) for specific structures and data meanings.

`PathManager` owns generation, updates, caching, and LOD. A generator selected by `PathMeshFactory`, such as `RoadPath`, creates geometry.

## Generation flow

1. **Select a generator.** Master `model_type` chooses `default` roads, `track` railways, `station_house` station buildings, `pier` ferry piers, `outline` paths with no physical form such as waterways, drawn as dashed lines along both edges of their width, `power_line` power-line towers and wires, `pipe` water mains and oil pipelines, `runway` runway pavement, markings, and lighting equipment, or `none` for no rendering. Missing values use `default`.
2. **Create a centerline.** Sample saved cubic Béziers using shared geometry calculations. Follow [path geometry](A_path-geometry.md) for control completion, terrain following, and design profiles. Use retrieved terrain elevations after earthworks and keep rendered road cross-sections horizontal.
3. **Connect and trim.** Nodes continuing an identical cross-section straight ahead connect paths directly at the node. Other nodes trim centerlines at cut sections and fill the perimeter with intersection surfaces, connecting sidewalks and walls using matching models ([path intersections](J_path-intersections.md)). Logical public transit paths do not participate in intersection generation; only the underlying roads and tracks determine junction geometry. Surfaces of at-grade intersections do not read the terrain; they join the heights and grades of the road entrances, and the core grades the ground underneath to the same shape. Keep cut positions, perimeters, and height rules in step with the core’s grading when changing them. Ropeways, power lines, water mains, and oil pipelines render to anchors without intersections.
4. **Build splines.** Create splines from trimmed points. Straight paths with waypoint corners omit waypoints inside the intersection and split the remaining spans into separate splines. Preserve the remaining corners and each span's height settings, filling corners like intersections.
5. **Place parts.** Dreamteck Splines SplineMesh bends repeated model parts along the spline.
6. **Create selection geometry.** A separate road-width ribbon along the spline supplies the collider. Equipment drawn beyond a path, such as the approach lights extending from both runway ends, lies outside both its occupied area and its selection collider.

Rendering does not modify saved data. Intersection trimming, ramp height blending, and pillar omission are visual adjustments that do not alter saved geometry, connectivity, or traffic. Changing street-parked cars and ropeway cabins are rendered separately by [vehicle rendering](O_vehicle-rendering.md). Placement previews use the same generators.

For paths shown in the city, copies of the same part split between left and right or by roadside entrances, such as sidewalks and walls, are combined into one render object. Thin parts laid on the ground, such as road surfaces and sidewalks, and intersection surfaces cast no shadows; only sections away from the ground, such as viaducts and bridges, cast them.

In close-up views of streets at ground level, Unity fills narrow gaps between the road edge and building sites, leaving entrances clear. It extends the sidewalk paving where present and uses concrete on paved roads without sidewalks or soil on unpaved roads. This surface leaves [parcel](B_land-geometry.md) boundaries and the road's selection area unchanged.

At normal and close-up LOD, Unity measures the terrain slope outward from each shoulder of active streets and motorways. Retaining walls on steep cuts and fills use the same material as those around buildings. Walls continue across short stretches of gentler terrain between two cuts or two fills. Each wall has a sloping face and a flat top. The outer edge of the road, including any sidewalk, meets the foot of the wall on cuts and the inner edge of the wall’s top on fills. On fills, the top follows the road’s longitudinal grade. The top and foot run in straight segments that shorten where the road curves or changes grade. Unpaved roads and narrow alleys leave the terrain exposed. Walls leave intersections, merges, and entrances clear and stop at elevated sections, bridges, and tunnel portals.

Unpaved roads keep the driving surface at its designed width and height. Only the outer shoulder edge follows the ground. Wheel ruts use the position across the road and distance along the spline. Soil grains and variations in shoulder color use the same world coordinates as the terrain. At Close the ruts are actually sunk into the surface, growing shallower toward the ends of the road to meet the flat intersection surface.

For runways, the site centerline determines the positions of the runway axis and taxiways. The terrain remains visible outside the pavement. Pavement markings and touchdown tire marks follow the runway and taxiway geometry even at far LOD. Near views add signs. At night, rows of lights on active runways and their taxiways also follow the pavement at far LOD. Both pavement markings and signs use runway numbers derived from the approach heading on the map.

For asphalt roads that follow the terrain, the core grades the roadbed 17 cm below the shoulder. The road surface sits 20 cm above the roadbed, leaving a 3 cm step on level ground. On sections without sidewalks, Unity extends the sides of the pavement outward to form earthen shoulders. The outer edges dip into the terrain and blend with the ground color. The driving surface keeps its designed width and height.

Asphalt grain and color variations use world coordinates so the pattern continues across intersections. In each lane, the shader follows the spline to draw slightly darker, smoother strips where a car's left and right tires would run. This wear pattern comes from the lane layout. It leaves the surface geometry unchanged and uses no vehicle history.

## Durability and dead ends

As durability falls on active streets and motorways, asphalt fades and cracks branch out from wheel tracks. At 70% durability, cracks and worn markings are noticeable. At 30%, large patches of missing pavement expose the aggregate. At 0%, only fragments of pavement remain, with soil and ruts covering most of the surface. On roads where rain forms puddles, water spreads from the damaged patches. On unpaved roads, ruts darken and more of the ground color shows through along the shoulders.

Unity stores damage for each road in a shared texture. Road surface vertices reference the corresponding texel. Cracks stay fixed in world coordinates. Changes to durability alone, including repairs, appear without rebuilding the mesh. Asphalt at an intersection uses the durability of the road that determines its paving material. Distant views omit fine cracks and retain the colors of faded pavement and exposed roadbed.

Markings stop short of dead ends. On smaller roads at ground level, rounded curbs connect the sidewalks across the end. Where there are no sidewalks, the surface blends into the soil and ground cover. Major roads end at a barricade with reflectors, with the median ending short of it where present. Motorways and elevated roads end at a protective barrier. A wall closes tunnels up to the ceiling. These details fit within the existing road width and leave terrain, occupied area, connectivity, and selection geometry unchanged. The end pieces disappear when the road connects to another road. Intersection cuts, tunnel portals, and render section boundaries receive no end pieces.

## Cross-sections and height

Path `width`, copied from the variant when the core creates the path, is total road width. Sidewalks lie inside its edges, walls and guardrails outside, and medians at the center. Master fields such as `sidewalk_width`, `wall_width`, and `center_width` size the parts. Height has two layers: the spline floats slightly above terrain, and parts sit at fixed offsets from it. `RoadPartHeights` centralizes these values for intersections, vehicles, and pedestrians too. Models are authored with this placement position as their origin, and rendering uses vertex heights relative to that origin directly. Road surfaces and track beds place their top at the origin.

Pipes join circular cross-sections along the centerline and round the bends at waypoints. Pipe diameter is independent of the path’s occupied width. One oil pipeline can cross the shoreline. On land it rests on supports. Sections placed at water level follow the seabed. These rendering offsets leave the stored relative heights of anchors unchanged. Distant views use a simpler cross-section along the same centerline and omit couplings and supports.

Marked streets and motorways (`PATH_STREET`, `PATH_MOTORWAY`) render lane and stop lines in the road shader rather than separate part planes. Markings and vehicle lanes share one lane-position definition.

## Part names

Models use `Models/Paths/p{path_variant}/{part}`, falling back to `Models/Paths/p{path_type}/{part}`. When the player chose an appearance for the path (`appearance`), the appearance folder `Models/Paths/p{path_variant}/{appearance number}/` is searched first. An appearance folder holds only the parts that differ from the standard set, and parts it lacks come from the variant folder. Close-up `_close` parts are searched in the same folder as their part. When an appearance has its own `body`, intersections, far strips, and entrance paving use that body's material too.

| Part | Role |
| --- | --- |
| `body`, `body_elevated` | Road surface (variants with `body_elevated` switch to it on elevated sections) |
| `line` | Markings for paths not using shader markings |
| `sidewalk` | Sidewalk |
| `wall` | Noise barriers, guardrails, parapets |
| `center`, `center_elevated`, `center_start`, `center_end` | Median (`center_elevated` for elevated sections) and rounded ends |
| `wall_underground`, `ceiling_underground` | Tunnel walls and ceiling |
| `pillar`, `pillar_cap` | Elevated support and cap |
| `pillar_leg`, `pillar_crossbeam`, `pillar_arm` | Legs assembled where a pillar cannot stand, with the portal-frame beam or the ㄱ-shaped arm |
| `span` | Bridge structure stretched across each span between piers (trusses, arches, and the like) |
| `approach_bar`, `approach_side`, `approach_pile`, `approach_walk` | Runway approach light assemblies along the centerline and on either side of the crossbar, support piles, and inspection walkway |
| `tree`, `center_tree`, `streetlight`, `utility_pole`, `utility_box`, `fence`, `bench`, `bin`, `planter`, `hedge`, `center_hedge`, `advert` | Roadside equipment |
| `far`, `far_elevated` | Far models (variants with `far_elevated` switch to it on elevated spans) |
| `{part}_close` | Close-up model |

Dedicated structures such as suspension bridges, on-street LRT, and ropeway stations keep generator-specific parts in the same folders. Structures drawn only when their part exists, such as suspension bridge towers, can differ per appearance by placing them in appearance folders. Materials are shared by name ([material resolution](R_material-resolution.md)). Master `body_material` names the material for surfaces without models, such as intersections and far strips.

On active runways, approach lights extend along the runway centerline from 60 to 900 m beyond each threshold at 30 m intervals. Extra assemblies on both sides form a crossbar at 300 m. Piles reach the ground or seabed, and an inspection walkway connects elevated sections. At night, steady white lights remain on while sequenced flashing lights sweep inward toward each threshold twice per second. A runway with a taxiway uses the simple runway’s approach light parts when its own are missing.

## Fallback and LOD

Search appearance, then variant, then type, omitting absent parts. Missing `body` alone falls back to a white strip of `width` so play can continue.

Each path, or each section of a long road, uses projected road width for Close and camera distance for Normal and Far ([LOD](E_lod.md)). Close prefers `_close` spline parts. Far repeats the `far` model, searched in the appearance and then the variant folder, along points (falling back to a strip of `width`), and variants with `far_elevated` switch to it on elevated spans only. Far models are tiled at actual size without width scaling, so the type folder is not searched. The strip stands in for a physical body, so `outline` paths, which have none, draw nothing at Far or in the citywide overview.

## Elevated and underground paths

Variants with `height_editable` and `pillar_spacing` place caps and ground-reaching pillars at anchors and regular intervals. Supports avoid other paths' carriageways and tracks and road surfaces above their feet, but may stand on sidewalks and medians defined by `sidewalk_width` and `center_width`. Depending on the parts the variant has, a conflicting pillar becomes a portal frame, with legs on both sides carrying a crossbeam, or a ㄱ-shaped support, with a leg on one side carrying an arm from which the cap hangs; otherwise it is omitted. ㄱ-shaped legs stand outside the path's own width. Caps, crossbeams, and arms may project above traffic clearance. Road variants with `body_elevated` draw `body_elevated`, `center_elevated`, `wall`, and `span` only on sections above terrain, omitting parapets and bridge spans on ground and underground sections. Terrain-following ground paths (every anchor at base height with terrain following enabled) merge with the terrain through earthworks, so they do not draw elevated parts or pillars even in placement previews or planned states with a saved design profile. `single_span` variants bridge each anchor interval with one surface span.

`base_height` offsets the rendering centerline to account for the height above ground already built into the model.

Each power line tower stands on the local ground at its original size, regardless of the relative heights of the anchors. Wires sag between adjacent attachment points independently of the terrain in between.

The same generator renders underground-path cuttings and tunnels according to the retrieved terrain and road-surface geometry. Tunnels stay hidden under terrain and show from outside only through their portals. A headwall covering the portal's cut face (wall, arch ring, and coping) is generated from the terrain rather than taken from a part, and the terrain shader skips terrain inside the tunnel interior within the headwall's thickness. Tunnel interiors can be clicked only in the [underground view](../programs/unity-visual-modes.md), which makes terrain transparent.

## Roadside equipment

Saved per-path values select equipment; `PATH_EQUIPMENT_FIELDS` lists fields. Values are `PATH_EQUIPMENT_NONE` or `PATH_EQUIPMENT_STANDARD`, except `utility_mode`, which uses `PATH_UTILITY_NONE`, `PATH_UTILITY_OVERHEAD`, or `PATH_UTILITY_UNDERGROUND`. Master `*_allowed` fields permit equipment and `default_*` fields set the standard new-path defaults, which each city can change per variant. Equipment is visual only and does not affect the economy. Roadside equipment is placed only on ground-level sections and omitted on elevated, cutting, and tunnel sections. Streetlights are the exception and also stand on elevated sections and bridges.

The top of a sidewalk model consists of strips, such as curb, paving, and lawn, in order from the roadway. Street trees, lights, and utility poles stand in the middle of the strip next to the curb, leaving the walking strip clear. Sidewalk paving uses the same material from Far to street level, so its color and pattern do not change on approach. For materials laid along the road (keyword `_ALONG_PATH`), the generator writes the distance from the start of the road as the lengthwise texture coordinate; only the crosswise UV comes from the model.

Planters (`planter_type`) become point equipment at regular intervals on roads that have the point model `planter`, and continuous strips along the sidewalk edge and the median on roads that have the strip models `hedge` and `center_hedge`.

Roadside equipment of paths shown in the city is not part of the path's render objects. Like building scatter parts ([building meshes](F_building-meshes.md)), its shared models are drawn with GPU instancing across paths. Its draw LOD is selected per item with the terrain-prop rules regardless of the path, including the handling of `_close` and `_far`. It casts shadows according to the tree and prop shadow setting. Placement previews and planned paths are painted in a single color as a whole, so their equipment stays part of the path's render objects.

## Construction display

`STATUS_CONSTRUCTING` paths show work progressing from start to end, with elevated pillars before girders. Active paths switch to normal meshes. `construction_progress` is the percentage of required construction volume procured. It is supplied on path-list entries as a rendering field outside the generated schema.

A path under repair (active, with `under_maintenance` at 1) keeps its normal meshes. An elevated path adds scaffolding around each standing pier and scaffolding hung under the girder between piers. It is built like the scaffolding of a building under repair ([Building mesh methods](F1_building-mesh-methods.md)), as one mesh per path. The roadworks along a street's curb are drawn by street parking ([Vehicle rendering](O_vehicle-rendering.md)).

