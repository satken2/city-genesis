# Unity visual modes

Visual modes change city rendering by layer. They are independent of [input modes](unity-input.md), with both applied together on entry to an editing state.

## Display dimensions

| Dimension | Role |
| --- | --- |
| Color mode | Select normal, hidden, data coloring, or similar display for each layer |
| Display flags | Show planned entities or supplementary information independently of color modes |
| Individual filters | Hide specific buildings or roads by ID |

Unity's common management owns display state. The UI requests changes and displays results. Rendered objects do not choose state independently; newly generated or restored objects receive current settings. Hidden objects are also removed from click targets.

Individual visibility filters last only for the session and are not saved. Construction project tags are core-persisted city data. The UI resolves tags to IDs; Unity handles them as rendering targets.

## Normal and temporary display

Distinguish the user's ordinary display choices from temporary views for editing or inspection. Ending editing restores normal display without overwriting user choices. Incremental updates within the same city preserve normal display settings. Opening another city starts with the default display. When switching directly to another editing state without returning to normal display, also clear guidance displays that the destination does not use.

Ordinary changes use `view:change_view`; temporary views from screens without editing states use presets. Bypassing common management can make the UI and actual rendering disagree. See [IPC](ipc.md) for synchronization.

When the player selects a color mode on the Roads or Buildings tab in Display Options, the renderer desaturates the city and overlays colors only on visible surfaces of the selected layer. Switching tabs or closing the panel ends the color mode. Visibility, plans, and speed limit signs retain their own settings.

On the **General** tab in Settings, **Color scale** offers **Red / green** and **Red / blue**. Map indicators, their legends, and standard meters such as the score meter blend smoothly between five colors. As conditions improve, red shifts to orange at the low end, and yellow-green shifts to green or light blue to blue at the high end. The cockpit bars for electricity, water, trade, and funds use the selected color when capacity or funds are ample. Their warning thresholds and flashing behavior stay the same. The setting persists across cities. It leaves floor use, district, and infrastructure network path utilization colors unchanged.

Lighter traffic is more favorable. Road and rail traffic use the utilization of roads and tracks respectively, while pedestrian traffic uses the number of pedestrians. Higher traversal speeds and higher road and building durability are more favorable. Lower accident risk is more favorable; while this view is active, Unity fetches per-distance motor-road risk from a dedicated endpoint for coloring.

Building colors follow the same rules at close range and at a distance. The floor view starts with residential space selected. Players can also select retail, factory, office, lodging, or other space. Buildings containing the selected use appear in color. Other buildings appear in translucent light gray. Road color modes also make buildings translucent so the road colors remain visible behind them. Both views draw the indicator colors first and blend only the nearest translucent building surface once, so overlapping walls and buildings do not increase opacity.

Each road segment retains its color at the entrance to an intersection. The colors blend smoothly toward the center. The intermediate colors are a visual interpolation and do not represent a separate value for the intersection.

When placing a path or building, Unity shows sites that cannot be cleared in normal play, such as suburban residential blocks and tourist attractions, in translucent red even before the preview overlaps them. The highlight covers the entire outer parcel of each suburban block, whether annexed or not. Roads can still connect to its entrances from outside.

During path placement, Unity desaturates the city in the background while preserving the original colors of the visible surfaces of the path being edited and the cut and fill previews. It draws connection candidates, editing guides, and interference warnings on top. Path candidates follow the same network compatibility rules as snapping in [input handling](unity-input.md). Highlighting alone does not establish whether the proposed shape and elevation allow construction.

When laying roads, motorways, or walkways, highlight only candidates near the ground at the center of the screen. The highlighted area moves with the view. For power lines, water pipes, oil pipelines, railways, monorails, ropeways, and ferry routes, the entire city is in scope. Generate guides as areas come into view so players can trace connections over long distances.

## Display and city data

Planned buildings appear in translucent blue when construction has a start date and lighter translucent red when the date is undecided. Unannexed suburban residential blocks appear in translucent white for both buildings and roads, while provisional (ungraded) blocks in scenario editing appear in translucent red. Close and distant views use the same colors.

Underground display makes terrain and surface objects transparent to reveal subsurface structures. It does not change terrain height or colliders, preserving camera, placement, and editing references.

Heatmaps, highlights, and [alerts](notifications.md) also present core-provided state. Display changes never alter city state or simulation results.

