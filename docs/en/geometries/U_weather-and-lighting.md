# Weather and lighting

Unity uses city climate settings to render sky, clouds, sunlight, shadows, haze, sky reflections, precipitation, and time-of-day sun motion. Rendered weather and time belong only to Unity and do not affect simulation or saves. `AppRoot` creates the entry point, `WeatherController`.

## Responsibilities

Core master `/api/v1/master/weather` defines weather IDs. City `climate` from `GET /api/v1/city/` supplies occurrence proportions by weather ID for each of twelve months. Unity stores appearances in `WeatherPreset` and selects weather from the current city month's proportions. Tauri owns cockpit labels and emoji. Weather-ID changes must align all three. Finalized epoch climate affecting production is distinct from rendered weather ([production](../economics/10_production.md)).

Normal weather slowly moves between neighboring states independently of epochs, from increasing cloud through precipitation and clearing. Long-run time shares match monthly proportions.

Visual time doubles as the countdown to the next epoch: one cycle starts with the morning glow, and the sun sets before the cycle ends so that the rest of it passes at night. Unity owns the clock; the UI only passes the cycle length, whether the player has stopped time, and whether to hold the sun at noon, and asks to extend the remaining time; it displays the remaining time that Unity reports. An extension slows the clock for the rest of the day instead of moving the sun back. When a cycle ends outside editing, Unity sends `epoch:due` and the UI starts the epoch through the same steps as its start button. The sun stops while time is stopped and while visual time is frozen for capture. While the UI fixes time, as in the tutorial, time stays stopped with the sun at noon, and an epoch's sunrise climbs back to noon. Stopping time alone from the cockpit does not stop visual effects. Pausing in Unity (from the pause button or while the system menu is open) stops time, weather transitions, all animations, and Unity audio together, and disables the cockpit timer controls while active. Visual time and weather transitions also pause while viewing a building interior (`InteriorMode`) so the epoch countdown does not advance.

Normal rendering continues during epoch computation, which waits at night until it finishes; a computation started before sunset first sets the sun. Once it finishes, the screen does not black out: the city is refetched while the night view stays visible, and sunrise follows without waiting for the player to review the results; the next cycle begins with that morning. Only when achievements are unlocked, fireworks are launched while it is still night, and sunrise follows once the achievement display is closed. This sequence proceeds even while time or the 3D view is paused, and from sunrise the weather changes to one reselected using the updated climate and date. Manually locked weather is preserved. Rendered weather and time are not saved: at session start, Unity also selects weather from that city's climate and date and begins in the morning. City reloads alone refresh proportions and season without starting the sequence.

Saved climate contains monthly weather proportions, average temperatures, precipitation, and sunshine. Finalized epoch climate is a core result; editing climate settings does not rewrite history. Unity uses monthly rendering proportions without recalculating production multipliers.

## Weather selection

The cockpit allows weather selection and locking in any play mode, because weather does not affect the simulation. The UI sends a weather ID through `weather:set`, with `null` releasing the lock. On changes and `weather:query`, Unity returns current weather and candidate proportions through `weather:state` ([IPC](../programs/ipc.md)). Unity owns candidates and probabilities; the UI performs no selection draw.

In debug sessions, the night view can be selected independently of the weather. Turning on night view replaces the city name in the cockpit with a five-step brightness slider. The leftmost position is nearly dark. The second position from the right is the default. The slider adjusts the sky, moonlight and ambient light while keeping stars, windows and streetlights at the same brightness. Unity stores the selection and brightness and reports both to the UI with the weather. The selection affects rendering only. Time of day and the countdown to the next epoch continue as usual.

## Rendering

A procedural URP skybox, `Resources/Weather/Atmosphere.shader`, and one scene Directional Light render the sky and sun. Time and weather determine direction, color, intensity, and shadow strength. At night the same directional light provides moonlight. Ambient light is adjusted separately from the sky color to keep the terrain visible. Weather modifies only its assigned sky, light, fog, and reflection probes, leaving city meshes and materials alone and restoring settings when disabled.

- The skybox generates stars from the viewing direction. Their positions stay fixed as the weather changes, while darkness and cloud cover determine their brightness. The same clouds that cover the blue sky by day hide stars at night. Stars remain visible through gaps and disappear under an overcast sky.
- Global `_SunScatterFraction` passes the cloud-diffused sunlight fraction to water rendering ([LOD](E_lod.md)).
- The darkness determined by the time of day and the night view setting (0 by day, 1 at night) controls the brightness of windows, streetlights and headlights ([material resolution](R_material-resolution.md)). Lights come on as it grows dark after sunset and are out by sunrise. Exposure is fixed, so even a faint glow while the sun is up washes dark glass out to white.
- Daytime ambient light approximates cloud-dependent skylight in the upper hemisphere and warm light reflected by pavement and walls in the lower hemisphere. The warm contribution fades as the sun gets lower and is absent at night. Under clear skies with the sun high, stronger direct light and less diffuse light from the sky and ground increase contrast between sunlit and shaded areas.
- With detailed models enabled during the day, a dedicated probe near the camera captures the city and sky for windows. All buildings share it, with at least 0.5 seconds between updates. Interior mode and aerial photo capture disable it.
- Sky reflections use a realtime reflection probe. Enable Realtime Reflection Probes at every quality level; otherwise water and buildings reflect default blue sky regardless of weather.
- Rain and snow particles appear only near the camera to keep cost independent of city size. `CameraAmbience` plays rain and environmental audio ([sound](../programs/sound.md)).

