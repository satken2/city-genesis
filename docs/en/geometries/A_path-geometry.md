# A. Path geometry

This page defines path shape data and the conventions that give Unity and the core identical geometry. See [paths and nodes](../economics/03_paths-and-nodes.md) for categories and roles, and [path intersections](J_path-intersections.md) for crossings and connections.

## Coordinates and heights

Path points are `[x, y, z]` in meters. Y is **height relative to the reference surface**, not absolute elevation. The reference surface is the water surface over sea and lake water, and the ground elsewhere, including rivers. An anchor's Y (`start_point`, `end_point`, or waypoint `position`) is measured from the reference surface beneath that anchor. A control point's Y is measured from the reference surface beneath its owning anchor. Using the surface beneath the control point would introduce intermediate terrain relief into the curve and disagree with the saved shape. Over water, pier lengths and tunnel depths still use the ground at the bed as their reference.

One path can contain surface, elevated, and underground sections. Height editing uses settings such as `path_master.height_editable` and `min_height`. Distinguish anchor Y height settings from fill and excavation for surface roads.

## Curves and control points

Each pair of anchors is connected by a cubic Bézier curve. The four points are anchor i, its outgoing control (`start_control` or `control_out`), anchor i+1's incoming control (`end_control` or `control_in`), and anchor i+1. Paths with `curved` false connect anchors by straight lines without using controls.

Unity prefers saved controls. Previews and rendering use shared geometry calculations for missing controls and alignment with connecting paths. These rules must also remain consistent with the core; do not change only one side. Consult Unity's geometry and editing sources for the calculations.

## Terrain following (`follow_terrain`)

A span follows the reference surface only when both anchor Y values are zero and terrain following is enabled. Other spans interpolate anchors and controls converted to absolute elevations using their owning anchors' reference surfaces, ignoring intermediate terrain. Straight paths interpolate linearly between absolute endpoint elevations.

The path's `follow_terrain` controls this behavior; -1 means use `path_master.follow_terrain`. Non-following paths can form bridges over valleys or cuttings and tunnels through hills even with Y zero.

## Earthworks and design profiles

Surface-path fill and excavation are specified through `embankment_heights`: one height in meters per anchor, positive for fill and negative for cuts. Unity uses the retrieved terrain after earthworks without applying fill, excavation, or smoothing again during rendering.

A design profile (`station_grade_profile`) is a road-surface reference independent of terrain, with points `[x, absolute elevation, z]`. When rendering a path with a profile, it takes precedence over anchor relative heights and terrain; use the elevation at the horizontal projection onto the reference line. Use the retrieved shape without assuming uniformly spaced points.

For a path being laid, `grade_smoothness` (0 means unspecified) is the smoothness from which the core designs the fill and excavation of surface sections. Send the value returned by automatic placement (`POST /api/v1/paths/auto-route`) in the same way for validation, cost estimates, earthwork previews, and creation. A request that omits it is calculated with a profile that follows the terrain, so what is displayed would differ from the completed road.

## Length and occupancy

`length` is the straight-line start–end distance, or the anchor polyline length when `curved` is false, rather than curve length. `polygon` represents the path's horizontal occupancy for overlaps and interference. The road surface is drawn with master dimensions around the path line itself as the roadway center. A road widened on one side keeps its nodes in place and shifts its own centerline sideways, so its endpoint coordinates can differ from the connected node's coordinates within half the roadway width. Junction cuts, lanes, and connection snapping all use the path's own endpoints as their reference.

A runway path covers the whole site, including the grass. Its endpoints define the site centerline. With a parallel taxiway, the runway axis lies to the left in the direction of construction and the taxiway lies to the right. Terminals adjoin the right long edge. Without a taxiway, the runway axis coincides with the site centerline and terminals can adjoin either long edge. Markings, lights, airspace restrictions, noise and aircraft approaches use the runway axis as their reference.

The approach surfaces extending beyond the runway ends at the landing-strip width and the transitional surfaces rising from the outer edges of the landing strip and approach surfaces use the local design elevation of the runway. A circular horizontal surface centered on the midpoint of the runway axis also applies to nearby buildings. It uses the design elevation at the midpoint as its reference, and where higher terrain lies between the runway and a site, the limit is relaxed up to the highest terrain elevation along that line as terrain shielding. Where surfaces overlap, the lowest one sets the upper limit for buildings. Airport facilities that require a runway connection are exempt from airspace limits. Terrain checks during runway placement use only the approach and transitional surfaces with a narrower landing-strip width than building restrictions.

A runway follows the design profile joining the absolute elevations of its endpoints, regardless of the terrain between them. Grading covers the full width of the site, including the grass. Rendering uses the same profile even when an endpoint lies outside the resident cells. Forest exclusion also covers the full width.

Terminal frontage is the length of the parcel boundary projected onto the long edge of the site within the allowed distance. Only the portion of an angled edge within that distance counts. Separate intervals are measured independently. Both fences open along the shared frontage. A paved connection runs from its midpoint to the parallel taxiway or, if there is none, directly to the runway. The parallel taxiway joins the runway at both ends, with diagonal exits in between where length permits.

## Valid shapes

Unity editing uses master constraints on curves, gradients, heights, and similar properties to aid interaction. Final eligibility follows core validation results. See [path intersections](J_path-intersections.md) for validation and preview responsibilities and [terrain](D_terrain.md) for city bounds.
