# LOD

Unity independently decides which cells remain resident, how terrain is rendered, and the detail level of each object. See [data loading](H_data-loading.md) for retrieval and replacement order and [terrain](D_terrain.md) for data formats and coordinate conventions.

## Responsibilities and owners

| Responsibility | Main implementation | Basis |
| --- | --- | --- |
| Resident range | `LodConfig` / `CameraCellChecker` | Select cells around the focus and camera using field of view and distance |
| Terrain rendering | `TerrainManager` / Unity Terrain | Current-elevation tiles in resident cells; overview land and background terrain outside |
| Grounding | `Utils.GetGroundHeight` | Displayed terrain tiles, falling back to citywide current elevation or background terrain |
| Detail generation timing | `CameraCellChecker` / `LodCamera` | Camera translation, rotation, zoom speed, and time at rest |
| Building and road draw LOD | `DrawLodEvaluator` | Screen coverage for Close and physical distance for Normal (buildings also use screen coverage) |
| Props | `PropManager` | Screen size and physical distance |
| Generation time budget | `RenderWorkScheduler` | Total synchronous work across generators |

The far, near, and dynamic names retained in `LodCellSets` and `LodTier` are compatibility entry points for existing managers. Every set contains the same resident cells. Do not infer terrain source, grounding behavior, or fixed far meshes from those names.

## Resident range

Candidates come from around the camera focus and camera position, ranked by view and distance up to a cell limit. The focus is the sightline intersection with the mathematical height-zero plane, rather than a terrain collider. This prevents terrain loading from moving the focus and triggering further loading. Resident cells receive some retention preference so small camera movements do not repeatedly load and unload edge cells.

Outside this range, overview land and background terrain supply ground, while the citywide overview supplies buildings and surface roads. Camera far clipping extends to the most distant map or background corner.

Unity and the core share a map-centered origin. Unity does not shift it when the camera travels far away: moving only Transforms would misalign terrain cells, unloaded-area heights, saved camera coordinates, and drag reference points.

## Terrain rendering

All resident cells use tiles of the same resolution from current elevation computed locally with the core's rule ([terrain](D_terrain.md)); Unity Terrain adjusts on-screen detail. Shared boundary grid points prevent height seams.

Outside resident cells, one citywide overview land mesh covers only the core coastline's land. A water plane supplies the sea, preventing coarse terrain from protruding above water offshore. Shaders sink overview land beneath cells with visible terrain tiles so it cannot poke through.

Tiles, overview land, and external background terrain share surface rendering: procedural colors, cliff rock, beaches, elevation and slope colors, and contours. Adjust each ground cover's colors and surface qualities in `GroundCoverPalette` without changing the shared shader. `TerrainManager` applies identical values to all three material types.

Grass near the camera follows the ground cover type. It uses the same road and water exclusions as [props](M_terrain-props.md). The entire [runway](A_path-geometry.md) site excludes trees. Once construction is complete, grass grows on the unpaved ground, clear of the runway, shoulders and taxiways.

Grass grows across the entire parcel when it is vacant or has a finished building with no ground panel. Farm exteriors with a crop, including stubble, exclude wild grass from the parcel. Construction sites and parcels with ground panels also have no grass. Building LOD does not affect grass coverage within the parcel. The [surface connecting the street to the site](G_road-meshes.md) excludes grass only while the road section is at close-up LOD. Lawn strips and weeds on close-up roads (`StreetGrass`) grow at the height of the road instead of the terrain.

Each patch stores terrain elevation and grass coverage. Patches share blade meshes and omit undergrowth and blade detail with distance. Grass has no saved prop records or selection targets. Hiding it preserves the surface and shoulder textures.

The ground visible between 3D grass blades up close uses the same blade colors and patterns as the ground in the distance. The ground cover type determines how much of the blade color blends into the ground. A texture records the light and dark areas of the close-up grass viewed from above for each ground cover type. The terrain shader uses it at two scales, for individual blades and for clumps. The grass looks darker under denser tree canopies.

[Farm crops](F1_building-mesh-methods.md) follow the visibility of the building. Hiding grass leaves crops visible. Overall graphics quality controls the range and detail of 3D plants. Even within one field, camera distance and projected size determine how much detail the ears and leaves retain. At a distance or with detailed models disabled, the terrain-following surface keeps the crop texture.

## Grounding

Use `Utils.GetGroundHeight` for CPU ground queries. It returns visible tile height, otherwise citywide current elevation inside the city or background height outside. Reclamation bands use the higher of terrain and quay top ([terrain](D_terrain.md)). Objects provisionally grounded on citywide elevation are repositioned when detailed tiles arrive. GPU terrain-following overlays such as parcel fills use a moving height-texture window around the camera.

## Object draw LOD

Buildings and roads choose Close, Normal, or Far individually. Props also support Hidden.

- Close uses projected size as a fraction of screen height. Buildings use the diameter of a sphere enclosing their footprint and height. Roads use their width. Close has no separate distance or altitude cap. Costly Close assemblies are limited to a few of the nearest qualifying objects.
- When Close does not apply, the 3D distance to the building center or the nearest point on the road's anchor polyline determines Normal or Far. This includes height differences even in orthographic views. A building within that distance still stays at Far while it appears small on screen, so dense low-rise neighborhoods do not generate large amounts of indistinguishable detail. Separate promotion and demotion thresholds for both screen coverage and distance prevent oscillation.

`LodCamera` estimates camera speed relative to screen height. During fast motion, new buildings and roads start at Far while existing geometry stays in place to avoid mass rebuilds. As the camera slows, new objects can use Normal. Once the camera settles, the renderer reevaluates candidates for promotion to Close. Objects already shown at Close retain it during small camera adjustments while they meet the screen coverage and other retention criteria. Building detail generation waits until the building bounds intersect the view. Turning in place also updates the visible set.

`DrawLodConfig` defines the thresholds. The distance for switching to Far and the distance beyond which props are not drawn scale with multipliers in the player's graphics settings, which can also switch Close and detailed models off ([visual effects and building animations](Y_effects-and-building-animations.md)). With detailed models off, props use Far models. Nearby buildings switch to their Far shape and remain selectable. Nearby power lines use simplified geometry while retaining selection and support placement. Roads stay Normal to keep their connections at intersections. See [building meshes](F_building-meshes.md) for building parts and [road meshes](G_road-meshes.md) for far roads.

Promotion from Far waits until the terrain tile beneath a building or crossed by a road is published, avoiding immediate reconstruction of detailed shapes built on coarse citywide elevation. Long paths divide parts extruded along the spline, such as road surfaces and pipes, into fixed spline sections with independent draw LOD.

Rendering centerlines, after intersection trimming, are reused while road data and the terrain along the road remain unchanged. Centerline changes advance the road geometry version, which dependent renderers such as vehicles and transit highlights use to detect changes.

## Street-level views

The overhead and fly cameras stop short of the ground. Closer views belong to the walking camera and to rides. Zooming in further from the lowest overhead height drops to the chosen place and switches to the walking camera. At street level, the ground floors of nearby buildings, the street, and people are drawn in more detail than Close. This adds no draw LOD level. Detail is added or swapped by distance from the camera, and the graphics setting that disables Close disables it too. At this height, turning and moving at walking speed count as standing still, so Close generation does not wait for the camera to stop.

- **Ground floors**: a building whose front is near is rebuilt without the front wall of its ground floor, and the ground floor of its shops, factory, offices, or homes is assembled in the opening (`GroundFloorManager`). What is inside comes from the building's tenants. A facility with a building of its own, such as a haulier, counts as its only tenant. Tenancy is recorded per building, with no floor or position, so Unity decides which shops face the street and which company uses the ground floor of a factory or an office building by a rule that depends only on the tenant list and the length of the front. The same tenants always give the same result. Vacant units are drawn too.
- **Inside shops, factories, and offices**: `Resources/Config/ground_floor.json` lists the shop fronts, floors and walls, fixtures, machines, furniture, and signs for each trade. Shops and companies of the same trade pick different looks. Trades that vary by region, such as restaurants, have looks per region, which groups city languages. The city language is the language of names inside the city and is separate from the display language. The gate of a factory and the dock doors of a haulier are open only while it operates.
- **Homes**: windows have curtains and a shallow room behind them, and the doors of an apartment building have an entrance hall. Nothing is read from the households. The building's number alone decides what is shown.
- **Building names**: the names of apartment buildings, factories, and offices are painted on the spot from the city data, on plates beside the entrance or gate and on the gate and standing sign of the site. The fonts are those of the OS. Where there is no serif font, or it lacks a letter, the sans-serif font is used.
- **Station platforms**: The text on name signs, track guides, departure boards, and boarding positions is painted on the spot from the city data and the [line clock](O_vehicle-rendering.md) (`PlatformSigns`), in the city's language. Track ballast shows the height of its stones only near the camera.
- **Station buildings**: Nearby station buildings, stairs, and underground entrances are replaced by models that can be seen into (`_close`; see [Station building meshes](Q_station-building-meshes.md)).
- **Supported appearances**: piers, sign bands, gates, and entrances are made to match the building's appearance. Only appearances with parts in `Models/Ground/shell/{building prefix}/{appearance number}` are drawn this way.
- **Streets and people**: Close streets gain manhole covers and grass on sidewalk lawns, unpaved roads gain stones and weeds, and pedestrians right next to the camera switch to [dedicated models](W_pedestrian-rendering.md). Street trees, lights, utility poles, fences, and other equipment are too small to turn Close from the overhead camera, so their `_close` models are made for street-level views. All of them switch at the same distance regardless of size.
- **Hidden objects and shadows**: nearby buildings close most of the view, so buildings, street equipment, props, and forests completely hidden behind them are not drawn (`StreetOcclusion`). Only buildings that carry their footprint outline straight up and cannot be seen through count as hiding something. Objects drawn together by instancing are judged one by one when submitted through `InstanceSet`. Hidden objects keep their shadows, which reach past the corner of a building into view. The sun's shadows are also drawn less far at this level.

The tenant list is read from the city copy like other drawing data. Camera movement never queries the core.

## Citywide overview

`CityOverviewManager` renders buildings and surface roads across the entire city from the beginning, independently of residency. The core's overview list is combined into meshes per terrain cell. Buildings use boxes at Far heights and roads use Far models or strips, grounded on citywide current elevation. Most of a wind turbine Buildings that are mostly ground from afar (open spaces, farms, and ground assets) get no box and are left to the terrain. Paths that do not follow terrain (bridges, viaducts) take their Far shape from the whole-city copy (`CityDataCache`), so they do not sink to the ground or seabed. Objects with real Far, Normal, or Close rendering, and objects hidden by filters, are excluded to avoid duplication. Reload the list after epochs and confirmed edits and rebuild only changed cells.

## Props and forests

Area placements, except near-only types, are scattered on the GPU. Other props thin resident candidates using a fixed ranking derived from saved coordinates, retaining the same points when budgets change. See [terrain props](M_terrain-props.md).

## Generation budget and lifetime

All generators share a time budget for each frame. While the camera moves, generation uses a fixed fraction of the frame time. Once the camera settles, the budget grows gradually and allows longer frames to bring details into view sooner. The budget shrinks under heavy load and returns to its moving-camera allocation as soon as the camera moves again. Initial loading uses a larger budget while the scene is hidden.

Once the view has settled, spare time in the shared budget goes toward computing the outlines of flat ground for exterior features across the city. Initial loading and display can proceed before this work finishes. Changes to a building or parcel invalidate the corresponding result. At display time, the renderer also checks which edges need a grading strip against the detailed terrain. It runs the same calculation on demand when the result is missing or the conditions differ.

Start and stop generation coroutines through `RenderWorkScheduler`. Do not call Unity's `StopCoroutine` directly: it does not dispose nested work. Stop work when its owning GameObject is disabled or destroyed. Publish terrain tiles, place parcels, and take in building data ahead of other work because object detail depends on terrain and building generation waits for parcels and building data. Once a building body is ready, its ground panels and paving run at the same priority as other building bodies. Site decorations, pedestrians and ambient vehicles use the budget left over by normal generation. Build large decorations before smaller details. At each stage of site work, prioritize ready buildings closest to the camera. When a displayed building is rebuilt in more detail, its previous shape stays visible until the exterior is complete, so that exterior runs at the same priority as building bodies.

Road detail and building exteriors are generated for objects in view first. Objects out of view use only frames with budget left over after all visible work, including low-priority work, has run out. When the camera turns, the remaining work is reordered.

GPU instancing groups building and road parts that share a model into 256 m squares based on each part's position. Even while buildings stay unchanged, parts entering or leaving the visible area or switching draw LOD cause the affected groups to be rebuilt.

For modular buildings with parking, also consider the projected length of each object's longest side. On a reference screen 1,080 pixels high, skip objects below 8 pixels and restore them at 9 pixels or more. Retain their placements. For distant parked cars with opaque, solid-color parts, combine the colors into one texture per vehicle model and draw LOD.

Use all placements and original materials when the building or part is at Close, or when one meter spans at least 8 pixels at the reference height. When zooming out, keep this detail until one meter spans less than 7 pixels. Orthographic projection uses the height of the visible area.

Meshes from retired rendering objects are retained in an LRU with per-target and global limits derived from PC memory.

## Water rendering and depth offsets

The sea is a scene plane at absolute elevation zero. Lakes and rivers use the same `Custom/WaterLit` shader. Terrain tiles extend below sea level to represent the seabed, so zero-elevation terrain and sea can have identical depth. Shader depth offsets determine ordering and prevent flicker.

| Target | Shader | Equal-depth ordering |
| --- | --- | --- |
| Buildings, surface roads, and similar objects | `Custom/DepthOffsetLit`, `Custom/PathTriplanarLit`, and others | In front of terrain |
| Tunnel ceilings and walls | `Custom/PathTriplanarLit` | Start with the terrain offset and compensate for differences in surface slope so wall edges stay hidden even under shallow cover |
| Sea, lakes, rivers | `Custom/WaterLit` | In front of terrain, covering the bed |
| Resident terrain tiles | `Custom/DepthOffsetTerrainLit` | Behind surface objects and water |
| Overview land | `Custom/DepthOffsetSimpleLitFar` | Furthest behind |

This exposes shores along the terrain's zero-elevation contour. Replacing object or water materials with shaders lacking depth offsets causes distant Z-fighting.

## Road-marking LOD and image budget

Road-marking image resolution depends on screen size independently of road geometry LOD. Markings are baked into content-shared pages and retained within a fixed image budget. When insufficient, reduce resolution or omit complex markings. Marking-image readiness is not an initial-load completion condition.

