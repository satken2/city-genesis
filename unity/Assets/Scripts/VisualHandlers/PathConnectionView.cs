using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>敷設ツールの接続候補。吸着先の互換性だけを示し、建設可否の警告は編集側に任せる。</summary>
internal sealed class PathConnectionView
{
    internal static readonly Color Border = new Color(.014f, .023f, .034f, .92f);
    internal static Color? NetworkColor(int type) => type switch
    {
        Constants.PATH_STREET or Constants.PATH_MOTORWAY or Constants.PATH_WALKWAY => new Color(.065f, .90f, .24f),
        Constants.PATH_ELECTRICITY => new Color(1f, .76f, .025f),
        Constants.PATH_WATER => new Color(.035f, .39f, 1f),
        Constants.PATH_PIPELINE => new Color(1f, .28f, .035f),
        Constants.PATH_TRACK => new Color(.61f, .22f, 1f),
        Constants.PATH_MONORAIL => new Color(1f, .17f, .55f),
        Constants.PATH_CONVEYOR => new Color(.46f, .95f, .06f),
        Constants.PATH_FERRY => new Color(.02f, .87f, .88f),
        _ => null
    };

    internal readonly Plane[] Planes = new Plane[6];
    internal readonly List<OverlayMeshRenderer> Lines = new();
    internal readonly HashSet<int> FacilityIds = new();
    private readonly Dictionary<int, (Vector3 position, int owner)> terminals = new();
    private readonly List<Vector3> diamonds = new();
    private readonly List<Color> diamondColors = new();
    private sealed class Area
    {
        internal Bounds bounds;
        internal readonly List<ConstructionPathSummary> paths = new();
    }
    private readonly List<Area> pending = new();
    private const float Margin = 120f;
    private const float FullVisibility = 800f;
    private const float Radius = 1000f;
    private readonly Material roadMaterial;
    internal bool UsesRoadRange => roadMaterial != null;
    private Vector2 focus, builtAt;
    private OverlayMeshRenderer batchInProgress;
    private readonly Dictionary<int, bool> compatible = new();
    private readonly RoadPlanManager editor;
    private readonly PathConnectionPass pass;
    private readonly CityDataCache city;
    private readonly int variant;
    internal readonly Color Color;
    private Coroutine worker;
    private (int city, long terrain, int filter, int pathMode, int pathFlags, int buildingMode, int buildingFlags, bool underground) state;
    private bool initialized;
    private int nodeRevision = -1;
    private int nextArea;

    internal PathConnectionView(RoadPlanManager editor, OverlayMeshRenderer background, OverlayMeshRenderer controls, Color color, int type)
    {
        this.editor = editor;
        city = CityDataCache.Instance;
        variant = editor.PathSubtype;
        Color = color;
        if (InfraNetworkUtil.IsRoadType(type))
        {
            roadMaterial = OverlayMeshRenderer.CreateBillboardMaterial(true);
            roadMaterial.EnableKeyword("OVERLAY_DISTANCE_FADE");
            roadMaterial.SetVector("_DistanceFadeRange", new Vector4(FullVisibility, Radius, 0, 0));
        }
        pass = new PathConnectionPass(this, background, controls);
    }

    internal bool Matches(RoadPlanManager current) => city == CityDataCache.Instance && variant == current.PathSubtype;

    internal bool ShowNode(NodeData node)
    {
        if (terminals.ContainsKey(node.node_id) || state.pathMode == VisualMode.MODE_HIDDEN) return false;
        foreach (var path in editor.pathManager.GetPathsConnectedToNode(node.node_id))
            if (IsCandidate(path)) return true;
        return false;
    }

    internal void Dispose()
    {
        ClearLines();
        CoreUtils.Destroy(roadMaterial);
        pass.Dispose();
    }

    private void ClearLines()
    {
        if (worker != null) RenderWorkScheduler.Stop(editor, worker);
        worker = null;
        if (batchInProgress != null) CoreUtils.Destroy(batchInProgress.gameObject);
        batchInProgress = null;
        ReleaseBatches();
        pending.Clear();
        compatible.Clear();
    }

    private void ReleaseBatches()
    {
        foreach (var batch in Lines) if (batch != null) CoreUtils.Destroy(batch.gameObject);
        Lines.Clear();
    }

    internal bool Refresh(Camera cam, bool cameraChanged, OverlayMeshRenderer earthwork)
    {
        pass.Camera = cam;
        pass.Earthwork = earthwork;
        var modes = VisualModeHandler.Instance;
        var terrain = Utils.CachedTerrainManager;
        var current = (city.Revision, terrain != null ? terrain.OverviewDataRevision : -1,
            ObjectVisibilityFilter.Revision, modes?.GetMode(InputObjectType.PATH) ?? VisualMode.MODE_NORMAL,
            modes?.GetFlags(InputObjectType.PATH) ?? VisualFlag.SHOW_PLAN,
            modes?.GetMode(InputObjectType.BUILDING) ?? VisualMode.MODE_NORMAL,
            modes?.GetFlags(InputObjectType.BUILDING) ?? VisualFlag.SHOW_PLAN, UndergroundView.IsActive);
        bool changed = !initialized || state != current;
        if (changed)
        {
            initialized = true;
            state = current;
            ClearLines();
            if (roadMaterial == null && state.pathMode != VisualMode.MODE_HIDDEN) CollectNetworkAreas(cam);
        }
        bool nodesChanged = nodeRevision != editor.pathManager.NodeDataVersion;
        if (changed || nodesChanged)
        {
            nodeRevision = editor.pathManager.NodeDataVersion;
            FindTerminals();
        }

        GeometryUtility.CalculateFrustumPlanes(cam, Planes);
        if (state.pathMode != VisualMode.MODE_HIDDEN && roadMaterial != null)
        {
            if (changed || cameraChanged)
            {
                var view = CameraController.Instance;
                Vector3 center = view != null && view.TryGetViewCenter(out var point) ? point : cam.transform.position;
                focus = new Vector2(center.x, center.z);
                roadMaterial.SetVector("_DistanceFadeCenter", new Vector4(focus.x, focus.y, 1, 0));
            }
            if (worker == null && (changed || (focus - builtAt).sqrMagnitude >= Margin * Margin))
            {
                builtAt = focus;
                worker = RenderWorkScheduler.Start(editor, BuildNearbyRoads(), "PathConnections");
            }
        }
        else if (changed || cameraChanged)
        {
            nextArea = pending.Count;
            if (worker == null && nextArea > 0)
                worker = RenderWorkScheduler.Start(editor, BuildVisibleAreas(), "PathConnections");
        }
        return changed || nodesChanged;
    }

    // 道路は表示半径の外側まで先読みしておき、移動のたびに全区間を作り直さない。
    // 新しい範囲が揃ってから古いメッシュと入れ替える。通過した地域の線は保持しない。
    private IEnumerator BuildNearbyRoads()
    {
        float reach = Radius + Margin;
        Rect rect = new Rect(builtAt.x - reach, builtAt.y - reach, 2 * reach, 2 * reach);
        yield return BuildLines(city.PathsIn(rect));
        ReleaseBatches();
        FinishBatch();
        worker = null;
    }

    // 広域の網は一つのパスを一つの升にだけ割り当てる。長い区間の途中だけが
    // 画面に入っても見えるよう、判定範囲には所属する全パスの外接矩形を使う。
    private void CollectNetworkAreas(Camera cam)
    {
        var areas = new Dictionary<Vector2Int, Area>();
        var terrain = Utils.CachedTerrainManager;
        float height = terrain != null ? terrain.terrainSize.y : 1200f;
        foreach (var (path, rect) in city.NetworkPaths)
        {
            if (!IsCandidate(path)) continue;
            var key = Vector2Int.FloorToInt(rect.center / CityDataCache.GridSize);
            var bounds = new Bounds(new Vector3(rect.center.x, 0, rect.center.y), new Vector3(rect.width, height * 2, rect.height));
            if (!areas.TryGetValue(key, out var area))
            {
                areas[key] = area = new Area { bounds = bounds };
                pending.Add(area);
            }
            else area.bounds.Encapsulate(bounds);
            area.paths.Add(path);
        }
        Vector3 eye = cam.transform.position;
        pending.Sort((a, b) => b.bounds.SqrDistance(eye).CompareTo(a.bounds.SqrDistance(eye)));
    }

    private IEnumerator BuildVisibleAreas()
    {
        while (nextArea > 0)
        {
            var area = pending[--nextArea];
            if (!GeometryUtility.TestPlanesAABB(Planes, area.bounds)) continue;
            pending.RemoveAt(nextArea);
            yield return BuildLines(area.paths);
            FinishBatch();
        }
        worker = null;
    }

    private IEnumerator BuildLines(List<ConstructionPathSummary> paths)
    {
        var roadNodes = UsesRoadRange ? new HashSet<int>() : null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var path in paths)
        {
            if (roadMaterial == null || IsCandidate(path))
            {
                // 吸着用の索引と同じく郊外住宅地の内部街路を除く。入口は街路の所属と独立に判定する。
                if (path.suburb_block_id <= 0)
                {
                    var points = editor.pathManager.CalculatePathPoints(path, false);
                    if (state.underground)
                    {
                        foreach (var run in TunnelSectionUtil.CollectTunnelRuns(points, TunnelSectionUtil.GetClearanceHeight(path.path_variant),
                            PathManager.GetPathFollowTerrain(path))) AddLine(path, run);
                    }
                    else AddLine(path, points);
                }
                if (roadNodes != null)
                {
                    AddRoadNode(path.start_node_id, roadNodes);
                    AddRoadNode(path.end_node_id, roadNodes);
                }
            }
            if (watch.Elapsed.TotalMilliseconds < PerformanceConfig.SliceBudgetMs) continue;
            yield return RenderWorkScheduler.Continue;
            watch.Restart();
        }
    }

    // 道路の端点から交差点を拾い、線と同じ地上距離で薄くする。
    // カメラ移動のたびに吸着用の細かいグリッドを広範囲に検索する必要がない。
    private void AddRoadNode(int id, HashSet<int> seen)
    {
        if (id <= 0 || !seen.Add(id) || terminals.ContainsKey(id) || !city.TryGetNode(id, out var node) || node.suburb_block_id > 0
            || !InfraNetworkUtil.IsNodeSnappable(node, variant, editor.pathManager)
            || !TerrainInputHandler.IsNodeSnapVisible(node, editor.pathManager)) return;
        var p = editor.pathManager.GetNodeSnapPosition(node) + Vector3.up * .1f;
        if (!InRoadRange(p, p, builtAt)) return;
        EnsureBatch();
        batchInProgress.AddSquare(p, editor.ExistingNodeHalfSize + 1.5f, Border);
        batchInProgress.AddSquare(p, editor.ExistingNodeHalfSize, Color);
    }

    private void EnsureBatch()
    {
        if (batchInProgress != null) return;
        batchInProgress = roadMaterial != null ? OverlayMeshRenderer.CreateStatic("PathConnections", roadMaterial)
            : OverlayMeshRenderer.CreateStatic("PathConnections", true);
        batchInProgress.SetManualDraw(true);
    }

    private void FinishBatch()
    {
        if (batchInProgress == null) return;
        batchInProgress.EndStaticFrame();
        Lines.Add(batchInProgress);
        batchInProgress = null;
    }

    private void AddLine(PathSummary path, List<Vector3> points)
    {
        if (points == null || points.Count < 2) return;
        // 送電線などのモデル原点は鉄塔の足元。案内は接続する高さに戻す。
        Vector3 lift = Vector3.up * PathManager.GetPathBaseHeight(path.path_variant);
        for (int i = 1; i < points.Count; i++)
        {
            var a = points[i - 1] + lift;
            var b = points[i] + lift;
            if (roadMaterial != null && !InRoadRange(a, b, builtAt)) continue;
            EnsureBatch();
            batchInProgress.AddSolidLine(a, b, Border, 6f);
            batchInProgress.AddSolidLine(a, b, Color, 3.5f);
        }
    }

    private static bool InRoadRange(Vector3 a, Vector3 b, Vector2 center)
    {
        const float reach = Radius + Margin;
        return Mathf.Min(a.x, b.x) <= center.x + reach && Mathf.Max(a.x, b.x) >= center.x - reach
            && Mathf.Min(a.z, b.z) <= center.y + reach && Mathf.Max(a.z, b.z) >= center.y - reach;
    }

    private bool IsCandidate(PathSummary path)
    {
        if (path.path_id <= 0 || path.path_type == Constants.PATH_TRANSPORT || path.path_type == Constants.PATH_STATION_HOUSE
            || ObjectVisibilityFilter.IsHidden(InputObjectType.PATH, path.path_id)) return false;
        if (PathManager.IsNavigationGuide(path))
        {
            if ((state.pathFlags & VisualFlag.SHOW_NAVIGATION_GUIDES) == 0) return false;
        }
        else if (!PlanVisible(path.status, state.pathFlags)) return false;
        if (!compatible.TryGetValue(path.path_variant, out bool accepts))
            compatible[path.path_variant] = accepts = InfraNetworkUtil.IsPathSnappable(path.path_variant, variant);
        return accepts;
    }

    private static bool PlanVisible(int status, int flags) =>
        (flags & VisualFlag.SHOW_PLAN) != 0 || (status != Constants.STATUS_TEMPORARY
            && status != Constants.STATUS_PENDING && status != Constants.STATUS_SCHEDULED_CONSTRUCTION);

    private void FindTerminals()
    {
        terminals.Clear();
        if (state.buildingMode == VisualMode.MODE_HIDDEN) return;
        foreach (var building in city.ConnectionFacilities)
        {
            if (!PlanVisible(building.status, state.buildingFlags)
                || ObjectVisibilityFilter.IsHidden(InputObjectType.BUILDING, building.agent_id)) continue;
            AddTerminal(building.infra_node_id, building.agent_id);
            if (building.depot_node_id != building.infra_node_id) AddTerminal(building.depot_node_id, building.agent_id);
        }
    }

    private void AddTerminal(int id, int owner)
    {
        if (id <= 0 || !city.TryGetNode(id, out var node)
            || !InfraNetworkUtil.IsNodeSnappable(node, variant, editor.pathManager)
            || !TerrainInputHandler.IsNodeSnapVisible(node, editor.pathManager)) return;
        terminals[id] = (editor.pathManager.GetNodeSnapPosition(node), owner);
    }

    internal void DrawTerminals(Camera cam, OverlayMeshRenderer target)
    {
        FacilityIds.Clear();
        diamonds.Clear();
        diamondColors.Clear();
        var t = cam.transform;
        Vector3 eye = t.position, forward = t.forward, up = t.up, right = t.right;
        float pixel = 2f * (cam.orthographic ? cam.orthographicSize : Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * .5f))
            / Mathf.Max(1, cam.pixelHeight);
        foreach (var (p, owner) in terminals.Values)
        {
            if (roadMaterial != null && (new Vector2(p.x, p.z) - focus).sqrMagnitude >= Radius * Radius) continue;
            FacilityIds.Add(owner);
            float depth = Vector3.Dot(p - eye, forward);
            if (depth <= cam.nearClipPlane) continue;
            float scale = pixel * (cam.orthographic ? 1 : depth);
            if (!GeometryUtility.TestPlanesAABB(Planes, new Bounds(p, Vector3.one * (scale * 24f)))) continue;
            Diamond(p, up * scale, right * scale, 10f, Border);
            Diamond(p, up * scale, right * scale, 7.5f, Color);
            Diamond(p, up * scale, right * scale, 3f, Border);
        }
        target.AddPreTriangulated(diamonds, diamondColors);
    }

    private void Diamond(Vector3 p, Vector3 up, Vector3 right, float size, Color color)
    {
        up *= size;
        right *= size;
        diamonds.Add(p + up); diamonds.Add(p + right); diamonds.Add(p - up);
        diamonds.Add(p + up); diamonds.Add(p - up); diamonds.Add(p - right);
        for (int i = 0; i < 6; i++) diamondColors.Add(color);
    }
}
