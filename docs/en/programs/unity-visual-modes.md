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

Road coloring is temporary and ends when the player leaves the Roads tab in Display Options. Road visibility and speed limit signs retain their own settings. After desaturating the city, the renderer overlays the selected colors on visible road surfaces. Each segment retains its color at the entrance to an intersection. The colors blend smoothly toward the center. The intermediate colors are a visual interpolation and do not represent a separate value for the intersection.

During placement, the same process desaturates the city before drawing connection candidates, editing guides, and interference warnings to preserve their colors. Path candidates follow the same network compatibility rules as snapping in [input handling](unity-input.md). Highlighting alone does not establish whether the proposed shape and elevation allow construction.

When laying roads, motorways, or walkways, highlight only candidates near the ground at the center of the screen. The highlighted area moves with the view. For power lines, water pipes, oil pipelines, railways, monorails, ropeways, and ferry routes, the entire city is in scope. Generate guides as areas come into view so players can trace connections over long distances.

## Display and city data

Planned buildings appear in translucent blue when construction has a start date and lighter translucent red when the date is undecided. Unannexed suburban residential blocks appear in translucent white for both buildings and roads. Close and distant views use the same colors.

Underground display makes terrain and surface objects transparent to reveal subsurface structures. It does not change terrain height or colliders, preserving camera, placement, and editing references.

Heatmaps, highlights, and [alerts](notifications.md) also present core-provided state. Display changes never alter city state or simulation results.

