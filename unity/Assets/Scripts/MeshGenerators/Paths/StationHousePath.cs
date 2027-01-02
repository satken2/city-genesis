using UnityEngine;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;

/// <summary>
/// Station-house path (PATH_STATION_HOUSE, model_type="station_house") mesh generator.
///
/// Stations are waypoint polylines rendered in three elements:
///   1. Passage: passage_mode selects over the tracks / ground / just under the tracks. Over the tracks and on the ground,
///      each anchor sits at terrain elevation directly below its XZ and the body prefab supplies deck clearance and piers
///      (origin=ground; actual-size placement without width stretching). Under the tracks, the floor is level, a fixed drop
///      below the lowest elevated track the passage crosses; where that floor would lie in the ground the passage is an
///      underground one and has no rendering or strip collider. Variants with a `concourse` part get a hall as wide as the
///      station under each platform crossed. At platform height, each end has its own passage from the platform's outer edge,
///      and nothing crosses the tracks; without a platform to leave from, it draws as a ground passage.
///   2. Buildings: ends whose exit is a station building get the station model (Models/Stations/{variant}/body) in the exclusive
///      rectangle, covered by a ground panel (floor-part material). outside rectangles extend outward from terminals;
///      inside shifts their outer edges to track outer edges. house_offset is shared. Model origin sits at
///      rectangle inner-edge midpoint (modelOrigin, same as path endpoint without sliding)
///      because prefab geometry supplies depth/lateral offset. Extend girders to that position too.
///   3. Stairs: ends whose exit is stairs get a flight beside the passage end, or an entrance well for an underground passage.
///      Stairs occupy no land. A part may have a `_foot`, placed once where people step onto it, with the sign of the station.
/// Near a camera at street level, buildings and stairs give way to finer models (StationCloseModel).
///
/// Calculate exclusive rectangles with the same deterministic placement rule as the core
/// (ComputeEndFootprints), and judge the passage mode of a path being laid by the core's rule (JudgePassageMode).
/// Keep both implementations consistent.
///
/// Picking uses PathObject (path details) like other paths; station=station-house path,
/// with no dedicated station window (UI path-details panel shows station sections).
/// Return bridge strip collider as PathMeshResult.Mesh; PathManager attaches the standard
/// collider/tag/handler to pathGO. Building and stair colliders are on children,
/// so also give them PathObject tag, PathInputHandler, and ObjectIdInfo
/// (InputHandler checks the hit collider's own GameObject).
/// </summary>
/// <summary>Exits at the two ends of a station-house path (Constants.STATION_EXIT_*). The default value means a building at each end.</summary>
public readonly struct StationExits : System.IEquatable<StationExits>
{
    public readonly string Start, End;

    public StationExits(string start, string end)
    {
        Start = start;
        End = end;
    }

    public bool Equals(StationExits other) => Start == other.Start && End == other.End;
    public override bool Equals(object other) => other is StationExits exits && Equals(exits);
    public override int GetHashCode() => (Start, End).GetHashCode();
}

public class StationHousePath : IPathMeshGenerator
{
    private const string PATH_TAG = "PathObject";

    // Placeholder box height if building prefab is missing (m). Only placeholders may scale; prefabs use actual dimensions.
    private const float FALLBACK_HOUSE_HEIGHT = 8f;

    // Floor of a passage under the tracks, below the lowest elevated track it crosses (m): the viaduct girder plus headroom.
    private const float UNDER_FLOOR_BELOW_TRACK = 4f;

    // A passage under the tracks is drawn only when its floor is at least this far above the ground at every anchor (m).
    private const float UNDER_FLOOR_MIN_HEIGHT = 1f;

    // Stair models (Models/Stations/stairs, stairs_top) are authored to these dimensions (m): one flight unit climbs
    // STAIR_RISE over STAIR_RUN, and the landing is STAIR_LANDING_DEPTH deep and STAIR_LANDING_LENGTH long before stretching.
    private const float STAIR_RISE = 1f;
    private const float STAIR_RUN = 1.8f;
    private const float STAIR_LANDING_DEPTH = 2.4f;
    private const float STAIR_LANDING_LENGTH = 4f;

    // Length of the hall under one platform, half to each side of the passage (m).
    private const float CONCOURSE_HALF_LENGTH = 12f;

    // Someone entering the station stands this far outside its stairs or building (m).
    private const float ENTRANCE_CLEARANCE = 1f;

    // A passage at platform height starts this far inside the platform edge, closing the gap at oblique crossings (m).
    private const float PLATFORM_PASSAGE_OVERLAP = 0.3f;

    // Deduplicate missing-building-prefab warnings to once per variant.
    private static readonly HashSet<int> missingHousePrefabWarnedVariants = new HashSet<int>();

    /// <summary>
    /// Exclusive-area rectangle (building footprint). center/direction lie in XZ (Vector2.y=z).
    ///
    /// center includes lateral house_offset (= occupied land position).
    /// modelOrigin is inner-edge midpoint; place building-prefab origin there.
    /// Without track-avoidance sliding, modelOrigin equals the station-house path endpoint;
    /// with sliding, extend footbridge to it. Prefab geometry supplies depth/lateral offset,
    /// so code must not recenter it or add house_offset.
    /// </summary>
    public struct StationHouseFootprint
    {
        public bool atEnd;
        public bool inside;
        public Vector2 center;
        public Vector2 modelOrigin;
        public Vector2 direction;
        public float rotationDeg;
        public float width;
        public float depth;
    }

    public PathMeshResult Generate(PathSummary pathData, List<Vector3> points, SidewalkSetback startSidewalkSetback = default, SidewalkSetback endSidewalkSetback = default)
    {
        if (points == null || points.Count < 2)
        {
            Debug.LogWarning($"[StationHousePath] ポイント不足 ({points?.Count ?? 0}件)。生成スキップ。");
            return new PathMeshResult(null, false);
        }

        RoadPath.GetPathMasterParams(pathData, out float width, out _, out _, out _, out _, out _, out _,
            out _, out _, out _, out bool singleSpan);

        GameObject container = new GameObject($"StationHouse_{pathData.path_id}");

        List<StationHouseFootprint> footprints = ComputeEndFootprints(pathData);
        List<Vector3> anchors = BuildBridgeAnchorPoints(pathData, points, footprints);

        string mode = pathData.passage_mode;
        if (mode == Constants.PASSAGE_PLATFORM)
        {
            if (TryCreatePlatformExits(container, pathData, anchors, width, out Mesh platformCollider))
                return new PathMeshResult(platformCollider, true, container);
            mode = Constants.PASSAGE_GROUND;
        }
        bool under = mode == Constants.PASSAGE_UNDER;
        float? underFloor = under ? UnderFloorHeight(anchors, pathData.path_id) : null;
        if (underFloor.HasValue)
            for (int i = 0; i < anchors.Count; i++) anchors[i] = new Vector3(anchors[i].x, underFloor.Value, anchors[i].z);

        // An underground passage has no surface rendering/picking plane; select the station via its exits.
        Mesh bridgeColliderMesh = null;
        float passageWidth = 0f;
        if (!under || underFloor.HasValue)
        {
            SplineComputer spline = RoadPath.BuildSpline(container, anchors, false);
            bool ground = mode == Constants.PASSAGE_GROUND;
            string part = under ? "passage_under" : ground ? "passage_ground" : "passage_elevated";
            string bodyPath = $"{PathParts.Folder(pathData)}/{part}";
            string bodyFallbackPath = $"Models/Paths/p{Constants.PATH_STATION_HOUSE}/{part}";

            // Use existing dedicated passages for supported modes; resolve other combinations to shared parts.
            bool existingBody = !under && (ground
                ? pathData.path_variant == 2004 || pathData.path_variant == 2007
                : pathData.path_variant == 2002 || pathData.path_variant == 2005);
            if (existingBody) bodyPath = $"{PathParts.Folder(pathData)}/body";
            RoadPath.CreateSplineMesh(container, spline, bodyPath, width,
                0f, RoadPartHeights.STATION_BRIDGE_BASE_ABOVE_SPLINE, false, bodyFallbackPath,
                stretchToWidth: false, singleSpan: singleSpan, maxTileLength: 0f, roadSurface: false, sectionLod: false);

            Bounds? body = GetBodyBounds(bodyPath, bodyFallbackPath);
            passageWidth = body.HasValue ? body.Value.size.x : 0f;
            bridgeColliderMesh = RoadPath.BuildColliderMeshFromSpline(spline, width);
            if (bridgeColliderMesh != null)
            {
                OffsetMeshY(bridgeColliderMesh, body.HasValue ? Mathf.Max(0f, body.Value.max.y) : 0f);
                bridgeColliderMesh.name = $"StationHouseBridgeCollider_{pathData.path_id}";
            }
        }

        if (underFloor.HasValue) CreateConcourses(container, pathData, anchors);

        // ---- Buildings at ends whose exit is a station building ----
        foreach (var footprint in footprints)
        {
            CreateHouseObject(container.transform, pathData, footprint);
        }

        // ---- Stairs at ends whose exit is stairs ----
        // A ground passage needs none. Over the tracks, the floor height is the elevated passage models' authored one.
        List<Vector2> line = PathAnchorPoints2D(pathData);
        for (int endIndex = 0; endIndex < 2; endIndex++)
        {
            bool atEnd = endIndex == 1;
            if (Exit(pathData, atEnd) != Constants.STATION_EXIT_STAIRS || !TryGetEndpointOutwardDir(line, atEnd, out Vector2 dir)) continue;
            Vector2 tip = atEnd ? line[line.Count - 1] : line[0];
            if (mode == Constants.PASSAGE_GROUND)
            {
                CreateEntrance(container.transform, pathData, atEnd, tip, dir);
                continue;
            }
            float? floor = under ? underFloor
                : Utils.GetGroundHeight(new Vector3(tip.x, 1000f, tip.y)) + RoadPartHeights.STATION_BRIDGE_FLOOR_ABOVE_SPLINE;
            CreateStairs(container.transform, pathData, atEnd, tip, dir, floor, passageWidth);
        }

        return new PathMeshResult(bridgeColliderMesh, true, container);
    }

    // =====================================================================
    // Footbridge.
    // =====================================================================

    /// <summary>
    /// Build footbridge anchors (start/waypoints/end) at terrain elevation
    /// directly below their XZ; join straight (no terrain-following subdivision).
    /// Prefab body geometry supplies deck clearance, so do not raise anchors.
    /// For unavailable anchors (degenerate data), ground the supplied points by the same rule.
    ///
    /// If exclusive areas slide outward to avoid tracks, extend the bridge to building attachment
    /// (footprint.modelOrigin). inside moves the passage end to the same attachment.
    /// </summary>
    private static List<Vector3> BuildBridgeAnchorPoints(PathSummary pathData, List<Vector3> points, List<StationHouseFootprint> footprints)
    {
        var anchors = new List<Vector3>();

        var startList = pathData.GetStartPointList();
        if (startList != null && startList.Count >= 2)
        {
            anchors.Add(MakeDeckPoint(startList[0], startList[startList.Count - 1]));
        }

        var waypointList = pathData.GetWaypointList();
        if (waypointList != null)
        {
            foreach (var wp in waypointList)
            {
                if (wp.position == null || wp.position.Length < 2) continue;
                anchors.Add(MakeDeckPoint(wp.position[0], wp.position[wp.position.Length - 1]));
            }
        }

        var endList = pathData.GetEndPointList();
        if (endList != null && endList.Count >= 2)
        {
            anchors.Add(MakeDeckPoint(endList[0], endList[endList.Count - 1]));
        }

        if (anchors.Count < 2)
        {
            anchors.Clear();
            foreach (var p in points)
            {
                anchors.Add(MakeDeckPoint(p.x, p.z));
            }
        }

        // Preserve endpoint identity even with only one side. Inside placement shortens passages to building attachments.
        if (anchors.Count >= 2 && footprints != null)
        {
            foreach (var footprint in footprints)
            {
                int index = footprint.atEnd ? anchors.Count - 1 : 0;
                Vector2 origin = footprint.modelOrigin;
                Vector3 point = MakeDeckPoint(origin.x, origin.y);
                if (footprint.inside) anchors[index] = point;
                else if (!IsSameXZ(anchors[index], origin))
                {
                    if (footprint.atEnd) anchors.Add(point);
                    else anchors.Insert(0, point);
                }
            }
        }
        return anchors;
    }

    private static bool IsSameXZ(Vector3 anchor, Vector2 xz)
    {
        return Mathf.Abs(anchor.x - xz.x) < 1e-3f && Mathf.Abs(anchor.z - xz.y) < 1e-3f;
    }

    private static Vector3 MakeDeckPoint(float x, float z)
    {
        float groundY = Utils.GetGroundHeight(new Vector3(x, 1000f, z));
        return new Vector3(x, groundY + RoadPartHeights.ROAD_SPLINE_OFFSET, z);
    }

    /// <summary>
    /// Return body-prefab mesh bounds. Prefab geometry supplies girder height and passage width;
    /// colliders rise to its top and stair landings span its width. Null if absent
    /// (fallback white strips render on the spline plane).
    /// </summary>
    private static Bounds? GetBodyBounds(string bodyPath, string fallbackPath)
    {
        if (ModelManager.Instance == null) return null;

        GameObject prefab = ModelManager.Instance.GetModel(bodyPath, suppressWarning: true)
            ?? ModelManager.Instance.GetModel(fallbackPath, suppressWarning: true);
        var mf = prefab != null ? prefab.GetComponent<MeshFilter>() : null;
        if (mf == null || mf.sharedMesh == null) return null;
        return mf.sharedMesh.bounds;
    }

    /// <summary>Translate all mesh vertices along Y.</summary>
    private static void OffsetMeshY(Mesh mesh, float offsetY)
    {
        if (mesh == null || Mathf.Approximately(offsetY, 0f)) return;

        Vector3[] vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i].y += offsetY;
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
    }

    // =====================================================================
    // Buildings.
    // =====================================================================

    /// <summary>
    /// Place buildings. Resolve Models/Stations/{variant}/body → Models/Stations/body;
    /// never scale prefabs (actual-size building-part convention). If absent, use placeholder boxes
    /// (house_width × FALLBACK_HOUSE_HEIGHT × house_depth; only placeholders may scale).
    ///
    /// Prefab positions use modelOrigin (inner-edge midpoint, equal to station-house path endpoint
    /// without sliding); placeholders use rectangle center. Prefab geometry supplies depth
    /// and lateral offset, so place origins directly. Placeholders visualize rectangle dimensions
    /// and therefore sit at rectangle positions.
    /// Each Y rests on local terrain elevation. Ground panels cover the exclusive rectangles.
    /// </summary>
    private static void CreateHouseObject(Transform parent, PathSummary pathData, StationHouseFootprint footprint)
    {
        CreateFootprintFloor(parent, pathData, footprint);

        GameObject prefab = ResolveStationPart(pathData.path_variant, "body", out string resource);

        GameObject go;
        Vector2 position;
        if (prefab != null)
        {
            go = Object.Instantiate(prefab, parent);
            RoadPath.ApplyRoadMaterials(go);
            position = footprint.modelOrigin;
        }
        else
        {
            WarnMissingHousePrefabOnce(pathData.path_variant);
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(footprint.width, FALLBACK_HOUSE_HEIGHT, footprint.depth);
            position = footprint.center;
        }
        go.name = "House";

        float groundY = Utils.GetGroundHeight(new Vector3(position.x, 1000f, position.y));
        go.transform.localPosition = new Vector3(position.x, groundY, position.y);
        go.transform.localRotation = Quaternion.Euler(0f, footprint.rotationDeg, 0f);
        go.SetActive(true);

        var parts = new BuildingMotionParts();
        if (prefab != null && PathDrawContext.BatchedDrawing)
        {
            // 通路の中心線から離れた階段口は、正面まで寄っても通路が接写にならない。
            if (PathDrawContext.CurrentDrawLod >= DrawLod.Normal)
                foreach (var renderer in go.GetComponentsInChildren<MeshRenderer>())
                    FacilityNameplate.AttachStation(renderer, pathData);

            // 軒下の光源は建物と同じ lamp_ マーカー。パスは独立した受電状態を持たない。
            var lamps = new List<InstancedPartRenderer.Instance>();
            var toHouse = go.transform.worldToLocalMatrix;
            foreach (var node in go.GetComponentsInChildren<Transform>())
            {
                parts.CollectCrowd(node, toHouse, go.transform);
                if (!node.name.StartsWith("lamp_", System.StringComparison.Ordinal)) continue;
                Vector3 point = go.transform.InverseTransformPoint(node.position);
                if (point.y <= 0) continue;
                const RoadLightBatch.Kind kind = RoadLightBatch.Kind.DeckLight;
                lamps.Add(new InstancedPartRenderer.Instance
                {
                    lamp = kind,
                    local = RoadLightBatch.LampPose(kind, new Vector3(point.x, 0, point.z), point.y),
                });
            }
            InstancedPartMember.Add(go, lamps, road: true);
            BuildingAnimations.AttachStation(go, parts, pathData.path_id, footprint.atEnd);
        }
        CreateHouseEntrance(parent, pathData, footprint, go.transform, parts);
        if (prefab != null) StationCloseModel.Attach(go, resource, pathData);

        EnsureHouseCollider(go);

        // Add the three path-detail picking components to every collider-bearing object
        // (InputHandler checks the hit collider's own tag/handler).
        foreach (var col in go.GetComponentsInChildren<Collider>())
        {
            SetupPathClick(col.gameObject, pathData);
        }
    }

    /// <summary>
    /// Resolve station parts from Models/Stations/{variant}/{partName} → Models/Stations/{partName}.
    /// Variant-specific folders take priority; otherwise use shared parts directly under
    /// Stations. Null if absent from both.
    /// </summary>
    private static GameObject ResolveStationPart(int pathVariant, string partName, out string resource)
    {
        resource = $"Models/Stations/{pathVariant}/{partName}";
        if (ModelManager.Instance == null) return null;

        var prefab = ModelManager.Instance.GetModel(resource, suppressWarning: true);
        if (prefab != null) return prefab;
        resource = $"Models/Stations/{partName}";
        return ModelManager.Instance.GetModel(resource, suppressWarning: true);
    }

    /// <summary>
    /// Cover exclusive rectangles with ground panels, like building ground panels
    /// (F_建物メッシュの生成). floor parts supply only material;
    /// generate surface geometry from polygons. Omit drawing if no floor part exists anywhere
    /// (no default-material fallback, avoiding unwanted slabs).
    /// Always follow terrain (rectangles span tens of meters; horizontal panels would sink/float on slopes).
    /// </summary>
    private static void CreateFootprintFloor(Transform parent, PathSummary pathData, StationHouseFootprint footprint)
    {
        GameObject floorPart = ResolveStationPart(pathData.path_variant, "floor", out _);
        if (floorPart == null) return;

        Material[] materials = BuildingMeshUtils.GetModuleMaterials(floorPart);
        if (materials == null || materials.Length == 0 || materials[0] == null) return;

        Vector2 dir = footprint.direction, right = RightAxis(dir);
        float groundY = Utils.GetGroundHeight(new Vector3(footprint.center.x, 1000f, footprint.center.y));
        Vector3 centerWorld = new Vector3(footprint.center.x, groundY, footprint.center.y);

        // Leave out the way down to an underground station. The plain model covers the ground there by itself.
        var panel = Rect.MinMaxRect(-footprint.width / 2f, -footprint.depth / 2f, footprint.width / 2f, footprint.depth / 2f);
        var panels = new List<Rect> { panel };
        ResolveStationPart(pathData.path_variant, "body", out string body);
        if (StationCloseModel.Cut(body) is { } cut)
        {
            Vector2 fromModel = footprint.center - footprint.modelOrigin;
            var hole = new Rect(cut.at.x - cut.size.x / 2f - Vector2.Dot(fromModel, right), cut.at.z - cut.size.z / 2f - Vector2.Dot(fromModel, dir), cut.size.x, cut.size.z);
            panels = new List<Rect>
            {
                Rect.MinMaxRect(panel.xMin, panel.yMin, hole.xMin, panel.yMax), Rect.MinMaxRect(hole.xMax, panel.yMin, panel.xMax, panel.yMax),
                Rect.MinMaxRect(hole.xMin, panel.yMin, hole.xMax, hole.yMin), Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, panel.yMax),
            };
        }

        var pieces = new List<CombineInstance>();
        foreach (Rect rect in panels)
        {
            if (rect.width < .01f || rect.height < .01f) continue;
            // Corners in unrotated local XZ with center as origin (same convention as ModularBodyBuilder ground panels). CCW order,
            // since ear clipping/panel winding reversal assume CCW input; CW would face downward.
            var polygon = new[] { new Vector2(rect.xMax, rect.yMin), rect.max, new Vector2(rect.xMin, rect.yMax), rect.min };
            for (int i = 0; i < polygon.Length; i++) polygon[i] = right * polygon[i].x + dir * polygon[i].y;
            Mesh piece = ModularBodyBuilder.GenerateTerrainConformingFloorMesh(polygon, centerWorld);
            if (piece != null) pieces.Add(new CombineInstance { mesh = piece, transform = Matrix4x4.identity });
        }
        if (pieces.Count == 0) return;
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.CombineMeshes(pieces.ToArray());
        foreach (var piece in pieces) Object.Destroy(piece.mesh);
        mesh.name = $"StationHouseFloor_{pathData.path_id}";

        // 石の目地は駅の正面に平行にし、玄関の床と同じ実寸（2m あたり UV 1）で連続させる。
        if (materials[0].name == "MAT_GRANITE_PAVER")
        {
            Vector2 offset = footprint.center - footprint.modelOrigin;
            var vertices = mesh.vertices;
            var uv = new Vector2[vertices.Length];
            for (int i = 0; i < uv.Length; i++)
            {
                var p = new Vector2(vertices[i].x, vertices[i].z) + offset;
                uv[i] = new Vector2(-Vector2.Dot(p, right), -Vector2.Dot(p, dir)) * .5f;
            }
            mesh.uv = uv;
        }

        GameObject go = new GameObject("Floor");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centerWorld;
        go.AddComponent<MeshFilter>().mesh = mesh;
        go.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = RoadPath.GetOrCreateRoadMaterial(materials[0]);
    }

    /// <summary>
    /// 斜めの駅でも選択領域が隣の敷地に広がらないよう、各部材の境界を駅舎の座標系で合わせる。
    /// </summary>
    private static void EnsureHouseCollider(GameObject go)
    {
        if (go.GetComponentInChildren<Collider>() != null) return;

        var renderers = go.GetComponentsInChildren<Renderer>();
        var box = go.AddComponent<BoxCollider>();
        if (renderers.Length == 0) return;

        var worldToHouse = go.transform.worldToLocalMatrix;
        Bounds LocalBounds(Renderer r) => Utils.TransformBounds(r.localBounds, worldToHouse * r.localToWorldMatrix);
        Bounds bounds = LocalBounds(renderers[0]);
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(LocalBounds(renderers[i]));
        }
        box.center = bounds.center;
        box.size = bounds.size;
    }

    /// <summary>
    /// Add PathObject tag, PathInputHandler, and ObjectIdInfo for opening path details on click,
    /// matching PathManager's pathGO setup.
    /// </summary>
    private static void SetupPathClick(GameObject go, PathSummary pathData)
    {
        go.tag = PATH_TAG;

        var idInfo = go.GetComponent<ObjectIdInfo>();
        if (idInfo == null) idInfo = go.AddComponent<ObjectIdInfo>();
        idInfo.id = pathData.path_id;
        idInfo.status = pathData.status;
        idInfo.isFarObject = false;

        var handler = go.GetComponent<PathInputHandler>();
        if (handler == null) handler = go.AddComponent<PathInputHandler>();
        handler.pathId = pathData.path_id;
    }

    private static void WarnMissingHousePrefabOnce(int pathVariant)
    {
        if (missingHousePrefabWarnedVariants.Add(pathVariant))
        {
            Debug.LogWarning($"[StationHousePath] Prefab not found: Models/Stations/{pathVariant}/body (仮箱で代替表示します)");
        }
    }

    // =====================================================================
    // Exits and passage mode.
    // =====================================================================

    /// <summary>Exit at one end (Constants.STATION_EXIT_*). A path without the value (other path types' defaults) has buildings.</summary>
    public static string Exit(PathSummary pathData, bool atEnd)
        => (atEnd ? pathData.end_exit : pathData.start_exit) ?? Constants.STATION_EXIT_HOUSE;

    /// <summary>
    /// Passage mode the core gives a new station-house path along anchors (same rule as backend
    /// geo_station_house.judge_passage_mode): the variant's own mode if the master sets one. Otherwise the passage stays on the ground when it can, goes over the tracks when it
    /// crosses a track on the ground, and goes just under the tracks when it crosses no such track but a road on the ground.
    /// </summary>
    public static string JudgePassageMode(int pathVariant, List<Vector3> anchors)
    {
        string fixedMode = MasterDataStore.Instance?.GetPathMaster(pathVariant)?.passage_mode;
        if (!string.IsNullOrEmpty(fixedMode)) return fixedMode;
        bool crossesRoad = false;
        foreach (var hit in CrossedSegments(anchors, 0))
        {
            int type = hit.path.path_type;
            bool rail = IsRail(hit.path);
            if (!rail && type != Constants.PATH_STREET && type != Constants.PATH_MOTORWAY) continue;
            float height = hit.y - Utils.GetPathSurfaceHeight(new Vector3(hit.x, 1000f, hit.z));
            if (height < -Constants.PASSAGE_BLOCK_MAX_DEPTH || height >= Constants.PASSAGE_BLOCK_MAX_HEIGHT) continue;
            if (rail) return Constants.PASSAGE_ELEVATED;
            crossesRoad = true;
        }
        return crossesRoad ? Constants.PASSAGE_UNDER : Constants.PASSAGE_GROUND;
    }

    /// <summary>
    /// Floor elevation of a passage just under the tracks: a fixed drop below the lowest elevated track it crosses.
    /// Null when it crosses none or the floor would not clear the ground at some anchor (an underground passage).
    /// </summary>
    private static float? UnderFloorHeight(List<Vector3> anchors, int ownPathId)
    {
        float lowest = float.PositiveInfinity;
        foreach (var hit in CrossedSegments(anchors, ownPathId))
        {
            if (!IsRail(hit.path)) continue;
            if (hit.y - Utils.GetPathSurfaceHeight(new Vector3(hit.x, 1000f, hit.z)) < Constants.PASSAGE_BLOCK_MAX_HEIGHT) continue;
            lowest = Mathf.Min(lowest, hit.y);
        }
        if (float.IsPositiveInfinity(lowest)) return null;
        float floor = lowest - UNDER_FLOOR_BELOW_TRACK;
        foreach (var anchor in anchors)
            if (floor - Utils.GetGroundHeight(new Vector3(anchor.x, 1000f, anchor.z)) < UNDER_FLOOR_MIN_HEIGHT) return null;
        return floor;
    }

    private static bool IsRail(PathSummary path) => path.path_type == Constants.PATH_TRACK || path.path_type == Constants.PATH_MONORAIL;

    /// <summary>A point where the anchor polyline crosses another path's centerline in XZ.</summary>
    private struct Crossing
    {
        public PathSummary path;
        /// <summary>Position on the crossed centerline.</summary>
        public float x, y, z;
        /// <summary>Distance along the polyline, and the unit directions of both lines there.</summary>
        public float along;
        public Vector2 line, track;
    }

    private static List<Crossing> CrossedSegments(List<Vector3> anchors, int ownPathId)
    {
        var hits = new List<Crossing>();
        var pathManager = Object.FindAnyObjectByType<PathManager>();
        if (pathManager == null) return hits;
        float walked = 0f;
        for (int i = 0; i + 1 < anchors.Count; i++)
        {
            Vector2 a = new Vector2(anchors[i].x, anchors[i].z), b = new Vector2(anchors[i + 1].x, anchors[i + 1].z);
            Vector2 ab = b - a;
            float start = walked;
            walked += ab.magnitude;
            foreach (var seg in pathManager.QueryNearbySegments(new Vector3((a.x + b.x) * .5f, 0f, (a.y + b.y) * .5f), ab.magnitude * .5f + 1f))
            {
                if (seg.path == null || (ownPathId != 0 && seg.path.path_id == ownPathId)) continue;
                Vector2 c = new Vector2(seg.a.x, seg.a.z), cd = new Vector2(seg.b.x - seg.a.x, seg.b.z - seg.a.z);
                float det = ab.x * cd.y - ab.y * cd.x;
                if (Mathf.Abs(det) < 1e-9f) continue;
                Vector2 ac = c - a;
                float t = (ac.x * cd.y - ac.y * cd.x) / det, u = (ac.x * ab.y - ac.y * ab.x) / det;
                if (t < 0f || t > 1f || u < 0f || u > 1f) continue;
                Vector2 point = a + ab * t;
                hits.Add(new Crossing
                {
                    path = seg.path, x = point.x, y = Mathf.Lerp(seg.a.y, seg.b.y, u), z = point.y,
                    along = start + ab.magnitude * t, line = ab.normalized, track = cd.normalized,
                });
            }
        }
        return hits;
    }

    // =====================================================================
    // Passages at platform height, and halls under the platforms.
    // =====================================================================

    /// <summary>
    /// Draw each end with an exit as a passage from the platform's outer edge to stairs beside the end of the line, with a doorway
    /// over the platform's outer wall. False when no end has a platform facing it.
    /// </summary>
    private static bool TryCreatePlatformExits(GameObject container, PathSummary pathData, List<Vector3> anchors, float width, out Mesh collider)
    {
        collider = null;
        bool faced = false;
        string body = $"{PathParts.Folder(pathData)}/passage_platform", shared = $"Models/Paths/p{Constants.PATH_STATION_HOUSE}/passage_platform";
        float passageWidth = GetBodyBounds(body, shared)?.size.x ?? 0f;
        GameObject gate = ModelManager.Instance != null
            ? ModelManager.Instance.GetModel($"Models/Paths/p{Constants.PATH_STATION_HOUSE}/platform_gate", true) : null;
        var strips = new List<CombineInstance>();
        for (int endIndex = 0; endIndex < 2; endIndex++)
        {
            bool atEnd = endIndex == 1;
            var line = new List<Vector3>(anchors);
            if (atEnd) line.Reverse();
            if (!TryPlatformEdge(line, pathData.path_id, out float edgeAt, out float floor, out Vector2 outward)) continue;
            faced = true;
            if (Exit(pathData, atEnd) == Constants.STATION_EXIT_NONE) continue;

            Vector2 tip = new Vector2(line[0].x, line[0].z);
            if (!TryGetEndpointOutwardDir(line.ConvertAll(p => new Vector2(p.x, p.z)), false, out Vector2 dir)) continue;
            // A line ending on the platform gets its stairs right outside the edge.
            if (edgeAt < 0f) tip -= dir * edgeAt;
            Vector2 edge = PointAlong(line, edgeAt);
            if (gate != null)
                PlaceStairPart(container.transform, pathData, gate, "PlatformGate", new Vector3(edge.x, floor, edge.y),
                    Quaternion.LookRotation(new Vector3(outward.x, 0f, outward.y), Vector3.up), Vector3.one);
            if (edgeAt > 0f)
            {
                var run = new List<Vector3> { new Vector3(tip.x, floor, tip.y) };
                float walked = 0f, end = edgeAt + PLATFORM_PASSAGE_OVERLAP;
                for (int i = 1; i < line.Count; i++)
                {
                    walked += Vector2.Distance(new Vector2(line[i - 1].x, line[i - 1].z), new Vector2(line[i].x, line[i].z));
                    if (walked >= end) break;
                    run.Add(new Vector3(line[i].x, floor, line[i].z));
                }
                Vector2 inner = PointAlong(line, end);
                run.Add(new Vector3(inner.x, floor, inner.y));
                var passage = new GameObject("PlatformPassage");
                passage.transform.SetParent(container.transform, false);
                SplineComputer spline = RoadPath.BuildSpline(passage, run, false);
                RoadPath.CreateSplineMesh(passage, spline, body, width, 0f, RoadPartHeights.STATION_BRIDGE_BASE_ABOVE_SPLINE, false, shared,
                    stretchToWidth: false, maxTileLength: 0f, roadSurface: false, sectionLod: false);
                Mesh strip = RoadPath.BuildColliderMeshFromSpline(spline, width);
                if (strip != null) strips.Add(new CombineInstance { mesh = strip, transform = Matrix4x4.identity });
            }
            CreateStairs(container.transform, pathData, atEnd, tip, dir, floor, passageWidth);
        }
        if (strips.Count > 0)
        {
            collider = new Mesh { name = $"StationHousePlatformCollider_{pathData.path_id}" };
            collider.CombineMeshes(strips.ToArray(), true, false);
            foreach (var strip in strips) Object.Destroy(strip.mesh);
        }
        return faced;
    }

    /// <summary>
    /// Outer edge of the outermost platform the line crosses, seen from the line's first point: its distance along the line (negative
    /// when the line starts on the platform), the platform surface elevation, and the direction out of the platform.
    /// An island platform, or a track whose platform is on the far side, has no outer edge facing that point.
    /// </summary>
    private static bool TryPlatformEdge(List<Vector3> line, int ownPathId, out float at, out float floor, out Vector2 outward)
    {
        at = float.PositiveInfinity;
        floor = 0f;
        outward = Vector2.zero;
        foreach (var hit in CrossedSegments(line, ownPathId))
        {
            if (!TryPlatformExtents(hit.path, out float left, out float right)) continue;
            Vector2 trackRight = RightAxis(hit.track);
            float facing = Vector2.Dot(-hit.line, trackRight);
            float platform = facing > 0f ? right : left;
            if (platform <= 0f || Mathf.Abs(facing) < .2f) continue;
            float edge = hit.along - (hit.path.width * .5f + platform) / Mathf.Abs(facing);
            if (edge >= at) continue;
            at = edge;
            floor = hit.y + RoadPartHeights.PLATFORM_SURFACE_ABOVE_SPLINE;
            outward = trackRight * Mathf.Sign(facing);
        }
        return !float.IsPositiveInfinity(at);
    }

    /// <summary>Platform widths beyond the left and right track-corridor edges. False for paths without passenger or freight platforms.</summary>
    private static bool TryPlatformExtents(PathSummary path, out float left, out float right)
    {
        left = right = 0f;
        if (!IsRail(path)) return false;
        float platformWidth = MasterDataStore.Instance?.GetPathMaster(path.path_variant)?.platform_width ?? 0f;
        if (platformWidth <= 0f) return false;
        TrackPath.ResolvePlatformExtents(path, platformWidth, out left, out right);
        return true;
    }

    /// <summary>Point at a distance along the polyline in XZ, extending its first segment for negative distances.</summary>
    private static Vector2 PointAlong(List<Vector3> line, float distance)
    {
        for (int i = 1; i < line.Count; i++)
        {
            Vector2 a = new Vector2(line[i - 1].x, line[i - 1].z), b = new Vector2(line[i].x, line[i].z);
            float length = Vector2.Distance(a, b);
            if (length < 1e-4f) continue;
            if (distance <= length || i == line.Count - 1) return Vector2.LerpUnclamped(a, b, distance / length);
            distance -= length;
        }
        return new Vector2(line[0].x, line[0].z);
    }

    /// <summary>
    /// Draw a hall under every elevated platform the passage crosses, following the platform's centerline and stretched to the full
    /// width of the station. Its floor lies UNDER_FLOOR_BELOW_TRACK below the track, level with the passage. The platform's own folder
    /// may supply the hall, matching the look the player chose for the station.
    /// </summary>
    private static void CreateConcourses(GameObject container, PathSummary pathData, List<Vector3> anchors)
    {
        string own = $"{PathParts.Folder(pathData)}/concourse";
        var pathManager = Object.FindAnyObjectByType<PathManager>();
        if (pathManager == null || ModelManager.Instance == null || !ModelManager.Instance.HasModel(own)) return;
        var drawn = new HashSet<int>();
        foreach (var hit in CrossedSegments(anchors, pathData.path_id))
        {
            if (!TryPlatformExtents(hit.path, out float left, out float right)) continue;
            if (hit.y - Utils.GetPathSurfaceHeight(new Vector3(hit.x, 1000f, hit.z)) < Constants.PASSAGE_BLOCK_MAX_HEIGHT) continue;
            if (!drawn.Add(hit.path.path_id)) continue;

            List<Vector3> points = pathManager.CalculatePathPoints(hit.path, false);
            if (points == null || points.Count < 2) continue;
            float length = 0f, at = 0f, nearest = float.PositiveInfinity;
            var here = new Vector3(hit.x, hit.y, hit.z);
            for (int i = 1; i < points.Count; i++)
            {
                Vector3 step = points[i] - points[i - 1];
                float t = step.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(here - points[i - 1], step) / step.sqrMagnitude) : 0f;
                float distance = (points[i - 1] + step * t - here).sqrMagnitude;
                if (distance < nearest)
                {
                    nearest = distance;
                    at = length + step.magnitude * t;
                }
                length += step.magnitude;
            }
            float from = Mathf.Max(0f, at - CONCOURSE_HALF_LENGTH), to = Mathf.Min(length, at + CONCOURSE_HALF_LENGTH);
            if (to - from < CONCOURSE_HALF_LENGTH) continue;
            List<Vector3> run = PathDrawContext.SlicePolylineByFraction(points, from / length, to / length);

            string look = $"{PathParts.Folder(hit.path)}/concourse";
            if (!ModelManager.Instance.HasModel(look)) look = own;
            Bounds? tile = GetBodyBounds(look, own);
            if (!tile.HasValue) continue;
            float stationWidth = hit.path.width + left + right, shift = (right - left) * .5f;
            var hall = new GameObject("Concourse");
            hall.transform.SetParent(container.transform, false);
            SplineComputer spline = RoadPath.BuildSpline(hall, run, false);
            RoadPath.CreateSplineMesh(hall, spline, look, stationWidth, shift, -UNDER_FLOOR_BELOW_TRACK, false, own,
                maxTileLength: 0f, roadSurface: false, sectionLod: false);

            GameObject wall = ModelManager.Instance.GetModel(look + "_end", true);
            if (wall == null) continue;
            for (int end = 0; end < 2; end++)
            {
                Vector3 point = end == 0 ? run[0] : run[run.Count - 1];
                Vector3 inward = Vector3.ProjectOnPlane(end == 0 ? run[1] - run[0] : run[run.Count - 2] - run[run.Count - 1], Vector3.up).normalized;
                Vector3 trackRight = Vector3.Cross(Vector3.up, end == 0 ? inward : -inward);
                PlaceStairPart(hall.transform, pathData, wall, "ConcourseEnd", point + trackRight * shift + Vector3.down * UNDER_FLOOR_BELOW_TRACK,
                    Quaternion.LookRotation(-inward, Vector3.up), new Vector3(stationWidth / tile.Value.size.x, 1f, 1f));
            }
        }
    }

    /// <summary>
    /// Place the stairs of one exit. The flight runs beside the passage end, perpendicular to it, so it comes down along
    /// the street or track the passage crosses instead of onto it; a landing as wide as the passage joins the two.
    /// floor is the passage floor elevation; null (an underground passage) places an entrance well instead.
    /// Flight units stack along the slope and stretch in height to meet the floor exactly.
    /// </summary>
    private static void CreateStairs(Transform parent, PathSummary pathData, bool atEnd, Vector2 tip, Vector2 dir, float? floor, float passageWidth)
    {
        Vector2 side = RightAxis(dir);
        Quaternion facing = Quaternion.LookRotation(new Vector3(-side.x, 0f, -side.y), Vector3.up);
        if (!floor.HasValue)
        {
            GameObject well = ResolveStationPart(pathData.path_variant, "exit_down", out string wellResource);
            var wellMesh = well != null ? well.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (wellMesh == null) return;
            Vector2 mouth = tip + side * wellMesh.bounds.max.z;
            var at = new Vector3(mouth.x, Utils.GetGroundHeight(new Vector3(mouth.x, 1000f, mouth.y)), mouth.y);
            StationCloseModel.Attach(PlaceStairPart(parent, pathData, well, "ExitDown", at, facing, Vector3.one), wellResource, pathData);
            PlaceFoot(parent, pathData, "exit_down", at, facing, Vector3.one);
            CreateEntrance(parent, pathData, atEnd, mouth, side);
            return;
        }

        GameObject flight = ResolveStationPart(pathData.path_variant, "stairs", out string flightResource);
        if (flight == null) return;
        Vector2 top = tip + dir * (STAIR_LANDING_DEPTH * .5f) + side * (passageWidth * .5f);
        int units = Mathf.Max(1, Mathf.RoundToInt((floor.Value - Utils.GetGroundHeight(new Vector3(top.x, 1000f, top.y))) / STAIR_RISE));
        Vector2 foot = top + side * (units * STAIR_RUN);
        float ground = Utils.GetGroundHeight(new Vector3(foot.x, 1000f, foot.y));
        float rise = (floor.Value - ground) / units;
        if (rise <= 0f) return;
        CreateEntrance(parent, pathData, atEnd, foot, side);

        GameObject landing = ResolveStationPart(pathData.path_variant, "stairs_top", out string landingResource);
        if (landing != null && passageWidth > 0f)
            StationCloseModel.Attach(PlaceStairPart(parent, pathData, landing, "StairsTop", new Vector3(top.x, floor.Value, top.y), facing,
                new Vector3(1f, 1f, passageWidth / STAIR_LANDING_LENGTH)), landingResource, pathData);
        var stretch = new Vector3(1f, rise / STAIR_RISE, 1f);
        for (int i = 0; i < units; i++)
        {
            Vector2 at = foot - side * (i * STAIR_RUN);
            StationCloseModel.Attach(PlaceStairPart(parent, pathData, flight, "Stairs", new Vector3(at.x, ground + rise * i, at.y), facing, stretch),
                flightResource, pathData);
        }
        PlaceFoot(parent, pathData, "stairs", new Vector3(foot.x, ground, foot.y), facing, stretch);
    }

    /// <summary>
    /// The entrance of a building lies where its passengers step onto the forecourt: the middle of the outer ends of the model's walking lines.
    /// A model without them is entered from the outer edge of its site.
    /// </summary>
    private static void CreateHouseEntrance(Transform parent, PathSummary pathData, StationHouseFootprint footprint, Transform house, BuildingMotionParts parts)
    {
        Vector3 doors = Vector3.zero, forecourt = Vector3.zero;
        int count = 0;
        foreach (var crowd in parts.Crowds)
        {
            if (crowd.Kind != BuildingMotionParts.CrowdKind.Walk) continue;
            doors += house.TransformPoint(crowd.A);
            forecourt += house.TransformPoint(crowd.B);
            count++;
        }
        if (count > 0) StationEntrance.Create(parent, pathData, footprint.atEnd, forecourt / count, forecourt - doors);
        else CreateEntrance(parent, pathData, footprint.atEnd, footprint.center + footprint.direction * (footprint.depth * .5f), footprint.direction);
    }

    private static void CreateEntrance(Transform parent, PathSummary pathData, bool atEnd, Vector2 edge, Vector2 outward)
    {
        Vector2 at = edge + outward * ENTRANCE_CLEARANCE;
        StationEntrance.Create(parent, pathData, atEnd, new Vector3(at.x, Utils.GetGroundHeight(new Vector3(at.x, 1000f, at.y)), at.y),
            new Vector3(outward.x, 0f, outward.y));
    }

    /// <summary>The sign of the station and the paving where people step onto the stairs.</summary>
    private static void PlaceFoot(Transform parent, PathSummary pathData, string part, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject prefab = ResolveStationPart(pathData.path_variant, part + "_foot", out string resource);
        if (prefab == null) return;
        GameObject go = PlacePart(parent, prefab, "Foot", position, rotation, scale);
        if (PathDrawContext.BatchedDrawing && PathDrawContext.CurrentDrawLod >= DrawLod.Normal) StationFaces.Attach(go, resource, pathData);
    }

    private static GameObject PlacePart(Transform parent, GameObject prefab, string name, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject go = Object.Instantiate(prefab, parent);
        RoadPath.ApplyRoadMaterials(go);
        go.name = name;
        go.transform.localPosition = position;
        go.transform.localRotation = rotation;
        go.transform.localScale = Vector3.Scale(prefab.transform.localScale, scale);
        go.SetActive(true);
        return go;
    }

    private static GameObject PlaceStairPart(Transform parent, PathSummary pathData, GameObject prefab, string name, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        GameObject go = PlacePart(parent, prefab, name, position, rotation, scale);
        EnsureHouseCollider(go);
        foreach (var col in go.GetComponentsInChildren<Collider>()) SetupPathClick(col.gameObject, pathData);
        return go;
    }

    // =====================================================================
    // Exclusive-area calculation follows the shared placement rule.
    // =====================================================================

    /// <summary>
    /// Return exclusive areas (building footprints) at terminals whose exit is a station building, at most two in start/end order.
    ///
    /// Same algorithm as backend geo_station_house.station_house_end_rects:
    /// solve one-dimensional interval avoidance along s (outward terminal direction),
    /// deterministically finding minimum inner-edge position s_in avoiding nearby track-path occupancy.
    /// Rectangles extend outward from terminals (inner edge sits on terminal), so center lies at
    /// s_in + half depth, plus lateral house_offset (positive rightward facing outward).
    /// Also works for preview PathSummary (path_id=0); skip own path only when
    /// path_id matches.
    /// </summary>
    public static List<StationHouseFootprint> ComputeEndFootprints(PathSummary pathData)
    {
        var result = new List<StationHouseFootprint>();

        GetHouseFootprintParams(pathData.path_variant, out float houseWidth, out float houseDepth, out float houseOffset);
        List<Vector2> anchors = PathAnchorPoints2D(pathData);
        if (anchors.Count < 2) return result;

        var pathManager = Object.FindAnyObjectByType<PathManager>();

        for (int endIndex = 0; endIndex < 2; endIndex++)
        {
            bool atEnd = endIndex == 1;
            if (Exit(pathData, atEnd) != Constants.STATION_EXIT_HOUSE) continue;
            if (!TryGetEndpointOutwardDir(anchors, atEnd, out Vector2 dir)) continue;
            Vector2 tip = atEnd ? anchors[anchors.Count - 1] : anchors[0];

            List<Vector2> intervals = CollectOccupiedIntervals(pathManager, tip, dir, houseWidth, houseOffset, pathData.path_id);
            bool inside = MasterDataStore.Instance?.GetPathMaster(pathData.path_variant)?.house_placement == "inside";
            float sIn = ResolveHousePosition(intervals, houseDepth, inside);
            Vector2 innerCenter = tip + dir * sIn;

            result.Add(new StationHouseFootprint
            {
                atEnd = atEnd,
                inside = inside,
                center = innerCenter + dir * (houseDepth / 2f) + RightAxis(dir) * houseOffset,
                modelOrigin = innerCenter,
                direction = dir,
                rotationDeg = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg,
                width = houseWidth,
                depth = houseDepth,
            });
        }
        return result;
    }

    /// <summary>
    /// Right direction of outward dir in XZ, matching rotated building local +X via rotationDeg.
    /// Positive house_offset and rectangle-width direction.
    /// </summary>
    private static Vector2 RightAxis(Vector2 dir) => new Vector2(dir.y, -dir.x);

    /// <summary>
    /// Return station-variant exclusive-area parameters (width/depth/offset), m.
    /// width is perpendicular to terminal segment; depth is along it;
    /// offset shifts laterally (positive rightward facing outward).
    /// Missing master dimensions use defaults; missing offset uses zero
    /// (same as backend get_house_footprint_params).
    /// </summary>
    public static void GetHouseFootprintParams(int pathVariant, out float width, out float depth, out float offset)
    {
        var master = MasterDataStore.Instance != null ? MasterDataStore.Instance.GetPathMaster(pathVariant) : null;
        width = (master != null && master.house_width.HasValue && master.house_width.Value > 0f)
            ? master.house_width.Value : Constants.STATION_HOUSE_DEFAULT_WIDTH;
        depth = (master != null && master.house_depth.HasValue && master.house_depth.Value > 0f)
            ? master.house_depth.Value : Constants.STATION_HOUSE_DEFAULT_DEPTH;
        offset = (master != null && master.house_offset.HasValue) ? master.house_offset.Value : 0f;
    }

    /// <summary>Return path anchors (start/waypoints/end) as a 2D XZ list.</summary>
    public static List<Vector2> PathAnchorPoints2D(PathSummary pathData)
    {
        var points = new List<Vector2>();

        var startList = pathData.GetStartPointList();
        if (startList != null && startList.Count >= 2)
        {
            points.Add(new Vector2(startList[0], startList[startList.Count - 1]));
        }
        var waypointList = pathData.GetWaypointList();
        if (waypointList != null)
        {
            foreach (var wp in waypointList)
            {
                if (wp.position == null || wp.position.Length < 2) continue;
                points.Add(new Vector2(wp.position[0], wp.position[wp.position.Length - 1]));
            }
        }
        var endList = pathData.GetEndPointList();
        if (endList != null && endList.Count >= 2)
        {
            points.Add(new Vector2(endList[0], endList[endList.Count - 1]));
        }
        return points;
    }

    /// <summary>
    /// Return terminal outward unit vector; false if degenerate (all points coincident).
    /// Skip consecutive endpoint duplicates until a nonzero distance determines direction.
    /// </summary>
    private static bool TryGetEndpointOutwardDir(List<Vector2> anchors, bool atEnd, out Vector2 dir)
    {
        dir = Vector2.zero;
        if (anchors.Count < 2) return false;

        Vector2 tip = atEnd ? anchors[anchors.Count - 1] : anchors[0];
        for (int i = 1; i < anchors.Count; i++)
        {
            Vector2 baseP = atEnd ? anchors[anchors.Count - 1 - i] : anchors[i];
            Vector2 d = tip - baseP;
            float norm = d.magnitude;
            if (norm > 1e-6f)
            {
                dir = d / norm;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Return left/right occupancy half-widths from track centerline (m). Add platform extensions
    /// (resolved by TrackPath.ResolvePlatformExtents) to track-corridor half-width,
    /// matching backend site polygons. Sides follow geometric start→end direction
    /// (same as backend _rail_side_extents).
    /// Single-track stations may have only one platform; adding platform_width on both sides
    /// would leave an unnecessary platform-width gap on the empty side (two-track stations have both).
    /// </summary>
    private static void RailSideExtents(PathSummary rail, out float extLeft, out float extRight)
    {
        var master = MasterDataStore.Instance != null ? MasterDataStore.Instance.GetPathMaster(rail.path_variant) : null;
        float half = (rail.width > 0f ? rail.width : 5f) / 2f;
        float platformWidth = (master != null && master.platform_width.HasValue) ? master.platform_width.Value : 0f;
        TrackPath.ResolvePlatformExtents(rail, platformWidth, out float platformLeft, out float platformRight);
        extLeft = half + platformLeft;
        extRight = half + platformRight;
    }

    /// <summary>
    /// Return nearby track occupancy intervals on s (terminal outward direction).
    /// With tip as origin, direction=+s and its right=+lat, project track segments
    /// overlapping the exclusive-area width band onto s; expand by track occupancy
    /// and collect (x=s_min, y=s_max)
    /// (same as backend _occupied_intervals; segments supplied by PathManager spatial hash).
    ///
    /// Track occupancy is asymmetric (wider only on platform sides); distribute its extension
    /// to each axis from projections (cs, cr) of segment-right onto s/lat,
    /// as occupancy half-width × absolute component. Center the lateral corridor
    /// on the rectangle shifted by houseOffset.
    /// </summary>
    private static List<Vector2> CollectOccupiedIntervals(PathManager pathManager, Vector2 tip, Vector2 direction, float houseWidth, float houseOffset, int excludePathId)
    {
        var intervals = new List<Vector2>();
        if (pathManager == null) return intervals;

        Vector2 right = RightAxis(direction);
        float hw = houseWidth / 2f;
        float margin = Constants.STATION_HOUSE_TRACK_CLEARANCE_MARGIN;
        var segments = pathManager.QueryNearbySegments(
            new Vector3(tip.x, 0f, tip.y), Constants.STATION_HOUSE_TRACK_SEARCH_RADIUS);

        foreach (var seg in segments)
        {
            var rail = seg.path;
            if (rail == null) continue;
            if (rail.path_type != Constants.PATH_TRACK && rail.path_type != Constants.PATH_MONORAIL) continue;
            if (excludePathId != 0 && rail.path_id == excludePathId) continue;

            Vector2 u = new Vector2(seg.b.x - seg.a.x, seg.b.z - seg.a.z);
            if (u.magnitude < 1e-9f) continue;
            u.Normalize();

            RailSideExtents(rail, out float extLeft, out float extRight);
            // Track-segment right direction. Occupancy extends extLeft leftward, extRight rightward.
            Vector2 railRight = new Vector2(u.y, -u.x);
            float cs = railRight.x * direction.x + railRight.y * direction.y;
            float cr = railRight.x * right.x + railRight.y * right.y;
            float extSPlus = (cs >= 0f ? extRight : extLeft) * Mathf.Abs(cs) + margin;
            float extSMinus = (cs >= 0f ? extLeft : extRight) * Mathf.Abs(cs) + margin;
            float extLatPlus = (cr >= 0f ? extRight : extLeft) * Mathf.Abs(cr) + margin;
            float extLatMinus = (cr >= 0f ? extLeft : extRight) * Mathf.Abs(cr) + margin;

            float la = (seg.a.x - tip.x) * right.x + (seg.a.z - tip.y) * right.y - houseOffset;
            float lb = (seg.b.x - tip.x) * right.x + (seg.b.z - tip.y) * right.y - houseOffset;
            float sa = (seg.a.x - tip.x) * direction.x + (seg.a.z - tip.y) * direction.y;
            float sb = (seg.b.x - tip.x) * direction.x + (seg.b.z - tip.y) * direction.y;

            // Clip centerline to lat ∈ [lo, hi] where occupancy overlaps exclusive-area width.
            float lo = -hw - extLatPlus;
            float hi = hw + extLatMinus;
            if ((la < lo && lb < lo) || (la > hi && lb > hi)) continue;

            float t0 = 0f, t1 = 1f;
            float dl = lb - la;
            if (Mathf.Abs(dl) > 1e-9f)
            {
                float tLo = (lo - la) / dl;
                float tHi = (hi - la) / dl;
                t0 = Mathf.Max(t0, Mathf.Min(tLo, tHi));
                t1 = Mathf.Min(t1, Mathf.Max(tLo, tHi));
            }
            if (t0 > t1) continue;

            float s0 = sa + (sb - sa) * t0;
            float s1 = sa + (sb - sa) * t1;
            intervals.Add(new Vector2(Mathf.Min(s0, s1) - extSMinus, Mathf.Max(s0, s1) + extSPlus));
        }
        return intervals;
    }

    /// <summary>Merge intervals ascending (same as backend _merge_intervals).</summary>
    private static List<Vector2> MergeIntervals(List<Vector2> intervals)
    {
        var merged = new List<Vector2>();
        if (intervals.Count == 0) return merged;

        intervals.Sort((x, y) => x.x != y.x ? x.x.CompareTo(y.x) : x.y.CompareTo(y.y));
        merged.Add(intervals[0]);
        for (int i = 1; i < intervals.Count; i++)
        {
            Vector2 last = merged[merged.Count - 1];
            if (intervals[i].x <= last.y)
            {
                last.y = Mathf.Max(last.y, intervals[i].y);
                merged[merged.Count - 1] = last;
            }
            else
            {
                merged.Add(intervals[i]);
            }
        }
        return merged;
    }

    /// <summary>
    /// Return minimum inner-edge s_in avoiding track occupancy intervals.
    /// Rectangle occupies [s_in, s_in + houseDepth] (s_in=0 is initial placement with inner edge
    /// on terminal). Candidates are terminal itself (s_in=0) and each occupancy interval end;
    /// choose minimum nonoverlapping candidate (same as backend _resolve_slide_distance).
    /// </summary>
    public static float ResolveHousePosition(List<Vector2> intervals, float depth, bool inside)
    {
        if (!inside) return ResolveSlideDistance(intervals, depth);
        var merged = MergeIntervals(intervals);
        if (merged.Count == 0) return -depth;
        Vector2 nearest = merged[0];
        float distance = Mathf.Max(nearest.x, -nearest.y, 0f);
        foreach (var interval in merged)
        {
            float candidate = Mathf.Max(interval.x, -interval.y, 0f);
            if (candidate < distance || (candidate == distance && interval.y > nearest.y))
            {
                nearest = interval;
                distance = candidate;
            }
        }
        return nearest.y - Constants.STATION_HOUSE_TRACK_CLEARANCE_MARGIN - depth;
    }

    private static float ResolveSlideDistance(List<Vector2> intervals, float houseDepth)
    {
        List<Vector2> merged = MergeIntervals(intervals);

        var candidates = new List<float> { 0f };
        foreach (var interval in merged)
        {
            candidates.Add(interval.y);
        }
        candidates.Sort();

        foreach (float cand in candidates)
        {
            if (cand < 0f) continue;
            bool free = true;
            float lo = cand, hi = cand + houseDepth;
            foreach (var interval in merged)
            {
                if (lo < interval.y && hi > interval.x)
                {
                    free = false;
                    break;
                }
            }
            if (free) return cand;
        }
        return 0f;
    }
}
