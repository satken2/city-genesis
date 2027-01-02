# Building mesh methods

`model_type` selects assembly. Construction, demolition, and collapse states take precedence and render sites or rubble instead of completed buildings. See [building meshes](F_building-meshes.md) for common inputs, naming, appearance variants, and draw LOD.

## Modular buildings

Ordinary buildings place wall and corner parts around each floor's footprint. Site decoration, rooftop structures, entrances, exterior stairs, and foundations are shared; the four methods differ in roofs.

| model_type | Roof |
| --- | --- |
| `MODEL_MODULAR_FLAT` | Flat |
| `MODEL_MODULAR_HOUSE` | Hipped, pitched roof |
| `MODEL_MODULAR_GABLE` | Two slopes and gable walls |
| `MODEL_MODULAR_SHED` | A thin single slope and gable walls |

Roofs are generated without shape parts, taking surface material from `ceil` and windowless gable material from `generic-wall`. Roof rise scales with floor height, preventing taller buildings from receiving disproportionately large roofs. `interior-floor`, if present, supplies each floor and doubles as the rooftop for flat roofs. When `building_shape` is `SHAPE_FULL`, footprints filling their parcels ([building geometry](C_building-geometry.md)) render one top-floor layer of walls and corners with roof and rooftop structures.

Pitched roofs use real-world distances along the roof surface for UVs, with U parallel to the eaves and V along the slope. Detached houses and small factories use the same [Color 2 material](R_material-resolution.md) for `ceil` and the roof of the distant model, which keeps the material's own color. A grayscale texture preserves the sheet-metal seams and variations in tone when a color is set.

Generated flat roofs use the first material in `ceil` for the roof surface, with UVs aligned to the front edge at real-world scale. When the second material supplies a low parapet, the generator raises the waterproof membrane and the equipment on it by the thickness of the roof finish to prevent flickering where the membrane overlaps the tops of walls and corners.

Specifying `MAT_ROOF_TRACK` in the second slot allows a steel frame and window-cleaning rails inside the top-floor parapet. The vertical distance between the centers of the two faces of `ceil` sets the height from the waterproof membrane to the tops of the beams. The horizontal distance sets the rail setback from the perimeter. The spaces between beams stay open, with service platforms only where needed.

An exterior that supports the frame and includes a service platform in its own `roofprop` uses both parts at any floor count. Other compatible exteriors replace their usual rooftop structure with the shared `common/roofprop` and frame only on high-rise buildings. If the frame does not fit the footprint, the building keeps its usual rooftop.

`roofprop` sits on the beams when a frame is present and on the roof surface otherwise. Equipment (`MAT_ROOF_EQUIPMENT`), rooftop access (`MAT_ROOF_ACCESS`), and service platforms (`MAT_ROOF_GRATING`) must fit together inside the parapet or rails. If the part includes a helipad (`MAT_ROOF_HELIPAD`), the landing mark is centered on the roof. If the whole assembly does not fit, the helipad is omitted and the remaining group is checked for a fit at the center.

### Parking lots around buildings

A modular building whose appearance folder has the stall lines' material `site_marking` draws the parking lot together with the other grounds around the building. The placement plan is built and its parts are held as for [gas stations](#gas-stations), treating the parcel edge that the footprint's front edge faces as the road-facing edge. On a graded parcel the layout stays on level ground.

To preserve stall width, the layout rounds the corners of planted strips that project into driveways and entrances. The pavement and curbs follow the same outline. Short edges use smaller curves to preserve narrow strips.

Each parked car `site_car1`… is drawn only while the building's operation rate exceeds the rate fixed for its stall. The more a building operates, the more cars stand in its lot, and a paused or vacant building has none. The number of stalls drawn does not affect simulated parking capacity.

#### Apartments, offices, shops, and hotels

For apartment buildings, office buildings, small shops, commercial buildings, shopping malls, and business hotels, the front wall is set back to accommodate the ground-floor entrance `entrance`. A walkway `site_paving` runs from the entrance to the road-facing edge of the site. It widens to the width of the doorway at the entrance and stays clear of parking stalls and plants. For shops with doors built into the wall, the walkway starts at the center of the storefront.

On a site deep enough for a front walk, a row of stalls, and a drive aisle between the storefront and the road-facing edge, a small shop has no walkway. The whole site becomes a parking lot laid out as for [other buildings](#other-buildings), with a roadside sign and yard lights. The appearance folder must have the sign `site_sign` for this layout. Shops with the same appearance therefore stand as street shops on shallow sites and as roadside stores on deep ones.

The walkway is 60% of the entrance part's width, clamped to 1.8–4 m for apartment buildings and 2.4–4 m for the other buildings in this group. Except for apartments, paving continues along the front wall past storefronts and under canopies. It extends up to 1.8 m beyond the footprint toward the street (2.4 m for malls), stopping at the parking area or site boundary.

The parking row goes behind the building if a driveway can reach it along one side, beside the building if the row and its aisle fit there, or in front otherwise. Shallow front yards use direct access from the street. Parking is omitted if the stalls and access cannot fit. Only vehicle areas receive `site_asphalt`. The remaining lawn `site_grass` has curbs `site_curb` and, where space permits, shrubs and trees.

Shopping malls favor parking in front. The depth of the yard determines how many rows fit on either side of the walkway. Where there is room for drive aisles, both ends of the lot connect to the street. Paving extends under the garden center on the side. If a driveway fits around it and across the rear, it leads to the rooftop ramp.

Business hotels have a driveway under the entrance canopy that meets the street on either side of the walkway. The walkway remains even if the driveway cannot fit.

#### Airport terminals

The drop-off drive takes about 22 m between the road-facing parcel edge and the front wall, with both the stopping and through lanes on level ground. On quadrilateral footprints, the layout reduces the depth where it can leave 8 m for the entrance, 20 m for the building body and 13 m for the boarding bridges on the third edge at the rear. The remaining space goes to the apron. If setting back the wall leaves insufficient room for the drive or the forecourt is too deep, the building and bridges move together within the level ground. The saved footprint stays unchanged. A walkway and crosswalk lead from the center of the entrance to the road. Covered bus stops and a taxi stand flank the crossing along the drop-off drive. Where the transition strip slopes, only the two ends of the drive, the central walkway and the taxiway leading to the runway follow the terrain to the parcel boundary. The terrain remains exposed outside the driveway and walks. The airport uses the same trees as the streets and places its own `site_hedge` sections between them.

The apron behind the building uses the concrete material from `floor`, with white service roads, red equipment restraint lines and yellow aircraft guidance lines. Where boarding bridges are present, the guidance and stop lines at the first two stands align the forward door of the aircraft with the bridge canopy. Additional remote stands follow at 36 m intervals where the frontage allows. The guidance line and [visiting aircraft](V_ambient-vehicles.md) follow the same path from the runway connection to the stand.

On quadrilateral footprints, the side walls also move inward to leave service passages where the frontage allows. At normal and close range, a security fence follows the apron boundary with openings for taxiways. Equipment sheds and marked bays for cargo dollies occupy spare space along the sides or rear.

At night, green inset lights follow the guidance lines. Blue lights mark the edges of taxiways and aircraft stands, and amber lights mark stopping positions. These lights, the floodlights, the drop-off lighting and the signs depend on the building’s power supply. The terminal’s utilization determines how many windows light up.

#### Other buildings

The whole site is paved with the material of `site_asphalt`, or of `floor` if the folder has none. A planted strip with a curb runs around its edge and opens for driveways on the road-facing edge. Parking stalls are drawn in front of the walk along the building's front, in facing rows on open ground, and along the site's edges, each with a drive aisle left clear behind it. On a shallow site, a driveway and the road beyond it serve as the aisle. The items in front of the shop `site_clutter1`… stand on the front walk near the entrance, and the planted strip holds the sign `site_sign`, lights `site_light`, shrubs `site_shrub1`…, and trees `site_tree1`….

The parts in the appearance folder change how the site is laid out. A building with a gate `gate` encloses its site with the fence `fence-w`, opens it at a single gate at one end of the road-facing edge, and stands a guardhouse `site_guard` beside it. Behind the fence, stalls are also drawn along the road-facing edge. A building with lorries `site_lorry1`… has loading bays before its entrance in place of the front walk. Lorries are numbered from the largest, and each bay takes the largest one that leaves a drive aisle clear before it, coming and going with the operation rate as cars do. Stalls facing the front are drawn on both sides of the bays, and `site_clutter1`… stand against the wall. A building that also has wheel guides `site_dock` has loading bays all along the front except before the entrance, each with its own guides.

## Prebuilt and mashup buildings

Prebuilt buildings (`MODEL_PREBUILT`) suit towers, statues, Ferris wheels, and other shapes unsuitable for wall assembly. They stack `base-prebuilt`, `mid-prebuilt`, and `top-prebuilt`, aligned to the front edge without stretching to fit the parcel (only fixed-size buildings whose shape fills the site are shrunk horizontally to fit the level ground of a graded site). `base` and `top` each represent one floor; `mid` spans the remaining floors. Only existing tiers are stacked, so `top-prebuilt` alone can represent an entire building. Each wind turbine or oil field pump occupies its own fixed-size footprint and counts as one building. A building with several appearance models takes its tiers from the numbered folder selected by `visual_variant`. Landmarks stack similarly in their own folders.

Mashup buildings (`MODEL_MASHUP`) represent facilities as multiple wings, such as school buildings and gymnasiums. The core supplies editable `sub_buildings` layouts. Width and depth use sub-building master `width` and `height`, in cells of side `MASHUP_CELL_SIZE`. `position` is the wing center in XZ relative to the parent's `center_point`. `rotation` is counterclockwise degrees from +X; width follows that direction. Wing floor counts are not saved: parent floors are clamped to each sub-building master's range. Wings whose sub-building master `loose` is enabled, such as heaps and parked machines, are drawn shifted and turned from the planned position and rotation by amounts fixed for each building and wing, so they do not line up on the grid. The distant view places them at the same position and rotation.

Wings stack parts such as `mashup-{model_prefix}-base-prebuilt`, but keep each tier at its actual size and place it on the previous tier's top. Numbered folders are selected per part. Wing models are authored smaller than the cells they occupy, and the remainder is the gap between wings. Each wing grounds at its own terrain position and retains its layout and actual-size footprint in Far. Prebuilt selection extrudes the parcel (or the footprint when unavailable) to a fixed low height so it does not cover the space around or above tall models. Mashup selection extrudes the parcel to the highest wing, covering actual-size models and spaces between wings. Prebuilt road frontages come from markers in the ground-level tier.

For new elementary schools and universities, the initial layout accounts for the field and the required wings together. Only the wing layout is saved, and the player can freely edit it later. Unity uses the sports park (`a3008`) parts and layout rules to place the largest single field that fits outside the actual wing footprints. Elementary schools get a dirt field and universities get an athletics track with an infield. Paths lead to wing entrances and field access points, with planting on the remaining lawn. Paths and planting also appear where no field fits. Unity regenerates the grounds when the player edits the wings.

The stadium (1093) uses one prebuilt model for the pitch, running track, stands, and roof. The grounds use the same sports park parts and placement rules as schools. A plaza follows the roof outline, with paths from entrances on all four sides to the first site boundary in each direction. The remaining land, including the corners of the rectangular footprint, accommodates paths, planting, benches, and other park furniture.

## Ground assets and open spaces

Ground assets (`MODEL_MODULAR_GROUND`) serve solar farms, gardens, and paved squares without a building body. Fences and ground panels cover the parcel, actual-size tiles fill the positions that fit inside it on a grid along the footprint's front edge, and the parcel also supplies selection geometry. Tiles take the same heading as the distant model. The building footprint is used when the parcel is unavailable.

Parking (`MODEL_PARKING`), station rotaries (`MODEL_ROTARY`), parks (`MODEL_PARK`), and civic squares (`MODEL_PLAZA`) derive layout plans from parcels and combine terrain-following surfaces with actual-size objects. Surfaces use materials such as `site_asphalt` and `site_grass`; objects use models such as `site_bench` and `site_tree`. Park trees, shrubs, plaza facilities, play equipment, and flower beds are numbered models per kind, such as `site_tree1` and `site_feature1`, used consecutively from 1 for as many as exist. Other open spaces, including paved squares or multistory parking, still follow their master's ground or modular `model_type`.

Layout depends on the parcel shape relative to its frontage edge and `visual_variant2`, independently of building ID, load order, and draw LOD. Parks connect entrances and plazas with curved paths, and larger sites get more entrances, plazas, and paths. When the model folder has court surface materials (`site_diamond`, `site_track`, `site_pitch`, `site_court`), the courts that fit the site are placed first, largest first, and the rest of the site becomes the park. On a small site only the courts are placed, centered, without the park part. Objects are placed to fit their actual model sizes, and `visual_variant3` changes the tree density. Civic squares lay slab joints and bands square to the frontage edge, stand the flagpole `site_flagpole` at the point farthest from the site edge, and line the perimeter with planters, benches, and lamps. The flagpole carries the city flag material, so it is combined into the building mesh rather than drawn as a shared model ([material resolution](R_material-resolution.md)). Parking bays, paths, and planting are visual only and do not simulate parking or passage. Rotary frontages are intersections of planned paving with frontage edges.

At Close, parks, sports parks, and beach resorts use a narrow strip along the outer edges and holes of lawns and paths. The second UV set stores a value based on distance from the edge. The ground materials blend across the strip with variations on the scale of grass tufts and grains of sand. World coordinates keep grass tones, paving joints, and deck boards continuous across mesh boundaries.

### Small or irregular sites

If the layout cannot place a single home in a hut settlement or a unit at a factory, power plant, water facility or oil terminal, it omits gates, planting and other accessories and places one representative part. A gas station prioritizes one fueling bay and omits cars and the canopy fascia if the bay is scaled down. A parking lot with no stalls left after allowing for drive aisles gets one marked space and a wheel stop. A station rotary without room for a loop gets a roadside boarding bay. If even the bay cannot fit, only the shelter is placed.

For a single part or parking space, the layout tests the authored size at up to nine points around the center of the site's bounding box, including the center itself. If none fits, it fixes the position at an interior point and scales down uniformly along all three axes. It tests at most six scales, regardless of site area.

## Utility plants

Substations (`MODEL_SUBSTATION`), water distribution stations (`MODEL_WATER_STATION`), sewage treatment plants (`MODEL_SEWAGE_PLANT`), and waste treatment plants (`MODEL_WASTE_PLANT`) build a placement plan from the parcel shape, as open spaces do. The core does not send the placement of their equipment, and the player cannot edit it.

Every plant opens a gate on the road-facing edge, runs a service road in from the gate along one side of the site, and lines up rows of equipment from the front to the rear. A row repeats its part at actual size as many times as fits, so the amount of equipment follows the parcel size, and an irregular parcel only loses the units that do not fit. Plants differ only in what their rows hold, listed from the front. A shallow parcel keeps the front rows, and a deep one repeats the same sequence behind a cross road. A parcel too small for any row gets a single small unit. `visual_variant2` decides which side the gate is on.

Equipment uses `site_{name}` models such as `site_office` and `site_transformer`, which can have a close-up `_close` and a distant `_far` with the same origin and footprint. Equipment is combined into the building mesh, while small parts such as pipes and yard lights are drawn from shared models like the trees in a park. The perimeter fence is the site decoration `fence-w`, opened at the gate, where `gate` is placed. Each unit rests at the terrain elevation of its own position, and the distant view places each unit's `_far` in the same layout. Parts missing from the model folder are not placed.

## Hospitals, fire stations and police stations

For hospitals, fire stations and police stations (`MODEL_EMERGENCY_SERVICES`), Unity takes the road-facing edge of the parcel as the front and uses the flat portion of the site if it has been graded. It reserves room for the garage or ambulance entrance (`site_garage`), including its vehicles and access from the road, at full size. If space permits, it places an annex (`site_annex`) behind the garage. On narrow sites, Unity shortens the forecourt and omits the garage if it still cannot fit beside the main building.

The ground floor follows the site boundary with a small setback, excluding the forecourt, garage and other reserved areas. Unity places the entrance on an edge with a straight path to the road and fits parking spaces to the frontage and forecourt depth. On wide, deep sites, a courtyard opens to the rear. Upper floors step back according to the building's use and design. Hospitals have either rounded ward corners or a roof garden between two wings.

The floor count and floor height determine the height of the main building. Window spacing follows the length of each wall. Unity uses `site_main` as the material reference for each design. Where a design includes planting beds by the entrance or in a rooftop garden, Unity fills each bed with the same shrubs used on the grounds, adjusting the number to fit the bed. Close, normal and distant views, construction stages and colliders share the same layout.

## Gas stations

Gas stations (`MODEL_GAS_STATION`) also build a placement plan from the parcel's shape. The backend does not send the placement, and players cannot edit it. Because the building footprint is smaller than the parcel, the plan uses the whole parcel as its site instead of the footprint, and treats the parcel edge that the footprint's front edge faces as the road-facing edge. When the parcel cannot be resolved, the footprint is used.

The whole site is a concrete forecourt. A planted strip with a curb runs around its edge and opens for driveways on the road-facing edge. The shop `site_store` stands in the rear corner, and the fueling area repeats `site_canopy`, one roof bay with an island and two pumps, edge to edge in both directions between the shop and the road (or beside the shop when fewer fit there), forming one roof. The number of bays is proportional to the site's area, and the roof's edge band `site_fascia` is attached only to edges with no neighboring bay. As the site gets smaller, the plan gives up the parking stalls in front of the shop, then the shop itself, places the office `site_office` instead of the shop, and finally keeps only the fueling area.

Around them stand the price sign `site_sign`, the underground tanks' fill covers `site_fill` and vent pipes `site_vent`, the air station `site_air`, and the dumpster enclosure `site_dumpster`, and parking stalls are drawn in front of the shop, on open ground, and along the site's edges. The items in front of the shop `site_clutter1`…, parked cars `site_car1`…, and the planted strip's shrubs `site_shrub1`… and trees `site_tree1`… are numbered parts, used for as many as are numbered consecutively from 1. Parts are held and drawn as for utility plants: the fueling bays, shop, office, and sign are units with a distant `_far` model, and the rest are small objects drawn with shared models. There is no perimeter fence or gate.

## Huts

Huts (`MODEL_HUTS`) are a cluster of single-story homes on a whole parcel. Unity generates the layout. Lanes (`lane`) lead in from the street. Where a hut fits at its authored size along a lane or the street, its entrance faces that frontage.

A parcel mixes the numbered `site_hut1`… parts. Once the huts are placed, storage sheds `site_storage1`… go into the gaps where no hut fits. Each hut model includes its household items. The terrain shows through between huts, with patches of weeds on open ground. The distant view places each hut’s and shed’s `_far` at the same position and orientation.

## Farms

Grain farms, vegetable fields, and ranches (`MODEL_FARM`) take the whole parcel as their site and build a placement plan from its shape. The core sends no layout, and players cannot edit it. The parts in the folder of the selected appearance decide what stands on the site. Nothing is paved: the terrain shows as it is.

| Part | Placement |
| --- | --- |
| `site_house1`… | Houses (greenhouses, cattle barns). They stand in rows from the street inward, gables to the street. The numbers run from the largest house down, and each slot of a row takes the largest house that fits. The ground the houses stand on takes the `site_yard` material |
| `site_machine1`… / `site_clutter1`… | Farm machines and clutter on the working yard between the street and the first row, turned loosely |
| `site_crop` / `site_ears` | Crop rows follow the site outside the houses and the yard |
| `site_animal1`… / `site_bale1`… | Herds of animals grazing and bales lying on the open ground |
| `gate` / `fence-w` / `site_shed` | With a gate, a fence encloses the site, the gate opens at the middle of the road-facing edge, and a shed stands beside it |

The dirt yard follows the work area by the street and the aisles around the houses. Both the yard and the planted area have rounded corners inside the parcel. Grass blends into each surface according to the distance from its edge, with patches of grass between houses as well. The whole parcel remains selectable.

The building layout determines the planted area and the row positions. Rows run along the longer dimension of the site, with equal margins on both sides. The surface follows the terrain. Its UVs are in meters, with U across the rows and V along them.

The width of the `site_crop` sample sets the row spacing. Its top material identifies the crop and supplies the distant texture. Plant height follows the taller of `site_crop` and `site_ears` when both are present. Exteriors with a low `site_crop`, such as stubble, use only the surface texture.

Up close, the standard wheat and vegetable fields show individual plants on ridges of soil. Each patch samples the terrain height and the planted area, thinning out the plants toward the boundary. The soil also has a finely irregular edge. Close-ups show wheat leaves and ears and the overlapping leaves of vegetables. [Graphics quality and distance](E_lod.md) determine how much detail remains as the camera moves away.

Houses, the gate, and the shed are combined into the building mesh. Machines, clutter, animals, and bales are drawn with shared models like park trees. The distant view draws the `_far` models of the houses and shed along with the yard and crop surfaces, including their grass patterns. To keep both surfaces continuous over uneven ground, the distant view samples terrain height more often than for other sites.

## Works whose units connect

In thermal power plants (`MODEL_THERMAL_PLANT`), steel works (`MODEL_STEEL_WORKS`), chemical plants (`MODEL_CHEMICAL_PLANT`), concrete plants (`MODEL_CONCRETE_PLANT`), sawmills (`MODEL_SAWMILL`), and oil refineries (`MODEL_OIL_REFINERY`), a unit's place follows from the unit it works with, and the placement plan goes on to join the units it has placed. The core does not send the placement, and the player cannot edit it. As with gas stations, the whole parcel is the site; the gate, service roads, and perimeter fence are the same as for utility plants.

The relations between units take three forms.

- Joining: parts with flat end walls stand edge to edge and form one building (turbine halls, rolling mills, aggregate bays).
- Spanning: a duct, conveyor, pipe, wire, or track part is laid between the ports of two units. The part is authored long along X, and as many as exactly fill the stretch are placed, stretched along X. Where the two ends differ in height, the part is sheared rather than turned, so its uprights stay vertical. The ends of a straight span lie at the port heights above the ground of the units they join, and a leg stretched only in height stands under each joint. A part that stands on its own supports, such as a pipe rack, reads the terrain height at every joint and follows the ground.
- Stacking: a column is stacked from segment parts, and the number of segments varies from column to column.

Where a port is (its distance from the unit's origin and its height) is agreed between the part's shape and the constants of the placement plan. When re-authoring a part, change both together.

The number of main units, such as generating units and blast furnaces, has an upper limit, so a larger site does not keep adding the same unit. A large site instead takes more stockpiles, each stretched a little along X so that they exactly fill the length of the yard, lengthens its tracks and racks, and gives the ground left over a use. A parking lot is laid beside the office, and its cars come and go with the building's operation rate. The ground beside the workshop becomes a gravel laydown yard with stacked materials and parked machines scattered over it. Ground still open becomes lawn with trees and shrubs. Narrow gaps between units stay bare.

| Facility | Layout |
| --- | --- |
| Thermal power plant | The office and a parking lot stand behind the gate, and the switchyard behind them. The switchyard has one bay per generating unit, and the bays join side by side. Turbine hall bays also join side by side, each with a boiler behind it and a main transformer before it, wired to its switchyard bay. The flues of two neighboring units meet at one stack. At the rear a few fuel tanks stand in one bund, and their pipes reach the back of the boilers on a rack that bridges the service road. Beside them stand the water treatment house with its tanks, and the workshop with its laydown yard. A plant on land has no seawater to cool with, so mechanical-draft cooling tower cells, one per unit, stand in a row past the end of the turbine hall, joined to it by circulating-water pipes. A site without the depth for a turbine hall, a boiler, and a stack becomes the diesel station of a small island: engine house bays join side by side, with the main transformer and the fuel tank on either side of the gate |
| Steel works | The site is divided into bands along the frontage. The far side is the ore yard, where stacker-reclaimer tracks run between rows of stockpiles. Next to it the melt shop, the blast furnaces, and a gas holder stand in a line along the depth, and a conveyor climbs on legs from the yard to each furnace top. A hot-metal track passes under the furnaces' cast houses to the melt shop, and a gas main runs behind them. The middle band holds lines of rolling mill bays, each with a product yard and a rail spur where wagons stand. The gate side holds the office, a parking lot, the workshop, and a laydown yard. The whole site stays ground stained by iron dust: the service roads are tracks of the same ground, and no lawn is laid |
| Sawmill | The mill stands between the office and bundles of finished lumber by the gate and the log yard at the rear |
| Oil refinery | The distillation and cracking units stand side by side with a flare stack at the outer edge. Pipes connect the process units to the loading rack by the gate and the storage tanks at the rear |
| Chemical plant | The office, a loading rack for tank trucks, the boiler house, and a parking lot stand behind the gate. Behind them, columns and vessels line both sides of a pipe rack, each joined to it by a branch pipe. The tanks at the rear stand inside a bund, joined by branch pipes that pass over the bund wall |
| Concrete plant | The office and a row of parked mixer trucks stand behind the gate. The tower straddles the service road and mixer trucks drive through under it. Silos stand against the back of the tower, joined by screw conveyors, and a conveyor climbs from the aggregate bays at the rear to the top of the tower |

Units, and the spanning parts that have a distant `_far` (ducts, conveyors, and their legs), are combined into the building mesh and placed in the same layout in the distant view. Thin parts such as pipes, wires, and tracks are drawn from shared models and left out of the distant view. On a small site, units are given up in an order set for each facility.

## Water sources

The Water Intake Facility (`MODEL_WATER_INTAKE`), the Seawater Desalination Plant (`MODEL_DESALINATION`), and the Groundwater Well Pump (`MODEL_WELL_FIELD`) place the equipment water passes through on its way from the source to the water main, and join it with ground pipes `site_pipe`. The pipes are laid the way service roads are, as a trunk with a branch to each row of units, with a valve `site_valve` where pipes meet. The layout does not come from the core, and the whole parcel is the site. Parts are held and drawn as for works whose units connect.

The intake, the desalination plant, and the oil pipeline receiving terminal, tanker berth, and nuclear power plant described below are laid out from the water's edge instead of the road-facing edge. The line where the coastline crosses the site is taken as the frontage: an intake tower `site_tower` stands in the water and a pump station `site_pump` on the bank, with a footbridge `site_bridge` between them. Parts standing over water are placed at the height of the water's surface.

The intake repeats this set along the water's edge as many times as it fits. The pipes join into one behind the pump stations, and the main goes underground at the inland end (`site_riser`). The site keeps its terrain and no ground is drawn. A site too small for a pump station gets the tower alone.

The desalination plant places one such set at the middle of the water's edge and lays a pipe corridor along the shore behind the pump station. On the inland side of the corridor stand sets of a membrane hall `site_main`, pretreatment filter basins `site_filter`, and a treated water tank `site_tank`; on the water side stand the power yard `site_transformer`, lime silos `site_silo`, and the office `site_office`. Units turn their rears to the corridor and join it by branch pipes. The number of sets follows the area of the land, up to a cap. Sets that do not fit along the corridor go to either side of another corridor laid further inland. One end of the corridor turns to the water and ends at the outfall `site_outfall`; the other runs inland and goes underground. Ground is laid only over the land, and open ground becomes lawn. On a site too shallow, the tower and the pump station are left out and the corridor runs along the water's edge.

The Oil Pipeline Receiving Terminal (`MODEL_OIL_TERMINAL`) receives crude oil rather than water, but is laid out the same way as the desalination plant. The set at the water's edge is the platform where the undersea pipes rise above the water, a pipe trestle, and a receiving station. Along the corridor stand crude oil tanks `site_tank`, the units that separate, pump, and meter the oil (`site_main`, `site_shed`, `site_filter`), the control building, the power yard, and the flare `site_flare`. Larger land holds more tanks, and where the land is too shallow they stand on the water side of the corridor.

The Inland Oil Pipeline Terminal (`MODEL_INLAND_OIL_TERMINAL`) is an oil terminal built on a land parcel, using the same gate, perimeter fence, and service road layout as utility plants. Along the street-facing band stand the tank-truck loading rack `site_loading` (with a parked tanker `site_tanker` following operation rate), the control building, and the power yard; behind them, pipe corridors connect the crude oil tanks `site_tank` and process units (`site_main`, `site_shed`, `site_filter`, `site_flare`) through their rear ports. A trunk pipe along the side opposite the service road collects the corridors and goes underground at the rear (`site_riser`). Open ground becomes lawn, without trees for fire safety.

The Tanker Berth (`MODEL_TANKER_TERMINAL`) follows real ones: liquid travels by pipe, so a ship does not need a quay to land cargo on. No quay slab is built, and a jetty reaches out to the ship instead. The same layout is used with the line ships berth along as the frontage rather than the water's edge. On that line stand a loading-arm platform `site_jetty`, breasting dolphins `site_dolphin` on either side that take the ship's side, and mooring dolphins `site_mooring` for its lines, joined by walkways `site_catwalk`. A pipe bridge runs from the platform to a cargo station on the bank. As for ports, the line is `berth_line` (the quay on reclaimed land), and [calling ships](V_ambient-vehicles.md) use the same line. Its length decides how far apart the dolphins stand; they are left out on a short line and on land.

The nuclear power plant (`MODEL_NUCLEAR_PLANT`) cools its condensers by passing large amounts of seawater straight through, so it has no cooling towers and faces the sea. From the water's edge inland stand a breakwater `site_breakwater` around the intakes, an intake `site_intake` for each reactor, a seawall `site_seawall`, and the generating units `site_reactor` with their turbine halls toward the sea. So that the intakes do not draw the warmed water back in, the outfall `site_outfall` stands at the end of the shore outside the breakwater. The inland side is laid out from the road-facing edge: a road from the gate passes behind the units, and the band beyond it holds the switchyard, the office, parking lots, and fresh-water tanks. The fence encloses the land behind the seawall rather than following the water's edge. Where the land is too shallow, the band goes first and then the road; if that is still not enough, the units stand out over the water on their deep foundations.

The well pump has a pump house `site_pump`, a tank `site_tank`, and a control panel `site_panel` behind the gate, and rows of wells `site_well` behind them. The number of wells is capped: a larger site sets the wells wider apart and turns the ground between them into lawn. The gate and the perimeter fence are the same as for utility plants.

## Facilities connected to terrain or tracks

### Seaside resorts

Beach resorts (1102) share `MODEL_PORT` with ports. The coastline splits the parcel, and white sand covers the land. Wet sand and foam follow the waterline. A restaurant and cottages fit at their actual sizes clear of the surf, with a pool where space permits. The park path generator connects the midpoint of the road-facing edge to the buildings and the beach. Parasols and palms avoid paths and buildings.

Resort hotels (2022) keep the first footprint edge as the front and select guest room walls by the direction of the surrounding sea. Sea-facing edges use windows with balconies (`w2`). Other edges use windows (`w1`). If the sea direction is unknown, all sides use `w2`.

At Normal and Close, the long sides of the rectangle left after the entrance setback are divided into guest room bays. Depending on the exterior variant, the walls and roof form two wings embracing the waterfront, an arc projecting toward the sea at the center, or an S-shaped curve. Rooftop lounges follow the local direction of the building and fit within its roof. Small or shallow rectangles and nonrectangular footprints retain their original outline. The saved footprint and selection area stay unchanged.

### Ports

Ports (`MODEL_PORT`) combine a docking waterfront and a landside cargo yard. `port_crane` equipment stands at the waterfront and `port_building` at parcel edge zero, the road side. Space between contains stacked `port_container{n}`, ground-level `port_cargo{n}`, or bulk heaps `port_heap{n}` whose neighbors merge into a long ridge. Container stacks rise and fall with the port's operation rate, as cars in parking lots come and go. Variant folders `a{variant}` define cargo types; parcel and waterfront shapes, ordinary-model dimensions, and `visual_variant2` determine placement. `port_building` markers supply road frontages. A port whose own folder has the in-site road material `site_asphalt` draws roads over the passage kept clear inward from each frontage and over the roadway on the landward side of the cranes; cargo avoids them. A port that has the quay-edge part `port_quay` tiles it along the waterfront line at the part's own length. If the light mast part `port_light` exists, masts stand at even intervals across the yard, clear of cargo and in-site roads, and are shorter in small yards. The distant mesh uses the same layout and draws the quay, the yard, the in-site roads, and only the parts that have a distant model `_far`.

On natural shores, the quay line returned as building `berth_line` clips the seaward side, and a quay slab extrudes to the seabed. Unity never derives this line itself; construction previews also use the line returned in the response. See [land geometry](B_land-geometry.md) for parcel shapes and quay-line meanings. Its top uses `floor` material to blend with landside ground. Ports on reclaimed land use [terrain-rendered quays](D_terrain.md) without an extra slab. Reclamation changes do not advance building versions, so ports must also redraw when reclamation content changes. Waterfronts supply [ship docking positions](V_ambient-vehicles.md).

### Depots

Rail depots (`MODEL_RAIL_YARD`) converge internal tracks onto a terminal node. Tracks, overhead wires, poles, and portal beams are the parts of the line the depot's vehicles run on (`p{path_variant}`), so a change to how [tracks](N_track-meshes.md) look also appears in depots. Lead tracks match the connected terminal track count. `yard_*` parts stand along the tracks: buffers, the maintenance shed, the washing machine, and walkways. The shed joins modules one track wide to suit the site. On the land the tracks leave free, `site_*` parts for the office, parking lot, and stacked materials are placed by the same mechanism as utility plants. Equipment follows terrain; ground panels use only that variant's own `floor`. Selection extrudes the footprint to overhead-pole height so wires and sheds are selectable. The distant model also draws the strips of track, the shed, and the office in the same layout.

Stabled trains are not part of the building mesh. They stand on the sidings by the [same mechanism as running trains](O_vehicle-rendering.md).

The terminal is `depot_node_id`, falling back to `infra_node_id`. Electrified depots share it between transport and power networks ([supply and transport](../economics/17_supply-and-transport.md)). Terminal positions or connected tracks can change without advancing the building version; notify and redraw the building for those changes.

### Open pits and quarries

Open pits (`MODEL_OPEN_PIT`) and quarries (`MODEL_QUARRY`) dig the terrain itself. The excavated shape is drawn by reloading the terrain cells whose version changes as mining progresses ([LOD](E_lod.md), [supply and transport](../economics/17_supply-and-transport.md)). Building rendering covers the equipment in the unexcavated frontage yard, the heavy machines, rocks, and materials scattered over the site, and the heavy machines working where the digging is. The frontage yard is the strip from the front edge of the footprint, `OPEN_PIT_YARD_DEPTH` deep for an open pit and `QUARRY_YARD_DEPTH` deep for a quarry.

| Method | How it digs | Excavation area |
| --- | --- | --- |
| Open pit | Digs downward. On flat land it becomes a stepped pit | A further `OPEN_PIT_RIM_MARGIN` behind the frontage yard, and the same distance from the parcel boundary |
| Quarry | Cuts the hill at the rear down in steps to the level of the frontage yard. The floor continues level from the frontage yard, and flat land is not dug | Directly behind the frontage yard, `QUARRY_RIM_MARGIN` from the parcel boundary |

Equipment in the frontage yard is laid out from the parcel shape and the actual sizes of the parts, by the same rule as utility plants. The core does not send its placement. An open pit follows the excavated rock from the pit to the gate: a haul road along the rim of the pit, the crushing plant `site_crusher` with its intake facing the pit, the product stockpiles `site_stockpile1`… joined to it by the elevated conveyor `site_conveyor`, a service road for shipping the product, and the office and workshop on the street side. A wide frontage repeats the set of a crushing plant and its stockpiles. A quarry's frontage yard is a single row: the office beside the gate and the crushing and screening plant `site_plant`, with its intake facing the working face, placed along the frontage, with product stockpiles and a settling pond between them.

On the free ground between the equipment, parked heavy machines (`site_truck`, `site_loader`, and others), rocks `site_rock1`…, small spoil heaps `site_heap1`…, and materials `site_clutter1`… are scattered without aligning their headings or positions. Rocks and heaps are also placed along the edges of the site and in the excavation area. Numbered parts are used for as many as are numbered consecutively from 1. These are drawn from shared models like the trees in a park and are not shown in the distant view. The heavy machines working where the digging is (pairs of an excavator and a dump truck) are placed by finding the level being dug in the current terrain (the lowest ground of an open pit, the floor of a quarry), so they move as the digging progresses.

### Landfills

A landfill (`MODEL_LANDFILL`) is the reverse of an open pit: the terrain behind the frontage yard rises into one gentle hill by the amount of garbage taken in. The hill arrives by reloading terrain cells, so building rendering makes no model of it and draws only the surfaces that follow the ground and the things on them. The frontage yard is `LANDFILL_YARD_DEPTH` deep, and the foot of the hill is `LANDFILL_RIM_MARGIN` from the parcel boundary.

The ground is covered by the garbage surface `site_garbage` over the whole hill, the soil `site_yard` spread over older parts, and the road `site_gravel` climbing from the gate to the tipping areas near the top. A larger hill has more tipping areas, and heavy machines and freshly dumped heaps `site_heap1`… gather around them. The layout is decided in plan and does not depend on the height of the hill. Things on the hill lean with the slope of the ground. The distant view also draws the ground surfaces.

### Selecting sites that dig or raise the terrain

On sites that dig and on sites that raise the terrain, the building center lies in the area that changes, so center-height parcel extrusion misses the frontage yard, while a flat surface or white box would cover the hole or be buried in the hill. Selection combines a terrain-following parcel surface and equipment bounding boxes. Ground panels cover the entire parcel, including the frontage yard and the area whose terrain changes.

## Construction, demolition, and collapse

Construction and demolition use dirt covering the site, and decide what stands on it from the state and progress. Collapse uses a debris heap for every method. Progress is `construction_progress`, the percentage of required construction or demolition volume procured. Every progress advances the building version, but the site is redrawn only when what stands on it changes or the building completes.

A site under construction is enclosed by a hoarding (`hoarding-wall`, tiled without a break along the same line as site fences) at every stage until completion. The site takes one of the following kinds from the completed building's `model_type` and floor count. Every kind starts with earthworks: earthwork machines (`earth-scatter{n}` and `earth-scatter-single{n}`) are scattered sparsely over the dirt, the footprint included, facing any direction. Kinds other than earthwork also stand pile drivers (`pile-driver`) on the footprint: more of them on a larger footprint, and scaled down as a whole on a small one.

| Kind | Applies to | After the earthworks |
| --- | --- | --- |
| Earthwork | Ground assets, farms, open pits, quarries, landfills, and open spaces | Earthworks to completion |
| Facility | The facilities, mashups, ports, and depots | Stands the completed layout's units and wings in order, the share matching progress, and keeps the machines clear of what stands. `crane-*` tower cranes stand from the ground, their number following the site area. Ports and depots have nothing to stand and keep only the machines and cranes |
| Prebuilt | Prebuilt buildings | Draws `construction-prebuilt`, the under-construction model in the building's own folder, placed as the completed parts are, until completion. Without it, earthworks to completion |
| Building | Any other single building | The frame is erected one floor ahead, and the scaffolding follows it upward with progress. The frame stops at the roof height, where the scaffolding catches up. At the end of the progress the scaffolding comes off and only the completed body is drawn on the dirt. Above a floor-count threshold, a `city-crane-*` crane sits on the top while the scaffolding stands |
| Tower | Single buildings above a floor-count threshold | Concrete slabs and columns rise above the finished floors. Translucent safety netting covers only the uppermost storeys. Guardrails line exposed edges, and `city-crane-*` cranes stand on the top working deck. The facade continues to rise from the bottom after the frame reaches roof height |

Under demolition, only buildings whose footprint is one building's outline carry scaffolds and equipment; other sites use only dirt. Huts keep the completed layout's huts not yet demolished.

| State | Parts |
| --- | --- |
| Construction (`STATUS_CONSTRUCTING`) | Dirt ground panel, `scatter{n}` and `scatter-single{n}` machinery and materials on vacant land, and cranes for the site kind. The Building kind uses `scaffold-wall` and `scaffold-corner` with `scaffold-top-wall` and `scaffold-top-corner` on top, and a steel frame of `frame-column` and `frame-beam` parts. For the Tower kind, Unity generates the unfinished storeys from the building outline |
| Demolition (`STATUS_DEMOLISHING`) | Dirt ground panel, `demo-scaffold-wall` and `demo-scaffold-corner`, the floor of the storey being broken (`demo-ceil`) with that storey's debris, an `excavator` on the debris, and `demo-scatter{n}` and `demo-scatter-single{n}` machinery and rubble scattered over vacant land |
| Collapse (`STATUS_COLLAPSED`) | A heap of rubble and sand matching the building's volume, settled at the angle of repose. Taller buildings leave higher, wider heaps that spread unevenly past the footprint onto other parcels and roads. Close-ups add broken columns with exposed rebar inside the footprint. A slum leaves no rubble and draws nothing |

Scaffolding stacks to floor height; under construction it carries one actual-size ring (`scaffold-top-*`), the lift erected ahead of the structure. The frame stands columns on a grid along the footprint's longest edge with beams between neighboring columns, one level per floor height with the parts at actual size, shortened only where they would rise above the roof. Demolition keeps scaffolding on the floors corresponding to the undemolished portion (at least one), takes the floor one storey below the scaffolding top as the site top (the ground for the last storey), and lays the same debris as a collapse on it, kept inside the footprint. Missing construction parts fall back to `common`, then are omitted.

Machinery and materials on vacant land follow the same rule as a building's [scatter parts](F_building-meshes.md). `scatter{n}` in a building's folder belongs to the finished site, so construction sites use only the parts in `common`.

At night, low white floodlights just inside the hoarding illuminate the ground toward the center of the site. On towers, white work lights in the same positions on each unfinished storey cast soft pools of light on the floor. Red lights on the jib tip, mast head and rear end of each crane pulse slowly and turn with the crane. These temporary site lights work independently of power to the completed building.

At Far, dirt covers the construction site and follows the terrain. Facilities use far models for only the units and wings already standing. Buildings and towers use the building's far model up to the last finished floor. Above that, buildings show dark scaffolding and a simplified steel frame, while towers retain the slabs and safety netting with fewer columns. The cranes' far models (`{part}_far`) stand in the same positions as in the detailed mesh.

A building under repair (active, with `under_maintenance` set) is drawn as completed, and only buildings whose footprint is one building's outline are surrounded by scaffolding. This scaffolding tiles no parts: it is generated as standards running from the ground to above the roof along the body's outline, and one deck per floor that passes through the body. Close-ups add a rail along each deck edge; the Far mesh has no scaffolding. Its materials are those of `scaffold-top-wall`. The start and completion of a repair also advance the building's version.
