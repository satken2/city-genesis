# Path intersections

This page explains crossings and connections, and how to handle Unity placement previews and core validation results. See [path geometry](A_path-geometry.md) for shape data and [road meshes](G_road-meshes.md) for rendering assembly.

## Crossings and connections

The road network is a graph of nodes and paths. Lines crossing in plan are distinct from traversable connections. Unity uses the retrieved node–path relationships rather than reconstructing connections from visual overlap. Planned and under-construction paths do not necessarily have the same connection information as the completed road network.

A level crossing connects at the same height, as at road intersections and railway crossings. A grade-separated crossing passes independently at different heights. Overlapping passage space is treated as placement interference. When two roads meet at the same elevation, the overlap of their widths that extends continuously from the connection is part of the intersection. On a slope, the road surface can be at a different elevation at the shoulder than at the connection.

Infrastructure, station buildings, and other path types have different connection meanings, so road intersection rendering does not apply to every path.

Infrastructure path endpoints may have Y values different from their connected nodes. Adding visual connection equipment does not change the saved endpoint heights or connections.

## Shared geometry in Unity previews

Placement snapping and interference displays follow the same coordinate and height conventions as saved shapes. In particular, do not compare road-surface heights using only interpolated relative Y for sections that do not follow terrain. Anchors use different reference surfaces, so absolute elevation at the crossing is required. Passage-space height comes from master `height`; use shared geometry calculations for checks.

Rail connections require previews to account for height and tangent alignment as well as position. Paths crossing water require ground and water surfaces to be distinguished. Consult Unity's editing sources, shared geometry calculations, and shared constants for these interaction aids and their tolerances rather than defining separate rules per screen.

Crossing water and placing an anchor over water have separate requirements. Whether an anchor can be placed over water follows `over_water_allowed` in the master data. A bridge span between anchors on opposite banks is checked using the deck elevation. Both are conditions for starting construction: a plan that is not on land can still be placed with an undecided start date (Pending Construction). This lets players place a plan over the sea first, reclaim the land around it, and set the start date once it is on land. `pending_placeable` in the validation response indicates this case, and new paths are then confirmed as Pending Construction. Unity only marks the sections over water; it does not reject anchor positions.

## Handling validation results

Unity checks are estimates during interaction; final eligibility follows the core response. `POST /api/v1/paths/validate` returns validation results without changing the city. Reflect API results even when the local preview shows no problem, since violations involving quays and other constraints may still be returned.

Display connection-shape violations in `junction_violations` separately from occupancy interference in `colliding_path_ids`. Connection-violation positions are `[x, absolute surface elevation, z]`, unlike the relative heights in saved paths. Interpret IDs for water, land, and other violations according to their response target type, rather than treating them as path IDs. Consult the API reference for the field inventory.

For grids and similar layouts, use the path list returned by `POST /api/v1/paths/layout` as input to validation and confirmation. The front end does not recreate the layout using separate rules. Follow [IPC](../programs/ipc.md) for preview, confirmation, and result-retrieval responsibilities.
