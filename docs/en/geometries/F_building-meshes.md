# Building meshes

Unity assembles FBX parts using core-provided footprints, floor counts, and appearance values. Master `agent_master.model_type` selects assembly independently of [footprint shape](C_building-geometry.md). This page defines shared conventions; [building mesh methods](F1_building-mesh-methods.md) covers individual methods and construction or collapse rendering.

## Inputs

Vertex ordering and frontage follow [building geometry](C_building-geometry.md). Buildings are grounded at terrain elevation at `center_point`, except water-parcel buildings at sea level. Floor heights follow the master's `height_per_floor` grid. Fences, ground panels, and other site decorations follow parcel geometry rather than the building footprint, and fences stand on a line drawn slightly inside the parcel boundary. The site entry is where the line through the middle of the footprint's front edge, perpendicular to the front, meets this fence line just inside the parcel boundary: the fence opens there, a gate stands there, and a walkway runs from the front to it. Scatter parts avoid both the footprint and this walkway (ground assets, which have no body, also place them over the footprint). `visual_variant` selects appearance; `visual_variant2` seeds variation such as rooftop or scattered-part placement. Identical values produce identical appearance.

The core grades the site when construction starts ([Terrain](D_terrain.md)), so buildings normally stand on level ground. On a graded site, site decoration and the ground panel lie horizontally on level ground. Where an entire parcel edge is level with the site, the grounds extend to that edge even if a transition strip was reserved there. This applies with or without road access. Where the elevation differs, the ground panel stops at the inner edge of the strip and steep steps get a retaining wall. The wall is made of flat faces joining the ground at the edge to the level ground; it stands in front of the terrain instead of tracing its small bumps. Gentle parts stay as ground. On sites that are not graded, modular building bodies are horizontal. Concrete foundations fill downhill gaps on slopes, while site decoration and the ground panel covering the whole parcel follow terrain. The ground panel merges gentle ground into large faces and keeps the terrain's own resolution only where the ground is uneven, such as cut slopes and benches. It coincides with the terrain on close-up buildings and otherwise allows a slight gap to use fewer faces. Its UVs come from the horizontal position on the site and repeat every 10 m. Ground panels are built after the building body as low-priority work. Entrances and exterior stairs stay inside the footprint, setting back the main body as needed. The footprint therefore includes projecting parts.

Completed modular buildings reuse assembled walls and corners when the footprint vertex sequence, floor count, floor height, building shape, model type, exterior variant, and draw LOD match. When the direction of the sea determines the walls, the wall assignments must also match for every edge. Retain only recurring shapes, up to 64 MiB in total, and evict the least recently used first. Terrain-fitting foundations, rooftop prop placement, and window lighting remain specific to each building.

For modular buildings with parking, create the body and a selectable surface for the site first. On platforms with thread support, a worker computes the paths, parking spaces, and planting layout and triangulates planar surfaces such as paving and curbs. The main thread fits the ground and paving to the terrain, then registers objects whose longest side measures at least 2 m, followed by smaller items. Add collision geometry for planting and other fixtures to the building in one pass. Construction plan previews generate the entire site in one pass.

Site layouts based on part dimensions are cached per building. Normal and Close share a layout when their inputs match, even while computation is in progress. Evict the least recently used entry when the cache exceeds 1,024 entries. Clear the cache when switching cities.

## Part locations and names

FBX files live at `Assets/Models/Buildings/{prefix}/{number}/{part}.fbx`, with matching relative wrapper-prefab paths under `Assets/Resources/Models/Buildings/` ([material sharing](P_material-sharing.md)). Select the first available prefix: landmark `landmark-{model_prefix}`, variant-specific `a{variant}`, or building-type shared `b{bd_type}`. `Resources/Config/agent_model_config.yaml` lists landmark and variant folders. Cities using an asset pack search this order in the pack first ([asset packs](X_asset-packs.md)). Parts shared by all buildings live in `Buildings/common/`.

| Part name | Role |
| --- | --- |
| `{level}-{type}{n}` | Modular exterior: levels `base`, `mid`, `top`, and site `fence`; types `w` for walls, `c` for corners, `stair` for exterior stairs. Position n refers to the edge starting at vertex n−1 for walls and stairs, or vertex n−1 for corners. Position 1 is the front |
| `roofprop` / `entrance` / `interior-floor` | Rooftop structures, entrances, and floor slabs |
| `ceil` / `floor` / `generic-wall` | Supply [materials](R_material-resolution.md) for roofs, ground panels, and gable walls. `ceil` can also specify the dimensions of a [flat roof's steel frame](F1_building-mesh-methods.md#modular-buildings) |
| `gate` / `trail` | Gate at the site entry and walkway from the front to the entry |
| `lane` | Lane leading into a parcel of huts from the street |
| `tile` / `scatter{n}` / `scatter-single{n}` | Ground tiles and plants, vehicles, or materials scattered over the vacant site (`scatter-single` at most once per building) |
| `fill{n}` | Fill parts, such as shacks, covering the whole site |
| `base-prebuilt` / `mid-prebuilt` / `top-prebuilt` | Prebuilt tiers; mashup wings use names such as `mashup-{model_prefix}-base-prebuilt` |
| `port_*` / `yard_*` / `site_*` | Port, depot, open-space, utility-plant, hospital, fire-station, police-station, open-pit, quarry, gas-station, hut, farm, connected-works, and building parking-lot parts |
| `scaffold-*` / `frame-*` / `crane-*` / `city-crane-*` / `earth-scatter{n}` / `hoarding-wall` / `pile-driver` / `construction-prebuilt` / `demo-*` / `excavator` | Construction and demolition sites |
| `far` / `mashup-{model_prefix}-far` / `site_{name}_far` / `port_{name}_far` | Far models for whole buildings, individual wings, individual utility-plant, open-pit, quarry, gas-station, and connected-works units, individual buildings at hospitals, fire stations and police stations, individual huts and farm houses, or a port's facility, cranes, and cargo |
| `{part}_close` | Close-up model |
| `road_access_{type}_{identifier}` | Empty model objects marking road-access frontages |
| Names starting with `rotor` | Child meshes in a model that spin with the utilization of an operating building (wind turbine blades) |
| Names starting with `smoke` | Empty model objects marking outlets that emit smoke with the utilization of an operating building |
| Names starting with `lamp_` | Empty model objects marking the light sources of site lamps that light up at night |
| `crowd_walk` / `crowd_queue` / `crowd_stand` (optionally followed by `_{set}`) | Empty model objects marking lines where people walk back and forth, queue with the head at `a`, or stand, in numbers that follow the operation rate (children `a` and `b` are the ends). `{set}` is the look of the people ([pedestrian rendering](W_pedestrian-rendering.md)); without it they are ordinary |
| `crowd_visitor_{set}` | Empty model objects marking the share of pedestrians coming and going at the building who have the `{set}` look (the uniform scale is the share) |

## Appearance variants and fallback

`{number}` is a folder for one appearance model. A building picks one number from the model table of its prefix folder and `visual_variant` ([asset packs](X_asset-packs.md)). Parts come from the largest folder at or below that number that contains the part, and the building-type shared folder (`b{bd_type}`) is searched with the same number. Modular buildings choose one folder for the whole building based on `mid-w1` (ground assets, which have no walls, use the selected number); other methods choose per part, except depots, which always use `0`. Prebuilt buildings also look up each tier by the selected number, but site decorations such as fences and gates come from folder `0` whichever appearance is drawn. A farm's appearances are different sites, so a farm uses only the parts in the folder of the selected number.

For missing walls and corners, search the same folder in this order: position 1 at the same level, the same position at `mid`, then `mid` position 1. Omit corners if none exists. Fences search only down to position 1 and never substitute building walls or corners. `floor` and construction parts also search `common`. Buildings with nothing renderable use a white extruded-footprint box to show location.

## Draw LOD

Close prefers `{part}_close` in the selected folder and falls back to the ordinary part. On a Close building body, faces with the `BD_CONCRETE` material are drawn with the shared path concrete `PATH_CONCRETE` (a texture projected in world space), tinted to the original material's color. Folder selection always depends on ordinary-part availability, regardless of LOD. Buildings with fill parts and beach resorts keep their site layout at Far. Wind turbines use a stationary Far model at the same origin and scale as the Normal model. For other buildings, Far stretches one far model to the building envelope, or each wing for mashups and open pits, falling back to boxes. Buildings that draw their site's ground (open spaces, facility sites, and ground assets) lay that ground (floor and crops) on the terrain at Far too and put their far models on it. Since they are mostly ground from afar, they never fall back to boxes. At Far, construction sites show progress on a layer of dirt. Demolition uses a low box, and collapse uses one plate over the area the debris covers. See [LOD](E_lod.md) and [data loading](H_data-loading.md) for retention, reuse, and waiting for terrain.

Scatter parts (`scatter{n}` and `scatter-single{n}`) and fill parts (`fill{n}`) are not built into the building mesh. Like [terrain props](M_terrain-props.md), their shared models are drawn with GPU instancing across buildings. Their draw LOD is selected per part with the terrain-prop rules, including the handling of `_close` and `_far`. Only the parts of a building drawn at close-up switch to close-up together with the building. Generation that creates no shown building object, such as plan previews, includes them in the single mesh.

Fill parts are placed one per cell of a grid fixed to world coordinates, with their position within the cell, orientation, and size varied as terrain props are, and those that do not fit inside the site are dropped. Neighboring parts may overlap. Each part's position, orientation, size, and kind depend only on the cell's index, so when the site's shape changes from epoch to epoch, parts in the cells that remain stay where they were. A slum also has `fringe_polygon`, a drawn range that affects only its look and may reach beyond its parcel. The drawn range coincides with the parcel where the slum was stopped by other parcels, paths, and the like, and extends beyond the parcel only where nothing blocks it. Fill parts are also placed in the drawn range outside the parcel, thinning out from the parcel's edge toward the edge of the drawn range. Buildings with fill parts do not stretch a far model even at Far: they draw the ground panel and fill parts, leaving the distant look to each part's draw LOD.

## Public facility nameplates

At close range, the building's current name appears in the nameplate cells of `BD_LABEL_ATLAS`. UVs identify the nameplate faces even when they share a material with directional signs. A rename leaves the building geometry unchanged, so updates to the [city copy](H_data-loading.md) replace only the nameplate. Text generation does not delay initial display. The model's original image remains visible while text is pending or if it cannot be drawn.

Airport terminals use extruded letters made from the outlines of the rendered text. On terminals of any height, they stand on the main roof directly above the front entrance. The lettering stays level while each support follows the height and overhang of the roof. Once the letters are ready, they replace the airport name board and its supports. The letter faces light up at night when the building has power. If extrusion fails, the flat nameplate remains in place. Departure, arrival and gate signs stay unchanged.

## Closed buildings

A building that has stopped operating (`STATUS_PAUSED`) has no model of its own. Rules shared by every building give it a closed look: sign materials such as `BD_SIGN_ATLAS` become blank, ground-floor glass is drawn as lowered shutters except on homes, and weeds grow over the open parts of the site. Farm fields turn to grass. A model whose sign lettering uses some other material keeps its lettering when it closes (`ClosedBuildingLook`).

## Road-access frontages

Facilities can provide entrances to which road rendering blends paving ([road meshes](G_road-meshes.md)). Frontages come from markers in prebuilt and port models or station-rotary layout plans. They exist only for active, paused, or scheduled-for-demolition buildings and do not depend on draw LOD.

