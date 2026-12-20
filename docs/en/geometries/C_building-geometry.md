# C. Building geometry

Building rendering uses the `polygon` returned by the core as the horizontal footprint. Placement previews also receive footprints from the API. The front end does not regenerate the footprint; it combines it with rendering inputs such as floor counts and floor heights. See [agents](../economics/02_agents.md) for the economic meaning of buildings.

## Footprints received by the front end

`polygon` is a counterclockwise sequence of XZ vertices relative to `center_point`, normally contained in the parcel. Edge 0→1 defines the building front for entrances and prebuilt-part orientation ([building meshes](F_building-meshes.md)). Footprints need not have right angles or four vertices: L-shapes, trapezoids, and parcel-shaped polygons are possible. See [land geometry](B_land-geometry.md) for parcel shape data.

In the construction panel, the player can also draw the footprint of a building placed on a parcel. The front end sends the drawn vertices to the core in the same relative coordinates, and the core validates them and returns a `polygon` whose vertex order follows the convention above. Render this `polygon`, not the drawn vertices.

An airport terminal faces away from the runway site adjoining its parcel. Unity places the passenger drop-off area in front and the apron behind the terminal. Where the runway has a parallel taxiway, the apron faces the taxiway. The parcel’s street frontage stays unchanged.

For automatic placement, the core shifts the building to leave a continuous area accessible to cars from the street, provided the footprint area stays the same. This applies to apartment buildings, apartment buildings with shops, high-rise housing, luxury condominiums, office buildings with shops, office buildings with shops and housing, and large office buildings. The preview shows this position. Player-drawn footprints are exempt, and changing only the floor count leaves the building in place.

The same area and preview rules apply to commercial buildings, business hotels, and shopping malls. The preferred location of parking depends on the use of the building.

- For the office buildings above, commercial buildings, and business hotels, the core first tries to fit parking behind the building with a driveway along one side. If space is limited, it tries the side and then the front. Business hotels leave room for vehicles to reach the covered drop-off area.
- Shopping malls favor a large front parking lot. Where space permits, a driveway runs past the garden center on the side to the rooftop ramp at the back.
- Small office buildings and small shops use `SHAPE_SETBACK` to sit toward the rear of the site, leaving the front yard for parking.

## Facilities with fixed building dimensions

The stadium (1093) has a rectangular `polygon` measuring 300 m across the front and 240 m deep, centered on the parcel. It can occupy a polygonal parcel when an orientation fits on the graded site. The space available for the grounds does not affect the dimensions of the building.

In direct placement, the player can change site width and depth for facilities in `DIRECT_SITE_MARGIN_MAP` even with `resizable=false`. The initial site adds the specified margin on each side. For the stadium, a 30 m margin gives a 360 × 300 m site. In `preview-direct`, `width`, `depth`, and `resizable` describe site dimensions and whether they can change. The `polygon` and `area` fields describe the building footprint and its area.

## Shape categories (`building_shape`)

Master `building_shape` describes the footprint category, separately from `model_type`, which describes mesh assembly. `SHAPE_FULL` uses the entire parcel as its footprint and also affects Unity rendering ([building mesh methods](F1_building-mesh-methods.md)). Do not infer a specific footprint from the category; use the returned `polygon` for every category.
