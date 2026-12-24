# Backend data loading

Unity renders city data from the core's HTTP API within resident cells. It keeps a whole-city copy (`CityDataCache`) of buildings, roads, nodes, parcels, props, and ordinary-car travel times, and draws resident ranges from that copy. Terrain tiles are also built locally from core elevations ([terrain](D_terrain.md)). Camera movement therefore never queries the core, and the camera can explore the city while an epoch runs. `CellDataLoader` owns load triggers and ordering; `TerrainManager` publishes terrain tiles; each `*Manager` owns its data and rendering lifetimes. See [LOD](E_lod.md) for residency and quality and [terrain](D_terrain.md) for formats.

Streets, internal nodes, individual lots and homes in a suburban residential block have positive IDs and use the same lists and incremental updates as other map objects. Each home references its lot, and each lot references its frontage road. The usual residential processes handle subdivision, home placement, grading and the rendering of gardens, fences, road edges and intersections.

`suburb_block_id` identifies the parent building that manages these objects as a group. Members cannot be edited individually. External roads can connect at shared entrance nodes. The economy uses the perimeter parcel and one parent building. The parent is the target for annexation, while the individual homes provide the geometry for rendering.

## Update triggers

| Trigger | Update |
| --- | --- |
| Camera movement or projection change | Draw resident-cell differences from the copy and retire departing cells |
| Epoch completion, the redraw during a computation (`epoch:redraw`), confirmed edits, `session:reload` | Synchronize the copy with the core, then mark resident ranges stale and redraw by diff |
| Confirmed building, parcels, or paths (`world:objects_committed`, `edit_path:finish`) | Fetch the confirmed objects by ID and draw them first, then synchronize as above |
| Diorama turn (`world:turn_passed`) | Synchronize as `session:reload` does, with no night or sunrise and without touching editing, driving, or display state |
| District detail save (`zone:updated`) | Reload that district only |
| Public facility rename (`building:renamed`) | Fetch that building only and update its name in the city copy and on its close-up nameplate |
| Station rename (`station:renamed`) | Fetch details for that station path and update the name in the city copy and on each entrance sign |
| Forced reload | Remove all rendering objects and reload |
| Session switch or game exit | Clear pending work and all data |

Requests are grouped into load batches; a new batch cancels the older one. Stale markers are set once synchronization finishes and cleared only after successful retrieval and application, allowing the next batch to inherit interrupted work. The copy synchronizes only at the triggers above, never on a timer. An epoch starts only after the copy matches the core. At session start and every `session:reload`, reload coastlines, lakes, rivers, and reclaimed land before parcels and buildings, which depend on quays and reclamation-band grounding.

## Retrieval and diff criteria

| Data | Retrieval unit | Redraw criterion |
| --- | --- | --- |
| Terrain | Original terrain and rewritten cells (resident tiles are built locally), citywide current elevation, background | Cell and citywide versions |
| Buildings, roads, nodes, parcels, props | Whole-city copy | Entity `version`, or placement and obstacle signatures for props, plus rendering-relevant shape, site, and terrain |
| Districts, interchanges/junctions, road names, resources | Citywide lists | `version` and content |
| Citywide overview buildings and roads | Citywide overview list | Content per terrain cell |

To synchronize the copy, receive every building, road, and parcel ID with its `version` and `state` from the sync lists, refetch only changed versions through the list APIs' ID query, and drop IDs absent from the sync lists. `state` is a fingerprint of the values that change without a `version` bump (utilization, land price, traffic, and similar); fetch those values as columns only for the objects whose fingerprint changed. Fingerprints are comparable only within one run of the core. While an epoch is being computed, values such as utilization restart from 0 and are recalculated, so synchronizations in between follow only `version` and keep showing the previous values until the synchronization after the computation. Travel times are fetched only for the roads refreshed by this synchronization. Nodes and props are taken whole each time. Until the first synchronization completes, ranges missing from the copy are fetched first through range lists, so the initial view appears before the whole city arrives. Rendering removes objects for IDs missing from a range only after reading the whole range. Data receipt and rendering completion are separate: retry interrupted generation even for the same data version. Alerts do not advance rendering versions and use a dedicated API ([notifications](../programs/notifications.md)). Alert-driven 3D effects use the same response and distinguish result generations by its epoch number. Random appearances and placements held in Unity survive redisplay of the same generation, but do not carry over to the next generation or another city.

## Terrain retrieval and publication

Build tiles separately from the display, replacing them only when complete. When only a small area changed, rewrite just that area of the displayed tile in one step. Either way, display, collider, grounding reference, and version switch together before `OnTerrainTileReady`. Tile-building lifetime follows cell residency and survives batch cancellation. Departing tiles remain hidden for reuse if their versions still match. Tiles for nearby nonresident cells are built ahead when idle.

Objects compare the terrain signature of the area whose heights they read (`TerrainManager.GetTerrainSignature`) against the value used during generation to decide whether to rebuild, rather than relying on notifications alone. The signature is built from the height contents of small blocks that divide each edited cell. When a distant part of the same cell changes and the cell version advances, objects whose own area kept its heights are not rebuilt.

## Dependent rendering order

1. Obtain terrain versions, citywide current elevation, and background, then establish resident cells. Tile retrieval and publication proceed concurrently from here.
2. Once the camera stops, fetch roads, districts, resources, and props. Fetch and apply parcels before buildings, because water-parcel buildings use parcel reference elevation. While moving, defer object retrieval and use the citywide overview. During the initial load only, object retrieval waits until the initial resident terrain tiles are published, avoiding immediate rebuilds of objects placed on provisional heights.
3. Start buildings and roads at Far on citywide elevation. Create detail only after their grounding or traversed resident tiles are published. Group building requests into rectangles and process cells in priority order based on the camera and its focus point. Start detail generation as each cell is processed and reserve time for it while the remaining cells arrive. Remove buildings absent from the results and switch the resident set only after all requested cells have been fetched successfully.
4. On each tile publication, managers adjust objects in and around that cell to the new terrain.

## Rendering lifetime and time budget

Generation and retirement progress within the shared [frame budget](E_lod.md). Departing roads and similar objects are hidden and retained, restoring when their rendering key matches. Buildings retain outlines nearby even after detail is retired. When regenerating a visible road, keep the old one visible until the new road is ready; when replacing a building's detail with new detail, keep the old building visible until the new one's ground panels and site decorations are complete, then swap them at once. Buildings detailed from a distant box or shown for the first time display their body first and add ground panels and site decorations progressively. A graphics setting turns building swaps and parts added later into a dithered cross-fade. Shaders drawing building surfaces take the dither; surfaces drawn by other shaders switch at the end of the cross-fade.

## Session switching

Stop camera-driven retrieval from `session:reset` until `session:reload`, while the core prepares the next city. Discard terrain, rendering caches, spatial indices, and pending loads per session. Matching version numbers in another city do not permit reuse. Master data, GENERAL_PARAMS, and the asset pack can differ per city, so reload them before redrawing after a city switch ([asset packs](X_asset-packs.md)).

## Initial-load completion

Unity sends `game:loaded` once the initial resident view's terrain, parcels, buildings, roads, districts, resources, and props are ready, along with citywide terrain and overview, and the saved camera has been restored. For buildings, wait for the body, the collision geometry needed to select the building and its site, and the ground and paving. Parked vehicles, planting, and other site decorations along with their additional collision geometry can continue loading after the player takes control. Aerial photography and the transition to interior mode wait for those jobs to finish. The initial load does not wait for detailed models across the entire city. During preparation, keep the camera used for LOD evaluation enabled while suppressing 3D scene rendering and input behind the opaque overlay, dedicating frame time to loading.

