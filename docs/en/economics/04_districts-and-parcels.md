# 4. Districts and parcels

## 4.1. Districts

Districts divide the city into units for aggregating economic activity and applying building regulations. A district consists of local road sides and the outer parcels of suburban residential blocks. Ordinary parcels belong to the district on their side of the adjoining road. Buildings and occupants inherit the parcel’s district. A road forms a boundary when its two sides belong to different districts.

Local roads and suburban residential blocks in the same district determine whether it is contiguous. A block can form a district on its own, and players can extend the district onto local roads at any of its entrances. Once the site is finalized, players can assign a district even before annexation. Internal streets and individual lots are excluded from district editing. Residents can use any entrance available to their mode of travel, regardless of district. Even when roads at different entrances belong to the same district, outside traffic cannot pass through the block.

When a completed road changes the city's layout, the districts around it are automatically split or merged into areas bounded by arterial roads. Only land under the same building regulations forms one district, so areas the player regulates differently are never mixed. A small district with changed regulations may extend onto neighboring land whose regulations are unchanged. A district's ID disappears when the district does, so a front end must not assume that an ID survives from turn to turn. A district whose shape the player has locked (`shape_locked`) changes only when road demolition cuts it apart.

To merge two neighboring districts, choose **Merge** in the district painting window. On the map, click the district to keep, then the district to absorb. A district consisting of a single suburban residential block can also be selected. Confirming the merge keeps the first district's name, color, and regulations and discards the second district's regulations. The first district stays selected so you can absorb another neighbor.

The map outline is derived from the roads and parcels in the district. Each district has a representative agent that obtains construction services for road building and maintenance, and a relocation agent that receives households and facilities awaiting premises.

## 4.2. Parcels

Parcels are units of land ownership and use. Every building occupies a parcel. Parcels have owners and land prices, and using private land for public works involves acquisition and compensation. Land prices reflect demand for the land and nearby rents.
Each parcel records whether private construction is allowed (`allow_private_construction`). A newly created parcel allows it, but once the parcel becomes the site of a public facility it no longer does, and it remains city land where no private building is built even after the facility is gone. The player can switch this per parcel.
Besides parcels the player creates, parcels are created along a street when it is completed. Each street holds a parcel area for each side (`left_lot_area`, `right_lot_area`; 0 means none), which the player chooses when laying it. Left and right are determined by the direction from the street's start to its end, and the values return to 0 once the parcels are created. The area is the size of a parcel when no street faces that side; where streets that create parcels face each other closely, they share the land between them, so the actual area varies with the spacing of the streets. Existing permanent parcels are left as they are, and the share of an opposite street that is not yet completed is kept free until that street is completed. While a street is being laid, the core returns the parcels it would receive if completed now, using the same calculation (`POST /paths/lot-preview`), so the frontend shows those outlines instead of reproducing the layout.

When permanent parcels exist nearby, automatic road expansion favors sites near them that share streets with developed blocks. If the city has several separate built-up areas, each candidate is evaluated using the distance to its nearest permanent parcel.

The coastline determines whether a parcel is land, shore, or water. Some onshore parcels are available for temporary use until the city expands. Buildings require compatible parcel types. Ports use shore parcels, and offshore structures use water parcels.

| Type | Constant | Meaning |
| --- | --- | --- |
| Land | `PARCEL_LAND` | Land onshore |
| Shore | `PARCEL_SHORE` | Land touching the coastline |
| Water | `PARCEL_WATER` | Sites for offshore structures |
| Temporary use | `PARCEL_TEMPORARY` | City land available until development |

When a street opens, the city lays out permanent parcels first, then creates temporary use parcels on nearby gently sloping land. These can also appear on a side where the permanent parcel area is set to 0. Temporary use parcels remain city-owned. They belong to a district but are excluded from the built-up area and average land price. While vacant before a building stands on them, they are treated as undeveloped and keep the forest. Buildings that stand on temporary use parcels can also stand on land parcels, and no other buildings can use temporary use parcels. In the standard master data, these are grain farms, fields, and ranches, which need a parcel of at least 500 m².

Automatic road expansion, permanent parcel creation, direct building placement, and grading treat temporary use parcels as vacant even when occupied. The new site takes the overlapping portion. If the remainder splits, the farm stays on the largest piece and its production capacity adjusts to the remaining area. Other pieces become vacant temporary use parcels, and narrow fragments left by trimming or splitting are absorbed into adjacent vacant temporary use parcels. Isolated pieces with no neighbor to merge into remain if they are large and wide enough to farm; other pieces cease to be parcels.

Ports stand only on shore parcels where the water in front of the quay reaches the depth the building requires.

See [land geometry](../geometries/B_land-geometry.md) for shapes and [buildings](05_buildings.md) for their relationship to buildings.

## 4.3. Regulations and location

Building regulations restrict building types, height, volume ratio, and building coverage. District regulations provide the baseline, with parcel-specific overrides. Regulations apply to new construction; changing them leaves existing buildings in place. On parcels in a runway's height restriction zone, the height limit drops to the zone's surface. The zone also limits buildings the city builds, and a runway cannot be placed where buildings or terrain rise above its surface.

Slopes, road access, and surrounding land uses affect how suitable a location is. Slopes increase construction burdens, while distance from roads increases travel and freight burdens.

The location multiplier (`agent_multiplier`) expresses how favorable factors such as natural resources and the living environment are for each use. For retail stores, the multiplier is 1. Households choose stores based on the price of their purchases and the cost of travel, and they favor stores on streets lined with shops that sell well. A shop that opens on a busy street gains orders more easily. Factories and offices also consider access for workers and the cost of transporting materials.

## 4.4. Earthworks

Earthworks are public projects that reshape terrain within an area selected by the player.

| Type | Purpose |
| --- | --- |
| Land grading | Cut and fill inland terrain to a target elevation |
| Land reclamation | Fill an area of sea to extend the land. An area not touching land becomes an island |

Earthworks create buildable land or new sites, but require funds and construction services.

Projects are represented by temporary public facilities and use the building construction system. The project area is reserved during construction and cannot be used for other construction or land edits. Road, rail, and runway plans that have not started construction may still overlap it; they start only after the earthworks finish. This lets players decide the area while seeing what will sit on it, such as reclaiming land around a runway placed over the sea. Terrain changes only on completion. Canceling leaves the terrain unchanged. Completed projects remove their temporary facilities and parcels so the land can be used again. See [budgets](15_budgets.md).

Grading changes relief; reclamation extends the coastline. Reclaimed land has quay walls along the sea (all around an island) and creates sites for roads, buildings, and port facilities. The finished terrain remains as the basis for subsequent development. See [terrain](../geometries/D_terrain.md) for geometry and rendering.

