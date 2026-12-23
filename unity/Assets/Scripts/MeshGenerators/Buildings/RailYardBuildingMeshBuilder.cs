using UnityEngine;
using System.Collections.Generic;
using System.Globalization;
using GeneratedModels;

/// <summary>
/// Railway depot (MODEL_RAIL_YARD) mesh generator. <see cref="RailYardLayout"/> plans the yard from the footprint and the terminal
/// (depot_node_id; shared with the power connection node for railway/monorail depots), and OpenSpaceLayout.RailYard the ground around its tracks.
///
/// - Tracks, wires, posts, and beams are the parts of the depot's own network (<see cref="YardProfile.TrackVariant"/>), laid at the height a
///   surface track lies, so the lead continues the line it is welded to. Tiles stretch only lengthwise; curves bend their vertices.
/// - yard_* parts of the model folder stand on the tracks' reference plane: buffer stops, the shed's bays, the washing machine, and walkways.
/// - Everything of these two follows the terrain vertex by vertex. The office, parking lot, and materials are placed as a plant's units are.
///
/// Trains stabled in the yard are not part of the mesh: TransitVehicleManager resolves the same plan and stands them at its berths.
///
/// Resolve terminal position from PathManager's node cache. If unloaded or in test scenes,
/// fall back to backend initial placement (short-edge midpoint for rectangular parcels; otherwise midpoint of the edge farthest from frontage;
/// front-edge midpoint for depots linking to a nearby network, i.e. LRT).
/// BuildingManager.OnTerminalNodeMoved regenerates this building after confirmed terminal movement.
///
/// If one double-track path connects to the terminal (LRT dedicated track 431 or combined double track), draw the lead
/// as double track with matching spacing. When connected tracks change, BuildingManager.OnDepotTerminalPathsChanged rebuilds this building.
///
/// Depots whose network also has non-track paths (LRT) link without a spur to the nearest running-network path within
/// DEPOT_LINK_RADIUS of the terminal (backend transit_route.depot_nearby_link). While no running path is welded to the terminal,
/// draw that link as tracks curving from the terminal leads into the path's nearest track. The judgment uses a slightly shorter
/// radius and requires the path to be at grade, so a drawn link is always one the core counts.
///
/// See city-genesis/docs/ja/geometries/F1_建物メッシュの生成方式.md for the overview.
/// </summary>
public class RailYardBuildingMeshBuilder : IBuildingMeshGenerator
{
    /// <summary>Height of the yard's tracks over the terrain (m), as a path's surface track.</summary>
    public const float TRACK_LIFT = RoadPartHeights.ROAD_SPLINE_OFFSET + RoadPartHeights.TRACK_ABOVE_SPLINE;

    /// <summary>Radius of the fence opening for a single-track lead (m).</summary>
    private const float LEAD_OPENING = 3f;

    /// <summary>Collider extrusion height (m), approximately overhead-wire post top.</summary>
    private const float COLLIDER_HEIGHT = 7f;

    /// <summary>How far a track crossing another lies below it (m), so that their beds do not share a plane.</summary>
    private const float CROSSING_SINK = .012f;

    /// <summary>Half-width of the sleepers a branch's sleepers and fastenings are cut at (m).</summary>
    private const float SLEEPER_HALF = 1.3f;

    /// <summary>Shortfall of the drawn-link radius versus the core's DEPOT_LINK_RADIUS (m), absorbing centerline sampling differences.</summary>
    private const float LINK_RADIUS_MARGIN = .5f;
    /// <summary>Minimum run along the path of a link curve (m), keeping a plausible LRT radius when the terminal is close to the track.</summary>
    private const float LINK_MIN_RUN = 12f;
    /// <summary>Lift over the path surface (m), avoiding Z-fighting where the link overlaps the path's own track.</summary>
    private const float LINK_SURFACE_LIFT = .005f;
    /// <summary>Height tolerance (m) treating the path as at grade where it is nearest the terminal. Elevated/underground paths get no drawn link.</summary>
    private const float LINK_GRADE_TOLERANCE = 1f;

    /// <summary>Terminal/lead rendering determined by the depot's running network and connected tracks.</summary>
    internal struct YardProfile
    {
        public bool LinksNearby;            // Links to a nearby path without a spur; initial terminal is the front-edge (vertex 0→1) midpoint.
        public HashSet<int> RunningVariants; // Path variants of the running network.
        public float LeadHalfSpacing;       // Half track-center spacing of double-track terminal leads. Zero for single track.
        public int TrackVariant;            // The network's plain track, whose parts the yard is laid with: its lowest-numbered track variant. 0 without master data.
        public int TrackType;               // Path type of that track, whose folder supplies parts its variant lacks.
        public int Product;                 // Vehicle goods the depot leases out. 0 without master data.
    }

    /// <summary>A depot's plan with what it was resolved from, shared by the detailed and the distant mesh.</summary>
    internal sealed class Site
    {
        public string Prefix;
        public Vector3 Center;       // center_point at its terrain height. The mesh is relative to it.
        public Vector2[] Footprint;
        public Vector2[] Ground;     // Parcel starting with its road-facing edge.
        public YardProfile Profile;
        public RailYardLayout Layout;
        public float LeadOpening => LEAD_OPENING + Profile.LeadHalfSpacing;
    }

    /// <summary>Meshes and materials being gathered. Temporary meshes are destroyed after combining.</summary>
    private sealed class Parts
    {
        public readonly List<CombineInstance> Instances = new List<CombineInstance>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<Mesh> Temporary = new List<Mesh>();
        public readonly Dictionary<string, Part> Yard = new Dictionary<string, Part>();

        public void Add(Part part, Matrix4x4 matrix)
        {
            if (part == null) return;
            for (int s = 0; s < part.Mesh.subMeshCount; s++)
            {
                Instances.Add(new CombineInstance { mesh = part.Mesh, subMeshIndex = s, transform = matrix });
                Materials.Add(part.Materials.Length > 0 ? part.Materials[Mathf.Min(s, part.Materials.Length - 1)] : null);
            }
        }
    }

    private sealed class Part
    {
        public Mesh Mesh;
        public Material[] Materials;
        public float Length => Mathf.Max(Mesh.bounds.size.z, .5f);
        public float From => Mesh.bounds.min.z;
    }

    /// <summary>Nearby path a terminal links to without a spur. Points are the rendering centerline (world); Closest is its point nearest the terminal.</summary>
    public sealed class NearbyLink
    {
        public PathSummary Path;
        public List<Vector3> Points;
        public Vector3 Closest;
        public long Revision;
    }

    /// <summary>
    /// (terminal node ID, running variants, radius) → nearest active path among the variants within the radius, or null.
    /// Null also when an active path among the variants is welded to the terminal. Supplied by PathManager.
    /// </summary>
    public static System.Func<int, ICollection<int>, float, NearbyLink> NearbyLinkProvider;

    /// <summary>Resolve and plan a depot. Null without a usable footprint; the layout has no rows where no track fits.</summary>
    internal static Site ResolveSite(BuildingSummary buildingData)
    {
        if (buildingData?.polygonArray == null || buildingData.polygonArray.Length < 3) return null;
        var site = new Site
        {
            Prefix = BuildingMeshUtils.ResolveModelNaming(buildingData).Prefix,
            Footprint = BuildingMeshUtils.GetFootprint(buildingData),
            Profile = ResolveProfile(buildingData),
        };
        if (buildingData.centerPointArray != null && buildingData.centerPointArray.Length >= 2)
        {
            float cx = buildingData.centerPointArray[0], cz = buildingData.centerPointArray[1];
            site.Center = new Vector3(cx, Utils.GetGroundHeight(new Vector3(cx, 1000f, cz)), cz);
        }
        Vector2[] parcelPolygon = BuildingMeshUtils.ResolveParcelContext(buildingData, out ParcelSummary parcel, out _);
        site.Ground = parcelPolygon != null && parcelPolygon.Length >= 3 ? OpenSpaceLayout.LotFacingRoad(parcelPolygon, site.Footprint) : site.Footprint;
        // Initial terminal placement depends on parcel vertex indices; inspect before normalizing winding.
        Vector2[] siteRing = ToLocalRing(parcel, site.Center) ?? site.Footprint;
        bool onFrontage = site.Profile.LinksNearby;
        site.Layout = RailYardLayout.Create(site.Footprint,
            ResolveTerminalNodeLocal(buildingData, site.Center, site.Footprint, siteRing, onFrontage),
            ResolveTerminalNodeLocal(null, site.Center, site.Footprint, siteRing, onFrontage),
            site.Profile.LeadHalfSpacing, buildingData.visual_variant2, BuildingMeshUtils.FindPartSuffix(site.Prefix, "yard_washer", 0) >= 0);
        return site;
    }

    /// <summary>Height of the running surface over the track part's origin (m): the part's top.</summary>
    internal static float RailTop(YardProfile profile) => TrackBounds(profile)?.max.y ?? 0f;

    /// <summary>Extent of the network's track part. Null without the model.</summary>
    internal static Bounds? TrackBounds(YardProfile profile)
    {
        foreach (string folder in TrackFolders(profile))
        {
            var model = InstancedPartRenderer.GetModel(folder + "/track");
            if (model?.render != null) return model.layout;
        }
        return null;
    }

    /// <summary>The network's track part for the current rendering LOD. Null without the model.</summary>
    internal static GameObject TrackModel(YardProfile profile)
    {
        foreach (string folder in TrackFolders(profile))
            if (BuildingMeshUtils.GetPartAtPath(folder + "/track") is GameObject model) return model;
        return null;
    }

    private static IEnumerable<string> TrackFolders(YardProfile profile)
    {
        if (profile.TrackVariant > 0) yield return PathParts.Folder(profile.TrackVariant, Constants.PATH_APPEARANCE_STANDARD);
        yield return PathParts.ROOT + profile.TrackType;
    }

    public BuildingMeshResult Generate(BuildingSummary buildingData, bool isDynamic = false)
    {
        Site site = ResolveSite(buildingData);
        if (site == null)
        {
            Debug.LogWarning($"[RailYardBMB] 底面ポリゴンが不正です (Building ID: {buildingData?.agent_id})。白い箱にフォールバックします。");
            return BuildingMeshBuilder.GenerateSimpleBuilding(null, 1, LocalConstants.FLOOR_HEIGHT);
        }
        RailYardLayout layout = site.Layout;
        var parts = new Parts();
        Part track = LoadTrackPart(site.Profile, "track", parts.Temporary);
        if (track == null || layout.Rows.Count == 0)
        {
            foreach (Mesh temp in parts.Temporary) Object.Destroy(temp);
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING,
                $"[RailYardBMB] agent={buildingData.agent_id} 線路を敷けない(敷地形状またはパーツ未配置)。白い箱にフォールバック");
            return BuildingMeshBuilder.GenerateSimpleBuilding(site.Footprint, 1, LocalConstants.FLOOR_HEIGHT);
        }
        bool electrified = site.Profile.TrackVariant > 0 && (MasterDataStore.Instance.GetPathMaster(site.Profile.TrackVariant)?.wire_spacing ?? 0f) > 0f;
        Part wire = electrified ? LoadTrackPart(site.Profile, "wire", parts.Temporary) : null;

        PlaceTracks(layout, track, wire, parts);
        if (electrified) PlacePortals(layout, LoadTrackPart(site.Profile, "pole", parts.Temporary), LoadTrackPart(site.Profile, "beam", parts.Temporary), parts);
        PlaceYard(site, parts);
        NearbyLink link = ResolveNearbyLink(buildingData, site.Profile);
        if (link != null) PlaceNearbyLink(link, site, track, wire, parts);

        TerrainOffsetSampler terrain = isDynamic ? new TerrainOffsetSampler(site.Center) : null;
        if (terrain != null) ConformToTerrain(terrain, parts.Instances, parts.Materials, parts.Temporary);

        BuildingMeshResult ground = OpenSpaceBuildingMeshBuilder.BuildRailYard(buildingData, site, isDynamic);
        if (ground?.ColliderMesh != null) parts.Temporary.Add(ground.ColliderMesh);
        if (ground?.Mesh != null)
        {
            parts.Temporary.Add(ground.Mesh);
            if (ground.Mesh.vertexCount > 0)
                BuildingMeshUtils.AddSubMeshInstances(ground.Mesh, Matrix4x4.identity, ground.Materials, parts.Instances, parts.Materials, parts.Temporary);
        }

        UnityLog.If(LocalConstants.UNITY_LOG_BUILDING,
            $"[RailYardBMB] agent={buildingData.agent_id} prefix={site.Prefix} tracks={layout.Rows.Count} instances={parts.Instances.Count}");

        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.CombineMeshes(parts.Instances.ToArray(), false, true);
        mesh.RecalculateBounds();
        foreach (Mesh temp in parts.Temporary) Object.Destroy(temp);

        // The whole site is one block to click on, as high as the wires and the shed.
        Mesh collider = BuildingMeshBuilder.GenerateColliderMesh(site.Footprint, COLLIDER_HEIGHT);
        if (terrain != null && collider != null)
        {
            // Conform each footprint vertex to terrain so uphill tracks do not exceed collider top.
            Vector3[] vertices = collider.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i].y += terrain.Offset(vertices[i].x, vertices[i].z);
            collider.vertices = vertices;
            collider.RecalculateNormals();
            collider.RecalculateBounds();
        }
        return BuildingMeshBuilder.MergeSubMeshes(new BuildingMeshResult(mesh, parts.Materials.ToArray(), collider));
    }

    private static Vector3 At(RailYardLayout layout, Vector2 uv, float y = TRACK_LIFT)
    {
        Vector2 local = layout.ToLocal(uv);
        return new Vector3(local.x, y, local.y);
    }

    /// <summary>Rotation of a part whose +Z points along the yard's U (toward the terminal), or away from it.</summary>
    private static Quaternion Facing(RailYardLayout layout, bool reversed = false)
        => Quaternion.LookRotation(new Vector3(layout.U.x, 0f, layout.U.y) * (reversed ? -1f : 1f), Vector3.up);

    private static void PlaceTracks(RailYardLayout layout, Part track, Part wire, Parts parts)
    {
        Quaternion rotation = Facing(layout);
        void Tile(Part part, RailYardLayout.TrackRow row)
        {
            if (part == null) return;
            float length = row.StraightEnd - row.StraightStart;
            int count = Mathf.Max(1, Mathf.RoundToInt(length / part.Length));
            float step = length / count;
            for (int i = 0; i < count; i++)
                parts.Add(part, Matrix4x4.TRS(At(layout, new Vector2(row.StraightStart + i * step, row.V)), rotation, new Vector3(1f, 1f, step / part.Length))
                    * Matrix4x4.Translate(new Vector3(0f, 0f, -part.From)));
        }
        foreach (RailYardLayout.TrackRow row in layout.Rows) { Tile(track, row); Tile(wire, row); }
        foreach (RailYardLayout.Curve curve in layout.Curves)
        {
            var bend = new Bend(layout, curve.P0, curve.P1, curve.P2, curve.P3);
            PlaceAlong(bend, track, parts, curve.Crossing ? _ => -CROSSING_SINK : null, curve.JoinPoint, curve.JoinDirection);
            PlaceAlong(bend, wire, parts);
        }
    }

    /// <summary>
    /// Posts and beams of the network's own overhead equipment. A path's beam spans one track, so a portal lines up one per track width,
    /// each stretched to its share as a path stretches it between its posts.
    /// </summary>
    private static void PlacePortals(RailYardLayout layout, Part pole, Part beam, Parts parts)
    {
        Quaternion rotation = Facing(layout), reversed = Facing(layout, true);
        foreach (RailYardLayout.Portal portal in layout.Portals)
        {
            float middle = (portal.Low + portal.High) * .5f;
            // The pole part is the right-hand one, its arms toward -X (+V): it stands as is on the low side and turned around on the high side.
            foreach (float v in portal.Posts)
                parts.Add(pole, Matrix4x4.TRS(At(layout, new Vector2(portal.U, v)), v < middle ? rotation : reversed, Vector3.one));
            if (beam == null) continue;
            int spans = Mathf.Max(1, Mathf.RoundToInt((portal.High - portal.Low) / RailYardLayout.TRACK_SPACING));
            float span = (portal.High - portal.Low) / spans;
            for (int i = 0; i < spans; i++)
                parts.Add(beam, Matrix4x4.TRS(At(layout, new Vector2(portal.U, portal.Low + span * (i + .5f))), rotation, new Vector3(span / beam.Mesh.bounds.size.x, 1f, 1f)));
        }
    }

    /// <summary>
    /// The model folder's own parts on the tracks: a buffer stop at every dead end, the walkways, the washing machine, and the shed.
    /// The shed is put together from parts one bay long: yard_shed covers one track, yard_shed_side closes it along both outer tracks
    /// (authored for the +X side), and yard_shed_front and yard_shed_rear close one track's end each.
    /// </summary>
    private static void PlaceYard(Site site, Parts parts)
    {
        RailYardLayout layout = site.Layout;
        Quaternion rotation = Facing(layout);
        Part Load(string name)
        {
            if (!parts.Yard.TryGetValue(name, out Part part))
                parts.Yard[name] = part = Combine(BuildingMeshUtils.GetPartNoPosition(site.Prefix, name, 0, true), parts.Temporary);
            return part;
        }
        foreach (RailYardLayout.TrackRow row in layout.Rows)
            parts.Add(Load("yard_stop"), Matrix4x4.TRS(At(layout, new Vector2(row.StraightStart, row.V)), rotation, Vector3.one));

        if (layout.Walks.Count > 0 && Load("yard_walk") is Part walk)
            foreach (RailYardLayout.Walk run in layout.Walks)
            {
                int count = Mathf.Max(1, Mathf.RoundToInt((run.End - run.Start) / walk.Length));
                float step = (run.End - run.Start) / count;
                for (int i = 0; i < count; i++)
                    parts.Add(walk, Matrix4x4.TRS(At(layout, new Vector2(run.Start + (i + .5f) * step, run.V)), rotation, new Vector3(1f, 1f, step / walk.Length)));
            }

        if (layout.Washer is Vector2 washer)
            parts.Add(Load("yard_washer"), Matrix4x4.TRS(At(layout, washer), rotation, Vector3.one));

        foreach (var (name, matrix) in ShedParts(layout))
            parts.Add(Load(name), matrix);
    }

    /// <summary>The shed's parts and where they stand, over the tracks' reference plane at the terrain height of the site's center.</summary>
    internal static IEnumerable<(string name, Matrix4x4 matrix)> ShedParts(RailYardLayout layout)
    {
        if (!(layout.Shed is RailYardLayout.ShedPlan shed)) yield break;
        Quaternion rotation = Facing(layout), reversed = Facing(layout, true);
        for (int bay = 0; bay < shed.Bays; bay++)
        {
            float u = shed.Start + (bay + .5f) * RailYardLayout.SHED_BAY;
            for (int i = 0; i < shed.Rows; i++)
                yield return ("yard_shed", Matrix4x4.TRS(At(layout, new Vector2(u, layout.Rows[shed.FirstRow + i].V)), rotation, Vector3.one));
            // +X is toward -V.
            yield return ("yard_shed_side", Matrix4x4.TRS(At(layout, new Vector2(u, shed.Low)), rotation, Vector3.one));
            yield return ("yard_shed_side", Matrix4x4.TRS(At(layout, new Vector2(u, shed.High)), reversed, Vector3.one));
        }
        for (int i = 0; i < shed.Rows; i++)
        {
            float v = layout.Rows[shed.FirstRow + i].V;
            yield return ("yard_shed_front", Matrix4x4.TRS(At(layout, new Vector2(shed.End, v)), rotation, Vector3.one));
            yield return ("yard_shed_rear", Matrix4x4.TRS(At(layout, new Vector2(shed.Start, v)), rotation, Vector3.one));
        }
    }

    /// <summary>
    /// Resolve terminal-node local XZ (depot_node_id, same as infra_node_id when shared).
    /// If absent from PathManager node cache (unloaded/test scenes), fall back to a position mimicking
    /// backend initial placement (crud_agents._connection_node_position):
    /// front-edge midpoint for onFrontage; short-edge midpoint for rectangular siteRing parcels;
    /// otherwise midpoint of the edge farthest from frontage/front edge. Matches unless the user moved the terminal.
    /// </summary>
    private static Vector2 ResolveTerminalNodeLocal(BuildingSummary buildingData, Vector3 centerPointWorld,
        Vector2[] footprint, Vector2[] siteRing, bool onFrontage)
    {
        int nodeId = buildingData == null ? 0 : buildingData.depot_node_id > 0 ? buildingData.depot_node_id : buildingData.infra_node_id;
        if (nodeId > 0)
        {
            PathManager pathManager = Object.FindAnyObjectByType<PathManager>();
            NodeData node = pathManager != null ? pathManager.GetNodeData(nodeId) : null;
            if (node != null)
            {
                Vector3 abs = node.GetAbsolutePosition();
                return new Vector2(abs.x - centerPointWorld.x, abs.z - centerPointWorld.z);
            }
        }

        int n = footprint.Length;
        if (onFrontage) return (footprint[0] + footprint[1 % n]) * 0.5f;
        if (RailYardLayout.TryGetRectangleShortSideMidpoint(siteRing, out Vector2 shortSide)) return shortSide;

        // Fallback: midpoint of edge farthest from front edge (vertex 0→1).
        Vector2 frontA = footprint[0];
        Vector2 frontB = footprint[1 % n];
        Vector2 best = (footprint[0] + footprint[n / 2]) * 0.5f;
        float bestDist = -1f;
        for (int i = 1; i < n; i++)
        {
            Vector2 mid = (footprint[i] + footprint[(i + 1) % n]) * 0.5f;
            float dist = PolylineUtils.DistanceToSegment(mid, frontA, frontB);
            if (dist > bestDist)
            {
                bestDist = dist;
                best = mid;
            }
        }
        return best;
    }

    /// <summary>Transform parcel polygon to local XZ relative to center_point, preserving vertex indices (null if no parcel).</summary>
    private static Vector2[] ToLocalRing(ParcelSummary parcel, Vector3 centerPointWorld)
    {
        float[][] polygon = parcel?.GetPolygonArray();
        if (polygon == null || polygon.Length < 3) return null;
        var ring = new Vector2[polygon.Length];
        for (int i = 0; i < polygon.Length; i++)
            ring[i] = new Vector2(polygon[i][0] - centerPointWorld.x, polygon[i][1] - centerPointWorld.z);
        return ring;
    }

    /// <summary>
    /// Raise internal-equipment vertices (tracks/wires/posts/stops/shed) to terrain elevation at their horizontal positions.
    /// Preserve relative heights (rail surface/wire/shed eaves), keeping posts/walls vertical while following slopes.
    /// Straight sections share meshes with placement matrices; combine per material before moving vertices.
    /// </summary>
    private static void ConformToTerrain(TerrainOffsetSampler terrain,
        List<CombineInstance> combineInstances, List<Material> materials, List<Mesh> temporaryMeshes)
    {
        var groupMaterials = new List<Material>();
        var groups = new List<List<CombineInstance>>();
        for (int i = 0; i < combineInstances.Count; i++)
        {
            int group = groupMaterials.IndexOf(materials[i]);
            if (group < 0)
            {
                group = groups.Count;
                groupMaterials.Add(materials[i]);
                groups.Add(new List<CombineInstance>());
            }
            groups[group].Add(combineInstances[i]);
        }
        combineInstances.Clear();
        materials.Clear();
        for (int g = 0; g < groups.Count; g++)
        {
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(groups[g].ToArray(), true, true);
            Vector3[] vertices = mesh.vertices;
            for (int v = 0; v < vertices.Length; v++)
                vertices[v].y += terrain.Offset(vertices[v].x, vertices[v].z);
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            temporaryMeshes.Add(mesh);
            combineInstances.Add(new CombineInstance { mesh = mesh, subMeshIndex = 0, transform = Matrix4x4.identity });
            materials.Add(groupMaterials[g]);
        }
    }

    /// <summary>
    /// Return terrain elevation minus center_point terrain elevation at center-relative local XZ.
    /// Sample only terrain-grid vertices; interpolate on grid triangles (diagonal from XZ minimum to maximum),
    /// matching terrain-following ground panels (BuildingMeshBuilder.GenerateTerrainSurfaceMesh).
    /// Far fewer samples than per-vertex terrain lookups (track tiles have many vertices).
    /// Use 1m-grid interpolation while terrain is unloaded; rebuild the building when terrain arrives.
    /// </summary>
    private sealed class TerrainOffsetSampler
    {
        private readonly Vector3 center;
        private readonly Vector2 origin;
        private readonly Vector2 spacing;
        private readonly Dictionary<Vector2Int, float> heights = new Dictionary<Vector2Int, float>();

        public TerrainOffsetSampler(Vector3 center)
        {
            this.center = center;
            if (!Utils.TryGetTerrainGrid(center, out origin, out spacing))
            {
                origin = Vector2.zero;
                spacing = Vector2.one;
            }
        }

        public float Offset(float localX, float localZ)
        {
            float gx = (localX + center.x - origin.x) / spacing.x;
            float gz = (localZ + center.z - origin.y) / spacing.y;
            int x = Mathf.FloorToInt(gx), z = Mathf.FloorToInt(gz);
            float fx = gx - x, fz = gz - z;
            float h00 = Height(x, z), h11 = Height(x + 1, z + 1);
            float h = fx >= fz
                ? h00 + (Height(x + 1, z) - h00) * fx + (h11 - Height(x + 1, z)) * fz
                : h00 + (Height(x, z + 1) - h00) * fz + (h11 - Height(x, z + 1)) * fx;
            return h - center.y;
        }

        private float Height(int x, int z)
        {
            var key = new Vector2Int(x, z);
            if (!heights.TryGetValue(key, out float h))
            {
                h = Utils.GetGroundHeight(new Vector3(origin.x + x * spacing.x, 1000f, origin.y + z * spacing.y));
                heights.Add(key, h);
            }
            return h;
        }
    }

    /// <summary>
    /// Derive terminal placement/lead rendering. Terminal position follows the running network of line types using
    /// the depot's vehicle goods (agent_master.supply). Networks with any non-track path (LRT) link to a nearby path and use front-edge terminals
    /// (same test as backend transit_route.depot_links_nearby).
    /// If connected track paths have at least two tracks, leads are double track with matching spacing
    /// (network alone is insufficient because single/double tracks coexist). With no connected tracks (unconnected/unloaded),
    /// draw using the network's minimum track count (single if available; double for LRT networks with double tracks only).
    /// Without master data (e.g. test scenes), use railway-depot rendering.
    /// </summary>
    private static YardProfile ResolveProfile(BuildingSummary building)
    {
        var profile = new YardProfile { TrackType = Constants.PATH_TRACK };
        MasterDataStore store = MasterDataStore.Instance;
        if (store == null || !store.GetAgentMasterDictionary().TryGetValue(building.variant, out var agent) || agent.supply == null)
            return profile;
        profile.Product = agent.supply.Value;
        var paths = store.GetPathMasterDictionary();
        var running = new HashSet<int>();
        bool linksNearby = false;
        float networkLead = float.MaxValue;
        foreach (var transit in store.GetTransitMasterDictionary().Values)
        {
            if (transit.vehicle != agent.supply) continue;
            foreach (List<int> variants in new[] { transit.route_path_variants, transit.stop_path_variants })
            {
                if (variants == null) continue;
                foreach (int variant in variants)
                {
                    if (!paths.TryGetValue(variant, out PathMasterItem path)) continue;
                    bool track = TrackIntersectionMeshGenerator.IsTrackType(path.type);
                    running.Add(variant);
                    linksNearby |= !track;
                    if (!track) continue;
                    networkLead = Mathf.Min(networkLead, LeadHalfSpacing(path.width, path.lanes ?? 1, path.center_width ?? 0f));
                    if (profile.TrackVariant != 0 && variant >= profile.TrackVariant) continue;
                    profile.TrackVariant = variant;
                    profile.TrackType = path.type;
                }
            }
        }
        profile.LinksNearby = linksNearby;
        profile.RunningVariants = running;
        profile.LeadHalfSpacing = ConnectedLeadHalfSpacing(building) ?? (networkLead < float.MaxValue ? networkLead : 0f);
        return profile;
    }

    /// <summary>
    /// Lead half track-center spacing (zero for single track) and the nearby link's path and centerline revision.
    /// Connected/nearby path changes affect appearance without changing building version, so BuildingManager includes this in the reuse key.
    /// </summary>
    public static string ResolveLeadKey(BuildingSummary building)
    {
        YardProfile profile = ResolveProfile(building);
        string spacing = profile.LeadHalfSpacing.ToString("R", CultureInfo.InvariantCulture);
        NearbyLink link = ResolveNearbyLink(building, profile);
        if (link == null) return spacing;
        return string.Concat(spacing, "/", link.Path.path_id.ToString(CultureInfo.InvariantCulture), ":",
            link.Revision.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Nearby path to draw a link to, or null (spur welded, nothing within the radius, or the path is not at grade there).</summary>
    private static NearbyLink ResolveNearbyLink(BuildingSummary building, YardProfile profile)
    {
        if (!profile.LinksNearby || NearbyLinkProvider == null || building.depot_node_id <= 0) return null;
        NearbyLink link = NearbyLinkProvider(building.depot_node_id, profile.RunningVariants,
            Constants.DEPOT_LINK_RADIUS - LINK_RADIUS_MARGIN);
        if (link == null) return null;
        float grade = Utils.GetGroundHeight(new Vector3(link.Closest.x, 1000f, link.Closest.z)) + RoadPartHeights.ROAD_SPLINE_OFFSET;
        return Mathf.Abs(link.Closest.y - grade) <= LINK_GRADE_TOLERANCE ? link : null;
    }

    /// <summary>
    /// Draw link tracks from the terminal leads into the link path's nearest track, in UV coordinates (line = path centerline).
    /// Each lead curves toward its own side along the path (a single lead both ways), meeting the track tangentially
    /// at least LINK_MIN_RUN along the path. Beside a street with embedded tracks, the yard's track sinks until its rails are flush with the
    /// street at its edge, and the path's lrt_track/lrt_wire continue on its surface (carriageway or sidewalk top).
    /// </summary>
    private static void PlaceNearbyLink(NearbyLink link, Site site, Part yardTrack, Part yardWire, Parts parts)
    {
        RailYardLayout layout = site.Layout;
        List<Vector2> line = link.Points.ConvertAll(p => layout.ToUV(new Vector2(p.x - site.Center.x, p.z - site.Center.z)));
        if (line.Count < 2) return;
        PathSummary path = link.Path;
        bool embedded = LrtRoadParts.IsEmbedded(path.path_variant);
        Part streetTrack = null, streetWire = null;
        if (embedded)
        {
            string folder = PathParts.Folder(path);
            streetTrack = LoadPathPart(folder + "/lrt_track", parts.Temporary);
            streetWire = (MasterDataStore.Instance?.GetPathMaster(path.path_variant)?.wire_spacing ?? 0) > 0 ? LoadPathPart(folder + "/lrt_wire", parts.Temporary) : null;
            if (streetTrack == null) return;
        }

        RoadPath.GetPathMasterParams(path, out float width, out float sidewalk, out _, out _, out _, out _, out _, out _, out _, out _, out _);
        float half = width * .5f, carriage = half - sidewalk;
        float road = RoadPartHeights.ROAD_SPLINE_OFFSET + LINK_SURFACE_LIFT + RoadPartHeights.BODY_ABOVE_SPLINE;
        float walk = embedded ? RoadPartHeights.ROAD_SPLINE_OFFSET + LINK_SURFACE_LIFT + RoadEquipmentGenerator.SurfaceHeight(path, "sidewalk") : 0f;
        float Distance(Vector2 uv) => ProjectOnPolyline(line, uv, out _, out _);
        float DistanceAt(Vector3 local) => Distance(layout.ToUV(new Vector2(local.x, local.z)));

        List<float> laterals = LrtRoadParts.TrackLaterals(path);
        foreach (var (start, side) in layout.LeadEnds)
        {
            float away = ProjectOnPolyline(line, start, out int segment, out Vector2 closest);
            Vector2 tangent = (line[segment + 1] - line[segment]).normalized;
            float offset = Vector2.Dot(start - closest, new Vector2(tangent.y, -tangent.x));
            float lateral = laterals[0];
            foreach (float candidate in laterals)
                if (Mathf.Abs(offset - candidate) < Mathf.Abs(offset - lateral)) lateral = candidate;
            // UV +V is the lead's left; side -1 turns toward -V.
            int sign = Mathf.Abs(tangent.y) < 1e-3f ? side : tangent.y * side > 0f ? 1 : -1;
            float approach = Mathf.Abs(offset - lateral);
            float run = Mathf.Max(approach, LINK_MIN_RUN);
            Vector2 center = WalkPolyline(line, segment, closest, run, sign, out Vector2 endTangent);
            Vector2 end = center + new Vector2(endTangent.y, -endTangent.x) * lateral;
            var bend = new Bend(layout, start, start + Vector2.right * (approach * .55f), end - endTangent * (sign * run * .55f), end);
            if (!embedded)
            {
                PlaceAlong(bend, yardTrack, parts, _ => LINK_SURFACE_LIFT);
                PlaceAlong(bend, yardWire, parts, _ => LINK_SURFACE_LIFT);
                continue;
            }
            Bend street = bend;
            if (away > half)
            {
                float edge = 0f;
                for (int k = 1; k <= 64 && Distance(bend.Point(k / 64f)) > half; k++) edge = k / 64f;
                float sink = walk + LrtRoadParts.EMBEDDED_RAIL_TOP - yardTrack.Mesh.bounds.max.y - TRACK_LIFT;
                float Lift(Vector3 local) => sink * Mathf.InverseLerp(away, half, DistanceAt(local));
                Bend yard = bend.Split(edge, out street);
                PlaceAlong(yard, yardTrack, parts, Lift);
                PlaceAlong(yard, yardWire, parts);
            }
            float Surface(Vector3 local) => (DistanceAt(local) > carriage ? walk : road) - TRACK_LIFT;
            PlaceAlong(street, streetTrack, parts, Surface);
            PlaceAlong(street, streetWire, parts, Surface);
        }
    }

    /// <summary>Distance from point to the polyline, with the nearest segment index and point.</summary>
    private static float ProjectOnPolyline(List<Vector2> line, Vector2 point, out int segment, out Vector2 closest)
    {
        segment = 0;
        closest = line[0];
        float best = float.MaxValue;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            Vector2 candidate = PolylineUtils.ClosestPointOnSegment(point, line[i], line[i + 1]);
            float distance = (candidate - point).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            segment = i;
            closest = candidate;
        }
        return Mathf.Sqrt(best);
    }

    /// <summary>
    /// Point reached by moving distance along the polyline from a point on segment, forward (sign=1) or backward (-1),
    /// and the start→end direction of the segment it lands on. Stops at the polyline ends.
    /// </summary>
    private static Vector2 WalkPolyline(List<Vector2> line, int segment, Vector2 from, float distance, int sign, out Vector2 tangent)
    {
        Vector2 point = from;
        tangent = (line[segment + 1] - line[segment]).normalized;
        for (int i = segment; i >= 0 && i + 1 < line.Count; i += sign)
        {
            Vector2 a = line[i], b = line[i + 1];
            if ((b - a).sqrMagnitude > 1e-8f) tangent = (b - a).normalized;
            Vector2 target = sign > 0 ? b : a;
            float remaining = Vector2.Distance(point, target);
            if (distance <= remaining) return point + tangent * (sign * distance);
            distance -= remaining;
            point = target;
        }
        return point;
    }

    /// <summary>Lead half-spacing determined by connected track paths. Null if none connect.</summary>
    private static float? ConnectedLeadHalfSpacing(BuildingSummary building)
    {
        int nodeId = building.depot_node_id > 0 ? building.depot_node_id : building.infra_node_id;
        var connected = nodeId > 0 ? TrackPath.ConnectedPathsProvider?.Invoke(nodeId) : null;
        if (connected == null) return null;
        float? spacing = null;
        foreach (PathSummary path in connected)
        {
            if (!TrackIntersectionMeshGenerator.IsTrackType(path.path_type)) continue;
            TrackPath.GetTrackMasterParams(path, out float width, out int lanes, out _, out _, out _, out _, out _, out _);
            spacing = Mathf.Max(spacing ?? 0f, LeadHalfSpacing(width, lanes, TrackPath.GetTrackCenterWidth(path)));
        }
        return spacing;
    }

    /// <summary>Half track-center spacing for paths with at least two tracks (includes central gap at island-platform stations). Zero for single track.</summary>
    private static float LeadHalfSpacing(float width, int lanes, float centerWidth)
    {
        return lanes >= 2 ? Mathf.Abs(TrackPath.GetTrackCenterOffset(width, lanes, 0, centerWidth)) : 0f;
    }

    /// <summary>A cubic Bezier in the yard's UV coordinates, parameterized by arc length.</summary>
    private sealed class Bend
    {
        private const int Samples = 96;
        public readonly RailYardLayout Layout;
        public readonly Vector2 P0, P1, P2, P3;
        private readonly float[] lengths = new float[Samples + 1];
        public float Length => lengths[Samples];

        public Bend(RailYardLayout layout, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
        {
            Layout = layout; P0 = p0; P1 = p1; P2 = p2; P3 = p3;
            Vector2 previous = p0;
            for (int i = 1; i <= Samples; i++)
            {
                Vector2 point = Point(i / (float)Samples);
                lengths[i] = lengths[i - 1] + Vector2.Distance(previous, point);
                previous = point;
            }
        }

        public Vector2 Point(float t) => PolylineUtils.CubicBezierPoint(P0, P1, P2, P3, t);
        public Vector2 Tangent(float t) => 3f * (1f - t) * (1f - t) * (P1 - P0) + 6f * (1f - t) * t * (P2 - P1) + 3f * t * t * (P3 - P2);

        public float Parameter(float distance)
        {
            int i = System.Array.BinarySearch(lengths, Mathf.Clamp(distance, 0f, Length));
            if (i >= 0) return i / (float)Samples;
            i = Mathf.Clamp(~i, 1, Samples);
            return (i - 1 + (distance - lengths[i - 1]) / (lengths[i] - lengths[i - 1])) / Samples;
        }

        /// <summary>The part before t, and the rest.</summary>
        public Bend Split(float t, out Bend rest)
        {
            Vector2 a = Vector2.Lerp(P0, P1, t), b = Vector2.Lerp(P1, P2, t), c = Vector2.Lerp(P2, P3, t);
            Vector2 d = Vector2.Lerp(a, b, t), e = Vector2.Lerp(b, c, t), middle = Vector2.Lerp(d, e, t);
            rest = new Bend(Layout, middle, e, c, P3);
            return new Bend(Layout, P0, a, d, middle);
        }
    }

    /// <summary>
    /// Tile a part along a bend, bending its vertices along arc length so neighboring tiles meet at identical positions/tangents.
    /// lift adds height by each bent vertex's local position. With joinDirection, the tiles are cut at the edge of the track through joinPoint.
    /// </summary>
    private static void PlaceAlong(Bend bend, Part part, Parts parts, System.Func<Vector3, float> lift = null, Vector2 joinPoint = default, Vector2? joinDirection = null)
    {
        if (part == null || bend.Length < .01f) return;
        int tiles = Mathf.Max(1, Mathf.RoundToInt(bend.Length / part.Length));
        float step = bend.Length / tiles;
        Vector3[] authored = part.Mesh.vertices;
        for (int tile = 0; tile < tiles; tile++)
        {
            var vertices = new Vector3[authored.Length];
            for (int v = 0; v < vertices.Length; v++)
            {
                Vector3 local = authored[v];
                float t = bend.Parameter((tile + (local.z - part.From) / part.Length) * step);
                Vector2 at = bend.Layout.ToLocal(bend.Point(t)), tangent = bend.Tangent(t);
                Vector2 forward = (bend.Layout.U * tangent.x + bend.Layout.V * tangent.y).normalized;
                vertices[v] = new Vector3(at.x + forward.y * local.x, local.y + TRACK_LIFT, at.y - forward.x * local.x);
                if (lift != null) vertices[v].y += lift(vertices[v]);
            }
            Mesh mesh = Object.Instantiate(part.Mesh);
            mesh.vertices = vertices;
            if (joinDirection is Vector2 direction) CutAtTrack(mesh, part, vertices, bend, joinPoint, direction);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            parts.Temporary.Add(mesh);
            parts.Add(new Part { Mesh = mesh, Materials = part.Materials }, Matrix4x4.identity);
        }
    }

    /// <summary>
    /// Cut a branch's bed and sleepers at the outer edge of the track it runs into, so the two join without a gap or overlapping surfaces.
    /// Ballast is cut where the other track's crest ends, and sleepers at the other sleepers' ends. Rails run on.
    /// </summary>
    private static void CutAtTrack(Mesh mesh, Part part, Vector3[] vertices, Bend bend, Vector2 joinPoint, Vector2 joinDirection)
    {
        Vector2 outward = new Vector2(-joinDirection.y, joinDirection.x);
        outward *= Mathf.Sign(Vector2.Dot(bend.P0 - joinPoint, outward));
        Vector2 worldOutward = bend.Layout.U * outward.x + bend.Layout.V * outward.y, joinLocal = bend.Layout.ToLocal(joinPoint);
        Vector3 normal = new Vector3(worldOutward.x, 0f, worldOutward.y), origin = new Vector3(joinLocal.x, 0f, joinLocal.y);
        Vector3[] authored = part.Mesh.vertices;
        // Thin single beams have no sleepers. Each of their submeshes joins at its own cross-section.
        bool beam = part.Mesh.bounds.size.x < 2f;
        var cutVertices = new List<Vector3>(vertices);
        var uvs = new List<Vector2>(part.Mesh.uv);
        while (uvs.Count < vertices.Length) uvs.Add(Vector2.zero);
        var colors = new List<Color>(part.Mesh.colors);
        bool coloured = colors.Count == vertices.Length;
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] indices = part.Mesh.GetTriangles(sub);
            string name = part.Materials[Mathf.Min(sub, part.Materials.Length - 1)]?.name ?? "";
            float edge = 0f;
            if (beam) foreach (int index in indices) edge = Mathf.Max(edge, Mathf.Abs(authored[index].x));
            else if (name.StartsWith("PATH_ROADBED"))
            {
                float top = float.MinValue;
                foreach (int index in indices) top = Mathf.Max(top, authored[index].y);
                foreach (int index in indices) if (authored[index].y > top - .01f) edge = Mathf.Max(edge, Mathf.Abs(authored[index].x));
            }
            else if (!name.StartsWith("PATH_RAIL") || name.StartsWith("PATH_RAIL_METAL")) edge = SLEEPER_HALF;
            if (edge == 0f) continue;
            var triangles = new List<int>();
            for (int f = 0; f < indices.Length; f += 3)
            {
                var polygon = new List<int>(4);
                for (int k = 0; k < 3; k++)
                {
                    int a = indices[f + k], b = indices[f + (k + 1) % 3];
                    float da = Vector3.Dot(vertices[a] - origin, normal) - edge;
                    float db = Vector3.Dot(vertices[b] - origin, normal) - edge;
                    if (da >= 0f) polygon.Add(a);
                    if ((da >= 0f) == (db >= 0f)) continue;
                    float ratio = da / (da - db);
                    polygon.Add(cutVertices.Count);
                    cutVertices.Add(Vector3.Lerp(vertices[a], vertices[b], ratio));
                    uvs.Add(Vector2.Lerp(uvs[a], uvs[b], ratio));
                    if (coloured) colors.Add(Color.Lerp(colors[a], colors[b], ratio));
                }
                for (int k = 1; k + 1 < polygon.Count; k++)
                {
                    triangles.Add(polygon[0]); triangles.Add(polygon[k]); triangles.Add(polygon[k + 1]);
                }
            }
            mesh.SetVertices(cutVertices);
            mesh.SetTriangles(triangles, sub);
        }
        mesh.SetUVs(0, uvs);
        if (coloured) mesh.SetColors(colors);
    }

    /// <summary>
    /// A part of the yard's track (see <see cref="YardProfile.TrackVariant"/>) for the current rendering LOD, with the shared path materials.
    /// Ballasted track gets the vertex colors the path generator records, which its material reads.
    /// </summary>
    private static Part LoadTrackPart(YardProfile profile, string name, List<Mesh> temporary)
    {
        foreach (string folder in TrackFolders(profile))
        {
            Part part = LoadPathPart(folder + "/" + name, temporary);
            if (part == null) continue;
            if (name == "track" && System.Array.Exists(part.Materials, RoadPath.IsTrackSurface))
                part.Mesh.colors = System.Array.ConvertAll(part.Mesh.vertices, v => RoadPath.TrackTileColor(v, part.Mesh.bounds));
            return part;
        }
        return null;
    }

    /// <summary>Path part as a combined mesh with pooled road materials (same materials as the path's own parts). Null if absent.</summary>
    private static Part LoadPathPart(string path, List<Mesh> temporary)
    {
        Part part = Combine(BuildingMeshUtils.GetPartAtPath(path), temporary);
        if (part != null) part.Materials = System.Array.ConvertAll(part.Materials, RoadPath.GetOrCreateRoadMaterial);
        return part;
    }

    /// <summary>Every object of a part prefab as one mesh, which the caller destroys through temporary. Null if the part is absent.</summary>
    private static Part Combine(GameObject prefab, List<Mesh> temporary)
    {
        if (prefab == null) return null;
        Mesh mesh = BuildingMeshUtils.CombineModuleMeshes(prefab, out Material[] materials);
        if (mesh == null) return null;
        temporary.Add(mesh);
        return new Part { Mesh = mesh, Materials = materials ?? new Material[0] };
    }
}
