# Track meshes

`TrackPath` renders variants with master `model_type` equal to `track`, including `PATH_TRACK`, `PATH_MONORAIL`, and station paths with platforms. Centerlines, LOD, colliders, underground splitting, and part lookup follow [road meshes](G_road-meshes.md). Track gauge and overhead-wire cross-sections must not vary with path width: beds stretch to total width, while tracks, wires, and platforms retain actual size.

Appearance also depends on connected and nearby parallel paths. `PathManager` supplies this context; isolated mesh scenes without it render standalone tracks.

## Parts

Prefabs are searched in the same order as for roads ([road meshes](G_road-meshes.md)). Elevated sections prefer `body_elevated` and `track_elevated` when available. Pillars and tunnel walls and ceilings share road parts, and portals are generated from the terrain as for roads.

| Part | Role |
| --- | --- |
| `body` | Track bed; elevated beds include girders and slabs |
| `track` | One track's rails and sleepers, or monorail beam |
| `rail` | Rails for turnouts and flat crossings |
| `level_crossing` | Level crossing deck and rails for one track |
| `wire`, `pole`, `beam` | Overhead wires, poles, and portal beams |
| `wall` | Elevated parapets and noise barriers, or bridge trusses |
| `arcade` | Continuous support such as viaduct arches |
| `platform`, `platform_wall`, `platform_foundation` | Platform edge, outer boundary, and lower exterior wall |
| `platform_panel` | Material-only source for the platform top |
| `platform_door` | Platform screen doors, placed per track like the edge |
| `shelter{n}_roof`, `shelter{n}_post` | Platform shelter roof and posts (`n` is the shelter type) |
| `underground_roof`, `underground_post` | Ceiling and posts of underground platforms |
| `wall_underground` | Side walls of underground sections, tiled for station variants |
| `platform_bench`, `platform_bin`, `platform_vending`, `platform_advert` | Platform benches, bins, vending machines, and advertising boards |
| `platform_name`, `platform_guide`, `platform_clock`, `platform_rod` | Station name signs, track and departure guides, clocks, and the rods that hang them |
| `buffer_stop`, `platform_end` | Buffers and end fences |

Absent parts are omitted. Only when both bed and track are absent does rendering use a white strip so play can continue. Monorails have no bed. On long paths the bed sections lay the far model on distant sections, so a monorail, which has no bed, places sections on its centerline that draw only the far model.

On ballasted surface tracks, `track` also includes the stones around the sleepers. The ballast texture uses the same world-space projection as the `body` and turnouts, keeping the stones the same size on curves. To align iron dust along the rails and shading around the sleepers with each track, the mesh stores positions across and along the tile in vertex colors before bending it. The sides of the bed take on a soil tint, with patches of the underlying ground showing through at the foot of the slope.

## Surface, elevated, underground, and electrification

Anchor relative height, rather than variant, determines surface, elevated, and underground sections ([path geometry](A_path-geometry.md)). One path can contain all three. Above-ground sections use elevated parts and parapets; fully buried sections omit wire poles. Master `wire_spacing` determines electrification; empty values omit wires and poles.

## Track positions

Track positions derive from path `width` and master `lanes` and `center_width`, like road lanes, without dedicated position parameters. `lanes` equal to 2 means one path contains two tracks and always allows both directions. Path and travel direction select one track; two-track paths use the traffic-hand side in the direction of travel. Main tracks, connecting rails, buffers, and [vehicles](O_vehicle-rendering.md) share `TrackPath` position rules.

## Nodes

Rail nodes form turnouts or flat crossings. Perimeters use the road intersection mechanism but show track-bed surfaces. Rails are drawn only for direction pairs trains can actually traverse, using routing's turning-angle constraints and each path's `travel_direction`. Railway track ends unused by connecting rails receive buffer stops.

### Level crossings

A level crossing appears where an active street or walkway crosses a railway at a shared node. `LevelCrossingLayout` joins the centers of the road cut sections and tests the resulting lines against the rails connecting active tracks. Dedicated LRT tracks qualify. Embedded tram tracks, monorails, and grade-separated crossings without a shared node are excluded.

Each crossed track receives a `level_crossing` deck. The pavement and the paths of [vehicles](O_vehicle-rendering.md) and pedestrians rise smoothly to deck height. Between two tracks, the height interpolates between the two track surfaces.

Each incoming approach receives a warning signal (`level_crossing_jp_warning`) and a barrier drive (`level_crossing_jp_gate`) placed according to the city's traffic hand. The lenses (`level_crossing_jp_lens`) and barrier arms (`level_crossing_jp_arm`) operate independently. Arm length follows the road width including sidewalks. Where the posts are more than 8 m apart, two arms meet at the center with an 8 cm gap between their tips. Elsewhere one arm reaches the opposite edge. All five parts, including the deck, switch between close (`_close`), normal, and far (`_far`) models.

`LevelCrossingCycle` uses each train's running clock on the connecting tracks to determine when the front enters and the rear clears the crossing. At least 20 seconds before entry, the red lights start alternating every 0.5 seconds and approaching [vehicles](T_traffic-and-rendering.md) and [pedestrians](W_pedestrian-rendering.md) stop entering. Longer crossings receive earlier warnings. Once the warning has run for at least 5 seconds and pedestrians already crossing have cleared the exit, the arms lower over 5 seconds. After the rear clears, the arms take 5 seconds to open fully. The lights then go out and traffic resumes. If the next warning would start before the arms open fully, they stay down.

## Station paths and platforms

Station paths are track variants with `platform_width`. Their ordinary `width` joins surrounding tracks directly; platforms project beyond the bed by `platform_width`. Single-track stations use `platform_side` (`PLATFORM_SIDE_*`), resolving inside and outside to left and right from city `traffic_hand` and `travel_direction`. This matches core station occupancy rules; changing only one side misaligns site and appearance.

Double-track stations use side platforms outside the tracks or one island between them. Two-track stations use side platforms unless positive `center_width` selects an island. Two parallel single-track stations with inward platforms merge visually into one island; outward platforms form side platforms.

Platform parts belong either to a track or to a platform face. The edge and platform doors are placed per track. The shelter and furniture are placed once per face of the deck, which runs from a track-side edge to the outer edge or to the facing track's edge. The shelter roof stretches to the face width and its posts stand at actual size on the face centerline. A side platform, an island station, and an island joined from two single tracks are therefore furnished the same way. Face equipment follows the path's equipment selection (`shelter_type`, `bench_type`, and so on); a face spanning two paths gets an item when either path selects it. In underground sections, a ceiling and posts take the place of the shelter, whichever is selected. Vending machines come with the bins, and passenger platforms always get name signs, guides, and clocks.

## Nearby track corridors

Nearby parallel tracks of the same kind render as one corridor, joining beds and omitting internal parapets or wire poles. This is visual only and does not alter core data or routing. A neighbor can change without advancing the current path's version, so railway data changes redraw nearby tracks too. Unfinished paths (`STATUS_TEMPORARY`, `STATUS_SCHEDULED_CONSTRUCTION`, `STATUS_PENDING`, `STATUS_CONSTRUCTING`) and placement previews can act as temporary neighbors. Removing them restores the original appearance.

