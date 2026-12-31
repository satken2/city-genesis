# M. Terrain props

Forests, shrubs, rocks, and street objects are decoration, unrelated to costs or natural resources. The economic simulation reads only scattered tree regions: the parts that remain undeveloped count as nature in the living environment ([environment](../economics/13_environment.md)). The core saves placement definitions; Unity determines individual positions, grounding, visibility, and draw LOD.

## Saved data

Area scattering distributes objects using regions and density; individual placement stores one object per entry. Both have `prop_type` registered in `prop_master`. Scattering `region` uses only the coordinates portion of GeoJSON MultiPolygon, supporting holes and multiple parts. `density` is objects per hectare; `edge_fade_width` is boundary fading in meters, disabled at zero. Individually placed `y` is meters above ground.

Scattering stores no individual coordinates. Unity generates candidates from a world-origin-fixed grid and `seed`, producing identical positions, rotations, and scales regardless of camera position or load order.

## Overlap

Unity hides scattered candidates that overlap parcels or surface or elevated paths. When scattering on water is disabled (`allow_water` is false), Unity also excludes water areas and reduces density on land near the water's edge. The saved region stays intact, so removing an obstacle restores the same individuals. Intentional individual placements remain visible despite overlap.

Temporary use parcels (`PARCEL_TEMPORARY`) keep their forest while vacant (`usage_id` equals `VALUE_NONE`). Suburban residential blocks keep their forest until annexation, when the individual lots and streets become exclusion areas. The block's administrative perimeter parcel stays out of the exclusion areas even after annexation. The same rules apply to nearby trees and distant forests.

Unity builds parcel and path obstacles from the [whole-city copy](H_data-loading.md), skipping fully underground paths using `is_underground`. For paths with both exposed and buried sections, Unity locates portals using the same depth test as [road rendering](G_road-meshes.md). Only surface, elevated, and open-cut sections count as obstacles. Forests and grass remain above a tunnel through a mountain even when both ends of the path are at ground level.

Unity requests water areas with `include_water` on the prop request. Exclusion areas update when obstacles are added or removed or their shape-based `signature` changes.

Reflect added, changed, and removed placements using reloaded prop data. Distinguish updates to saved data from temporary hiding caused by obstacles. Adding, editing, and removing area scattering is limited to scenario editing mode; normal play allows placing and removing individual placements only.

## Rendering

Forest trees, street trees and trees on building lots and in gardens share the same leaf shading and cutout rules. At Normal and Close detail, broadleaf trees and conifers use crossed cards textured with leafy twigs. Palms use cards curved along each frond. The foliage material renders both sides and applies the same cutout to colour, depth and shadows. Far models retain the silhouettes of branch clusters or fronds without cutouts. The shader supplies fine variations in brightness.

GPU-scattered trees use position and rotation to vary height and spread within their placement bounds. The trunk, leaves, Normal and Far models, and shadows share the same scale. Placement points and exclusion tests stay unchanged.

GPU-scattered conifers and broadleaf trees switch shadow rendering independently of model detail. Nearby trees cast shadows in batches per subarea. With increasing distance, the terrain gradually takes over the shading using forest coverage and the direction of sunlight. This shading appears in gaps between trees even while the trees are still drawn in 3D.

`PropManager` subdivides resident terrain cells and creates candidates, exclusions, and rendering batches per subarea. Except for near-only types (grass), `ForestRenderer` scatters area placements on the GPU using the same grid and `seed`. GPU-placed points are gathered into one buffer per terrain cell and scatter; Far models are drawn per that unit, and Normal models per subarea within the switching distance. Neither creates GameObjects or Colliders per prop. Shared models use GPU instancing. The Normal range for trees uses the base distance for the [quality level](Y_effects-and-building-animations.md) multiplied by the Far model distance setting. Individually placed and CPU-scattered trees use different thresholds when approaching and receding to prevent flicker. GPU-rendered forests choose the Normal or Far model for each tree by camera distance. During fast movement, trees use Normal if they were close to the camera when movement began and are still close. Trees that come into range during the move switch to Normal once the camera slows down.

Grass candidates are generated when the ground at the horizontally closest point in the subarea lies within the 3D residency range. Fast motion suspends grass generation. CPU-placed props use screen coverage for Close and physical distance for Normal, Far, and Hidden. `PropRenderModel` measures the Normal model for placement and loads a dedicated `_close` model on first use. Scattered building parts and roadside equipment share this loading behavior.

Scatter previews and bulldozer selection in scenario editing mode reproduce the same candidates, preserving positions across confirmation. See [LOD](E_lod.md).

## Model names

Models live in `Assets/Models/Props/`; originals are in `blender/props.blend`.

| Name | Role |
| --- | --- |
| `{prop_type}` | Ordinary model, sufficient on its own |
| `{prop_type}_close`, `{prop_type}_far` | Optional Close and Far models; Unity simplifies the ordinary model if Far is absent |
| `construction_*`, `traffic_signal_*`, `bus_stop`, `ambient_*`, `pedestrian_*` | Fixed names consumed by rendering for construction vehicles, signals, stops, [ambient vehicles](V_ambient-vehicles.md), and [pedestrians](W_pedestrian-rendering.md); not registered in `prop_master` |

To allow manual placement of vehicles and similar objects, export the same geometry under numeric-ID aliases registered in `prop_master`. Moving-vehicle aliases share geometry with [vehicle rendering](O_vehicle-rendering.md) models.

The sign face materials `PROP_SIGN_BLUE` and `PROP_SIGN_GREEN` (guide signs) and `PROP_BILLBOARD` (roadside billboards) are read by name by the rendering code. When an individually placed sign is drawn at close range, Unity paints that face with an image made from the city data it already holds for drawing (district and firm names), without asking the core. Signs whose content cannot be decided, and all signs while the graphics setting is off, keep the model's image.

## Scenarios

Scenarios contain initial placement; imported elevation files do not. The terrain editor passes received props back unchanged ([terrain](D_terrain.md)). The scenario terrain API returns scattering as the outer ring of the largest part only, so saving through the terrain editor replaces regions containing holes or multiple parts with that shape.

