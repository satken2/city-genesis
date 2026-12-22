# Material resolution

These conventions assign material instances to generated faces. [Building](F_building-meshes.md), [road](G_road-meshes.md), [track](N_track-meshes.md), and [station building](Q_station-building-meshes.md) generators share them. See [material sharing](P_material-sharing.md) for names and shared instances across models.

## Material sources

Modeled components use their prefab materials. Generated surfaces, including roofs, ground panels, gables, quays, and open spaces, take materials from reference parts such as `ceil`, `floor`, `generic-wall`, and `site_*`.

Common faces independent of parts use shared materials looked up by name: default `BuildingMaterial`, foundation concrete `COMMON_CONCRETE`, construction site `ConstructionMaterial` (for buildings; `ConstructionDirt` takes precedence when present) and `ConstructionPathDirt` (for paths), and collapse rubble and sand `CollapsedRubble` and `CollapsedSand`, and rebar of broken columns `CollapsedRebar`. `BuildingMaterial` is the final fallback, so building meshes never lack a material. A material looked up by name comes from the asset pack when it has one with that name, and otherwise from directly under `Assets/Resources/` ([asset packs](X_asset-packs.md)).

Ground panels alone may be omitted. They apply only to buildings with master `draw_floor`; if no `floor` part exists, omit the panel instead of using a default material. This avoids unnecessary slabs under tile-based facilities. Station building exclusive-area ground follows the same `floor` availability rule.

## Buildings and paths

When combining meshes, buildings use the first material instance found for each name and shader pair. Faces using the same instance are grouped to reduce draw calls. At render time, buildings generally share one depth-offset copy per original material. Exterior parts drawn separately keep their original materials.

Ground panels and paved areas use the same surface materials even when drawn separately from the building. Both `PATH_ASPHALT` and `BD_ASPHALT_FLOOR` use a building-specific copy of the road's `PATH_ASPHALT` with the same road surface shader, color and texture scale. The copy omits road markings. The lot draws its own stall lines. Lawns use the named material `BD_GRASS`. Both surfaces project color and normal maps in world space so the textures stay continuous across faces split to follow the terrain.

The triplanar shader applies its own depth offset, so faces merged into the building mesh keep that shader. At metal mines and ore stations, gravel appears at the same scale on terrain-following lots and prebuilt meshes even when their UV scales differ. The shader projects gravel onto level surfaces and exposed rock onto steep slopes.

At Close, parks, sports parks, and beach resorts copy `BD_GRASS` and `PATH_CONCRETE` for their ground surfaces. Faces with the same source material and surface type share a copy, which is released when the city changes. The second UV set controls blending with the ground beneath path and lawn edges. Night lighting on sports fields continues to use the fifth UV set.

Trees embedded in buildings keep their shared `CityGenesis/Foliage` leaf materials. The shader uses vertex color alpha to identify leaf cards and the cutout texture to shape both the leaves and their shadows. When combining prebuilt buildings that include foliage, Unity also preserves the normals authored to follow the curvature of the canopy.

Paths always use a shared pool keyed by material name. A same-named material looked up by name takes precedence. Otherwise the pool clones the part material and shifts render order one step later to avoid Z-fighting, sharing one instance per name. Intersection and sidewalk joins also use this pool instead of prefab materials directly.

Path master `body_material` names the variant's representative surface material under `Assets/Resources/`, used by model-free faces such as intersection asphalt and far strips.

A path's paint material `PATH_PAINT` is replaced with a copy painted in the path's color (API `color`: the path's own color, otherwise the variant's default color), sharing one instance per color. Which parts are painted is decided by the parts of the model that use this material name. Variants that use no color keep the model's own color.

A building model's city flag and emblem materials `SLOT_CITY_FLAG` and `SLOT_CITY_EMBLEM` are replaced with materials showing the city's flag and emblem images (API `/city/insignia/{flag|emblem}`), one instance shared by all buildings. Where they appear is decided by the parts of the model that use these material names, and the image fits within the UV 0–1 frame of those parts. Cities without an image draw nothing there.

A building model's materials whose names start with `SLOT_COLOR1` or `SLOT_COLOR2` are replaced with copies painted in the building's color 1 or color 2 (API `color1` / `color2`), one instance shared per source material and color. Which parts take which color is decided by the parts of the model that use these material names. The colors are among the building's appearance values: they are drawn from the shared constants' palettes when the building is created, and the player can change them. Buildings without colors keep the model's own colors. Parts drawn apart from the building's mesh, such as ground panels and scatter parts, are not painted.

Building materials whose names contain `WINDOW` or `GLASS` are treated as window glass. During the day at [Standard or High quality](Y_effects-and-building-animations.md) with detailed models enabled, reflections of the city and sky get stronger at grazing angles. Homes show curtains behind the glass, while offices and commercial buildings show blinds. The building and the position on the wall determine their color and how far they open, independently of occupancy or power. At night, occupancy or utilization determines how many lights are on, by window in homes and resorts and by section of each floor in offices. Homes use warm lighting, resort hotels, beach cottages and beach cafés use warm yellow lighting, and offices and other commercial buildings use white lighting. Tint and brightness vary by building and room. Distant residential, office and commercial models without windows use simplified window patterns on their walls. The fifth UV channel (`TEXCOORD4`) of a building mesh stores the position on the wall or roof and the number used to look up the building’s own values: occupancy or utilization, power, wear, and how unsafe the area is. All of them change without raising the geometry version, so city data synchronization writes them to a shared texture. Distant mesh batches keep the number, so a change in these values never rebuilds a mesh.

Walls and roofs fade and get dirtier as durability falls, and ground-floor walls in unsafe parcels carry graffiti. Both change the surface color before lighting, so they work the same way on patterned and recolored surfaces. `Assets/Shaders/BuildingWear.hlsl` defines the layout of the values and the codes for each kind of surface.

A building’s `has_power` flag indicates whether the building itself received electricity in the latest epoch, including free supply. Without power, windows, red rooftop beacons, park lamps, site lamps around buildings, stadium lights and playing surfaces go dark regardless of occupancy. Road streetlights, vehicle headlights and temporary construction lights operate independently of building power.

On lit surfaces in sports parks and stadiums, the same fifth UV channel stores nighttime brightness. This lets the field light up even when it shares its grass material with the grounds outside the stadium. Airport terminal signs use the same mechanism on `BD_LABEL_ATLAS` to light up at night whenever the building has power, regardless of utilization. Interior lighting applies only to `MAT_GLASS_CURTAIN`, leaving decorative roof glazing and service vehicle windows unlit.

The minimum height for rooftop aircraft warning lights is a night view setting saved with each city. It has no effect on the economy. Building height excludes rooftop equipment. When the threshold changes, Unity updates only buildings that gain or lose beacons and applies the same rule when switching levels of detail. On powered buildings the red beacons blink at night at the same rate as the crane lights, regardless of occupancy.

Streetlights, floodlights, headlights, red beacons and runway lights use GPU instancing to draw points of light. Runway lights show the runway's shape from afar, so distance never hides them. Lights on wind turbines, suspension bridge towers and airplane wingtips emit white flashes by day and night. They keep a minimum screen diameter so the bright core remains visible from afar. They use the traffic clock and work independently of building power and the height threshold for rooftop beacons. Streetlights along roads, in parks and on building sites, as well as floodlights in sports parks and on construction sites, use camera depth to project light onto the ground. Within the pool of light from a road streetlight, a faint reflection appears at the base of walls facing the lit pavement. Construction sites distinguish the white light source from the colour reflected by the soil. A texture shared with dirt roads supplies the slopes and shading of small stones. At the edges of machinery and fences, the shader avoids calculating the ground normal across large depth gaps. Headlights appear as points of light at the lamp positions of moving road vehicles and transit buses. They stay off on parked vehicles and cast no light onto the road ([weather and lighting](U_weather-and-lighting.md)).

At station entrances, only the material assigned to the station name face of the pooled `BD_LABEL_ATLAS` is cloned per entrance. Identical station names share an image, which also supplies the emission map. Windows using `MAT_GLASS_CURTAIN` retain the shading of the glass texture when lit.

New generators should follow one of these two approaches rather than adding independent resource loading or `new Material` calls.

## Replacement after generation

Hover, planned or construction state colors, district colors, and heatmaps are applied afterward by visual-mode components replacing renderer materials and restoring them when the mode ends ([Unity visual modes](../programs/unity-visual-modes.md)). Materials resolved here define the ordinary appearance. Building scatter parts and the roadside equipment of paths shown in the city are not part of their owner's renderers, so they are not replaced: they keep their ordinary appearance and follow only the owner's visibility ([building meshes](F_building-meshes.md), [road meshes](G_road-meshes.md)).

