# 19. Stations and station buildings

## 19.1. Station structure

Platforms are station paths, a kind of track. A platform works as a station by itself: trains stop there and residents board from nearby roads. Large stations have multiple platforms, and a platform may span multiple paths. A station building path (`PATH_STATION_HOUSE`) groups these into the single station recognized by the player and supplies its name and identity. Stations are distinct from buildings represented as economic agents.

## 19.2. Station buildings and platforms

A station building path represents a passage connecting platforms and the exits at its two ends. Platforms crossed by the passage belong to the station, allowing multiple lines and platforms to be grouped. Each end has a building, stairs, or no exit (`start_exit`, `end_exit`). Only buildings occupy land; stairs can stand in places such as a road's sidewalk. Some station buildings for elevated stations have stairs only. The passage goes over the tracks, along the ground, just under the tracks, or out to both sides at platform height (`passage_mode`). The mode is set by the kind of station building, or decided by the core for a new path from the tracks and roads the line crosses. In the latter case, the passage stays on the ground when it can, goes over the tracks when it meets a track on the ground, and goes just under the tracks when it meets a road on the ground. A passage just under the tracks is an above-ground concourse beneath elevated tracks and an underground passage otherwise. Freight-only platforms do not belong to passenger station buildings ([supply and transport](17_supply-and-transport.md)). See [station building meshes](../geometries/Q_station-building-meshes.md) for geometry and rendering.

## 19.3. Entrances and transfers

At platforms belonging to a station building, residents walk from the station's exits to platforms and board or leave trains. They can transfer between platforms within a station. At platforms without a station building, they reach the platform directly from the nearest road. Stations with exits on both sides serve both sides of the railway and provide pedestrian routes through the station building. Station position and exits affect walkability nearby. See [public transport](18_public-transport.md) for lines and stops.

