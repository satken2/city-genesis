# Y. Visual effects and building animations

Everything that moves in Unity (building animations, cars, pedestrians, aircraft and ships) and every fine model is a visual effect. The core decides the city's state when it runs an epoch, and Unity draws what it receives. Unity never sends what it drew (positions of cars and people, animation states, render LOD) to the core; it sends only the player's operations.

## Keeping rendering light

Visual effects take no part in the city's results, so the city develops the same way however many of them are reduced or switched off. To let the game run on weak PCs, effects and detailed rendering can be switched off in the player's graphics settings (`GraphicsConfig`). Rendering features such as shadows, camera motion blur, Close models, detailed models, building animations, building swap cross-fades, cars, pedestrians, and sign text each have their own switch.

Quality and per-feature toggles are changed from the UI Settings window and synchronized over IPC to Unity's `GraphicsConfig` (also saved to `graphics_settings.json`). The default is Standard. Switching levels preserves individual toggles and distance multipliers. Sunlight intensity and leaf colors are the same at all levels.

| Quality | Base tree detail distance | Daytime window reflections (face width and minimum update interval) | Sun shadow map width |
| --- | ---: | --- | ---: |
| Low | 50 m | No capture | 1024 px |
| Standard | 100 m | 256 px every 1.5 seconds | 2048 px |
| High | 200 m | 512 px every 0.5 seconds | 4096 px |

Road and building retaining walls share a concrete material. All quality levels show joints and subtle variations in color on the wall face. Standard and High use a normal map to shade small surface irregularities. High adds a finer layer of grain to both color and relief. In close-up views on Standard and High, the top and ends have chamfered edges. The joints and weep holes on the front face stop at these edges.

The `Far model distance` multiplier scales the tree distance. With `Detailed models` off, trees use Far models and windows omit daytime reflections, curtains and blinds. The active render pipeline sets the upper limit on shadow resolution.

A new effect either follows one of the existing settings or adds one. Operations such as selecting and building must work the same with effects switched off. What the player asked to see (the car being ridden, the citizen being followed) is drawn even when its setting is off.

## Building animations

Animations are attached to buildings drawn in detail (render LOD Normal or Close; [LOD](E_lod.md)). Far buildings do not move.

| Kind | Where it moves |
| --- | --- |
| Motion seen from a distance | While the building is drawn in detail |
| Motion of small things | While what moves is large enough on screen |

For small things such as people and site vehicles, each animation fixes the size of what moves, and screen size decides whether it moves, as with the render LOD of buildings and roads. Larger things move from farther away, and pulling the camera back stops them. The range is not matched to the range where pedestrians are drawn. Close models are expensive to assemble and limited to a few in front of the camera, so the range of an animation does not follow the Close model.

Motion that happens only now and then is drawn once per epoch from the building ID to decide whether it happens during that epoch. The result depends only on the epoch number and the building, so it survives render LOD switches, regeneration and reloading a save, and needs no saving. The chance may follow values from the core.

Only parts on screen advance. Motion whose pose follows from the time takes the pose of that time when it comes on screen. The parts and places that move are given by markers inside the models or by the layout code ([building meshes](F_building-meshes.md)).

The entry points are `BuildingAnimation` (base of one kind of motion) and `BuildingAnimations` (the list of kinds and their attachment to buildings).
