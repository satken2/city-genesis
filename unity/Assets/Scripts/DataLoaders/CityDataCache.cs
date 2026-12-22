using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Whole-city copy of the core's buildings, paths, nodes, parcels, props, and road travel times.
/// Managers read resident cells from here instead of asking the core per range, so the camera can move anywhere
/// (including while an epoch runs) without requests. Only CellDataLoader.ReloadAllData synchronizes with the core
/// (load, committed edits, epoch completion, session:reload); nothing here refetches on a timer.
///
/// Synchronization: /…/sync returns every ID with its version and a fingerprint of the list fields that change without
/// a version bump. Refetch changed or new versions through the list API's ids query, drop absent IDs, and overwrite the
/// other fields from /…/sync/values only for the records whose fingerprint changed. Travel times follow the path records
/// refreshed this way. Nodes and props are taken whole. Obstacles for props are the parcels and paths held here plus
/// the water areas from the core. Records are never modified in place (managers compare old and new objects);
/// replacements are new objects.
///
/// Until the first synchronization completes, EnsureRect fetches the requested range through the list APIs,
/// so the first view appears as fast as before the whole city arrives.
/// </summary>
public sealed class CityDataCache : MonoBehaviour
{
    public static CityDataCache Instance { get; private set; }

    /// <summary>Whether the whole city has been synchronized at least once since the last Clear.</summary>
    public bool IsComplete { get; private set; }
    /// <summary>Whether the cache matches the core with no synchronization running or requested. Epochs start only then.</summary>
    public bool IsSettled => IsComplete && syncCoroutine == null && completedTicket == requestedTicket;
    /// <summary>Advanced whenever records change, for callers that cache derived results.</summary>
    public int Revision { get; private set; }
    public float MotionActiveHours { get; private set; }
    /// <summary>
    /// The core's daily active hours (PATH_ACTIVE_HOURS) that convert daily traffic into flow: the value delivered with the
    /// travel times, or the city's GENERAL_PARAMS until they first arrive.
    /// </summary>
    public static float ActiveHoursPerDay => Instance != null && Instance.MotionActiveHours > 0
        ? Instance.MotionActiveHours
        : (MasterDataStore.Instance != null && MasterDataStore.Instance.GeneralParams != null
            ? MasterDataStore.Instance.GeneralParams.PATH_ACTIVE_HOURS
            : 15f);

    /// <summary>IDs per request of the list APIs' ids query.</summary>
    public const int IdsPerRequest = 500;
    private const int MotionPerRequest = 4096;   // Upper bound accepted by POST /paths/motion.

    private readonly SpatialTable<BuildingSummary> buildings = new(b => b.agent_id, b => b.version, PointBounds<BuildingSummary>(b => b.centerPointArray));
    private readonly SpatialTable<ConstructionPathSummary> paths = new(p => p.path_id, p => p.version, PathBounds);
    private readonly SpatialTable<ParcelSummary> parcels = new(p => p.parcel_id, p => p.version, PolygonBounds<ParcelSummary>(p => p.GetPolygonArray()));
    private readonly SpatialTable<NodeData> nodes = new(n => n.node_id, n => 0, NodeBounds);
    // 描画物がまだない遠景でも、端子のある施設だけを全建物の走査なしに引く。
    private readonly Dictionary<int, BuildingSummary> connectionFacilities = new();
    internal IEnumerable<BuildingSummary> ConnectionFacilities => connectionFacilities.Values;
    // 広域表示用には普通の道路を含めず、位置や形状は元の空間索引を共有する。
    private readonly HashSet<int> networkPathIds = new();
    internal IEnumerable<(ConstructionPathSummary path, Rect bounds)> NetworkPaths
    {
        get
        {
            foreach (var id in networkPathIds)
                if (paths.TryGetBounds(id, out var bounds) && paths.TryGet(id, out var path))
                    yield return (path, bounds);
        }
    }
    private readonly SpatialTable<PropScatterItem> scatters = new(s => s.prop_scatter_id, s => s.version, ScatterBounds);
    private readonly SpatialTable<PropInstanceItem> instances = new(i => i.prop_instance_id, i => i.version, i => new Rect(i.x, i.z, 0, 0));
    private readonly List<(PropObstacleItem item, Rect bounds)> water = new();
    /// <summary>Obstacles made from parcel and path records, by ID. Dropped when the record is refetched or removed (its shape may differ).</summary>
    private readonly Dictionary<int, PropObstacleItem> parcelObstacles = new(), pathObstacles = new();
    private readonly Dictionary<int, (int revision, List<PropObstacleItem> strips)> runwayPavement = new();
    private readonly Dictionary<int, RoadMotionData> motion = new();
    /// <summary>
    /// How run-down unsafe areas look (0-1), from the core's public safety score: per parcel, and per street as the mean of the parcels fronting it.
    /// </summary>
    private readonly Dictionary<int, float> parcelBlight = new(), streetBlight = new();
    private const float SafeScore = .1f, WorstScore = .5f;   // Scores at which blight starts to show and is complete.
    /// <summary>Paths whose records were refreshed but whose travel times were not fetched yet. Kept across failed synchronizations.</summary>
    private readonly HashSet<int> motionPending = new();
    // Frozen suburb block visuals fetched once per session (and refetched only when a new block appears).
    private readonly Dictionary<int, SuburbVisualBlock> suburbVisualBlocks = new();
    private readonly HashSet<int> unannexedSuburbParcelIds = new();
    private readonly HashSet<int> suburbSyntheticBuildingIds = new();
    private readonly HashSet<int> suburbSyntheticPathIds = new();
    private readonly HashSet<int> suburbSyntheticNodeIds = new();
    private bool suburbVisualsLoaded = false;

    public IReadOnlyDictionary<int, SuburbVisualBlock> SuburbVisualBlocks => suburbVisualBlocks;
    public bool IsSuburbParcelUnannexed(int parcelId) => unannexedSuburbParcelIds.Contains(parcelId);

    private IpcClient boundIpc;
    /// <summary>epoch:prepare awaiting the reply. The UI starts the epoch on epoch:ready, so reply only once the cache matches the core.</summary>
    private string pendingEpochId;
    private int requestedTicket, completedTicket;
    private int generation;
    private Coroutine syncCoroutine;
    private float retryAt;

    public static CityDataCache Ensure()
    {
        if (Instance == null)
        {
            var go = new GameObject("CityDataCache");
            DontDestroyOnLoad(go);
            go.AddComponent<CityDataCache>();
        }
        return Instance;
    }

    private void Awake()
    {
        Instance = this;
        buildings.Updated = BuildingWindowLights.Refresh;
        buildings.Updated += FacilityNameplate.Refresh;
        buildings.Updated += b =>
        {
            if (b.infra_node_id > 0 || b.depot_node_id > 0) connectionFacilities[b.agent_id] = b;
            else connectionFacilities.Remove(b.agent_id);
        };
        buildings.Removed += id => connectionFacilities.Remove(id);
        paths.Updated += FacilityNameplate.RefreshStation;
        paths.Updated += p =>
        {
            if (p.path_id > 0 && !InfraNetworkUtil.IsRoadType(p.path_type)) networkPathIds.Add(p.path_id);
            else networkPathIds.Remove(p.path_id);
        };
        parcels.Removed = id => parcelObstacles.Remove(id);
        paths.Removed = id => { pathObstacles.Remove(id); runwayPavement.Remove(id); };
        paths.Removed += id => networkPathIds.Remove(id);
    }

    private void OnDestroy()
    {
        if (boundIpc != null) boundIpc.OnEpochPrepare -= OnEpochPrepare;
        if (Instance == this) Instance = null;
    }

    private void OnEpochPrepare(string id) => pendingEpochId = id;

    private void Update()
    {
        if (boundIpc != IpcClient.Instance)
        {
            if (boundIpc != null) boundIpc.OnEpochPrepare -= OnEpochPrepare;
            boundIpc = IpcClient.Instance;
            if (boundIpc != null) boundIpc.OnEpochPrepare += OnEpochPrepare;
        }
        if (pendingEpochId != null && IsSettled)
        {
            boundIpc?.EmitEpochReady(pendingEpochId);
            pendingEpochId = null;
        }
        if (syncCoroutine == null && completedTicket != requestedTicket && Time.unscaledTime >= retryAt
            && GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted())
            syncCoroutine = RenderWorkScheduler.Start(this, Sync(requestedTicket, generation), "CityDataCache", () => false);
    }

    /// <summary>Request synchronization with the core. Returns a ticket for IsSyncedThrough.</summary>
    public int RequestSync() => ++requestedTicket;

    public bool IsSyncedThrough(int ticket) => completedTicket >= ticket && syncCoroutine == null;

    /// <summary>Discard everything (session switch or full reload). Synchronize again only when requested.</summary>
    public void Clear()
    {
        generation++;
        nameRequests.Clear();
        FacilityNameplate.Clear();
        if (syncCoroutine != null) RenderWorkScheduler.Stop(this, syncCoroutine);
        syncCoroutine = null;
        // 通常の建物だけを再描画するときには、超遠景のメッシュが引き続き同じ画素を参照する。
        BuildingWindowLights.Clear();
        buildings.Clear(); paths.Clear(); parcels.Clear(); nodes.Clear(); scatters.Clear(); instances.Clear();
        connectionFacilities.Clear();
        networkPathIds.Clear();
        water.Clear(); parcelObstacles.Clear(); pathObstacles.Clear(); runwayPavement.Clear(); motion.Clear(); motionPending.Clear();
        parcelBlight.Clear(); streetBlight.Clear();
        suburbVisualBlocks.Clear(); unannexedSuburbParcelIds.Clear();
        suburbSyntheticBuildingIds.Clear(); suburbSyntheticPathIds.Clear(); suburbSyntheticNodeIds.Clear();
        suburbVisualsLoaded = false;
        MotionActiveHours = 0;
        IsComplete = false;
        completedTicket = requestedTicket;
        retryAt = 0;
        Revision++;
    }

    // ================================================================
    // Queries (same range semantics as the core's bbox queries)
    // ================================================================

    /// <summary>Buildings whose center lies in the rectangle (the core indexes buildings by center).</summary>
    public List<BuildingSummary> BuildingsIn(Rect rect) => buildings.Query(rect);
    /// <summary>Paths whose bounds overlap the rectangle.</summary>
    public List<ConstructionPathSummary> PathsIn(Rect rect) => paths.Query(rect);
    public List<NodeData> NodesIn(Rect rect) => nodes.Query(rect);
    /// <summary>Parcels whose bounds overlap the rectangle.</summary>
    public List<ParcelSummary> ParcelsIn(Rect rect) => parcels.Query(rect);

    /// <summary>
    /// Props in the rectangle and the obstacles within margin of it: developed land (parcels, and paths on or above the
    /// ground, the same shapes the core treats as developed) and water.
    /// </summary>
    public PropListResponse PropsIn(Rect rect, float obstacleMargin)
    {
        var expanded = Rect.MinMaxRect(rect.xMin - obstacleMargin, rect.yMin - obstacleMargin, rect.xMax + obstacleMargin, rect.yMax + obstacleMargin);
        return new PropListResponse { scatters = scatters.Query(rect), instances = instances.Query(rect), obstacles = ObstaclesIn(expanded, forGrass: false) };
    }

    // 未舗装の区画と滑走路の余白には地表の草を残す。樹木は用地全体から除外する。
    internal List<PropObstacleItem> ObstaclesIn(Rect area, bool forGrass)
    {
        var result = new List<PropObstacleItem>();
        foreach (ParcelSummary parcel in parcels.Query(area))
            if (!forGrass || !KeepsGroundGrass(parcel)) AddDeveloped(result, parcel);
        foreach (ConstructionPathSummary path in paths.Query(area)) AddDeveloped(result, path, forGrass);
        foreach (var (item, bounds) in water)
            if (SpatialTable<PropObstacleItem>.Overlaps(bounds, area)) result.Add(item);
        return result;
    }

    private bool KeepsGroundGrass(ParcelSummary parcel)
    {
        if (parcel.usage_id == Constants.VALUE_NONE) return true;
        if (!TryGetBuilding(parcel.usage_id, out var building)) return false;
        if (building.status is not (Constants.STATUS_ACTIVE or Constants.STATUS_PAUSED or Constants.STATUS_SCHEDULED_DEMOLITION))
            return false;

        var masters = MasterDataStore.Instance;
        if (masters == null || !masters.IsInitialized ||
            !masters.GetAgentMasterDictionary().TryGetValue(building.variant, out var master) ||
            master == null || master.draw_floor == true) return false;
        // 耕した農地は床がなくても野草を生やさない。刈り跡も含め、遠景でも外観自身の部品で判定する。
        if (master.model_type != Constants.MODEL_FARM || ClosedBuildingLook.IsClosed(building)) return true;
        string prefix = BuildingMeshUtils.GetGlbPrefix1(building);
        int model = BuildingMeshUtils.ResolveModelId(prefix, building.visual_variant);
        return !BuildingMeshUtils.HasModelAtPath(BuildingMeshUtils.PartPath(prefix, "site_crop", model));
    }

    /// <summary>Developed land of the whole city, for the distant forest mask.</summary>
    public List<PropObstacleItem> DevelopedObstacles()
    {
        var result = new List<PropObstacleItem>();
        foreach (ParcelSummary parcel in parcels.Rows()) AddDeveloped(result, parcel);
        foreach (ConstructionPathSummary path in paths.Rows()) AddDeveloped(result, path);
        return result;
    }

    private void AddDeveloped(List<PropObstacleItem> result, ParcelSummary parcel)
    {
        if (unannexedSuburbParcelIds.Contains(parcel.parcel_id)) return;
        // 暫定利用区画は建物が建つまでの空き地のあいだ未開発として扱い、森を残す。
        if (parcel.parcel_type == Constants.PARCEL_TEMPORARY && parcel.usage_id == Constants.VALUE_NONE) return;
        if (!parcelObstacles.TryGetValue(parcel.parcel_id, out PropObstacleItem item))
            parcelObstacles[parcel.parcel_id] = item = DevelopedObstacle($"parcel:{parcel.parcel_id}", parcel.GetPolygonArray());
        if (item.polygon != null) result.Add(item);
    }

    private void AddDeveloped(List<PropObstacleItem> result, ConstructionPathSummary path, bool forGrass = false)
    {
        if (path.is_underground != 0 || path.path_type == Constants.PATH_TRANSPORT) return;
        if (path.path_id < 0 && path.status != Constants.STATUS_ACTIVE) return;
        if (forGrass && path.path_type == Constants.PATH_RUNWAY && path.status != Constants.STATUS_CONSTRUCTING)
        {
            // ターミナルの増減でも接続路が変わる。都市の写しが同じ間は全ての草の小区画で輪郭を共有する。
            if (!runwayPavement.TryGetValue(path.path_id, out var cached) || cached.revision != Revision)
                runwayPavement[path.path_id] = cached = (Revision, RunwayPavement(path));
            result.AddRange(cached.strips);
            return;
        }
        if (!pathObstacles.TryGetValue(path.path_id, out PropObstacleItem item))
            pathObstacles[path.path_id] = item = DevelopedObstacle($"path:{path.path_id}", GeneratedModelUtils.ToFloatJaggedArray(path.polygon));
        if (item.polygon != null) result.Add(item);
    }

    private static List<PropObstacleItem> RunwayPavement(ConstructionPathSummary path)
    {
        var result = new List<PropObstacleItem>();
        if (!RunwayLayout.TryFrame(path, out var a, out var b)) return result;
        var site = new RunwayLayout(path.path_variant, path.width, Vector2.Distance(a, b));
        Vector2 forward = (b - a).normalized, right = new(forward.y, -forward.x);
        float[] World(Vector2 p)
        {
            Vector2 point = a + forward * p.x + right * p.y;
            return new[] { point.x, point.y };
        }
        void Add(IList<Vector2> axis, float width)
        {
            var ring = new float[2 * axis.Count][];
            for (int i = 0; i < axis.Count; i++)
            {
                Vector2 offset = RunwayLayout.EdgeOffset(axis, i, width);
                ring[i] = World(axis[i] - offset);
                ring[ring.Length - 1 - i] = World(axis[i] + offset);
            }
            result.Add(DevelopedObstacle($"path:{path.path_id}:pavement:{result.Count}", ring));
        }
        Add(new[] { new Vector2(0, site.Runway), new Vector2(site.Length, site.Runway) }, Constants.RUNWAY_BODY_WIDTH_M);
        foreach (var axis in site.Taxiways(RunwayAccess.Gates(path))) Add(axis, Constants.RUNWAY_TAXIWAY_WIDTH_M);
        return result;
    }

    /// <summary>
    /// The signature comes from the shape alone, so a version bump that keeps the shape (owner, usage, status)
    /// does not make the prop renderer rebuild its exclusions. polygon stays null for fewer than 3 points.
    /// </summary>
    private static PropObstacleItem DevelopedObstacle(string key, float[][] points)
    {
        var item = new PropObstacleItem { key = key };
        if (points == null || points.Length < 3) return item;
        ulong hash = 14695981039346656037UL;
        var polygon = new List<List<float>>(points.Length);
        foreach (float[] p in points)
        {
            if (p == null || p.Length < 2) return item;
            float x = p[0], z = p.Length >= 3 ? p[2] : p[1];
            polygon.Add(new List<float>(2) { x, z });
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(x)) * 1099511628211UL;
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(z)) * 1099511628211UL;
        }
        item.polygon = polygon;
        item.signature = hash.ToString("x");
        return item;
    }

    public bool TryGetBuilding(int agentId, out BuildingSummary building) => buildings.TryGet(agentId, out building);
    public bool TryGetParcel(int parcelId, out ParcelSummary parcel) => parcels.TryGet(parcelId, out parcel);
    public bool TryGetPath(int pathId, out ConstructionPathSummary path) => paths.TryGet(pathId, out path);
    public bool TryGetNode(int nodeId, out NodeData node) => nodes.TryGet(nodeId, out node);
    public bool TryGetMotion(int pathId, out RoadMotionData data) => motion.TryGetValue(pathId, out data);
    public float ParcelBlight(int parcelId) => parcelBlight.TryGetValue(parcelId, out float blight) ? blight : 0f;
    public float StreetBlight(int pathId) => streetBlight.TryGetValue(pathId, out float blight) ? blight : 0f;

    /// <summary>Register records the managers fetched themselves (single-object refreshes after edits), keeping the newest version.</summary>
    public void Register(BuildingSummary building) { if (buildings.PutIfNotOlder(building)) Revision++; }

    // 名前は形状の版を進めない。改名前の同期を先に終わらせ、連続した改名は最後の応答だけを使う。
    private readonly Dictionary<(bool station, int id), object> nameRequests = new();
    public void RefreshBuildingName(int id) => RefreshName(false, id);
    public void RefreshStationName(int id) => RefreshName(true, id);

    private void RefreshName(bool station, int id)
    {
        if (id <= 0) return;
        var token = new object();
        nameRequests[(station, id)] = token;
        RenderWorkScheduler.Start(this, FetchName(station, id, token), "CityDataCache", () => false);
    }

    private IEnumerator FetchName(bool station, int id, object token)
    {
        bool Current() => nameRequests.TryGetValue((station, id), out var latest) && latest == token;
        while (syncCoroutine != null && Current()) yield return null;
        if (!Current()) yield break;
        try
        {
            if (station)
            {
                yield return ApiClient.Get<PathSummary>($"/paths/{id}", result =>
                {
                    // パス詳細には一覧の描画用の属性が揃わないため、都市の写しには名前だけを戻す。
                    if (!Current() || result == null || result.path_id != id) return;
                    if (paths.TryGet(id, out var cached) && cached.name != result.name)
                        ReplacePath(MsgPackDecoder.CloneWithFields(cached, new Dictionary<string, object> { ["name"] = result.name }));
                }, error => { if (Current()) Debug.LogWarning($"Station name ({id}): {error}"); });
                yield break;
            }
            yield return ApiClient.Get<BuildingSummary>($"/buildings/{id}", result =>
            {
                if (!Current() || result == null || result.agent_id != id) return;
                if (!buildings.TryGet(id, out var cached)) { Register(result); return; }
                if (cached.name != result.name)
                    Register(MsgPackDecoder.CloneWithFields(cached, new Dictionary<string, object> { ["name"] = result.name }));
            }, error => { if (Current()) Debug.LogWarning($"Building name ({id}): {error}"); });
        }
        finally { if (Current()) nameRequests.Remove((station, id)); }
    }

    public void Register(ConstructionPathSummary path) { if (paths.PutIfNotOlder(path)) Revision++; }
    /// <summary>改名や再建プレビューのように、境界を変えずにパスの内容を差し替える。</summary>
    public void ReplacePath(ConstructionPathSummary path) { paths.Replace(path); Revision++; }
    public void Register(ParcelSummary parcel) { if (parcels.PutIfNotOlder(parcel)) Revision++; }
    public void Register(NodeData node) { nodes.Put(node); Revision++; }

    // ================================================================
    // Range fetching before the first synchronization
    // ================================================================

    public enum Kind { Buildings, Paths, Nodes, Parcels, Props }

    /// <summary>
    /// Make the rectangle's records available. Once the whole city is synchronized this returns immediately;
    /// before that, fetch the range through the list APIs. Leaves the cache unchanged on failure or cancellation.
    /// </summary>
    public IEnumerator EnsureRect(Kind kind, Rect rect, Func<bool> isCanceled, Action<bool> onDone = null)
    {
        if (IsComplete) { onDone?.Invoke(true); yield break; }
        int expected = generation;
        Func<bool> canceled = () => expected != generation || (isCanceled != null && isCanceled());
        string bbox = FormattableString.Invariant($"{rect.xMin},{rect.yMin},{rect.xMax},{rect.yMax}");
        bool ok = false;
        switch (kind)
        {
            case Kind.Buildings:
                yield return FetchPages<BuildingsListResponse>(c => $"/buildings/?bbox={bbox}&limit={IdsPerRequest}&cursor={c}", r => r.next_cursor,
                    r => { foreach (var b in r.buildings) buildings.PutIfNotOlder(b); }, canceled, v => ok = v);
                break;
            case Kind.Paths:
                yield return FetchPages<PagedPathListResponse>(c => $"/paths/?bbox={bbox}&limit={IdsPerRequest}&cursor={c}", r => r.next_cursor,
                    r => { foreach (var p in r.paths) paths.PutIfNotOlder(p); }, canceled, v => ok = v);
                break;
            case Kind.Nodes:
                NodeGeometryResponse nodeResponse = null;
                yield return ApiClient.GetBulk<NodeGeometryResponse>(FormattableString.Invariant(
                    $"/nodes?start_x={rect.xMin}&end_x={rect.xMax}&start_z={rect.yMin}&end_z={rect.yMax}"), r => nodeResponse = r, isCanceled: canceled);
                if (!canceled() && nodeResponse?.nodes != null) { foreach (var n in nodeResponse.nodes) nodes.Put(n); ok = true; }
                break;
            case Kind.Parcels:
                ParcelListResponse parcelResponse = null;
                yield return ApiClient.GetBulk<ParcelListResponse>($"/parcels/?bbox={bbox}&limit={int.MaxValue}", r => parcelResponse = r, isCanceled: canceled);
                if (!canceled() && parcelResponse?.parcels != null) { foreach (var p in parcelResponse.parcels) parcels.PutIfNotOlder(p); ok = true; }
                break;
            case Kind.Props:
                PropListResponse propResponse = null;
                yield return ApiClient.GetBulk<PropListResponse>($"/props?bbox={bbox}&include_water=true", r => propResponse = r, isCanceled: canceled);
                if (canceled() || propResponse?.water == null) break;
                PutProps(propResponse, false);
                // The developed land among the obstacles comes from the parcels and paths of the same range.
                yield return EnsureRect(Kind.Parcels, rect, isCanceled, v => ok = v);
                if (ok) yield return EnsureRect(Kind.Paths, rect, isCanceled, v => ok = v);
                break;
        }
        if (ok) Revision++;
        onDone?.Invoke(ok);
    }

    /// <summary>Make the nodes available. Before the first synchronization, fetch the missing ones by ID.</summary>
    public IEnumerator EnsureNodes(List<int> nodeIds, Func<bool> isCanceled)
    {
        if (IsComplete) yield break;
        var missing = nodeIds.FindAll(id => !nodes.TryGet(id, out _));
        int expected = generation;
        for (int i = 0; i < missing.Count; i += 100)
        {
            NodeGeometryResponse response = null;
            string ids = string.Join(",", missing.GetRange(i, Math.Min(100, missing.Count - i)));
            yield return ApiClient.GetBulk<NodeGeometryResponse>($"/nodes?ids={ids}", r => response = r,
                isCanceled: () => expected != generation || (isCanceled != null && isCanceled()));
            if (expected != generation || response?.nodes == null) yield break;
            foreach (var n in response.nodes) nodes.Put(n);
            Revision++;
        }
    }

    private static IEnumerator FetchPages<T>(Func<int, string> url, Func<T, int?> nextCursor, Action<T> apply, Func<bool> canceled, Action<bool> onDone) where T : class
    {
        int cursor = 0;
        while (true)
        {
            T page = null;
            yield return ApiClient.GetBulk<T>(url(cursor), r => page = r, isCanceled: canceled);
            if (canceled() || page == null) { onDone(false); yield break; }
            int? next = nextCursor(page);
            if (next.HasValue && next.Value <= cursor) { onDone(false); yield break; }
            apply(page);
            if (!next.HasValue) break;
            cursor = next.Value;
        }
        onDone(true);
    }

    // ================================================================
    // Synchronization
    // ================================================================

    [Serializable]
    private sealed class SyncRows
    {
        public int count;
        public byte[] id;
        public byte[] version;
        public byte[] state;
    }

    [Serializable]
    private sealed class SyncValues
    {
        public int count;
        public byte[] id;
        public Dictionary<string, List<object>> values;
    }

    private IEnumerator Sync(int ticket, int expected)
    {
        bool ok = false;
        try
        {
            Func<bool> canceled = () => expected != generation;
            yield return SyncTable(buildings, "buildings", (BuildingsListResponse r) => r.buildings, null, canceled, v => ok = v);
            if (ok) yield return SyncTable(paths, "paths", (PagedPathListResponse r) => r.paths, motionPending, canceled, v => ok = v);
            if (ok) yield return SyncTable(parcels, "parcels", (ParcelListResponse r) => r.parcels, null, canceled, v => ok = v);
            if (ok) yield return SyncSafety(canceled);
            if (ok) yield return SyncNodes(canceled, v => ok = v);
            if (ok) yield return SyncSuburbVisuals(canceled, v => ok = v);
            if (ok) yield return SyncProps(canceled, v => ok = v);
            if (ok) yield return SyncMotion(canceled, v => ok = v);
            if (canceled()) yield break;
            if (ok)
            {
                IsComplete = true;
                completedTicket = ticket;
            }
            else retryAt = Time.unscaledTime + 5f;
        }
        finally
        {
            if (expected == generation) syncCoroutine = null;
        }
    }

    /// <summary>
    /// Bring one table to the core's current rows. refreshed collects the IDs whose records were replaced or removed.
    /// A record keeps its fingerprint only while it is the one the fingerprint was listed for, so records registered
    /// by single-object fetches are compared again here.
    /// </summary>
    private IEnumerator SyncTable<T, TList>(SpatialTable<T> table, string resource, Func<TList, List<T>> items, HashSet<int> refreshed,
        Func<bool> canceled, Action<bool> onDone) where T : class where TList : class
    {
        SyncRows rows = null;
        yield return ApiClient.GetBulk<SyncRows>($"/{resource}/sync", r => rows = r, timeoutSeconds: 60, isCanceled: canceled);
        if (canceled() || rows?.id == null || rows.version == null || rows.state == null) { onDone(false); yield break; }
        int count = rows.count;
        var ids = new int[count];
        var versions = new int[count];
        var states = new long[count];
        Buffer.BlockCopy(rows.id, 0, ids, 0, count * sizeof(int));
        Buffer.BlockCopy(rows.version, 0, versions, 0, count * sizeof(int));
        Buffer.BlockCopy(rows.state, 0, states, 0, count * sizeof(long));

        // A changed or unknown version needs the whole record; a changed fingerprint alone needs only the version-free fields.
        var stale = new List<int>();
        var drifted = new List<int>();
        var listed = new HashSet<int>(ids);
        for (int i = 0; i < count; i++)
        {
            if (!table.TryGetVersion(ids[i], out int version) || version != versions[i]) stale.Add(ids[i]);
            else if (!table.TryGetState(ids[i], out long state) || state != states[i]) drifted.Add(ids[i]);
        }
        for (int i = 0; i < stale.Count; i += IdsPerRequest)
        {
            TList response = null;
            string query = string.Join(",", stale.GetRange(i, Math.Min(IdsPerRequest, stale.Count - i)));
            yield return ApiClient.GetBulk<TList>($"/{resource}/?ids={query}", r => response = r, timeoutSeconds: 60, isCanceled: canceled);
            List<T> received = response != null ? items(response) : null;
            if (canceled() || received == null) { onDone(false); yield break; }
            foreach (var item in received) { table.Put(item); refreshed?.Add(table.IdOf(item)); }
            Revision++;
        }
        foreach (int id in table.Ids())
        {
            if (id < 0 || listed.Contains(id)) continue;
            table.Remove(id);
            refreshed?.Add(id);
        }

        if (drifted.Count > 0)
        {
            // Ask for those rows alone while they fit one ids query, or else for every row.
            SyncValues columns = null;
            string query = drifted.Count <= IdsPerRequest ? "?ids=" + string.Join(",", drifted) : "";
            yield return ApiClient.GetBulk<SyncValues>($"/{resource}/sync/values{query}", r => columns = r, timeoutSeconds: 60, isCanceled: canceled);
            if (canceled() || columns?.id == null || columns.values == null) { onDone(false); yield break; }
            var valueIds = new int[columns.count];
            Buffer.BlockCopy(columns.id, 0, valueIds, 0, columns.count * sizeof(int));
            var wanted = new HashSet<int>(drifted);
            var targets = new List<(int index, T record)>();
            for (int i = 0; i < valueIds.Length; i++)
                if (wanted.Contains(valueIds[i]) && table.TryGet(valueIds[i], out T record)) targets.Add((i, record));
            Dictionary<string, List<object>> values = columns.values;
            // Overwrite the version-free fields off the main thread.
            Task<List<T>> apply = BackgroundWork.Run(() =>
            {
                var result = new List<T>(targets.Count);
                var fields = new List<KeyValuePair<string, object>>(values.Count);
                foreach (var (index, record) in targets)
                {
                    fields.Clear();
                    foreach (var column in values) fields.Add(new KeyValuePair<string, object>(column.Key, column.Value[index]));
                    result.Add(MsgPackDecoder.CloneWithFields(record, fields));
                }
                return result;
            });
            yield return Utils.WaitTask(apply);
            if (canceled() || apply.IsFaulted) { onDone(false); yield break; }
            foreach (T record in apply.Result) { table.Replace(record); refreshed?.Add(table.IdOf(record)); }
            Revision++;
        }
        for (int i = 0; i < count; i++) table.SetState(ids[i], states[i]);
        onDone(true);
    }

    /// <summary>Only the look of buildings and streets depends on this, so a failure keeps the previous scores and does not fail the synchronization.</summary>
    private IEnumerator SyncSafety(Func<bool> canceled)
    {
        EnvironmentHeatmapResponse response = null;
        yield return ApiClient.Get<EnvironmentHeatmapResponse>("/city/crime", r => response = r,
            error => { if (!canceled()) Debug.LogWarning($"CityDataCache: public safety scores: {error}"); });
        if (canceled() || response?.parcel_ids == null || response.values == null) yield break;
        parcelBlight.Clear();
        streetBlight.Clear();
        for (int i = 0; i < response.parcel_ids.Count && i < response.values.Count; i++)
        {
            // The response stretches the city's own range over 0-65535. Undo it, or the least safe street of a safe city would look like a slum.
            float score = response.min + response.values[i] / 65535f * (response.max - response.min);
            float blight = Mathf.InverseLerp(SafeScore, WorstScore, score);
            if (blight > 0f) parcelBlight[response.parcel_ids[i]] = blight;
        }
        var streets = new Dictionary<int, (float sum, int count)>();
        foreach (ParcelSummary parcel in parcels.Rows())
        {
            if (parcel.front_path_id <= 0) continue;
            streets.TryGetValue(parcel.front_path_id, out var street);
            streets[parcel.front_path_id] = (street.sum + ParcelBlight(parcel.parcel_id), street.count + 1);
        }
        foreach (var (path, street) in streets)
            if (street.sum > 0f) streetBlight[path] = street.sum / street.count;
        BuildingWindowLights.RefreshAll();
        Revision++;
    }

    private IEnumerator SyncNodes(Func<bool> canceled, Action<bool> onDone)
    {
        NodeGeometryResponse response = null;
        yield return ApiClient.GetBulk<NodeGeometryResponse>("/nodes", r => response = r, timeoutSeconds: 60, isCanceled: canceled);
        if (canceled() || response?.nodes == null) { onDone(false); yield break; }
        nodes.Clear();
        foreach (var n in response.nodes) nodes.Put(n);
        Revision++;
        onDone(true);
    }

    private IEnumerator SyncSuburbVisuals(Func<bool> canceled, Action<bool> onDone)
    {
        bool needFetch = !suburbVisualsLoaded;
        if (!needFetch)
        {
            int liveBlockCount = 0;
            foreach (BuildingSummary b in buildings.Rows())
            {
                if (b.agent_id > 0 && b.variant == Constants.VARIANT_SUBURB_BLOCK)
                {
                    liveBlockCount++;
                    if (!suburbVisualBlocks.ContainsKey(b.agent_id))
                    {
                        needFetch = true;
                        break;
                    }
                }
            }
            if (!needFetch && liveBlockCount != suburbVisualBlocks.Count)
            {
                needFetch = true;
            }
        }

        if (needFetch)
        {
            SuburbVisualsResponse response = null;
            yield return ApiClient.GetBulk<SuburbVisualsResponse>("/suburb-visuals", r => response = r, timeoutSeconds: 60, isCanceled: canceled);
            if (canceled()) { onDone(false); yield break; }
            suburbVisualBlocks.Clear();
            if (response?.blocks != null)
            {
                foreach (var block in response.blocks)
                {
                    if (block != null && block.block_agent_id > 0)
                        suburbVisualBlocks[block.block_agent_id] = block;
                }
            }
            suburbVisualsLoaded = true;
        }

        ApplySuburbVisuals();
        onDone(true);
    }

    /// <summary>
    /// Materializes frozen suburb houses, streets, and internal nodes into the spatial tables
    /// using each parent block's live status (STATUS_ACTIVE when annexed, STATUS_SCHEDULED_CONSTRUCTION
    /// when un-annexed) and updates unannexedSuburbParcelIds for forest obstacle synchronization.
    /// </summary>
    private void ApplySuburbVisuals()
    {
        foreach (int id in suburbSyntheticBuildingIds) buildings.Remove(id);
        foreach (int id in suburbSyntheticPathIds) paths.Remove(id);
        foreach (int id in suburbSyntheticNodeIds) nodes.Remove(id);
        suburbSyntheticBuildingIds.Clear();
        suburbSyntheticPathIds.Clear();
        suburbSyntheticNodeIds.Clear();
        unannexedSuburbParcelIds.Clear();

        foreach (var block in suburbVisualBlocks.Values)
        {
            bool isAnnexed = block.is_annexed;
            int parcelId = block.parcel_id;
            if (buildings.TryGet(block.block_agent_id, out BuildingSummary liveParent) && liveParent != null)
            {
                isAnnexed = liveParent.status == Constants.STATUS_ACTIVE;
                if (liveParent.parcel_id > 0) parcelId = liveParent.parcel_id;
            }

            if (!isAnnexed && parcelId > 0)
            {
                unannexedSuburbParcelIds.Add(parcelId);
                parcelObstacles.Remove(parcelId);
            }

            int synthStatus = isAnnexed ? Constants.STATUS_ACTIVE : Constants.STATUS_SCHEDULED_CONSTRUCTION;
            int synthVersion = isAnnexed ? 2 : 1;

            if (block.nodes != null)
            {
                foreach (var n in block.nodes)
                {
                    if (n == null || n.node_id >= 0 || n.position == null) continue;
                    nodes.Put(new NodeData
                    {
                        node_id = n.node_id,
                        position = n.position,
                        type = Constants.NODE_ROAD,
                    });
                    suburbSyntheticNodeIds.Add(n.node_id);
                }
            }

            if (block.streets != null)
            {
                foreach (var s in block.streets)
                {
                    if (s == null || s.path_id >= 0) continue;
                    float width = MasterDataStore.Instance?.GetPathMaster(s.path_variant)?.width ?? 6f;
                    var pathSummary = new ConstructionPathSummary
                    {
                        path_id = s.path_id,
                        name = "",
                        version = synthVersion,
                        path_type = s.path_type,
                        path_variant = s.path_variant,
                        status = synthStatus,
                        curved = s.curved,
                        travel_direction = s.travel_direction,
                        start_node_id = s.start_node_id,
                        end_node_id = s.end_node_id,
                        start_point = s.start_point,
                        end_point = s.end_point,
                        start_control = s.start_control,
                        end_control = s.end_control,
                        waypoints = s.waypoints,
                        width = width,
                        durability = 1f,
                        is_underground = 0,
                        follow_terrain = 1,
                    };
                    paths.Put(pathSummary);
                    suburbSyntheticPathIds.Add(s.path_id);
                }
            }

            if (block.houses != null)
            {
                foreach (var h in block.houses)
                {
                    if (h == null || h.agent_id >= 0) continue;
                    var buildingSummary = new BuildingSummary
                    {
                        agent_id = h.agent_id,
                        name = "",
                        version = synthVersion,
                        type = Constants.TYPE_BUILDING,
                        variant = h.variant,
                        status = synthStatus,
                        floors = h.floors,
                        parcel_id = parcelId,
                        center_point = h.center_point,
                        polygon = h.polygon,
                        visual_variant = h.visual_variant,
                        visual_variant2 = h.visual_variant2,
                        visual_variant3 = h.visual_variant3,
                        color1 = string.IsNullOrEmpty(h.color1) ? null : h.color1,
                        color2 = string.IsNullOrEmpty(h.color2) ? null : h.color2,
                        has_power = isAnnexed,
                        durability = 1f,
                    };
                    buildings.Put(buildingSummary);
                    suburbSyntheticBuildingIds.Add(h.agent_id);
                }
            }
        }

        Revision++;
    }

    private IEnumerator SyncProps(Func<bool> canceled, Action<bool> onDone)
    {
        PropListResponse response = null;
        yield return ApiClient.GetBulk<PropListResponse>("/props?include_water=true", r => response = r, timeoutSeconds: 60, isCanceled: canceled);
        if (canceled() || response?.water == null) { onDone(false); yield break; }
        PutProps(response, true);
        Revision++;
        onDone(true);
    }

    private void PutProps(PropListResponse response, bool replaceAll)
    {
        if (replaceAll) { scatters.Clear(); instances.Clear(); water.Clear(); }
        if (response.scatters != null) foreach (var s in response.scatters) scatters.Put(s);
        if (response.instances != null) foreach (var i in response.instances) instances.Put(i);
        var known = new HashSet<string>();
        foreach (var (item, _) in water) known.Add(item.key);
        foreach (var o in response.water)
            if (known.Add(o.key)) water.Add((o, ObstacleBounds(o)));
    }

    /// <summary>
    /// Travel times derive from the path record (traffic, speed, shape), so fetch them only for the paths refreshed since
    /// the last successful fetch.
    /// </summary>
    private IEnumerator SyncMotion(Func<bool> canceled, Action<bool> onDone)
    {
        var ids = new List<int>();
        foreach (int id in motionPending) if (paths.TryGet(id, out _)) ids.Add(id);
        var received = new Dictionary<int, RoadMotionData>();
        float activeHours = 0;
        for (int i = 0; i < ids.Count; i += MotionPerRequest)
        {
            RoadMotionResponse response = null;
            bool failed = false;
            yield return ApiClient.Post<RoadMotionResponse>("/paths/motion", ids.GetRange(i, Math.Min(MotionPerRequest, ids.Count - i)),
                r => response = r, (_, __) => failed = true);
            if (canceled() || failed || response == null) { onDone(false); yield break; }
            if (response.paths != null) foreach (var item in response.paths) if (item.Valid) received[item.path_id] = item;
            if (response.active_hours > 0) activeHours = response.active_hours;
        }
        foreach (int id in motionPending) motion.Remove(id);
        foreach (var item in received) motion[item.Key] = item.Value;
        motionPending.Clear();
        if (activeHours > 0) MotionActiveHours = activeHours;
        onDone(true);
    }

    // ================================================================
    // Bounds (same sources as the core's R-tree entries)
    // ================================================================

    private static Func<T, Rect?> PointBounds<T>(Func<T, float[]> point) => item =>
    {
        float[] p = point(item);
        return p != null && p.Length >= 2 ? new Rect(p[0], p[1], 0, 0) : (Rect?)null;
    };

    private static Func<T, Rect?> PolygonBounds<T>(Func<T, float[][]> polygon) => item => BoundsOf(polygon(item));

    private static Rect? BoundsOf(IEnumerable<float[]> points)
    {
        if (points == null) return null;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (float[] p in points)
        {
            if (p == null || p.Length < 2) continue;
            float x = p[0], z = p.Length >= 3 ? p[2] : p[1];
            minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
            minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
        }
        return minX <= maxX ? Rect.MinMaxRect(minX, minZ, maxX, maxZ) : (Rect?)null;
    }

    /// <summary>Path polygon (at least 3 points) or else its control points, matching the core's path R-tree bounds.</summary>
    private static Rect? PathBounds(ConstructionPathSummary p)
    {
        float[][] polygon = GeneratedModelUtils.ToFloatJaggedArray(p.polygon);
        if (polygon != null && polygon.Length >= 3) return BoundsOf(polygon);
        var points = new List<float[]>
        {
            GeneratedModelUtils.ToFloatArray(p.start_point), GeneratedModelUtils.ToFloatArray(p.start_control),
            GeneratedModelUtils.ToFloatArray(p.end_point), GeneratedModelUtils.ToFloatArray(p.end_control),
        };
        var waypoints = p.GetWaypointList();
        if (waypoints != null)
            foreach (var w in waypoints) { points.Add(w.position); points.Add(w.control_in); points.Add(w.control_out); }
        return BoundsOf(points);
    }

    private static Rect? NodeBounds(NodeData n)
    {
        if (n.position == null || n.position.Length < 2) return null;
        float z = n.position.Length >= 3 ? n.position[2] : n.position[1];
        return new Rect(n.position[0], z, 0, 0);
    }

    private static Rect? ScatterBounds(PropScatterItem s)
    {
        var points = new List<float[]>();
        void Collect(Newtonsoft.Json.Linq.JToken token)
        {
            if (token is Newtonsoft.Json.Linq.JArray array)
            {
                if (array.Count >= 2 && array[0].Type != Newtonsoft.Json.Linq.JTokenType.Array)
                    points.Add(new[] { (float)array[0], (float)array[1] });
                else foreach (var child in array) Collect(child);
            }
        }
        if (s.region != null) Collect(s.region);
        return BoundsOf(points);
    }

    private static Rect ObstacleBounds(PropObstacleItem o)
    {
        var points = new List<float[]>();
        if (o.polygon != null) foreach (var p in o.polygon) points.Add(p.ToArray());
        return BoundsOf(points) ?? new Rect();
    }

    internal const float GridSize = 500f;

    /// <summary>Records indexed by ID and by the grid squares their bounds touch.</summary>
    private sealed class SpatialTable<T> where T : class
    {
        private readonly Func<T, int> idOf;
        private readonly Func<T, int> versionOf;
        private readonly Func<T, Rect?> boundsOf;
        private readonly Dictionary<int, T> rows = new();
        private readonly Dictionary<int, long> states = new();
        private readonly Dictionary<int, Rect> bounds = new();
        private readonly Dictionary<Vector2Int, HashSet<int>> grid = new();
        /// <summary>Called with the ID whenever its record leaves the table, including just before a new record takes its place in Put.</summary>
        public Action<int> Removed;
        public Action<T> Updated;

        public SpatialTable(Func<T, int> idOf, Func<T, int> versionOf, Func<T, Rect?> boundsOf)
        {
            this.idOf = idOf;
            this.versionOf = versionOf;
            this.boundsOf = boundsOf;
        }

        public int IdOf(T item) => idOf(item);
        public IEnumerable<int> Ids() => new List<int>(rows.Keys);
        public IEnumerable<T> Rows() => rows.Values;
        public bool TryGetBounds(int id, out Rect rect) => bounds.TryGetValue(id, out rect);
        public bool TryGet(int id, out T item) => rows.TryGetValue(id, out item);

        /// <summary>Fingerprint of the version-free fields the held record was synchronized with. Absent after Put.</summary>
        public bool TryGetState(int id, out long state) => states.TryGetValue(id, out state);
        public void SetState(int id, long state) { if (rows.ContainsKey(id)) states[id] = state; }

        public bool TryGetVersion(int id, out int version)
        {
            bool found = rows.TryGetValue(id, out T item);
            version = found ? versionOf(item) : 0;
            return found;
        }

        public void Clear() { rows.Clear(); states.Clear(); bounds.Clear(); grid.Clear(); }

        public void Put(T item)
        {
            int id = idOf(item);
            Remove(id);
            rows[id] = item;
            Updated?.Invoke(item);
            Rect? b = boundsOf(item);
            if (!b.HasValue) return;
            bounds[id] = b.Value;
            ForEachSquare(b.Value, square =>
            {
                if (!grid.TryGetValue(square, out HashSet<int> ids)) grid[square] = ids = new HashSet<int>();
                ids.Add(id);
            });
        }

        /// <summary>Store unless a newer version is already held.</summary>
        public bool PutIfNotOlder(T item)
        {
            if (TryGetVersion(idOf(item), out int version) && version > versionOf(item)) return false;
            Put(item);
            return true;
        }

        /// <summary>Swap the record of an ID whose shape (and therefore bounds) is unchanged.</summary>
        public void Replace(T item)
        {
            int id = idOf(item);
            if (!rows.ContainsKey(id)) return;
            rows[id] = item;
            Updated?.Invoke(item);
        }

        public void Remove(int id)
        {
            if (!rows.Remove(id)) return;
            states.Remove(id);
            Removed?.Invoke(id);
            if (!bounds.TryGetValue(id, out Rect b)) return;
            bounds.Remove(id);
            ForEachSquare(b, square =>
            {
                if (grid.TryGetValue(square, out HashSet<int> ids) && ids.Remove(id) && ids.Count == 0) grid.Remove(square);
            });
        }

        /// <summary>Records whose bounds overlap the rectangle, edges included, ordered by ID.</summary>
        public List<T> Query(Rect rect)
        {
            var found = new HashSet<int>();
            ForEachSquare(rect, square =>
            {
                if (!grid.TryGetValue(square, out HashSet<int> ids)) return;
                foreach (int id in ids) if (Overlaps(bounds[id], rect)) found.Add(id);
            });
            var sorted = new List<int>(found);
            sorted.Sort();
            var result = new List<T>(sorted.Count);
            foreach (int id in sorted) result.Add(rows[id]);
            return result;
        }

        public static bool Overlaps(Rect a, Rect b) => a.xMin <= b.xMax && b.xMin <= a.xMax && a.yMin <= b.yMax && b.yMin <= a.yMax;

        private static void ForEachSquare(Rect rect, Action<Vector2Int> action)
        {
            int x0 = Mathf.FloorToInt(rect.xMin / GridSize), x1 = Mathf.FloorToInt(rect.xMax / GridSize);
            int z0 = Mathf.FloorToInt(rect.yMin / GridSize), z1 = Mathf.FloorToInt(rect.yMax / GridSize);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    action(new Vector2Int(x, z));
        }
    }
}
