# Fire effects

Building fire (`ALERT_AGENT_ON_FIRE`) is shown as 3D flames, embers, black smoke, and flickering point lights rather than an icon. Buildings burned down during the epoch (`STATUS_COLLAPSED`) emit thin white smoke from smoldering rubble. Ignition (`ALERT_AGENT_ACCIDENTAL_FIRE`) has no 3D effect. Fires are epoch events; flames and smoke disappear when the bit clears in the next epoch. See [notifications and alerts](../programs/notifications.md) for bit meanings and delivery.

## Data and display

There is no separate API. `FireEffectManager` receives alert-list results from `AlertManager`. Shared `ALERT_AGENT_VFX_BITS` separates fire bits from icons. Flames and smoke are part of the city scene, so the alert visibility and type toggles do not affect them.

Fire effects are managed independently of building GameObjects. Their origins follow the [building mesh](F_building-meshes.md) currently on display. Detailed buildings use the same glass surfaces and pane layout as window lighting. Flames emerge from every window, whether lit or dark. Each building draws its window flames in a single batch and emits smoke and embers from the same positions. Buildings without windows and distant models use a fire source near the roof. The smoke plume scales with the building footprint.

Vehicles involved in traffic accidents use the same flame and smoke materials. The source follows the front of the vehicle. Flames and smoke rise upward regardless of vehicle orientation. Underground roads and tunnels omit both effects so they cannot appear above ground. Textures are generated in code without image assets.

## Emergency vehicles at the scene

Fire engines gather on the road in front of a burning building and throw water on it. Police cars gather in front of a building where a crime occurred (`ALERT_AGENT_CRIME`) and the sidewalk is taped off. `IncidentSceneManager` builds both as city scenery from the same alert list. They do not represent simulation results such as dispatch from a station or response time.

The vehicles stand along the curb of the road the building fronts, so other rendering makes room for them. Nearby cars parked on the street and on building sites are not drawn, ordinary cars stay off that road, and pedestrians are not drawn inside the cordon. This only affects appearance: parking counts and traffic volumes stay the same. The scenes also follow the setting that turns vehicles off. Marker objects inside the vehicle models give the positions of the beacons and water nozzles.

## One-shot demolition explosion

After a successful building explosion API call, the UI sends `building:exploded` to Unity ([IPC](../programs/ipc.md)). Unity reloads the building, switches to [rubble](F1_building-mesh-methods.md), and plays one-shot flames, smoke, and explosion audio at the same position through `VisualEffectManager`.

