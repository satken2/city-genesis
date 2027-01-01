using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System;
using System.Threading.Tasks;
using System.Linq;
using System.Globalization;
using System.Runtime.CompilerServices;
using GeneratedModels;

/// <summary>
/// Manager for building information.
/// Fetch BuildingSummary (single_agent schema plus coordinates) from the backend GET /buildings/ endpoint
/// and create building objects in Unity space.
/// </summary>
public class BuildingManager : BaseApiDataManager
{
    public static BuildingManager Instance { get; private set; }
    public int PendingDetailCount => deferredDetailBuildings.Count;

    private const string BUILDING_PREFIX = "Building_";
    private const string BUILDING_TAG = "BuildingObject";

    private static readonly StageMarker createDetailedMarker = new StageMarker("Building.CreateDetailed");
    private static readonly StageMarker createFarMarker = new StageMarker("Building.CreateFar");
    private static readonly StageMarker restoreLodMarker = new StageMarker("Building.RestoreLod");
    private static readonly StageMarker uploadMeshMarker = new StageMarker("Building.UploadMesh");
    private static readonly StageMarker baseHeightMarker = new StageMarker("Building.BaseHeight");
    private static readonly StageMarker visualModeMarker = new StageMarker("Building.VisualMode");
    private static readonly StageMarker selectCandidatesMarker = new StageMarker("Building.SelectCandidates");
    private static readonly StageMarker evictOverCapMarker = new StageMarker("Building.EvictOverCap");
    private static readonly StageMarker colliderAssignMarker = new StageMarker("Building.Collider.Assign");

    private Dictionary<int, GameObject> buildingObjectsCache = new Dictionary<int, GameObject>();
    private Dictionary<int, BuildingSummary> buildingDataCache = new Dictionary<int, BuildingSummary>();
    private int? interiorBuildingId;
    private Vector3 interiorRight;
    private Rect interiorOpening;
    private Vector3 interiorForward;
    private float interiorBack;
    private Dictionary<Vector2Int, LodTier> cellBuildingLod = new Dictionary<Vector2Int, LodTier>();
    private Dictionary<Vector2Int, HashSet<int>> buildingIdsByCell = new Dictionary<Vector2Int, HashSet<int>>();
    private Dictionary<int, Vector2Int> buildingCellById = new Dictionary<int, Vector2Int>();

    /// <summary>
    /// Reverse index from infrastructure terminal node ID (agents.infra_node_id) to building agent_id.
    /// The node API exposes no owner facility, using a one-way agent-to-node reference, so
    /// the frontend identifies terminal nodes with this index built from buildings loaded within the bbox
    /// (used for infrastructure path snapping, terminal markers, and network compatibility checks).
    /// Always register entries in buildingDataCache through RegisterBuildingDataToCache,
    /// and synchronize removals in SyncBuildingsInCells / ClearAllCells.
    /// </summary>
    private Dictionary<int, int> buildingIdByInfraNodeId = new Dictionary<int, int>();

    /// <summary>
    /// Reverse index from depot terminal node ID (agents.depot_node_id) to building agent_id.
    /// Depot terminals without an electricity bit (LRT depots) cannot be identified as facility terminals from node type alone,
    /// so track endpoint checks (whether to add buffer stops) use this index. Follow the same rules as buildingIdByInfraNodeId.
    /// </summary>
    private Dictionary<int, int> buildingIdByDepotNodeId = new Dictionary<int, int>();

    /// <summary>
    /// Reverse index from parcel ID (agents.parcel_id) to the set of building agent_ids on that parcel.
    /// Used to find buildings on a parcel without scanning every building.
    /// Always register entries in buildingDataCache through RegisterBuildingDataToCache,
    /// and synchronize removals in SyncBuildingsInCells / ClearAllCells (same rules as buildingIdByInfraNodeId).
    /// </summary>
    private Dictionary<int, HashSet<int>> buildingIdsByParcel = new Dictionary<int, HashSet<int>>();

    /// <summary>
    /// 埋立時に全棟を走査せず、岸壁・砂浜・客室の向きが変わり得る建物だけを更新する。
    /// </summary>
    private readonly HashSet<int> coastalBuildingIds = new HashSet<int>();

    /// <summary>
    /// Cache building versions fetched from the backend.
    /// Compare them against backend versions during incremental updates and recreate objects only when changed.
    /// Record the version each shown object draws (an outline drawn from received data counts, a detailed object kept until its rebuild
    /// does not); track unfinished detail generation in the deferred queue.
    /// </summary>
    private Dictionary<int, int> buildingVersionCache = new Dictionary<int, int>();
    private readonly HashSet<int> pendingExplosions = new HashSet<int>();
    private readonly Dictionary<int, int> explodedVersions = new Dictionary<int, int>();
    private int explosionGeneration;

    // ================================================================
    // View gate and count limit (LRU) for detail mesh generation
    // ================================================================

    /// <summary>
    /// Maximum number of building objects holding full detail meshes (non-Far) simultaneously.
    /// When exceeded, discard buildings that have been outside the view longest (LRU).
    /// Discarded buildings remain in the data cache and are regenerated through the deferred queue when viewed.
    /// Far (white boxes) is exempt because it is lightweight and needed to preserve the skyline.
    /// </summary>
    [SerializeField] private int maxDetailedBuildingObjects = 2000;

    /// <summary>Frame interval for the LRU visibility sweep.</summary>
    private const int VISIBILITY_SWEEP_INTERVAL_FRAMES = 15;

    /// <summary>表示中の形状を保ちながら詳細生成を待つ建物。</summary>
    private struct DeferredDetailRequest
    {
        public BuildingSummary data;
        public bool isDynamic;
        /// <summary>Render LOD to generate (Normal / Close). Far is lightweight and generated immediately without deferral.</summary>
        public DrawLod drawLod;
    }

    // ================================================================
    // Render LOD (per-building detail, independent of the cell data tier)
    // ================================================================

    /// <summary>
    /// Buildings meeting the close-up condition around the camera, ascending by (distance, ID). Rebuilt on first use each frame (closeRankingFrame)
    /// so every evaluation in a frame shares it; only the DrawLodConfig.MAX_CLOSE_BUILDINGS nearest render Close.
    /// </summary>
    private readonly List<(float distance, int id)> closeRanking = new List<(float distance, int id)>();
    private int closeRankingFrame = -1;
    private float closeRankingReach;

    // 中心の高さは地表からの相対値で持ち、地形の更新時にも寸法を使い回す。
    private readonly Dictionary<int, (float radius, float halfHeight)> buildingDimensions = new Dictionary<int, (float, float)>();

    /// <summary>Building ID to deferred generation request. The latest request replaces earlier requests for the same ID.</summary>
    private readonly Dictionary<int, DeferredDetailRequest> deferredDetailBuildings = new Dictionary<int, DeferredDetailRequest>();

    /// <summary>Building IDs currently holding full detail mesh objects (non-Far). Population counted by the LRU limit.</summary>
    private readonly HashSet<int> detailedBuildingIds = new HashSet<int>();

    /// <summary>Last frame each building ID was observed in view. Used to prioritize LRU eviction.</summary>
    private readonly Dictionary<int, int> buildingLastVisibleFrame = new Dictionary<int, int>();

    /// <summary>Revision advanced whenever work enters the deferred queue. Used to detect idle deferred workers.</summary>
    private int deferredRevision;

    /// <summary>Revision advanced on each terrain tile publication. Signals reselecting requests awaiting terrain (without repeating restoration scans).</summary>
    private int detailTerrainRevision;

    /// <summary>Revision indicating whether candidates need reselection. Changes on queue insertion or terrain tile publication.</summary>
    private long DeferredSelectionRevision => ((long)deferredRevision << 32) | (uint)detailTerrainRevision;

    /// <summary>
    /// LRU eviction candidates ordered by oldest last-visible frame. To avoid scanning all entries per eviction,
    /// rebuild when exhausted or every VISIBILITY_SWEEP_INTERVAL_FRAMES, and recheck visibility when taking a candidate.
    /// </summary>
    private readonly List<(int lastSeen, int id)> evictionOrder = new List<(int lastSeen, int id)>();
    private int evictionCursor;
    private int evictionOrderFrame;


    /// <summary>
    /// Track coroutines started by LoadLodCells so new camera movement can cancel them.
    /// </summary>
    private List<Coroutine> activeLodCoroutines = new List<Coroutine>();

    // ================================================================
    // Incremental unloading of departing cells
    // ================================================================

    /// <summary>
    /// Departing cell to registration generation, awaiting detail parking and outline switching. CellUnloadWorker processes these within the frame budget.
    /// Remove on reentry and advance the generation on registration (to discard snapshots being scanned as stale).
    /// </summary>
    private readonly Dictionary<Vector2Int, int> pendingUnloadCells = new Dictionary<Vector2Int, int>();
    private int unloadGeneration;

    /// <summary>
    /// Cells that may hold visible building objects and are not currently unloading. Kept separately from loadedCells so
    /// the next batch reliably unloads buildings generated or reshown by a canceled batch before application.
    /// </summary>
    private readonly HashSet<Vector2Int> cellsWithShownObjects = new HashSet<Vector2Int>();

    /// <summary>Revision advanced whenever loadedCells changes. Used to detect idle deferred workers.</summary>
    private int loadedCellsRevision;

    /// <summary>Reusable list for CellUnloadWorker to snapshot IDs for one cell, avoiding HashSet enumeration across yields.</summary>
    private readonly List<int> unloadScanIds = new List<int>();

    // ================================================================
    // Incremental fetch ranges
    // ================================================================

    /// <summary>
    /// Loaded cells to fetch again in the next batch. Camera-triggered batches fetch only unloaded cells, cells recorded here, and cells with tier changes.
    /// MarkLoadedCellsStale records them on request; retain until successfully fetched and applied (canceled batches do not clear them).
    /// </summary>
    private readonly HashSet<Vector2Int> staleBuildingCells = new HashSet<Vector2Int>();

    // 受信を終えたセルは全域の確定前にも詳細化できる。中断時に既存の常駐範囲を残せるよう別に管理する。
    private readonly Dictionary<Vector2Int, bool> preparedDynamicCells = new();

    /// <summary>Revision advanced on every MarkLoadedCellsStale call, identifying stale results from batches that span a refetch request.</summary>
    private int staleMarkRevision;

    // ================================================================
    // Rebuild decisions when terrain tiles arrive
    // ================================================================

    /// <summary>
    /// Building ID to terrain signature when the object was aligned to the current terrain (TerrainManager.GetTerrainSignature).
    /// OnTerrainTileReady also fires on LRU tile restoration, so adjust heights or rebuild only buildings whose signature changed.
    /// Buildings without a recorded signature always count as mismatches.
    /// </summary>
    private readonly Dictionary<int, long> buildingTerrainSignatures = new Dictionary<int, long>();
    private readonly HashSet<Vector2Int> previewCellsWithObjects = new HashSet<Vector2Int>();
    private int preparingRepresentations;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        BuildingMeshUtils.InitializeCache();
        TerrainManager.OnTerrainTileReady += OnTerrainTileReadyHandler;
        ReclaimedLandManager.OnContentChanged += OnReclaimedLandsChanged;
        // Prepare the site light overlays (persistent rendering that references building data).
        PublicFacilityGlowOverlay.Ensure();
        VariantSiteGlowOverlay.Ensure();
        // 詳細生成は、セル単位で建物の取り込みと地形の到着を待ってから進める。
        RenderWorkScheduler.Start(this, DetailGenerationWorker(), "BuildingManager", () => HasPendingInitialDetails);
        // Persistent worker reevaluating per-building render LOD as the camera moves.
        RenderWorkScheduler.Start(this, DrawLodReevaluationWorker(), "BuildingManager", () => false);
        // Persistent worker moving buildings in departing cells into the parked cache within the frame budget.
        RenderWorkScheduler.Start(this, CellUnloadWorker(), "BuildingManager", () => false);
        RenderWorkScheduler.Start(this, FacilityNameplate.Work(this), "FacilityNameplate", () => false, RenderWorkPriority.Low);
        RenderWorkScheduler.Start(this, PrepareSitesWhenIdle(), "BuildingManager", () => false, RenderWorkPriority.Low);
    }

    /// <summary>Previous camera state for the LRU visibility sweep. Check in Update, including rotation, because view depends on direction.</summary>
    private LodViewState sweepViewState;

    private void Update()
    {
        // LRU visibility sweep at fixed intervals to avoid unnecessary work every frame.
        // Update the last-visible frame for detailed buildings currently in view.
        // Skip while the camera is stationary. Buildings generated then receive their last-visible frame in MarkBuildingDetailed, preserving LRU order.
        if (Time.frameCount % VISIBILITY_SWEEP_INTERVAL_FRAMES != 0) return;
        if (LodCamera.Fast || detailedBuildingIds.Count == 0) return;

        Camera cam = Camera.main;
        if (cam == null) return;
        if (!sweepViewState.Update(cam)) return;
        foreach (int id in detailedBuildingIds)
        {
            if (!buildingObjectsCache.TryGetValue(id, out GameObject obj) || obj == null) continue;
            // Visible buildings are always active (unloading moves them to the parked cache). Handle inactive objects defensively:
            // do not update their last-visible frame, which would keep them out of LRU eviction indefinitely.
            if (!obj.activeInHierarchy) continue;
            if (InGenerationView(id, obj.transform.position))
            {
                buildingLastVisibleFrame[id] = Time.frameCount;
            }
        }
    }

    private bool InGenerationView(int id, Vector3 position)
    {
        if (!buildingDataCache.TryGetValue(id, out var data)) return false;
        var dimensions = GetBuildingDimensions(data);
        position.y += dimensions.halfHeight;
        return LodCamera.InView(position, dimensions.radius);
    }

    private void LateUpdate() => BuildingWindowLights.Upload();

    // 描画用メッシュは生成後に CPU 側の頂点を手放す。設置の有無が変わる棟だけ既存の生成キューに戻し、
    // 退避中の別 LOD は再利用キーで判別する。入居率・通電状態の更新では作り直さない。
    internal void RefreshRooftopLights(int previousHeight)
    {
        int height = CityInfoStore.ObstructionLightHeight;
        foreach (var (id, obj) in buildingObjectsCache)
        {
            if (obj == null || !buildingDataCache.TryGetValue(id, out var data)) continue;
            float? roof = BuildingWindowLights.BeaconRoofHeight(data);
            if ((roof >= previousHeight) == (roof >= height)) continue;
            QueueDeferredDetail(id, data, IsBuildingInDynamicCell(data), DrawLodInfo.GetDrawLod(obj, DrawLod.Normal));
        }
    }

    private void OnDestroy()
    {
        FacilityNameplate.Clear();
        BuildingWindowLights.Clear();
        BuildingRoadAccessIndex.Clear();
        lodCache.Clear();
        TerrainManager.OnTerrainTileReady -= OnTerrainTileReadyHandler;
        ReclaimedLandManager.OnContentChanged -= OnReclaimedLandsChanged;
    }

    /// <summary>
    /// Align buildings in a cell to new terrain after its tile is published. Buildings are placed at overview heights without waiting for tiles, so
    /// adjust heights and rebuild shapes that follow the terrain (<see cref="FollowsTerrain"/>) with changed terrain signatures through the deferred queue.
    /// Also resume details awaiting terrain.
    /// </summary>
    private void OnTerrainTileReadyHandler(Vector2Int cellIndex, Terrain terrain)
    {
        Utils.InvalidateHeightCache();
        // Have the deferred worker reselect detail requests previously skipped while awaiting terrain.
        if (deferredDetailBuildings.Count > 0) detailTerrainRevision++;

        if (!buildingIdsByCell.TryGetValue(cellIndex, out HashSet<int> buildingIds)) return;

        bool isDynamic = false;
        if (cellBuildingLod.TryGetValue(cellIndex, out LodTier tier))
        {
            isDynamic = tier != LodTier.UltraFar;
        }

        // Do not rebuild meshes inside the handler (synchronously rebuilding an entire cell causes spikes).
        // Align heights immediately and rebuild terrain-following geometry through the deferred queue, prioritizing view and respecting the budget.
        // The following operations do not modify buildingIdsByCell, so the set can be enumerated directly.
        foreach (int buildingId in buildingIds)
        {
            if (!buildingObjectsCache.TryGetValue(buildingId, out GameObject obj)) continue;
            if (obj == null) continue;
            if (!buildingDataCache.TryGetValue(buildingId, out BuildingSummary buildingData)) continue;

            // If the terrain data revision at completion matches, do not rebuild details solely because a tile returned.
            DrawLod objectLod = DrawLodInfo.GetDrawLod(obj, DrawLod.Normal);
            string contentKey = BuildingRenderKey(buildingData, objectLod);
            var identity = obj.GetComponent<RenderCacheIdentity>();
            if (identity != null && (identity.key == contentKey || identity.key == BuildingGenerationKey(buildingData, objectLod, contentKey)))
            {
                UpdateBuildingHeight(obj);
                RecordBuildingTerrainSignature(buildingData);
                continue;
            }

            // Do nothing if LRU restoration merely republishes the same tile revision.
            bool known = TryGetBuildingTerrainSignature(buildingData, out long signature);
            if (known && buildingTerrainSignatures.TryGetValue(buildingId, out long recorded) && recorded == signature) continue;

            UpdateBuildingHeight(obj);
            // A shape that does not follow the terrain needs only the height adjustment, even in Dynamic cells.
            DrawLod currentDrawLod = DrawLodInfo.GetDrawLod(obj, DrawLod.Normal);
            if (isDynamic && FollowsTerrain(currentDrawLod, BuildingMeshBuilder.GetModelType(buildingData), buildingData))
                QueueDeferredDetail(buildingId, buildingData, true, currentDrawLod);

            if (known) buildingTerrainSignatures[buildingId] = signature;
        }
    }

    /// <summary>
    /// Area affecting building appearance (building bounding circle and site polygon bounding rectangle). Used for both the reuse key terrain revision and terrain signature.
    /// </summary>
    internal Rect GetBuildingTerrainBounds(BuildingSummary data, ParcelSummary parcel)
    {
        float[] cp = data.centerPointArray;
        float radius = GetBuildingDimensions(data).radius;
        var bounds = new Rect(cp != null ? cp[0]-radius : 0, cp != null ? cp[1]-radius : 0, 2*radius, 2*radius);
        if (parcel == null) return bounds;
        ParcelKeyPart part = GetParcelKeyPart(parcel);
        if (part.hasBounds)
        {
            bounds.xMin = Mathf.Min(bounds.xMin, part.bounds.xMin); bounds.xMax = Mathf.Max(bounds.xMax, part.bounds.xMax);
            bounds.yMin = Mathf.Min(bounds.yMin, part.bounds.yMin); bounds.yMax = Mathf.Max(bounds.yMax, part.bounds.yMax);
        }
        return bounds;
    }

    /// <summary>False when TerrainManager is absent (including after destruction). Callers must treat this as unknown and must not skip rebuilding.</summary>
    private bool TryGetBuildingTerrainSignature(BuildingSummary data, out long signature)
    {
        TerrainManager terrain = Utils.CachedTerrainManager;
        if (terrain == null)
        {
            signature = 0;
            return false;
        }
        signature = terrain.GetTerrainSignature(GetBuildingTerrainBounds(data, GetParcelManager()?.GetParcelSummary(data.parcel_id)));
        return true;
    }

    /// <summary>Record the current terrain signature when generating, restoring, or adjusting an object's height to the current terrain.</summary>
    private void RecordBuildingTerrainSignature(BuildingSummary data)
    {
        if (TryGetBuildingTerrainSignature(data, out long signature)) buildingTerrainSignatures[data.agent_id] = signature;
        else buildingTerrainSignatures.Remove(data.agent_id);
    }

    public override void ClearAllCells()
    {
        // Reject late application of old fetch batches; otherwise the cell becomes loaded and incremental fetching never refetches it.
        StopActiveLodCoroutines();
        explosionGeneration++;
        pendingExplosions.Clear();
        explodedVersions.Clear();
        VisualEffectManager.Instance?.ClearTransientEffects();
        Debug.Log("BuildingManager: 全建物データをクリア");
        foreach (var obj in buildingObjectsCache.Values)
        {
            if (obj == null) continue;
            // 入れ替え中の古い描画物をここで破棄させ、網点の終わりに片付け後の退避先へ戻させない。
            obj.SetActive(false);
            Destroy(obj);
        }

        lodCache.Clear();
        buildingObjectsCache.Clear();
        buildingDataCache.Clear();
        OpenSpaceBuildingMeshBuilder.ClearPlans();
        ModularBodyBuilder.ClearWalls();
        BuildingRoadAccessIndex.Clear();
        ConstructionAmbience.Clear(ConstructionAmbience.Kind.Building);
        buildingIdByInfraNodeId.Clear();
        buildingIdByDepotNodeId.Clear();
        buildingIdsByParcel.Clear();
        coastalBuildingIds.Clear();
        buildingIdsByCell.Clear();
        buildingCellById.Clear();
        loadedCells.Clear();
        cellBuildingLod.Clear();
        buildingVersionCache.Clear();
        deferredDetailBuildings.Clear();
        detailedBuildingIds.Clear();
        buildingLastVisibleFrame.Clear();
        closeRankingFrame = -1;
        buildingDimensions.Clear();
        pendingUnloadCells.Clear();
        previewCellsWithObjects.Clear();
        cellsWithShownObjects.Clear();
        staleBuildingCells.Clear();
        staleMarkRevision++;
        buildingTerrainSignatures.Clear();
        buildingGeometryRevisions.Clear();
        evictionOrder.Clear();
        evictionCursor = 0;
        loadedCellsRevision++;
        lastDrawLodVersion = -1;
        lastDrawLodLoadedRevision = -1;
        DrawLodStats.ResetCounts(DrawLodStats.Category.Building);
    }

    private void StopActiveLodCoroutines()
    {
        foreach (var c in activeLodCoroutines)
        {
            if (c != null) RenderWorkScheduler.Stop(this, c);
        }
        activeLodCoroutines.Clear();
    }

    /// <summary>
    /// Mark every loaded cell as needing refetch. Called synchronously when data refetching (CellDataLoader.ReloadAllData) is requested.
    /// The marker survives batch cancellation and is cleared when that cell is successfully fetched and applied.
    /// Outlines retained outside the loaded cells are never fetched again, so CellUnloadWorker compares them with the city cache.
    /// </summary>
    public void MarkLoadedCellsStale()
    {
        staleBuildingCells.UnionWith(loadedCells);
        staleMarkRevision++;
        foreach (var cell in previewCellsWithObjects)
            if (!loadedCells.Contains(cell)) pendingUnloadCells[cell] = ++unloadGeneration;
    }

    // ================================================================
    // LOD-aware cell loading (merged BBOX)
    // ================================================================

    public override void LoadLodCells(LodCellSets cellSets, bool isForce)
    {
        LoadLodCells(cellSets, null, isForce);
    }

    public override void LoadLodCells(LodCellSets cellSets, HashSet<Vector2Int> tierChangedCells, bool isForce)
    {
        // Cancel all older running coroutines (handling repeated calls on camera movement)
        StopActiveLodCoroutines();

        var allBuildingCells = new HashSet<Vector2Int>(cellSets.farCells);
        // Cells leaving residency are fetched as unloaded on reentry, so no marker is needed.
        staleBuildingCells.IntersectWith(allBuildingCells);

        // Stop hiding cells that return to residency during unloading. Some visible objects may not yet be parked, so
        // record them again as cells with shown objects, allowing the next batch to collect them even if this batch is canceled.
        if (pendingUnloadCells.Count > 0)
        {
            foreach (var cell in cellSets.farCells)
                if (pendingUnloadCells.Remove(cell)) cellsWithShownObjects.Add(cell);
        }

        RemoveDeferredRequestsOutside(allBuildingCells);
        var nearSet = new HashSet<Vector2Int>(cellSets.nearCells);
        var dynamicSet = new HashSet<Vector2Int>(cellSets.dynamicCells);

        // Include both loaded cells and cells shown by canceled batches before application (absent from loadedCells).
        var toUnload = new List<Vector2Int>();
        foreach (var cell in previewCellsWithObjects)
            if (!allBuildingCells.Contains(cell) && !KeepBuildingPreviewCell(cell)) toUnload.Add(cell);
        foreach (var cell in loadedCells)
        {
            if (!allBuildingCells.Contains(cell))
                toUnload.Add(cell);
        }
        foreach (var cell in cellsWithShownObjects)
        {
            if (!allBuildingCells.Contains(cell) && !loadedCells.Contains(cell))
                toUnload.Add(cell);
        }

        var lodUpdates = new Dictionary<Vector2Int, LodTier>();
        foreach (var cell in cellSets.farCells)
        {
            lodUpdates[cell] = dynamicSet.Contains(cell) ? LodTier.Dynamic : (nearSet.Contains(cell) ? LodTier.Near : LodTier.Far);
        }

        // Identify cells whose tier actually changed.
        // Even if building versions are unchanged, a Far-to-Near/Dynamic cell tier transition
        // requires regeneration from distant to full detail geometry.
        var tierChangedBuildingCells = new HashSet<Vector2Int>();
        foreach (var kvp in lodUpdates)
        {
            if (!cellBuildingLod.TryGetValue(kvp.Key, out LodTier oldTier) || oldTier != kvp.Value)
            {
                tierChangedBuildingCells.Add(kvp.Key);
            }
        }

        // Fetch only unloaded cells, cells needing refetch, and cells with tier changes. Other loaded cells keep their received data
        // and objects (ReloadAllData records backend changes through MarkLoadedCellsStale).
        var cellsToLoad = new List<Vector2Int>();
        foreach (var cell in cellSets.farCells)
        {
            bool loaded = loadedCells.Contains(cell);
            if (isForce || !loaded || staleBuildingCells.Contains(cell) || tierChangedBuildingCells.Contains(cell))
            {
                cellsToLoad.Add(cell);
                RenderWorkScheduler.CountEvent(loaded ? "building.fetchExistingCells" : "building.fetchNewCells");
            }
            else
            {
                RenderWorkScheduler.CountEvent("building.fetchSkippedCells");
            }
        }

        if (cellsToLoad.Count > 0)
        {
            // Detailed generation can select only received buildings, so data intake runs ahead of normal render work like parcel loading.
            activeLodCoroutines.Add(RenderWorkScheduler.Start(this, LoadMergedBuildingsAndApplyCells(cellsToLoad, nearSet, dynamicSet, toUnload, lodUpdates, tierChangedBuildingCells, staleMarkRevision), "BuildingManager",
                priority: RenderWorkPriority.High));
        }
        else
        {
            ApplyLodCellChanges(cellsToLoad, toUnload, lodUpdates, staleMarkRevision);
        }
    }

    /// <summary>
    /// Generate buildings in new cells before hiding unneeded cells.
    /// Removing old cells first on camera movement would leave the city blank during API waits,
    /// so switch the visible cell set only after confirming a successful load.
    /// </summary>
    private IEnumerator LoadMergedBuildingsAndApplyCells(List<Vector2Int> cellsToLoad, HashSet<Vector2Int> nearSet, HashSet<Vector2Int> dynamicSet, List<Vector2Int> cellsToUnload, Dictionary<Vector2Int, LodTier> lodUpdates, HashSet<Vector2Int> tierChangedBuildingCells, int requestedStaleRevision)
    {
        bool succeeded = false;
        // Yield return the IEnumerator directly instead of using StartCoroutine.
        // Children launched with StartCoroutine survive StopCoroutine on their parent during camera movement,
        // allowing old-batch building generation to run alongside the new batch.
        try
        {
            yield return LoadMergedBuildings(cellsToLoad, nearSet, dynamicSet, tierChangedBuildingCells, success => succeeded = success);
            if (succeeded) ApplyLodCellChanges(cellsToLoad, cellsToUnload, lodUpdates, requestedStaleRevision);
        }
        finally { preparedDynamicCells.Clear(); }
    }

    /// <summary>
    /// Mark successfully fetched cells as loaded and unload departing cells. requestedStaleRevision is the batch-start
    /// staleMarkRevision; if a refetch was requested during fetching, received data may predate it, so retain the refetch markers.
    /// </summary>
    private void ApplyLodCellChanges(List<Vector2Int> cellsToLoad, List<Vector2Int> cellsToUnload, Dictionary<Vector2Int, LodTier> lodUpdates, int requestedStaleRevision)
    {
        foreach (var cell in cellsToLoad)
        {
            loadedCells.Add(cell);
        }
        if (requestedStaleRevision == staleMarkRevision) staleBuildingCells.ExceptWith(cellsToLoad);
        else staleBuildingCells.UnionWith(cellsToLoad);

        foreach (var kvp in lodUpdates)
        {
            cellBuildingLod[kvp.Key] = kvp.Value;
        }

        foreach (var cell in cellsToUnload)
        {
            loadedCells.Remove(cell);
            cellBuildingLod.Remove(cell);
            staleBuildingCells.Remove(cell);
            UnloadCell(cell);
        }

        loadedCellsRevision++;

        RemoveDeferredRequestsOutside(loadedCells);

        // Alert icon heights depend on building GameObject mesh heights, so request reapplication here after generation finishes.
        AlertManager.Instance?.RefreshPositions();
    }

    /// <summary>Remove deferred requests whose center cell is absent from cells. Retain requests without center points.</summary>
    private void RemoveDeferredRequestsOutside(HashSet<Vector2Int> cells)
    {
        var obsoleteRequests = new List<int>();
        foreach (var item in deferredDetailBuildings)
        {
            float[] point = item.Value.data.centerPointArray;
            if (point != null && point.Length >= 2 && !cells.Contains(TerrainManager.WorldToCell(new Vector3(point[0], 0f, point[1]))))
                obsoleteRequests.Add(item.Key);
        }
        foreach (int id in obsoleteRequests) FinishDeferredDetail(id);
    }

    /// <summary>
    /// 通信は矩形ごとにまとめ、表示は視点と注視点に近いセルから進める。
    /// 一部でも取得に失敗した場合は削除と常駐範囲の確定を見送り、表示済みの建物を次の読み込みで照合する。
    /// </summary>
    private IEnumerator LoadMergedBuildings(List<Vector2Int> cells, HashSet<Vector2Int> nearSet, HashSet<Vector2Int> dynamicSet, HashSet<Vector2Int> tierChangedBuildingCells, Action<bool> onComplete = null)
    {
        var receivedIds = new HashSet<int>();
        float cellSize = TerrainManager.CellSize;
        CityDataCache cache = CityDataCache.Ensure();
        var unfetched = cache.IsComplete ? null : SplitFetchRects(cells);
        foreach (var cell in cells)
        {
            if (unfetched != null && !cache.IsComplete)
            {
                for (int i = 0; i < unfetched.Count; i++)
                {
                    var (min, max) = unfetched[i];
                    if (cell.x < min.x || cell.x > max.x || cell.y < min.y || cell.y > max.y) continue;
                    var area = Rect.MinMaxRect(min.x * cellSize, min.y * cellSize, (max.x + 1) * cellSize, (max.y + 1) * cellSize);
                    bool available = false;
                    yield return cache.EnsureRect(CityDataCache.Kind.Buildings, area, null, ok => available = ok);
                    if (!available)
                    {
                        onComplete?.Invoke(false);
                        yield break;
                    }
                    unfetched.RemoveAt(i);
                    break;
                }
            }
            var buildings = cache.BuildingsIn(new Rect(cell.x * cellSize, cell.y * cellSize, cellSize, cellSize));
            RenderWorkScheduler.CountEvent("building.received", buildings.Count);
            if (buildings.Count > 0)
            {
                yield return PrepareReceivedBuildings(buildings, receivedIds, cell, nearSet, dynamicSet, tierChangedBuildingCells);
                preparedDynamicCells[cell] = dynamicSet.Contains(cell);
                deferredRevision++;
            }
            yield return IntakeYield();
        }

        // Remove buildings absent from the result
        SyncBuildingsInCells(cells, receivedIds);

        onComplete?.Invoke(true);
    }

    // 高優先度の受信だけでフレームを使い切らず、先に届いたセルの詳細生成にも時間を残す。
    private object IntakeYield() => preparedDynamicCells.Count > 0 && deferredDetailBuildings.Count > 0
        && RenderWorkScheduler.UsedMs >= PerformanceConfig.FrameBudgetMs * .5f ? null : RenderWorkScheduler.Continue;

    private IEnumerator PrepareReceivedBuildings(List<BuildingSummary> buildings, HashSet<int> receivedIds, Vector2Int cell,
        HashSet<Vector2Int> nearSet, HashSet<Vector2Int> dynamicSet, HashSet<Vector2Int> tierChangedBuildingCells)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Camera state for the detail generation view gate. The loop spans multiple frames, so
        // refresh it after every yield.
        Camera viewCam = Camera.main;
        Vector3 viewCamPos = viewCam != null ? viewCam.transform.position : Vector3.zero;
        float tanHalfFov = DrawLodEvaluator.GetTanHalfFov(viewCam);
        bool viewOrtho = viewCam != null && viewCam.orthographic;

        preparingRepresentations++;
        try
        {
            foreach (var b in buildings)
            {
                if (b == null) continue;

                // Determine the LOD tier from the building center_point
                float[] cp = b.centerPointArray;
                Vector3 buildingPos = (cp != null && cp.Length >= 2)
                    ? new Vector3(cp[0], 0, cp[1])
                    : Vector3.zero;

                Vector2Int buildingCell = TerrainManager.WorldToCell(buildingPos);
                // 矩形検索は両端を含む。隣接セルとの境界上では中心点を所有するセルだけで受理する。
                if (buildingCell != cell || !receivedIds.Add(b.agent_id)) continue;
                // Do not restore rubble to its original building when a bulk fetch started before the explosion arrives late.
                if (!explodedVersions.TryGetValue(b.agent_id, out int explodedVersion) || b.version >= explodedVersion)
                {
                    LodTier desiredTier = dynamicSet.Contains(buildingCell) ? LodTier.Dynamic : (nearSet.Contains(buildingCell) ? LodTier.Near : LodTier.Far);

                    bool needsRebuild = false;

                    if (buildingVersionCache.TryGetValue(b.agent_id, out int cachedVersion) && cachedVersion == b.version)
                    {
                        // Matching version: normally no recreation is needed, but regenerate if an existing object
                        // conflicts with the new tier in a cell whose tier changed.
                        // For example, Far (white box) to Near/Dynamic, or transitions between Near and Dynamic (to enable terrain-following meshes).
                        if (tierChangedBuildingCells != null && tierChangedBuildingCells.Contains(buildingCell))
                        {
                            if (buildingObjectsCache.TryGetValue(b.agent_id, out GameObject existingTier) && existingTier != null)
                            {
                                cellBuildingLod.TryGetValue(buildingCell, out LodTier oldTier);
                                bool isFarTransition = (oldTier == LodTier.Far) || (desiredTier == LodTier.Far);
                                needsRebuild = isFarTransition;
                            }
                        }

                        if (!needsRebuild)
                        {
                            RenderWorkScheduler.CountEvent("building.dataUnchanged");
                            // Visible buildings are always active (unloading moves them to the parked cache). Reactivation is a defensive measure.
                            if (buildingObjectsCache.TryGetValue(b.agent_id, out GameObject existing) && existing != null)
                            {
                                if (!existing.activeSelf) existing.SetActive(true);
                                cellsWithShownObjects.Add(buildingCell);
                            }
                        }
                    }
                    else
                    {
                        needsRebuild = true;
                    }

                    if (needsRebuild)
                    {
                        // Detect status changes and play effects
                        if (buildingDataCache.TryGetValue(b.agent_id, out BuildingSummary oldBuildingData))
                        {
                            if (oldBuildingData.status != b.status)
                            {
                                float groundHeight = Utils.GetGroundHeight(new Vector3(buildingPos.x, 1000f, buildingPos.z));
                                Vector3 effectPos = new Vector3(buildingPos.x, groundHeight, buildingPos.z);
                                TriggerBuildingStatusEffect(effectPos, oldBuildingData.status, b.status);
                            }
                        }

                        // Reuse details when the geometry key matches even if the received version changed; display outlines first for ungenerated geometry.
                        // Pass isDynamic from desiredTier, which is already determined here
                        // (do not read cellBuildingLod, which retains the old tier until ApplyLodCellChanges after loading finishes).
                        UnityLog.If(LocalConstants.UNITY_LOG_LOADER, () => $"BuildingManager: 建物 {b.agent_id} の再描画を開始 (version {cachedVersion} -> {b.version}, tier -> {desiredTier})");

                        DrawLod desiredDrawLod = DetermineDesiredDrawLod(b, viewCamPos, tanHalfFov, viewOrtho);

                        PrepareBuildingRepresentation(b, desiredTier == LodTier.Dynamic, desiredDrawLod);
                    }
                }

                // Yield to other workers when the generation slice expires; resume within the same frame if shared budget remains.
                // This reduces stuttering caused by concentrated object generation.
                if (stopwatch.Elapsed.TotalMilliseconds > PerformanceConfig.SliceBudgetMs)
                {
                    // Enforce the detail mesh count limit at budget slice boundaries
                    // (scanning all buildings after each one would make scanning the dominant cost).
                    EvictDetailedBuildingsOverCap(justCreatedId: b.agent_id);
                    yield return IntakeYield();
                    stopwatch.Restart();
                    // Refresh camera state because the pause may span frames.
                    viewCam = Camera.main;
                    viewCamPos = viewCam != null ? viewCam.transform.position : Vector3.zero;
                    tanHalfFov = DrawLodEvaluator.GetTanHalfFov(viewCam);
                    viewOrtho = viewCam != null && viewCam.orthographic;
                }
            }
        }
        finally { preparingRepresentations--; }

        // Enforce the count limit for the final slice too.
        EvictDetailedBuildingsOverCap(justCreatedId: 0);
    }

    /// <summary>
    /// Restore at once, or queue the detail for DetailGenerationWorker to generate nearest first while later pages are still being prepared.
    /// A shown detailed object stays until the generated one replaces it; a building without one shows the outline meanwhile.
    /// </summary>
    private void PrepareBuildingRepresentation(BuildingSummary data, bool isDynamic, DrawLod lod)
    {
        // 道路側の出入口登録と直後の遠景生成で、同じ既成建物の縮尺に使う整地範囲を共有する。
        using var grading = new SiteGrading.GenerationScope(data);
        RegisterBuildingDataToCache(data);
        if (lod != DrawLod.Far && RestoreBuildingDetail(data, lod, keepCurrentNormal: true)) return;
        // A kept detailed object still draws the previous version, so leave it unrecorded: a request dropped before generation
        // is queued again when the cell is next loaded.
        if (lod == DrawLod.Far || !detailedBuildingIds.Contains(data.agent_id))
        {
            CreateFarBuildingObject(data);
            buildingVersionCache[data.agent_id] = data.version;
        }
        if (lod != DrawLod.Far) QueueDeferredDetail(data.agent_id, data, isDynamic, lod);
    }

    private bool RestoreBuildingDetail(BuildingSummary data, DrawLod lod, bool keepCurrentNormal = false)
    {
        if (RestoreBuildingLod(data, lod, BuildingRenderKey(data, lod), false)) return true;
        // Exclude visible normal-detail buildings from restoration scans to avoid repeatedly requeuing close-up requests.
        bool needsFallback = keepCurrentNormal || !buildingObjectsCache.TryGetValue(data.agent_id, out var shown) || shown == null
            || DrawLodInfo.GetDrawLod(shown, DrawLod.Far) < DrawLod.Normal;
        if (lod == DrawLod.Close && needsFallback && RestoreBuildingLod(data, DrawLod.Normal, BuildingRenderKey(data, DrawLod.Normal), false))
        {
            QueueDeferredDetail(data.agent_id, data, IsBuildingInDynamicCell(data), lod);
            return true;
        }
        return false;
    }

    /// <summary>Maximum fetch rectangles. Fall back to one bounding rectangle above this limit (each request round trip adds at least one frame).</summary>
    private const int MAX_FETCH_RECTS = 12;

    /// <summary>
    /// Return rectangles covering fetched cells (inclusive cell coordinates). Incremental fetch sets may form L shapes or arcs; one bounding rectangle
    /// would receive and decode loaded cells that do not need refetching. Build contiguous x intervals per z row,
    /// then merge successive rows with identical x intervals into rectangles.
    /// </summary>
    private static List<(Vector2Int min, Vector2Int max)> SplitFetchRects(List<Vector2Int> cells)
    {
        var rects = new List<(Vector2Int min, Vector2Int max)>();
        if (cells.Count == 0) return rects;
        var sorted = new List<Vector2Int>(cells);
        sorted.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));

        var open = new Dictionary<(int x0, int x1), int>();
        var next = new Dictionary<(int x0, int x1), int>();
        int prevZ = int.MinValue;
        int i = 0;
        while (i < sorted.Count)
        {
            int z = sorted[i].y;
            if (prevZ != int.MinValue && z != prevZ + 1)
            {
                foreach (var run in open) rects.Add((new Vector2Int(run.Key.x0, run.Value), new Vector2Int(run.Key.x1, prevZ)));
                open.Clear();
            }
            next.Clear();
            while (i < sorted.Count && sorted[i].y == z)
            {
                int x0 = sorted[i].x, x1 = x0;
                i++;
                while (i < sorted.Count && sorted[i].y == z && sorted[i].x <= x1 + 1) x1 = Math.Max(x1, sorted[i++].x);
                if (open.TryGetValue((x0, x1), out int z0)) open.Remove((x0, x1));
                else z0 = z;
                next[(x0, x1)] = z0;
            }
            foreach (var run in open) rects.Add((new Vector2Int(run.Key.x0, run.Value), new Vector2Int(run.Key.x1, prevZ)));
            (open, next) = (next, open);
            prevZ = z;
        }
        foreach (var run in open) rects.Add((new Vector2Int(run.Key.x0, run.Value), new Vector2Int(run.Key.x1, prevZ)));

        if (rects.Count <= MAX_FETCH_RECTS) return rects;
        Vector2Int min = sorted[0], max = sorted[0];
        foreach (var cell in sorted)
        {
            min = Vector2Int.Min(min, cell);
            max = Vector2Int.Max(max, cell);
        }
        rects.Clear();
        rects.Add((min, max));
        return rects;
    }

    /// <summary>
    /// Trigger effects according to building status changes.
    /// </summary>
    private void TriggerBuildingStatusEffect(Vector3 position, int oldStatus, int newStatus)
    {
        if (VisualEffectManager.Instance == null) return;

        // Completion transition from constructing (STATUS_CONSTRUCTING) to active (STATUS_ACTIVE)
        if (oldStatus == Constants.STATUS_CONSTRUCTING && newStatus == Constants.STATUS_ACTIVE)
        {
            VisualEffectManager.Instance.PlayConstructionComplete(position);
        }
        // Transition from active (STATUS_ACTIVE) to ruins (STATUS_COLLAPSED) or demolition (STATUS_DEMOLISHING)
        else if (oldStatus == Constants.STATUS_ACTIVE &&
                 (newStatus == Constants.STATUS_COLLAPSED
                  || newStatus == Constants.STATUS_DEMOLISHING))
        {
            VisualEffectManager.Instance.PlayDemolition(position);
        }
    }

    /// <summary>
    /// Synchronize buildings spanning multiple cells (for incremental updates).
    /// Remove buildings within the specified cells that are absent from the API response.
    /// </summary>
    private void SyncBuildingsInCells(List<Vector2Int> cells, HashSet<int> receivedIds)
    {
        List<int> idsToRemove = new List<int>();

        foreach (var cell in cells)
        {
            if (!buildingIdsByCell.TryGetValue(cell, out HashSet<int> ids)) continue;
            foreach (int id in ids)
            {
                if (!receivedIds.Contains(id))
                {
                    idsToRemove.Add(id);
                }
            }
        }

        foreach (int id in idsToRemove) RemoveBuildingLocally(id);
    }

    /// <summary>Destroy the building's object and every cache entry. Does nothing for an unknown ID.</summary>
    public void RemoveBuildingLocally(int id)
    {
        if (buildingObjectsCache.TryGetValue(id, out GameObject obj))
        {
            if (obj != null) DrawLodStats.OnDrawLodChanged(DrawLodStats.Category.Building, DrawLodInfo.GetDrawLod(obj, DrawLod.Normal), null);
            Destroy(obj);
            buildingObjectsCache.Remove(id);
        }
        UnregisterBuildingCell(id);
        // Remove terminal node and parcel reverse index entries together
        if (buildingDataCache.TryGetValue(id, out BuildingSummary removedData))
        {
            if (removedData.infra_node_id > 0)
            {
                buildingIdByInfraNodeId.Remove(removedData.infra_node_id);
            }
            if (removedData.depot_node_id > 0)
            {
                buildingIdByDepotNodeId.Remove(removedData.depot_node_id);
            }
            if (removedData.parcel_id > 0
                && buildingIdsByParcel.TryGetValue(removedData.parcel_id, out HashSet<int> byParcel))
            {
                byParcel.Remove(id);
                if (byParcel.Count == 0) buildingIdsByParcel.Remove(removedData.parcel_id);
            }
        }
        coastalBuildingIds.Remove(id);
        buildingDataCache.Remove(id);
        BuildingRoadAccessIndex.Remove(id);
        ConstructionAmbience.Unregister(ConstructionAmbience.Kind.Building, id);
        // Remove view gate and LRU bookkeeping together
        detailedBuildingIds.Remove(id);
        buildingLastVisibleFrame.Remove(id);
        FinishDeferredDetail(id);
        buildingVersionCache.Remove(id);
        buildingDimensions.Remove(id);
        buildingTerrainSignatures.Remove(id);
        buildingGeometryRevisions.Remove(id);
    }

    // ================================================================
    // Deferred generation worker and LRU eviction
    // ================================================================

    /// <summary>常駐中または今回の受信が済んだセルだけを詳細生成の対象にする。</summary>
    private bool IsDeferredCellReady(BuildingSummary data)
    {
        float[] point = data.centerPointArray;
        if (point == null || point.Length < 2) return true;
        var cell = TerrainManager.WorldToCell(point[0], point[1]);
        return loadedCells.Contains(cell) || preparedDynamicCells.ContainsKey(cell);
    }

    // 表示待ちの仕事には数えず、地形・建物・道路・敷地装飾が落ち着いたフレームだけ使う。
    IEnumerator PrepareSitesWhenIdle()
    {
        var watch = new System.Diagnostics.Stopwatch();
        double debt = 0;
        while (true)
        {
            yield return null;
            var city = CityDataCache.Instance;
            if (city == null || !city.HasPendingSites || !LodCamera.Settled || BuildingPresentation.IsFading || PendingDetailCount != 0
                || GameStateManager.Instance == null || !GameStateManager.Instance.IsWorldVisible
                || MasterDataStore.Instance == null || !MasterDataStore.Instance.IsInitialized
                || CellDataLoader.Instance == null || !CellDataLoader.Instance.IsInitialSceneReady) continue;

            // 1回の図形演算は途中で止められない。超過分を後続のフレームで取り戻す。
            double remaining = PerformanceConfig.FrameBudgetMs - RenderWorkScheduler.UsedMs;
            if (remaining < 1 || Time.unscaledDeltaTime > 1f / 30f) continue;
            if (debt >= 1) { debt -= 1; continue; }
            watch.Restart();
            do
            {
                try { city.PrepareNextSite(); }
                catch (Exception e) { Debug.LogException(e); }
            } while (city.HasPendingSites && debt + watch.Elapsed.TotalMilliseconds < 1);
            debt = Math.Max(0, debt + watch.Elapsed.TotalMilliseconds - 1);
        }
    }

    private bool HasPendingInitialDetails
    {
        get
        {
            // 常駐が確定していないセルの要求は、セルの読み込みが終わるまで処理できない。
            foreach (var request in deferredDetailBuildings)
                if (IsDeferredCellReady(request.Value.data)) return true;
            return false;
        }
    }

    /// <summary>Number of top candidate slots. Take up to this many per queue scan to amortize scanning cost.</summary>
    private const int DEFERRED_TOP_CANDIDATES = 32;

    /// <summary>Signature of conditions that wake the deferred worker. Changes with the queue, terrain tiles, detail count, loaded cells, or limit.</summary>
    private int DeferredWorkSignature()
    {
        unchecked
        {
            int h = deferredRevision;
            h = h * 31 + detailTerrainRevision;
            h = h * 31 + deferredDetailBuildings.Count;
            h = h * 31 + detailedBuildingIds.Count;
            h = h * 31 + loadedCells.Count;
            h = h * 31 + loadedCellsRevision;
            return h * 31 + maxDetailedBuildingObjects;
        }
    }

    /// <summary>
    /// Persistent worker processing the deferred generation queue (deferredDetailBuildings).
    /// 視野内の建物を距離順に処理する。待機中に視野外へ出た要求は遠景で完了する。
    /// Select the top DEFERRED_TOP_CANDIDATES in one scan and reuse them until exhausted or the viewpoint changes.
    /// If no request can progress, do not scan again until the queue, bookkeeping, or camera changes.
    /// </summary>
    private IEnumerator DetailGenerationWorker()
    {
        // Keep all state local (tests recreate the worker midway, so fields would retain stale state).
        var budgetWatch = new System.Diagnostics.Stopwatch();
        var topScore = new float[DEFERRED_TOP_CANDIDATES];
        var topId = new int[DEFERRED_TOP_CANDIDATES];
        int topCount = 0, topCursor = 0;
        long topRevision = 0;
        // Whether this candidate set generated or removed anything. If exhausted without progress, wait instead of reselecting
        // 地形待ちの候補を同じ状態で繰り返し調べるのを防ぐ。
        bool topUseful = false;
        LodViewState topView = default;
        bool stalled = false;
        int stalledSignature = 0;
        LodViewState stalledView = default;
        int restoreRevision = -1;
        while (true)
        {
            if (LodCamera.Fast || deferredDetailBuildings.Count == 0)
            {
                stalled = false;
                topCount = topCursor = 0;
                yield return null;
                continue;
            }

            Camera cam = Camera.main;
            if (cam == null)
            {
                yield return null;
                continue;
            }
            // Collect all restorable requests before beginning expensive generation in distance order.
            // Skip the scan while pages are being prepared (each request queued there already tried restoration) and run it once afterwards.
            if (restoreRevision != deferredRevision && preparingRepresentations == 0)
            {
                restoreRevision = deferredRevision;
                yield return RestoreDeferredBuildingRepresentations();
                topCount = topCursor = 0;
                stalled = false;
                continue;
            }
            if (stalled)
            {
                if (DeferredWorkSignature() == stalledSignature && !stalledView.Update(cam))
                {
                    yield return null;
                    continue;
                }
                stalled = false;
                topCount = topCursor = 0;
            }
            // Viewpoint changes affect both processing order and deferral decisions, so reselect candidates.
            if (topView.Update(cam)) topCount = topCursor = 0;
            // Requests keep arriving while later pages are prepared; reselect so nearer new requests come before the remaining candidates.
            if (topRevision != DeferredSelectionRevision) topCount = topCursor = 0;
            Vector3 camPos = cam.transform.position;
            float tanHalfFov = DrawLodEvaluator.GetTanHalfFov(cam);
            bool ortho = cam.orthographic;

            bool progressed = false;
            bool exhausted = false;
            budgetWatch.Restart();
            while (deferredDetailBuildings.Count > 0 && budgetWatch.Elapsed.TotalMilliseconds <= PerformanceConfig.SliceBudgetMs)
            {
                if (topCursor >= topCount)
                {
                    if (topCount > 0 && !topUseful && topRevision == DeferredSelectionRevision)
                    {
                        exhausted = true;
                        break;
                    }
                    topCount = SelectTopDeferredBuildings(camPos, topScore, topId);
                    topCursor = 0;
                    topRevision = DeferredSelectionRevision;
                    topUseful = false;
                    if (topCount == 0)
                    {
                        exhausted = true;
                        break;
                    }
                }
                int id = topId[topCursor];
                topCursor++;

                if (!deferredDetailBuildings.TryGetValue(id, out DeferredDetailRequest req)) continue;
                if (!IsDeferredCellReady(req.data)) continue;
                if (!buildingDataCache.TryGetValue(id, out BuildingSummary latest))
                {
                    FinishDeferredDetail(id);
                    topUseful = true;
                    continue;
                }

                // Do not generate buildings in cells outside the loaded range. If the cell was unloaded
                // between enqueueing and processing here, generation would revive a building that should be hidden
                // as an active GameObject. When the cell loads again, merged loading
                // requeues it for deferred generation.
                if (!IsDeferredCellReady(latest))
                {
                    FinishDeferredDetail(id);
                    topUseful = true;
                    continue;
                }

                // Data may change while waiting, so reevaluate using the latest data and current camera.
                bool isDynamic = IsBuildingInDynamicCell(latest);
                DrawLod lod = DetermineDesiredDrawLod(latest, camPos, tanHalfFov, ortho);
                progressed = true;
                topUseful = true;
                if (lod != req.drawLod) RenderWorkScheduler.CountEvent("building.deferredLodChanged");
                try
                {
                    if (lod == DrawLod.Far) CreateFarBuildingObject(latest);
                    else CreateOrUpdateBuildingObject(latest, isDynamic, forceRebuild: true, drawLod: lod);
                    buildingVersionCache[id] = latest.version;
                    EvictDetailedBuildingsOverCap(justCreatedId: id);
                }
                catch (System.Exception ex)
                {
                    FinishDeferredDetail(id);
                    // Isolate per-building mesh failures so one bad building never terminates the persistent detail worker.
                    Debug.LogError($"BuildingManager: failed to generate building {id} (variant={latest.variant}, lod={lod})");
                    Debug.LogException(ex);
                }
            }

            // If no request could progress (and none was added since candidate selection), wait until conditions change.
            if (!progressed && exhausted && topRevision == DeferredSelectionRevision)
            {
                stalled = true;
                stalledSignature = DeferredWorkSignature();
                stalledView = default;
                stalledView.Update(cam);
            }
            yield return progressed ? RenderWorkScheduler.Continue : null;
        }
    }

    private IEnumerator RestoreDeferredBuildingRepresentations()
    {
        var ids = new List<int>(deferredDetailBuildings.Keys);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (int id in ids)
        {
            if (LodCamera.Fast || preparingRepresentations > 0) yield break;
            var cam = Camera.main;
            if (cam == null) yield break;
            if (deferredDetailBuildings.TryGetValue(id, out var request) && IsDeferredCellReady(request.data)
                && buildingDataCache.TryGetValue(id, out var latest))
            {
                DrawLod lod = DetermineDesiredDrawLod(latest, cam.transform.position, DrawLodEvaluator.GetTanHalfFov(cam), cam.orthographic);
                if (RestoreBuildingDetail(latest, lod)) EvictDetailedBuildingsOverCap(id);
            }
            if (watch.Elapsed.TotalMilliseconds > PerformanceConfig.SliceBudgetMs)
            {
                yield return RenderWorkScheduler.Continue;
                watch.Restart();
            }
        }
    }

    /// <summary>
    /// Select up to topId.Length requests with the best processing scores from the deferred queue, in ascending order (ties favor earlier requests).
    /// Exclude requests in unloaded cells or whose underlying resident-cell terrain tiles have not arrived
    /// (details built at overview heights would need rebuilding on tile arrival). Tile arrival advances detailTerrainRevision and triggers reselection.
    /// Requests missing center_point (score float.MaxValue) are also selected if slots remain.
    /// </summary>
    private int SelectTopDeferredBuildings(Vector3 camPos, float[] topScore, int[] topId)
    {
        using var scope = selectCandidatesMarker.Auto();
        int capacity = topId.Length;
        int count = 0;
        TerrainManager terrain = Utils.CachedTerrainManager;
        foreach (var kvp in deferredDetailBuildings)
        {
            if (!IsDeferredCellReady(kvp.Value.data)) continue;
            if (terrain != null && !terrain.IsDetailTerrainReady(GetBuildingTerrainBounds(kvp.Value.data, GetParcelManager()?.GetParcelSummary(kvp.Value.data.parcel_id)))) continue;
            var cp = kvp.Value.data.centerPointArray;
            float score = cp == null || cp.Length < 2 ? float.MaxValue
                : (new Vector2(cp[0] - camPos.x, cp[1] - camPos.z)).sqrMagnitude;
            if (count == capacity && !(score < topScore[capacity - 1])) continue;
            int at = count < capacity ? count : capacity - 1;
            while (at > 0 && score < topScore[at - 1])
            {
                topScore[at] = topScore[at - 1];
                topId[at] = topId[at - 1];
                at--;
            }
            topScore[at] = score;
            topId[at] = kvp.Key;
            if (count < capacity) count++;
        }
        return count;
    }

    /// <summary>
    /// While detail mesh count exceeds the limit, discard out-of-view buildings that have been unseen longest.
    /// Discard only the GameObject: retain the data cache and cell reverse index, clear the version cache, and
    /// return the request to the deferred queue for regeneration when viewed. Do not discard in-view buildings
    /// (temporarily exceed the limit to preserve appearance if in-view buildings alone exceed it).
    /// Take candidates from evictionOrder in order and rebuild the ordering at most once per call.
    /// </summary>
    private void EvictDetailedBuildingsOverCap(int justCreatedId)
    {
        using var scope = evictOverCapMarker.Auto();
        bool rebuilt = false;
        while (detailedBuildingIds.Count > maxDetailedBuildingObjects)
        {
            if (evictionCursor >= evictionOrder.Count || Time.frameCount - evictionOrderFrame >= VISIBILITY_SWEEP_INTERVAL_FRAMES)
            {
                if (rebuilt) break;
                RebuildEvictionOrder();
                rebuilt = true;
            }
            while (evictionCursor < evictionOrder.Count)
            {
                int id = evictionOrder[evictionCursor++].id;
                if (id == justCreatedId || !detailedBuildingIds.Contains(id)) continue;
                // Do not evict buildings that entered the view after sorting.
                if (buildingObjectsCache.TryGetValue(id, out GameObject obj) && obj != null && obj.activeInHierarchy
                    && InGenerationView(id, obj.transform.position)) continue;
                EvictDetailedBuilding(id);
                break;
            }
        }
    }

    /// <summary>
    /// Reorder LRU eviction candidates by oldest last-visible frame. Put orphaned bookkeeping entries first,
    /// exclude active in-view objects, and include inactive objects (defensive handling) regardless of view.
    /// </summary>
    private void RebuildEvictionOrder()
    {
        evictionOrder.Clear();
        evictionCursor = 0;
        evictionOrderFrame = Time.frameCount;
        foreach (int id in detailedBuildingIds)
        {
            int lastSeen;
            if (!buildingObjectsCache.TryGetValue(id, out GameObject obj) || obj == null) lastSeen = int.MinValue;
            else if (obj.activeInHierarchy && InGenerationView(id, obj.transform.position)) continue;
            else lastSeen = buildingLastVisibleFrame.TryGetValue(id, out int frame) ? frame : 0;
            evictionOrder.Add((lastSeen, id));
        }
        evictionOrder.Sort();
    }

    /// <summary>
    /// Park a detailed building through LRU eviction. Replace it with Far (a box) in resident cells and the outline retention range, moving detail into the cache.
    /// Outside that range, park the visible object too. Retain the data cache and cell reverse index.
    /// </summary>
    private void EvictDetailedBuilding(int buildingId)
    {
        // Keep a box within the outline retention range even while awaiting unload, preserving visibility when capacity eviction overlaps cell departure.
        buildingObjectsCache.TryGetValue(buildingId, out GameObject obj);
        bool knownCell = buildingCellById.TryGetValue(buildingId, out Vector2Int cell);
        bool displayable = knownCell && !pendingUnloadCells.ContainsKey(cell)
            && (loadedCells.Contains(cell) || cellsWithShownObjects.Contains(cell));
        bool keepPreview = knownCell && KeepBuildingPreviewCell(cell);
        bool hidden = obj != null && !obj.activeInHierarchy;
        if ((displayable || keepPreview) && !hidden && buildingDataCache.TryGetValue(buildingId, out BuildingSummary data))
        {
            CreateFarBuildingObject(data);
            if (!displayable)
            {
                buildingVersionCache.Remove(buildingId);
                cellsWithShownObjects.Remove(cell);
                previewCellsWithObjects.Add(cell);
            }
            return;
        }
        ParkBuildingObject(buildingId);
    }

    /// <summary>
    /// Register the building ID as holding a full detail mesh and set its last-visible frame to the current frame.
    /// Called by both generation and pooled reuse paths in CreateOrUpdateBuildingObject.
    /// </summary>
    private void MarkBuildingDetailed(int buildingId)
    {
        detailedBuildingIds.Add(buildingId);
        buildingLastVisibleFrame[buildingId] = Time.frameCount;
    }

    // ================================================================
    // Render LOD selection and reevaluation worker
    // ================================================================

    /// <summary>
    /// Building bounding sphere radius (m). Combines the farthest point from the footprint center (including a slum's drawn range, where huts stand
    /// beyond the footprint) with building height for projected ratio checks.
    /// 建物データを登録し直すまで半径と高さを再利用する。
    /// </summary>
    private (float radius, float halfHeight) GetBuildingDimensions(BuildingSummary data)
    {
        if (buildingDimensions.TryGetValue(data.agent_id, out var cached)) return cached;
        float horizontal = 0f;
        foreach (float[][] poly in new[] { data.polygonArray, data.fringePolygonArray })
        {
            if (poly == null) continue;
            for (int i = 0; i < poly.Length; i++)
            {
                if (poly[i] == null || poly[i].Length < 2) continue;
                float d = Mathf.Sqrt(poly[i][0] * poly[i][0] + poly[i][1] * poly[i][1]);
                if (d > horizontal) horizontal = d;
            }
        }
        float height = Mathf.Max(1, data.floors ?? 1) * BuildingMeshUtils.GetFloorHeight(data);
        float radius = Mathf.Max(3f, Mathf.Sqrt(horizontal * horizontal + 0.25f * height * height));
        return buildingDimensions[data.agent_id] = (radius, height * .5f);
    }

    /// <summary>
    /// 接写は投影サイズ、通常は距離で選び、セルの常駐範囲とは独立に扱う。
    /// Use the existing object's render LOD as the hysteresis reference.
    /// </summary>
    internal DrawLod DetermineDesiredDrawLod(BuildingSummary data, Vector3 camPos, float tanHalfFov, bool orthographic)
    {
        float[] cp = data.centerPointArray;
        if (cp == null || cp.Length < 2) return DrawLod.Normal;
        if (LodCamera.Fast) return DrawLod.Far;
        ResolveBuildingLodBase(data, cp, out DrawLod current, out float baseY);
        return EvaluateBuildingDrawLod(data, current, baseY, camPos, tanHalfFov, orthographic);
    }

    /// <summary>Hysteresis reference and base height for render LOD: the existing object's values, otherwise Far at the terrain height.</summary>
    private void ResolveBuildingLodBase(BuildingSummary data, float[] cp, out DrawLod current, out float baseY)
    {
        if (buildingObjectsCache.TryGetValue(data.agent_id, out GameObject existing) && existing != null)
        {
            current = DrawLodInfo.GetDrawLod(existing, DrawLod.Normal);
            baseY = existing.transform.position.y;
            return;
        }
        current = DrawLod.Far;
        baseY = Utils.GetGroundHeight(new Vector3(cp[0], 1000f, cp[1]));
    }

    private DrawLod EvaluateBuildingDrawLod(BuildingSummary data, DrawLod current, float baseY, Vector3 camPos, float tanHalfFov, bool orthographic)
        => EvaluateBuildingDrawLod(data, current, baseY, camPos, tanHalfFov, orthographic, true, out _);

    /// <summary>
    /// Core render LOD decision. baseY is the building reference height; reuse an existing object's position to avoid sampling terrain
    /// (the few-meter difference from parcel elevation is negligible relative to the hysteresis band).
    /// limitClose=true allows Close only for the nearest close-up candidates (closeRanking); false evaluates the close-up condition alone to build that ranking.
    /// </summary>
    private DrawLod EvaluateBuildingDrawLod(BuildingSummary data, DrawLod current, float baseY, Vector3 camPos, float tanHalfFov, bool orthographic, bool limitClose, out float distance, bool keepOutside = false)
    {
        distance = float.MaxValue;
        float[] cp = data.centerPointArray;
        if (cp == null || cp.Length < 2) return DrawLod.Normal;
        var (radius, halfHeight) = GetBuildingDimensions(data);
        Vector3 center = new Vector3(cp[0], baseY + halfHeight, cp[1]);
        distance = Vector3.Distance(camPos, center);
        DrawLod lod = DrawLodEvaluator.EvaluateBuilding(radius, distance, tanHalfFov, current, true, orthographic);
        if (lod == DrawLod.Far) return lod;

        // 視野外へ出た瞬間に作り直さず、未生成の詳細だけを見送る。境界に掛かる建物は残す。
        if (!LodCamera.InView(center, radius)) return keepOutside ? current : DrawLod.Far;
        if (lod != DrawLod.Close || !limitClose) return lod;
        RefreshCloseRanking(camPos, tanHalfFov, orthographic, distance);
        return DrawLodEvaluator.IsAmongNearest(closeRanking, data.agent_id, distance, DrawLodConfig.MAX_CLOSE_BUILDINGS)
            ? lod : DrawLodEvaluator.EvaluateBuilding(radius, distance, tanHalfFov, current, false, orthographic);
    }

    // 候補自身より近い建物だけで順位が決まる。検索範囲は候補に応じて広げ、同じフレーム内では使い回す。
    private void RefreshCloseRanking(Vector3 camPos, float tanHalfFov, bool orthographic, float distanceToCandidate)
    {
        if (closeRankingFrame == Time.frameCount && distanceToCandidate <= closeRankingReach) return;
        closeRankingFrame = Time.frameCount;
        closeRanking.Clear();
        float reach = closeRankingReach = distanceToCandidate + TerrainManager.CellSize * .25f;
        Vector2Int min = TerrainManager.WorldToCell(new Vector3(camPos.x - reach, 0f, camPos.z - reach));
        Vector2Int max = TerrainManager.WorldToCell(new Vector3(camPos.x + reach, 0f, camPos.z + reach));
        for (int x = min.x; x <= max.x; x++)
        {
            for (int z = min.y; z <= max.y; z++)
            {
                if (!buildingIdsByCell.TryGetValue(new Vector2Int(x, z), out HashSet<int> ids)) continue;
                foreach (int id in ids)
                {
                    if (!buildingDataCache.TryGetValue(id, out BuildingSummary data)) continue;
                    float[] cp = data.centerPointArray;
                    if (cp == null || cp.Length < 2) continue;
                    float dx = cp[0] - camPos.x, dz = cp[1] - camPos.z;
                    if (dx * dx + dz * dz > reach * reach) continue;
                    ResolveBuildingLodBase(data, cp, out DrawLod current, out float baseY);
                    if (EvaluateBuildingDrawLod(data, current, baseY, camPos, tanHalfFov, orthographic, false, out float distance) == DrawLod.Close && distance <= reach)
                        closeRanking.Add((distance, id));
                }
            }
        }
        closeRanking.Sort();
    }

    /// <summary>
    /// Entry point for the deferred generation queue. The latest request replaces earlier ones for the same ID.
    /// Always enqueue here (deferredRevision wakes the deferred generation worker).
    /// </summary>
    private void QueueDeferredDetail(int id, BuildingSummary data, bool isDynamic, DrawLod drawLod)
    {
        deferredDetailBuildings[id] = new DeferredDetailRequest { data = data, isDynamic = isDynamic, drawLod = drawLod };
        deferredRevision++;
    }

    internal bool HasPendingDetail(int id) =>
        deferredDetailBuildings.TryGetValue(id, out var request) && request.drawLod > DrawLod.Far;

    private void FinishDeferredDetail(int id)
    {
        // 生成待ちの間にカメラが離れると、遠景のまま同じ描画物を使うので再登録が起こらない。
        if (deferredDetailBuildings.Remove(id) && !detailedBuildingIds.Contains(id)
            && buildingObjectsCache.TryGetValue(id, out var shown) && shown != null
            && shown.TryGetComponent<FarBuildingMember>(out var member))
            FarBuildingBatcher.ResumeBatching(member);
    }

    /// <summary>描画範囲・投影と移動状態の変化を記録する。</summary>
    private LodViewState drawViewState;
    private bool isReevaluatingDrawLod;
    private Vector3 lastDrawLodPos;
    private int lastDrawLodVersion = -1;
    private int lastDrawLodLoadedRevision = -1;

    /// <summary>Snapshot of IDs for one reevaluation pass, avoiding dictionary enumeration across yields.</summary>
    private readonly List<int> drawLodScanIds = new List<int>();

    /// <summary>Whether render LOD reevaluation has finished for the current camera position, distance settings, and loaded cells.</summary>
    public bool IsDrawLodReadyForCapture(Camera cam) =>
        cam == null || loadedCells.Count == 0
        || (!isReevaluatingDrawLod
            && lastDrawLodVersion == LodCamera.Version
            && lastDrawLodLoadedRevision == loadedCellsRevision
            && (cam.transform.position - lastDrawLodPos).sqrMagnitude < 1f);

    /// <summary>
    /// Persistent worker reevaluating render LOD for buildings in loaded cells as the camera moves.
    /// 向きだけが変わったときも新たに視野に入った建物を拾う。
    /// Split scans by frame budget. Far boxes are cheap and generated immediately; enqueue Normal/Close detail requests for
    /// DetailGenerationWorker to generate within budget, prioritizing the view. Keep old objects until generation finishes.
    /// </summary>
    private IEnumerator DrawLodReevaluationWorker()
    {
        var watch = new System.Diagnostics.Stopwatch();
        while (true)
        {
            for (int i = 0; i < DrawLodConfig.REEVALUATE_INTERVAL_FRAMES; i++)
            {
                yield return null;
                if (AerialPhotoCapture.IsCapturing) break;
            }
            if (LodCamera.Fast || loadedCells.Count == 0) continue;
            Camera cam = Camera.main;
            if (cam == null) continue;
            int scanLoadedRevision = loadedCellsRevision;
            bool captureRescan = AerialPhotoCapture.IsCapturing && lastDrawLodLoadedRevision != scanLoadedRevision;
            if (!drawViewState.UpdateDetail(cam) && !captureRescan) continue;

            int scanVersion = LodCamera.Version;
            Vector3 camPos = cam.transform.position;
            Vector3 scanPos = camPos;
            bool aborted = false;
            isReevaluatingDrawLod = true;
            try
            {
                drawLodScanIds.Clear();
                foreach (var cell in loadedCells)
                    if (buildingIdsByCell.TryGetValue(cell, out HashSet<int> ids)) drawLodScanIds.AddRange(ids);
                RenderWorkScheduler.CountEvent("building.lodScanned", drawLodScanIds.Count);

                float tanHalfFov = DrawLodEvaluator.GetTanHalfFov(cam);
                bool ortho = cam.orthographic;
                float slice = PerformanceConfig.SliceBudgetMs;
                watch.Restart();
                for (int i = 0; i < drawLodScanIds.Count; i++)
                {
                    bool heavy = ReevaluateBuildingDrawLod(drawLodScanIds[i], camPos, tanHalfFov, ortho);
                    if ((heavy || (i & 31) == 31) && watch.Elapsed.TotalMilliseconds > slice)
                    {
                        yield return RenderWorkScheduler.Continue;
                        watch.Restart();
                        cam = Camera.main;
                        if (cam == null || LodCamera.Fast)
                        {
                            // Clear the recorded camera state so buildings not reached in this scan are picked up next time.
                            drawViewState = default;
                            aborted = true;
                            break;
                        }
                        camPos = cam.transform.position;
                        tanHalfFov = DrawLodEvaluator.GetTanHalfFov(cam);
                        ortho = cam.orthographic;
                        slice = PerformanceConfig.SliceBudgetMs;
                    }
                }
                drawLodScanIds.Clear();
            }
            finally
            {
                isReevaluatingDrawLod = false;
            }
            if (!aborted)
            {
                lastDrawLodPos = scanPos;
                lastDrawLodVersion = scanVersion;
                lastDrawLodLoadedRevision = scanLoadedRevision;
            }
        }
    }

    /// <summary>
    /// Reevaluate one building's render LOD. Return true if Far was generated or restored (for caller budget checks).
    /// Consume pending deferred requests here as boxes when Far suffices. Leave detail requests without objects to the worker.
    /// </summary>
    private bool ReevaluateBuildingDrawLod(int id, Vector3 camPos, float tanHalfFov, bool ortho)
    {
        if (!buildingDataCache.TryGetValue(id, out BuildingSummary data)) return false;
        if (!buildingCellById.TryGetValue(id, out Vector2Int cell) || !loadedCells.Contains(cell)) return false;
        bool hasObj = buildingObjectsCache.TryGetValue(id, out GameObject obj) && obj != null;
        bool pending = deferredDetailBuildings.ContainsKey(id);
        if (!hasObj && !pending) return false;
        if (hasObj && !obj.activeSelf) return false;

        DrawLodInfo info = hasObj ? obj.GetComponent<DrawLodInfo>() : null;
        DrawLod current = info != null ? info.drawLod : DrawLod.Far;
        float[] cp = data.centerPointArray;
        float baseY = hasObj ? obj.transform.position.y
            : (cp != null && cp.Length >= 2 ? Utils.GetGroundHeight(new Vector3(cp[0], 1000f, cp[1])) : 0f);
        DrawLod desired = EvaluateBuildingDrawLod(data, current, baseY, camPos, tanHalfFov, ortho, true, out _, keepOutside: !pending);
        if (desired == DrawLod.Far)
        {
            if (current == DrawLod.Far && !pending) return false;
            CreateFarBuildingObject(data);
            buildingVersionCache[id] = data.version;
            return true;
        }
        // A detailed object drawn before GraphicsConfig.DetailModels changed has the other shape and is rebuilt at the same LOD.
        bool shapeCurrent = info == null || info.farShape != GraphicsConfig.DetailModels;
        if (!hasObj || (desired == current && shapeCurrent)) return false;
        QueueDeferredDetail(id, data, GetCellLodTier(cell) == LodTier.Dynamic, desired);
        return false;
    }

    /// <summary>Offset (meters) lifting buildings slightly above the ground to avoid Z-fighting.</summary>
    private const float BuildingBaseLift = 0.01f;

    /// <summary>
    /// Determine building base height (world Y). Place land buildings at terrain elevation at their center, regardless of model_type
    /// (modular building foundations fill downhill gaps on slopes).
    ///
    /// Only water parcels (PARCEL_WATER) use parcel reference elevation (parcel.altitude = sea level).
    /// Terrain sampling returns the seabed (worldY&lt;0), which would submerge offshore wind turbines and similar structures.
    /// </summary>
    private float ResolveBuildingBaseHeight(ParcelSummary parcel, float cx, float cz)
    {
        using var scope = baseHeightMarker.Auto();
        if (parcel == null)
        {
            parcel = ResolveParcelBelowSeaLevel(cx, cz);
        }
        float ground = parcel != null && parcel.parcel_type == Constants.PARCEL_WATER
            ? parcel.altitude
            : Utils.GetGroundHeight(new Vector3(cx, 1000f, cz));
        return ground + BuildingBaseLift;
    }

    /// <summary>
    /// For buildings with no identifiable site and terrain elevation below sea level, find the parcel containing the center point
    /// by coordinates. Even if the parcel ID is unset or missing from the parcel cache,
    /// place offshore structures at parcel reference elevation to prevent sinking to the seabed.
    /// Perform this lookup only below sea level to avoid unnecessary work for land buildings.
    /// </summary>
    private ParcelSummary ResolveParcelBelowSeaLevel(float cx, float cz)
    {
        if (Utils.GetGroundHeight(new Vector3(cx, 1000f, cz)) >= 0f)
        {
            return null;
        }
        ParcelManager parcelManager = GetParcelManager();
        if (parcelManager == null)
        {
            return null;
        }
        int parcelId = parcelManager.GetParcelIdAtPoint(new Vector3(cx, 0f, cz));
        return parcelId > 0 ? parcelManager.GetParcelSummary(parcelId) : null;
    }

    /// <summary>
    /// Cached ParcelManager referenced by UpdateBuildingHeight.
    /// Retained to avoid calling FindAnyObjectByType per building
    /// when processing many buildings for terrain alignment.
    /// </summary>
    private ParcelManager cachedParcelManager;

    private ParcelManager GetParcelManager()
    {
        if (cachedParcelManager == null)
        {
            cachedParcelManager = UnityEngine.Object.FindAnyObjectByType<ParcelManager>();
        }
        return cachedParcelManager;
    }

    private void UpdateBuildingHeight(GameObject buildingGO)
    {
        var idInfo = buildingGO.GetComponent<ObjectIdInfo>();
        if (idInfo != null && buildingDataCache.TryGetValue(idInfo.id, out BuildingSummary buildingData))
        {
            ParcelSummary parcel = null;
            if (buildingData.parcel_id > 0)
            {
                ParcelManager parcelManager = GetParcelManager();
                if (parcelManager != null)
                {
                    parcel = parcelManager.GetParcelSummary(buildingData.parcel_id);
                }
            }

            float[] cp = buildingData.centerPointArray;
            float cx = cp != null && cp.Length >= 2 ? cp[0] : buildingGO.transform.position.x;
            float cz = cp != null && cp.Length >= 2 ? cp[1] : buildingGO.transform.position.z;

            var terrain = Utils.CachedTerrainManager;
            if (terrain != null && !terrain.HasSurfaceTile(TerrainManager.WorldToCell(new Vector3(cx, 0f, cz)))) return;
            float buildingBaseHeight = ResolveBuildingBaseHeight(parcel, cx, cz);
            buildingGO.transform.position = new Vector3(cx, buildingBaseHeight, cz);
        }
        else
        {
            Vector3 p = buildingGO.transform.position;
            float groundHeight = Utils.GetGroundHeight(new Vector3(p.x, 1000f, p.z));
            buildingGO.transform.position = new Vector3(p.x, groundHeight + BuildingBaseLift, p.z);
        }
        // Distant combined batches and instanced scatter parts do not detect position changes themselves, so notify them from the code moving the object.
        FarBuildingMember.RefreshObject(buildingGO);
        InstancedPartMember.RefreshObject(buildingGO);
    }

    /// <summary>
    /// Register a building in the cell reverse index. shown indicates registration with a visible object; if true,
    /// record the cell in cellsWithShownObjects. Use false for data-only registration (deferred or unloaded cells).
    /// </summary>
    private void RegisterBuildingCell(int buildingId, Vector3 position, bool shown = true)
    {
        Vector2Int cell = TerrainManager.WorldToCell(position);
        if (shown) cellsWithShownObjects.Add(cell);
        if (buildingCellById.TryGetValue(buildingId, out Vector2Int previousCell) && previousCell != cell)
        {
            RemoveBuildingFromCellLookup(buildingId, previousCell);
        }

        if (!buildingIdsByCell.TryGetValue(cell, out HashSet<int> ids))
        {
            ids = new HashSet<int>();
            buildingIdsByCell[cell] = ids;
        }

        ids.Add(buildingId);
        buildingCellById[buildingId] = cell;
    }

    private void UnregisterBuildingCell(int buildingId)
    {
        if (!buildingCellById.TryGetValue(buildingId, out Vector2Int cell)) return;
        RemoveBuildingFromCellLookup(buildingId, cell);
        buildingCellById.Remove(buildingId);
    }

    private void RemoveBuildingFromCellLookup(int buildingId, Vector2Int cell)
    {
        if (!buildingIdsByCell.TryGetValue(cell, out HashSet<int> ids)) return;
        ids.Remove(buildingId);
        if (ids.Count == 0) buildingIdsByCell.Remove(cell);
    }

    // Query memory usage through Unity APIs when parking on the main thread, not during construction.
    private readonly RenderObjectCache lodCache = new RenderObjectCache(() => PerformanceConfig.BuildingCacheBytes);

    // ================================================================
    // Reuse key
    // ================================================================

    /// <summary>
    /// Geometry revision for buildings whose appearance changes without a data version change (depots following terminal positions). Include it in reuse keys to reject cached old geometry.
    /// Use a global sequence so revisions never collide with previously issued values even after records are cleared.
    /// </summary>
    private readonly Dictionary<int, int> buildingGeometryRevisions = new Dictionary<int, int>();
    private int buildingGeometryRevisionCounter;

    /// <summary>64-bit reuse key hash. Mix FNV-1a by word, then apply splitmix64 scrambling.</summary>
    private struct RenderKeyHasher
    {
        private const ulong NullMarker = 0x9E3779B97F4A7C15UL;
        private ulong h;

        public static RenderKeyHasher Create() => new RenderKeyHasher { h = 14695981039346656037UL };

        public void Add(ulong v) { h ^= v; h *= 1099511628211UL; }
        public void Add(int v) => Add((ulong)(uint)v);
        public void Add(bool v) => Add(v ? 1UL : 0UL);
        public void Add(float v) => Add(BitConverter.SingleToInt32Bits(v));
        public void Add(double v) => Add((ulong)BitConverter.DoubleToInt64Bits(v));
        public void Add(int? v) { Add(v.HasValue); if (v.HasValue) Add(v.Value); }
        public void Add(float? v) { Add(v.HasValue); if (v.HasValue) Add(v.Value); }

        public void Add(string s)
        {
            if (s == null) { Add(NullMarker); return; }
            Add(s.Length);
            for (int i = 0; i < s.Length; i++) Add((int)s[i]);
        }

        public void Add(float[] values)
        {
            if (values == null) { Add(NullMarker); return; }
            Add(values.Length);
            for (int i = 0; i < values.Length; i++) Add(values[i]);
        }

        public void Add(float[][] points)
        {
            if (points == null) { Add(NullMarker); return; }
            Add(points.Length);
            for (int i = 0; i < points.Length; i++) Add(points[i]);
        }

        /// <summary>Untyped value. Compare numeric values as double regardless of type; compare nonnumeric values as strings.</summary>
        public void AddValue(object value)
        {
            if (value is Newtonsoft.Json.Linq.JValue token) value = token.Value;
            if (value == null) { Add(NullMarker); return; }
            if (value is string text) { Add(text); return; }
            if (value is IConvertible convertible && TryToDouble(convertible, out double number)) { Add(number); return; }
            Add(value.ToString());
        }

        private static bool TryToDouble(IConvertible value, out double number)
        {
            try
            {
                number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception)
            {
                number = 0;
                return false;
            }
        }

        public ulong Finish()
        {
            ulong z = h + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>
    /// Hash (hexadecimal) of fields determining building appearance. Add any new appearance-affecting fields here too.
    /// BuildingSummary is immutable after reception, so compute only once per instance.
    /// </summary>
    private static readonly ConditionalWeakTable<BuildingSummary, string> buildingShapeKeys = new ConditionalWeakTable<BuildingSummary, string>();
    private static readonly ConditionalWeakTable<BuildingSummary, string>.CreateValueCallback createBuildingShapeKey = d => HashBuildingShape(d).ToString("x16");

    private static ulong HashBuildingShape(BuildingSummary d)
    {
        var hasher = RenderKeyHasher.Create();
        hasher.Add(d.agent_id);
        hasher.Add(d.variant);
        hasher.Add(d.bd_type);
        hasher.Add(d.floors);
        hasher.Add(d.status);
        hasher.Add(d.public_facility);
        hasher.Add(d.under_maintenance == true);
        hasher.Add(d.polygonArray);
        hasher.Add(d.centerPointArray);
        hasher.Add(d.berthLineArray);
        hasher.Add(d.fringePolygonArray);
        hasher.Add(d.visual_variant);
        hasher.Add(d.visual_variant2);
        hasher.Add(d.visual_variant3);
        hasher.Add(d.color1);
        hasher.Add(d.color2);
        if (d.sub_buildings == null) hasher.Add(-1);
        else
        {
            hasher.Add(d.sub_buildings.Count);
            foreach (SubBuildingPlacement sub in d.sub_buildings)
            {
                hasher.Add(sub != null);
                if (sub == null) continue;
                hasher.Add(sub.subbuilding_id);
                hasher.Add(sub.model_prefix);
                hasher.Add(sub.position);
                hasher.Add(sub.rotation);
                hasher.Add(sub.floors);
                hasher.Add(sub.height_per_floor);
            }
        }
        hasher.Add(d.infra_node_id);
        hasher.Add(d.depot_node_id);
        return hasher.Finish();
    }

    /// <summary>
    /// Key fragment for parcel fields affecting building appearance (polygon, reference elevation, and the site-grading strip), and the polygon bounding rectangle.
    /// Exclude fields unrelated to versions (land price, road access, etc.), or every parcel refetch would rebuild the building.
    /// </summary>
    private sealed class ParcelKeyPart
    {
        public string token;
        public Rect bounds;
        public bool hasBounds;
    }

    private static readonly ConditionalWeakTable<ParcelSummary, ParcelKeyPart> parcelKeyParts = new ConditionalWeakTable<ParcelSummary, ParcelKeyPart>();
    private static readonly ConditionalWeakTable<ParcelSummary, ParcelKeyPart>.CreateValueCallback createParcelKeyPart = CreateParcelKeyPart;

    private static ParcelKeyPart CreateParcelKeyPart(ParcelSummary parcel)
    {
        float[][] polygon = parcel.GetPolygonArray();
        var hasher = RenderKeyHasher.Create();
        hasher.Add(polygon);
        hasher.Add(parcel.altitude);
        hasher.Add(parcel.site_strip_width);
        if (parcel.flush_edge_index != null) foreach (object index in parcel.flush_edge_index) hasher.AddValue(index);
        var part = new ParcelKeyPart { token = parcel.parcel_id.ToString(CultureInfo.InvariantCulture) + "/" + hasher.Finish().ToString("x16") };
        if (polygon == null) return part;
        foreach (float[] point in polygon)
        {
            if (point == null || point.Length < 2) continue;
            if (!part.hasBounds) part.bounds = new Rect(point[0], point[1], 0f, 0f);
            else
            {
                part.bounds.xMin = Mathf.Min(part.bounds.xMin, point[0]); part.bounds.xMax = Mathf.Max(part.bounds.xMax, point[0]);
                part.bounds.yMin = Mathf.Min(part.bounds.yMin, point[1]); part.bounds.yMax = Mathf.Max(part.bounds.yMax, point[1]);
            }
            part.hasBounds = true;
        }
        return part;
    }

    private static ParcelKeyPart GetParcelKeyPart(ParcelSummary parcel) => parcelKeyParts.GetValue(parcel, createParcelKeyPart);

    /// <summary>
    /// Render object reuse key. Distinguishes geometry, appearance, status, what a construction or demolition site stands (not its progress), sub-buildings, parcel, geometry revision, render LOD,
    /// underlying terrain revision, reclaimed land revision (port detail only), and siding track spacing and nearby link (depots only); version-only changes leave it unchanged.
    /// Identical data always produces the same key (tests calculate and compare keys externally).
    /// Mix in <see cref="ReclaimedLandStore.ContentVersion"/> for port detail because quay geometry and placement depend on whether the parcel faces a reclaimed land quay.
    /// Far ports and non-port buildings do not depend on reclaimed land, so use "-" (avoiding rebuilds on each reclamation).
    /// Depot sidings switch between single and double track according to the track count connecting to the terminal, and draw the link to a nearby path.
    /// </summary>
    private string BuildingRenderKey(BuildingSummary data, DrawLod lod)
    {
        ParcelSummary parcel = GetParcelManager()?.GetParcelSummary(data.parcel_id);
        var terrain = Utils.CachedTerrainManager;
        int modelType = BuildingMeshBuilder.GetModelType(data);
        string surface = !FollowsTerrain(lod, modelType, data) ? "-" : terrain != null ? terrain.GetContentStamp(GetBuildingTerrainBounds(data, parcel)) : "none";
        buildingGeometryRevisions.TryGetValue(data.agent_id, out int revision);
        string reclaimed = modelType == Constants.MODEL_PORT || OpenSpaceLayout.IsWatersideModel(modelType)
            ? ReclaimedLandStore.ContentVersion.ToString(CultureInfo.InvariantCulture) : "-";
        string yardLead = modelType == Constants.MODEL_RAIL_YARD
            ? RailYardBuildingMeshBuilder.ResolveLeadKey(data) : "-";
        return string.Concat(new[]
        {
            data.agent_id.ToString(CultureInfo.InvariantCulture), ":", buildingShapeKeys.GetValue(data, createBuildingShapeKey), ":",
            revision.ToString(CultureInfo.InvariantCulture), ":", parcel != null ? GetParcelKeyPart(parcel).token : "-", ":",
            ((int)lod).ToString(CultureInfo.InvariantCulture), ":", surface, ":", reclaimed, ":", yardLead, ":", BuildingMeshBuilder.SiteKey(data, lod),
            BuildingWindowLights.BeaconRoofHeight(data) >= CityInfoStore.ObstructionLightHeight ? ":beacons" : "",
            lod != DrawLod.Far && GraphicsConfig.DetailModels && FireEffectManager.IsBlazing(data.agent_id) ? ":fire" : "",
            lod != DrawLod.Far && !GraphicsConfig.DetailModels ? ":far" : "",
            data.agent_id == interiorBuildingId ? FormattableString.Invariant($":opening:{interiorRight:R}:{interiorOpening:R}:{interiorForward:R}:{interiorBack:R}") : "",
            openGroundFloors.Contains(data.agent_id) ? ":ground" : "",
        });
    }

    /// <summary>
    /// 建設中は完成時の形式にかかわらず遠景でも敷地に土を敷くので、中心以外の地形が変わっても作り直す。
    /// </summary>
    private static bool FollowsTerrain(DrawLod lod, int modelType, BuildingSummary data) => lod != DrawLod.Far
        || data.status == Constants.STATUS_CONSTRUCTING || modelType == Constants.MODEL_PORT || BuildingMeshBuilder.HasGroundSite(modelType);

    /// <summary>Keep objects generated using overview grounding separate from geometry built with complete terrain.</summary>
    private string BuildingGenerationKey(BuildingSummary data, DrawLod lod, string key)
    {
        var terrain = Utils.CachedTerrainManager;
        if (terrain == null || !FollowsTerrain(lod, BuildingMeshBuilder.GetModelType(data), data)) return key;
        Rect bounds = GetBuildingTerrainBounds(data, GetParcelManager()?.GetParcelSummary(data.parcel_id));
        return terrain.HasCurrentSurface(bounds) ? key : key + ":sampling:" + terrain.GetTerrainSignature(bounds).ToString(CultureInfo.InvariantCulture);
    }

    private bool RestoreBuildingLod(BuildingSummary data, DrawLod lod, string key, bool reportMiss = true)
    {
        using var scope = restoreLodMarker.Auto();
        buildingObjectsCache.TryGetValue(data.agent_id, out GameObject old);
        var identity = old != null ? old.GetComponent<RenderCacheIdentity>() : null;
        string sampledKey = BuildingGenerationKey(data, lod, key);
        GameObject ready = identity != null && (identity.key == key || identity.key == sampledKey) ? old : lodCache.Take(key);
        if (ready == null && sampledKey != key) ready = lodCache.Take(sampledKey);
        if (ready == null)
        {
            if (reportMiss) RenderWorkScheduler.CountEvent("building.buildRequested");
            return false;
        }
        RenderWorkScheduler.CountEvent(ready == old ? "building.reuseActive" : "building.reuseCached");
        if (ready != old)
        {
            DrawLodStats.OnDrawLodChanged(DrawLodStats.Category.Building,
                old != null ? DrawLodInfo.GetDrawLod(old, DrawLod.Normal) : (DrawLod?)null, lod);
        }
        // 形状を再利用できても、耐久度などの表示値は新しいサマリーに合わせる。
        RegisterBuildingDataToCache(data);
        if (ready.TryGetComponent<VisualBuildingStats>(out var stats)) stats.InitFrom(data);
        ready.SetActive(true);
        if (ready != old) BuildingPresentation.Replace(ready, old, lodCache);
        // The hidden set may change while parked or before reuse; resolve the filter again as during generation.
        ObjectVisibilityFilter.ApplyToObject(ready, InputObjectType.BUILDING, data.agent_id);
        int mode = VisualModeHandler.Instance?.GetMode(InputObjectType.BUILDING) ?? VisualMode.MODE_NORMAL;
        if (VisualModeBuilding.IsColorMode(mode) || VisualModeBuilding.FadeForRoads(mode))
            ready.GetComponent<IVisualModeHandler>()?.ApplyVisualMode(mode);
        FarBuildingMember.RefreshObject(ready);
        buildingObjectsCache[data.agent_id] = ready;
        // Retain the completed grounding position instead of moving to coarse overview heights before terrain returns.
        var terrain = Utils.CachedTerrainManager;
        if (terrain == null || terrain.HasSurfaceTile(TerrainManager.WorldToCell(ready.transform.position))) UpdateBuildingHeight(ready);
        RecordBuildingTerrainSignature(data);
        RegisterBuildingCell(data.agent_id, ready.transform.position);
        if (lod == DrawLod.Far) detailedBuildingIds.Remove(data.agent_id);
        else MarkBuildingDetailed(data.agent_id);
        FinishDeferredDetail(data.agent_id);
        buildingVersionCache[data.agent_id] = data.version;
        return true;
    }

    internal void CreateFarBuildingObject(BuildingSummary buildingData)
    {
        using var scope = createFarMarker.Auto();
        string renderKey = BuildingRenderKey(buildingData, DrawLod.Far);
        if (RestoreBuildingLod(buildingData, DrawLod.Far, renderKey)) return;
        renderKey = BuildingGenerationKey(buildingData, DrawLod.Far, renderKey);
        GameObject oldBuilding = null;
        if (buildingObjectsCache.TryGetValue(buildingData.agent_id, out GameObject existing))
        {
            if (existing != null)
            {
                var existingIdInfo = existing.GetComponent<ObjectIdInfo>();
                int currentStatus = existingIdInfo != null ? existingIdInfo.status : 0;
                bool existingIsFar = existingIdInfo != null && existingIdInfo.isFarObject;
                // Reuse from the pool if the existing object is Far LOD and its status matches
                if (currentStatus == buildingData.status && existingIsFar && existing.GetComponent<RenderCacheIdentity>()?.key == renderKey)
                {
                    if (!existing.activeSelf)
                        existing.SetActive(true);
                    ObjectVisibilityFilter.ApplyToObject(existing, InputObjectType.BUILDING, buildingData.agent_id);
                    FarBuildingMember.RefreshObject(existing);
                    RegisterBuildingDataToCache(buildingData);
                    UpdateBuildingHeight(existing);
                    RecordBuildingTerrainSignature(buildingData);
                    RegisterBuildingCell(buildingData.agent_id, existing.transform.position);
                    // The tier is now Far, so invalidate any remaining deferred detail request.
                    FinishDeferredDetail(buildingData.agent_id);
                    return;
                }
                oldBuilding = existing;
            }
            else
            {
                buildingObjectsCache.Remove(buildingData.agent_id);
            }
        }

        RegisterBuildingDataToCache(buildingData);

        int status = buildingData.status;
        GameObject buildingGO = new GameObject($"{BUILDING_PREFIX}{buildingData.agent_id}");
        var idInfo = buildingGO.AddComponent<ObjectIdInfo>();
        idInfo.id = buildingData.agent_id;
        idInfo.status = status;
        idInfo.isFarObject = true;
        Transform container = GetContainer("Buildings");
        if (container != null) buildingGO.transform.SetParent(container);

        buildingGO.tag = BUILDING_TAG;

        MeshFilter mf = buildingGO.AddComponent<MeshFilter>();
        MeshRenderer mr = buildingGO.AddComponent<MeshRenderer>();

        // Distant rendering stretches the Far model to the outline or uses a box (GenerateFarBuilding). Do not run full-detail assembly.
        // Buildings with fill parts keep their assembly instead, and their scatter and fill parts go to instanced rendering as for details.
        var farWatch = System.Diagnostics.Stopwatch.StartNew();
        BuildingMeshResult meshResult = GenerateOpen(buildingData, false, DrawLod.Far, false, out bool groundOpen);
        if (buildingData.agent_id == interiorBuildingId)
            BuildingMeshBuilder.OpenInteriorView(meshResult?.Mesh, interiorRight, interiorOpening, interiorForward, interiorBack);
        BuildingWindowLights.Prepare(meshResult, buildingData, true);
        // Far GameObjects have no colliders, so release the generated collider mesh here.
        if (meshResult?.ColliderMesh != null && meshResult.ColliderMesh != meshResult.Mesh)
            MeshBakeService.Release(meshResult.ColliderMesh);
        var renderIdentity = buildingGO.AddComponent<RenderCacheIdentity>();
        renderIdentity.key = renderKey;
        renderIdentity.mesh = meshResult?.Mesh;
        renderIdentity.groundOpen = groundOpen;
        DrawLodStats.AddGenerationMs(DrawLodStats.Category.Building, farWatch.Elapsed.TotalMilliseconds);
        if (meshResult?.Mesh != null)
        {
            mf.mesh = meshResult.Mesh;
        }

        mr.sharedMaterials = GetSharedDepthOffsetMaterials(meshResult?.Materials) ?? new[] { GetFarBuildingMaterial() };
        if (status == Constants.STATUS_SCHEDULED_CONSTRUCTION || status == Constants.STATUS_PENDING)
        {
            var plannedMat = VisualModeObject.BuildingPlanMaterial(status, buildingData.suburb_block_id > 0);
            if (plannedMat != null)
            {
                int subCount = Mathf.Max(1, meshResult?.Mesh != null ? meshResult.Mesh.subMeshCount : 1);
                var plannedMats = new Material[subCount];
                for (int i = 0; i < subCount; i++) plannedMats[i] = plannedMat;
                mr.sharedMaterials = plannedMats;
            }
        }
        DrawLodInfo.Ensure(buildingGO).drawLod = DrawLod.Far;

        // Far LOD buildings have no VisualModeObject (FarBuildingBatcher combines outline meshes),
        // so hide them by directly disabling MeshRenderer. FarBuildingMember is attached
        // after this, so its initial enabled state determines inclusion in the combined batch.
        // Later visibility changes must notify the combined batch through FarBuildingMember.RefreshObject.
        ObjectVisibilityFilter.ApplyToObject(buildingGO, InputObjectType.BUILDING, buildingData.agent_id);

        float[] cp = buildingData.centerPointArray;
        if (cp != null && cp.Length >= 2)
        {
            float cx = cp[0];
            float cz = cp[1];
            ParcelSummary parcel = null;
            if (buildingData.parcel_id > 0)
            {
                ParcelManager parcelManager = GetParcelManager();
                if (parcelManager != null)
                {
                    parcel = parcelManager.GetParcelSummary(buildingData.parcel_id);
                }
            }

            float buildingBaseHeight = ResolveBuildingBaseHeight(parcel, cx, cz);
            buildingGO.transform.position = new Vector3(cx, buildingBaseHeight, cz);
            RecordBuildingTerrainSignature(buildingData);
            RegisterBuildingCell(buildingData.agent_id, buildingGO.transform.position);
        }

        if (meshResult?.Mesh != null) buildingGO.AddComponent<FarBuildingMember>().Configure(mr, meshResult.Mesh, this);
        buildingGO.AddComponent<UndergroundGhostObject>();
        InstancedPartMember.Add(buildingGO, meshResult?.Scatter);

        // Update the dictionary to the new object immediately.
        // This prevents duplicate objects if the same ID is redrawn again shortly afterward.
        buildingObjectsCache[buildingData.agent_id] = buildingGO;
        DrawLodStats.OnDrawLodChanged(DrawLodStats.Category.Building,
            oldBuilding != null ? DrawLodInfo.GetDrawLod(oldBuilding, DrawLod.Normal) : (DrawLod?)null, DrawLod.Far);

        // Now that the building is Far (a box), remove it from detail LRU bookkeeping and deferred requests.
        detailedBuildingIds.Remove(buildingData.agent_id);
        buildingLastVisibleFrame.Remove(buildingData.agent_id);
        FinishDeferredDetail(buildingData.agent_id);

        BuildingPresentation.Replace(buildingGO, oldBuilding, lodCache);
    }

    /// <summary>Add IDs of buildings displaying actual objects (Far, Normal, or Close) to result, for exclusion from the citywide overview.</summary>
    public void CollectShownBuildingIds(HashSet<int> result)
    {
        foreach (var pair in buildingObjectsCache)
            if (pair.Value != null && pair.Value.activeInHierarchy) result.Add(pair.Key);
    }

    /// <summary>Add IDs of buildings with a detailed object (Normal or Close) to result.</summary>
    internal void CollectDetailedBuildingIds(List<int> result) => result.AddRange(detailedBuildingIds);

    public GameObject GetBuildingObject(int buildingId)
    {
        if (buildingObjectsCache.TryGetValue(buildingId, out GameObject obj))
        {
            return obj;
        }
        return null;
    }

    // 火災通知は建物の版と独立して届く。表示用の頂点は転送後に手放すため、表示済みの棟も
    // 通常の生成キューで窓の位置を取り出す。予約済みの接写への切り替えはそのまま使える。
    internal void RequestFireWindows(int id)
    {
        if (!GraphicsConfig.DetailModels || deferredDetailBuildings.ContainsKey(id)
            || !buildingDataCache.TryGetValue(id, out var data)) return;
        var lod = DrawLodInfo.GetDrawLod(GetBuildingObject(id), DrawLod.Far);
        if (lod != DrawLod.Far) QueueDeferredDetail(id, data, IsBuildingInDynamicCell(data), lod);
    }

    // 入退室時は表示中の棟だけを切り替え、
    // 後から届く棟や別のLODにも同じ条件を生成・復元時に適用する。
    internal void SetInteriorOpening(int? buildingId, Vector3 right = default, Rect opening = default, Vector3 forward = default, float back = 0f)
    {
        if (interiorBuildingId == buildingId && (!buildingId.HasValue ||
            (interiorRight == right && interiorOpening == opening && interiorForward == forward && interiorBack == back))) return;
        int? previous = interiorBuildingId;
        interiorBuildingId = buildingId;
        interiorRight = right;
        interiorOpening = opening;
        interiorForward = forward;
        interiorBack = back;
        if (previous != buildingId) Refresh(previous);
        Refresh(buildingId);

        void Refresh(int? id)
        {
            if (!id.HasValue || !buildingDataCache.TryGetValue(id.Value, out var data)) return;
            var shown = GetBuildingObject(id.Value);
            if (shown == null || !shown.activeSelf) return;
            // 同じLODでの差し替えで、地形待ちや接写への切り替え予約を消さない。
            bool pending = deferredDetailBuildings.TryGetValue(id.Value, out var request);
            DrawLod lod = DrawLodInfo.GetDrawLod(shown, DrawLod.Normal);
            if (lod == DrawLod.Far) CreateFarBuildingObject(data);
            else CreateOrUpdateBuildingObject(data, IsBuildingInDynamicCell(data), drawLod: lod);
            if (pending) QueueDeferredDetail(id.Value, data, request.isDynamic, request.drawLod);
        }
    }

    private readonly HashSet<int> openGroundFloors = new HashSet<int>();

    /// <summary>1階の正面を抜いた形で描くかを切り替える。抜いた所には GroundFloorManager が店・工場・住まいの1階を置く。作り直しは通常の生成キューで行い、それまで今の描画物を残す。</summary>
    internal void SetGroundFloorOpen(int id, bool open)
    {
        if (open ? !openGroundFloors.Add(id) : !openGroundFloors.Remove(id)) return;
        var shown = GetBuildingObject(id);
        if (shown == null || deferredDetailBuildings.ContainsKey(id) || !buildingDataCache.TryGetValue(id, out var data)) return;
        QueueDeferredDetail(id, data, IsBuildingInDynamicCell(data), DrawLodInfo.GetDrawLod(shown, DrawLod.Normal));
    }

    /// <summary>建物のメッシュを作る。1階の正面を抜く建物は、目線の高さの形に任せる玄関と壁を省く。</summary>
    private BuildingMeshResult GenerateOpen(BuildingSummary data, bool isDynamic, DrawLod drawLod, bool animate, out bool open)
    {
        var site = openGroundFloors.Contains(data.agent_id) ? GroundFloorSite.Create(data) : null;
        ModularBuildingMeshBuilder.OmitEntrance = site != null && site.ReplacesEntrance;
        try
        {
            var result = new BuildingMeshBuilder().Generate(data, isDynamic, drawLod, separateExterior: true, animate: animate);
            open = site != null && result?.Mesh != null;
            if (open) site.Open(result.Mesh);
            return result;
        }
        finally { ModularBuildingMeshBuilder.OmitEntrance = false; }
    }

    public List<BuildingSummary> GetAllBuildings()
    {
        return buildingDataCache.Values.ToList();
    }

    /// <summary>
    /// Collect building IDs registered in cells overlapping the specified world XZ rectangle.
    /// Used to narrow nearby building candidates without scanning everything, such as local interference estimates during path placement
    /// (O(cell count) spatial filtering through buildingIdsByCell).
    /// </summary>
    public HashSet<int> QueryBuildingIdsInBounds(float minX, float minZ, float maxX, float maxZ)
    {
        var result = new HashSet<int>();
        TerrainManager.WorldRectToCellRange(minX, minZ, maxX, maxZ, out Vector2Int minCell, out Vector2Int maxCell);
        for (int cx = minCell.x; cx <= maxCell.x; cx++)
        {
            for (int cz = minCell.y; cz <= maxCell.y; cz++)
            {
                if (buildingIdsByCell.TryGetValue(new Vector2Int(cx, cz), out HashSet<int> ids))
                {
                    foreach (int id in ids) result.Add(id);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Get cached building data for the specified ID.
    /// Loaded with the multi_agent schema (including visual_variant), so
    /// used to read appearance variants, for example when initializing BuildingPlanManager edit mode.
    /// Return null if absent from the cache (such as cells not loaded yet).
    /// </summary>
    public BuildingSummary GetBuildingSummary(int buildingId)
    {
        if (buildingDataCache.TryGetValue(buildingId, out BuildingSummary data))
        {
            return data;
        }
        return null;
    }

    /// <summary>
    /// Reapply the per-object display filter (ObjectVisibilityFilter) to generated buildings.
    /// Called when the hidden set changes. Unloaded buildings resolve the filter themselves during generation and are excluded.
    /// </summary>
    public void RefreshVisibilityFilter()
    {
        foreach (var pair in buildingObjectsCache)
        {
            ObjectVisibilityFilter.ApplyToObject(pair.Value, InputObjectType.BUILDING, pair.Key);
            FarBuildingMember.RefreshObject(pair.Value);
        }
    }

    /// <summary>
    /// Synchronize construction sound site registration with building data. Register center points only during construction or demolition; unregister otherwise.
    /// Pass backend coordinates (without FloatingOrigin offsets).
    /// </summary>
    private static void SyncConstructionSound(BuildingSummary data)
    {
        bool site = data.status == Constants.STATUS_CONSTRUCTING || data.status == Constants.STATUS_DEMOLISHING;
        float[] cp = data.centerPointArray;
        if (!site || cp == null || cp.Length < 2)
        {
            ConstructionAmbience.Unregister(ConstructionAmbience.Kind.Building, data.agent_id);
            return;
        }
        float y = Utils.GetGroundHeight(new Vector3(cp[0], 1000f, cp[1]));
        ConstructionAmbience.Register(ConstructionAmbience.Kind.Building, data.agent_id, new[] { new Vector3(cp[0], y, cp[1]) });
    }

    /// <summary>
    /// Register building data in the cache and synchronize the terminal node reverse indices
    /// (buildingIdByInfraNodeId / buildingIdByDepotNodeId). Direct assignment to buildingDataCache is prohibited;
    /// always use this method to preserve reverse index consistency.
    /// </summary>
    private void RegisterBuildingDataToCache(BuildingSummary buildingData)
    {
        // Remove old reverse entries if the previous data referenced different terminal nodes or parcels
        // (normally immutable for a facility, but synchronize defensively)
        if (buildingDataCache.TryGetValue(buildingData.agent_id, out BuildingSummary oldData))
        {
            if (oldData.infra_node_id > 0 && oldData.infra_node_id != buildingData.infra_node_id)
            {
                buildingIdByInfraNodeId.Remove(oldData.infra_node_id);
            }
            if (oldData.depot_node_id > 0 && oldData.depot_node_id != buildingData.depot_node_id)
            {
                buildingIdByDepotNodeId.Remove(oldData.depot_node_id);
            }
            if (oldData.parcel_id > 0 && oldData.parcel_id != buildingData.parcel_id
                && buildingIdsByParcel.TryGetValue(oldData.parcel_id, out HashSet<int> oldByParcel))
            {
                oldByParcel.Remove(buildingData.agent_id);
                if (oldByParcel.Count == 0) buildingIdsByParcel.Remove(oldData.parcel_id);
            }
        }

        buildingDataCache[buildingData.agent_id] = buildingData;
        BuildingRoadAccessIndex.Register(buildingData);
        buildingDimensions.Remove(buildingData.agent_id);
        SyncConstructionSound(buildingData);

        int modelType = BuildingMeshBuilder.GetModelType(buildingData);
        if (modelType == Constants.MODEL_PORT || OpenSpaceLayout.IsWatersideModel(modelType) || buildingData.variant == OpenSpaceLayout.ResortHotel)
            coastalBuildingIds.Add(buildingData.agent_id);
        else coastalBuildingIds.Remove(buildingData.agent_id);

        if (buildingData.infra_node_id > 0)
        {
            buildingIdByInfraNodeId[buildingData.infra_node_id] = buildingData.agent_id;
        }
        if (buildingData.depot_node_id > 0)
        {
            buildingIdByDepotNodeId[buildingData.depot_node_id] = buildingData.agent_id;
        }

        if (buildingData.parcel_id > 0)
        {
            if (!buildingIdsByParcel.TryGetValue(buildingData.parcel_id, out HashSet<int> byParcel))
            {
                byParcel = new HashSet<int>();
                buildingIdsByParcel[buildingData.parcel_id] = byParcel;
            }
            byParcel.Add(buildingData.agent_id);
        }
    }

    /// <summary>
    /// Return the set of building agent_ids on the specified parcel.
    /// General reverse lookup finding buildings on a parcel without scanning all buildings.
    /// Return an empty set if none match.
    /// </summary>
    public IReadOnlyCollection<int> GetBuildingIdsByParcel(int parcelId)
    {
        if (parcelId > 0 && buildingIdsByParcel.TryGetValue(parcelId, out HashSet<int> ids))
        {
            return ids;
        }
        return System.Array.Empty<int>();
    }

    /// <summary>
    /// Find owner facility building data by infrastructure terminal node ID (agents.infra_node_id).
    /// The node API uses one-way references without exposing the owner facility, so terminal identification
    /// uses this method (for infrastructure path snapping, terminal markers, and network compatibility checks).
    /// Return false if the facility is not loaded (outside the bbox).
    /// </summary>
    public bool TryGetInfraTerminalOwner(int nodeId, out BuildingSummary building)
    {
        building = null;
        if (nodeId <= 0) return false;
        return buildingIdByInfraNodeId.TryGetValue(nodeId, out int agentId)
            && buildingDataCache.TryGetValue(agentId, out building)
            && building != null;
    }

    /// <summary>
    /// Whether this is a depot terminal node (agents.depot_node_id). False if the facility is not loaded.
    /// </summary>
    public bool IsDepotTerminalNode(int nodeId)
    {
        return nodeId > 0 && buildingIdByDepotNodeId.ContainsKey(nodeId);
    }

    /// <summary>Depot terminal node IDs of loaded facilities, copied because rebuilding may change the index.</summary>
    public List<int> GetDepotTerminalNodeIds()
    {
        return new List<int>(buildingIdByDepotNodeId.Keys);
    }

    /// <summary>
    /// Called after terminal node movement is committed (PATCH /nodes/{id} succeeds).
    /// Depots (MODEL_RAIL_YARD) build internal tracks from the terminal position,
    /// so their appearance depends on the node position even without a version change. Find the owner
    /// through the reverse index and regenerate its mesh at the new terminal position. Other model_type values
    /// do nothing because terminal positions do not affect their appearance.
    /// </summary>
    public void OnTerminalNodeMoved(int nodeId)
    {
        if (!TryGetInfraTerminalOwner(nodeId, out BuildingSummary building))
        {
            return;
        }
        if (BuildingMeshBuilder.GetModelType(building) != Constants.MODEL_RAIL_YARD)
        {
            return;
        }
        // The data version is unchanged, so advance the geometry revision to prevent reuse of parked or visible objects.
        buildingGeometryRevisions[building.agent_id] = ++buildingGeometryRevisionCounter;
        CreateOrUpdateBuildingObject(building, IsBuildingInDynamicCell(building), forceRebuild: true, drawLod: GetCurrentDrawLod(building.agent_id));
    }

    /// <summary>
    /// Called by PathManager when paths within DEPOT_LINK_RADIUS of a depot terminal (depot_node_id) are added, changed, or removed.
    /// Depot (MODEL_RAIL_YARD) sidings are single or double track depending on the track count connecting to the terminal,
    /// and draw the link to the nearby path when no spur is welded.
    /// The building version is unchanged, so rebuild visible objects only when their reuse key changes.
    /// Parked or ungenerated depots include sidings in their reuse key and take the new shape on next generation.
    /// </summary>
    public void OnDepotTerminalPathsChanged(int nodeId)
    {
        if (nodeId <= 0 || !buildingIdByDepotNodeId.TryGetValue(nodeId, out int agentId)
            || !buildingDataCache.TryGetValue(agentId, out BuildingSummary building)) return;
        if (BuildingMeshBuilder.GetModelType(building) != Constants.MODEL_RAIL_YARD) return;
        if (!buildingObjectsCache.TryGetValue(agentId, out GameObject obj) || obj == null || !obj.activeSelf) return;
        DrawLod lod = DrawLodInfo.GetDrawLod(obj, DrawLod.Normal);
        var identity = obj.GetComponent<RenderCacheIdentity>();
        if (identity != null && identity.key == BuildingRenderKey(building, lod)) return;
        if (lod == DrawLod.Far) CreateFarBuildingObject(building);
        else CreateOrUpdateBuildingObject(building, IsBuildingInDynamicCell(building), drawLod: lod);
    }

    /// <summary>
    /// Shown depots (MODEL_RAIL_YARD) with the reuse key of the object shown, which changes with everything their tracks depend on.
    /// </summary>
    internal void GetShownRailYards(List<(BuildingSummary data, string key)> result)
    {
        result.Clear();
        foreach (int agentId in buildingIdByDepotNodeId.Values)
            if (buildingDataCache.TryGetValue(agentId, out BuildingSummary building) && building.status == Constants.STATUS_ACTIVE
                && BuildingMeshBuilder.GetModelType(building) == Constants.MODEL_RAIL_YARD
                && buildingObjectsCache.TryGetValue(agentId, out GameObject obj) && obj != null && obj.activeSelf
                && obj.TryGetComponent(out RenderCacheIdentity identity))
                result.Add((building, identity.key));
    }

    /// <summary>
    /// 埋立だけでは建物の版が変わらないため、表示中の沿岸施設を再生成する。
    /// ホテルだけは遠景に海岸線が表れない。退避中の建物は再利用キーで変更を検出する。
    /// </summary>
    public void OnReclaimedLandsChanged()
    {
        if (coastalBuildingIds.Count == 0) return;
        // Rebuilding may modify the set through RegisterBuildingDataToCache, so copy before iterating.
        foreach (int id in new List<int>(coastalBuildingIds))
        {
            if (!buildingObjectsCache.TryGetValue(id, out GameObject obj) || obj == null || !obj.activeSelf) continue;
            if (!buildingDataCache.TryGetValue(id, out BuildingSummary building)) continue;
            DrawLod lod = DrawLodInfo.GetDrawLod(obj, DrawLod.Normal);
            // 1棟の生成失敗で残りの沿岸施設の更新を止めない。
            try
            {
                if (lod == DrawLod.Far)
                {
                    if (building.variant != OpenSpaceLayout.ResortHotel) CreateFarBuildingObject(building);
                    continue;
                }
                bool isDynamic = IsBuildingInDynamicCell(building);
                if (!LodCamera.Fast && InGenerationView(id, obj.transform.position))
                    CreateOrUpdateBuildingObject(building, isDynamic, forceRebuild: true, drawLod: lod);
                else
                    QueueDeferredDetail(id, building, isDynamic, lod);
            }
            catch (Exception e)
            {
                Debug.LogError($"BuildingManager: 埋立地の変更に伴う沿岸施設の作り直しに失敗 agent_id={id}: {e}");
            }
        }
    }

    /// <summary>Render LOD of the generated object (Normal if ungenerated). Used to retain current detail during individual updates.</summary>
    private DrawLod GetCurrentDrawLod(int buildingId)
    {
        if (buildingObjectsCache.TryGetValue(buildingId, out GameObject obj) && obj != null)
        {
            DrawLod lod = DrawLodInfo.GetDrawLod(obj, DrawLod.Normal);
            return lod == DrawLod.Far ? DrawLod.Normal : lod;
        }
        return DrawLod.Normal;
    }

    /// <summary>
    /// Queue departing cells for incremental unloading. CellUnloadWorker parks detail and displays outlines within budget
    /// (calling SetActive(false) on hundreds of buildings in a cell at once would cause spikes).
    /// </summary>
    protected override void UnloadCell(Vector2Int cellIndex)
    {
        cellsWithShownObjects.Remove(cellIndex);
        if (!KeepBuildingPreviewCell(cellIndex)) previewCellsWithObjects.Remove(cellIndex);
        if (!buildingIdsByCell.TryGetValue(cellIndex, out HashSet<int> ids)) return;
        pendingUnloadCells[cellIndex] = ++unloadGeneration;

        // Discard deferred requests for cells outside the range (to keep the worker from reviving
        // active buildings outside the loaded range). When the cell reloads,
        // merged loading enqueues them again.
        foreach (int id in ids) FinishDeferredDetail(id);
    }

    /// <summary>
    /// Persistent worker parking detail in departing cells and retaining nearby outlines. Snapshot IDs per cell and split work by frame budget.
    /// Discard a snapshot if reentry or reregistration changes its cell record.
    /// </summary>
    private IEnumerator CellUnloadWorker()
    {
        var watch = new System.Diagnostics.Stopwatch();
        while (true)
        {
            if (pendingUnloadCells.Count == 0)
            {
                yield return null;
                continue;
            }

            Vector2Int cell = default;
            int generation = 0;
            foreach (var pair in pendingUnloadCells)
            {
                cell = pair.Key;
                generation = pair.Value;
                break;
            }
            unloadScanIds.Clear();
            if (buildingIdsByCell.TryGetValue(cell, out HashSet<int> ids)) unloadScanIds.AddRange(ids);

            bool interrupted = false;
            watch.Restart();
            for (int i = 0; i < unloadScanIds.Count; i++)
            {
                ParkUnloadedBuilding(unloadScanIds[i], cell);
                if ((i & 15) == 15 && watch.Elapsed.TotalMilliseconds > PerformanceConfig.SliceBudgetMs)
                {
                    yield return RenderWorkScheduler.Continue;
                    watch.Restart();
                    if (!pendingUnloadCells.ContainsKey(cell))
                    {
                        interrupted = true;
                        break;
                    }
                }
            }
            unloadScanIds.Clear();
            if (!interrupted && pendingUnloadCells.TryGetValue(cell, out int current) && current == generation)
                pendingUnloadCells.Remove(cell);
            yield return RenderWorkScheduler.Continue;
        }
    }

    /// <summary>
    /// Park detail in departing cells and retain nearby outlines, drawn from the city cache's latest record (a building it no longer holds was removed).
    /// Clear received versions to compare current data and restoration keys on reentry.
    /// Retain the data cache, cell reverse index, terminal/parcel indices, and construction sounds according to data lifetime.
    /// </summary>
    private void ParkUnloadedBuilding(int id, Vector2Int cell)
    {
        if (loadedCells.Contains(cell)) return;
        if (!buildingCellById.TryGetValue(id, out Vector2Int currentCell) || currentCell != cell) return;
        FinishDeferredDetail(id);
        if (!buildingObjectsCache.TryGetValue(id, out GameObject shown)) return;
        if (!CityDataCache.Ensure().TryGetBuilding(id, out BuildingSummary data))
        {
            RemoveBuildingLocally(id);
            return;
        }
        if (KeepBuildingPreviewCell(cell))
        {
            bool current = DrawLodInfo.GetDrawLod(shown, DrawLod.Normal) == DrawLod.Far
                && buildingDataCache.TryGetValue(id, out BuildingSummary drawn) && drawn.version == data.version;
            if (!current) CreateFarBuildingObject(data);
            buildingVersionCache.Remove(id);
            cellsWithShownObjects.Remove(cell);
            previewCellsWithObjects.Add(cell);
        }
        else ParkBuildingObject(id);
    }

    /// <summary>Retain lightweight outlines by distance independent of camera direction; pass only more distant objects to normal parking.</summary>
    private bool KeepBuildingPreviewCell(Vector2Int cell)
    {
        var camera = Camera.main;
        if (camera == null) return false;
        float size = TerrainManager.CellSize;
        var position = camera.transform.position;
        float dx = Mathf.Max(cell.x * size - position.x, Mathf.Max(0f, position.x - (cell.x + 1) * size));
        float dz = Mathf.Max(cell.y * size - position.z, Mathf.Max(0f, position.z - (cell.y + 1) * size));
        float radius = LodConfig.MAX_FOCUS_RADIUS * 2f;
        return dx * dx + dz * dz <= radius * radius;
    }

    /// <summary>Release CPU copies only for completed display meshes requiring neither further processing nor physics baking.</summary>
    private static void ReleaseBuildingCpuCopy(BuildingMeshResult result)
    {
        using var scope = uploadMeshMarker.Auto();
        if (result?.Mesh != null && result.Mesh != result.ColliderMesh && result.Mesh.isReadable)
            result.Mesh.UploadMeshData(true);
    }

    /// <summary>Move the building object into the parked cache and remove its bookkeeping and version.</summary>
    private void ParkBuildingObject(int id)
    {
        if (buildingObjectsCache.TryGetValue(id, out GameObject obj) && obj != null)
        {
            DrawLodStats.OnDrawLodChanged(DrawLodStats.Category.Building, DrawLodInfo.GetDrawLod(obj, DrawLod.Normal), null);
            lodCache.Park(obj);
        }
        buildingObjectsCache.Remove(id);
        buildingVersionCache.Remove(id);
        detailedBuildingIds.Remove(id);
        buildingLastVisibleFrame.Remove(id);
        buildingTerrainSignatures.Remove(id);
    }

    /// <summary>
    /// Use shared replacements of MeshRenderer materials with Custom/DepthOffsetLit to prevent Z-fighting.
    /// These are shared, so RenderCacheIdentity must not own them.
    /// </summary>
    internal static void ApplyDepthOffsetShader(MeshRenderer renderer, DrawLod drawLod)
    {
        if (renderer == null) return;
        Material[] source = renderer.sharedMaterials;
        Material[] shared = GetSharedDepthOffsetMaterials(source);
        if (drawLod == DrawLod.Close && shared != null)
        {
            shared = (Material[])shared.Clone();
            // 高層ビルの工事中は、基礎と同じコンクリートが地上の床と柱にも露出する。
            bool tower = System.Array.Exists(source, TowerConstructionMesh.IsSafetyMaterial);
            for (int i = 0; i < shared.Length; i++)
            {
                if (source[i] != null && (source[i].name == CONCRETE_MATERIAL || (tower && source[i].name == "COMMON_CONCRETE")))
                    shared[i] = GetCloseConcreteMaterial(source[i]) ?? shared[i];
            }
        }
        renderer.sharedMaterials = shared;
    }

    /// <summary>Plain concrete of building parts. Close-up buildings draw it with the path concrete instead.</summary>
    private const string CONCRETE_MATERIAL = "BD_CONCRETE";
    private const string PATH_CONCRETE_MATERIAL = "PATH_CONCRETE";
    /// <summary>Mean color (linear) of the path concrete albedo (path-concrete-albedo.png), used to keep the building's own concrete color.</summary>
    private static readonly Color PATH_CONCRETE_MEAN = new Color(0.4526f, 0.4385f, 0.3920f);
    private static readonly Dictionary<Material, Material> closeConcreteMaterials = new Dictionary<Material, Material>();

    /// <summary>What a close-up building draws for a material of its parts, for the parts of it that are drawn elsewhere.</summary>
    internal static Material CloseMaterial(Material source) => source.name == CONCRETE_MATERIAL ? GetCloseConcreteMaterial(source) ?? source : source;

    /// <summary>
    /// Path concrete (PATH_CONCRETE: world-projected albedo and normal, so it needs no UVs or tangents and never stretches)
    /// tinted so that its mean color equals the source material's color: switching between Normal and Close keeps the color.
    /// One shared copy per source material, drawn in front of terrain by the shader's own depth offset. Null if the material is missing.
    /// </summary>
    private static Material GetCloseConcreteMaterial(Material source)
    {
        if (closeConcreteMaterials.TryGetValue(source, out Material shared) && shared != null) return shared;
        Material concrete = AssetPackStore.LoadNamedMaterial(PATH_CONCRETE_MATERIAL);
        if (concrete == null) return null;
        Color color = source.color.linear;
        var tint = new Color(color.r / PATH_CONCRETE_MEAN.r, color.g / PATH_CONCRETE_MEAN.g, color.b / PATH_CONCRETE_MEAN.b, 1f);
        shared = new Material(concrete) { name = source.name + " (Close)", color = tint.gamma };
        closeConcreteMaterials[source] = shared;
        return shared;
    }

    private static Material siteAsphalt, siteGrass;
    private static Shader triplanarShader;
    private static readonly Dictionary<(Material, string),Material> gardenMaterials = new();
    private static Shader farmGroundShader;
    private static readonly Dictionary<(Material, bool), Material> farmMaterials = new();

    // 作物の種類は部品の材質名で決まる。立体の株を表示する距離だけは描画側の複製に設定する。
    internal static Material FarmGroundMaterial(Material source, bool yard)
    {
        if (source == null || source.name == ClosedBuildingLook.FieldMaterial || !source.HasProperty("_BaseMap")) return source;
        if (farmMaterials.TryGetValue((source, yard), out var shared)) return shared;
        farmGroundShader ??= Resources.Load<Shader>("Shaders/FarmGround");
        if (farmGroundShader == null || !farmGroundShader.isSupported) return source;
        shared = new Material(source) { shader = farmGroundShader, name = yard ? source.name + " (Farm Yard)" : source.name };
        shared.SetFloat("_Yard", yard ? 1f : 0f);
        shared.SetTexture("_DirtDetailMap", Resources.Load<Texture2D>("Textures/path-dirt-detail"));
        shared.SetTexture("_GrassMap", Resources.Load<Texture2D>("Textures/site-grass-albedo"));
        farmMaterials.Add((source, yard), shared);
        return shared;
    }

    // 下地を先に描き、芝、砂、舗装の順に縁だけをなじませる。屋根や柱と同じ材質でも地面だけに適用する。
    internal static Material GardenMaterial(Material source, string layer)
    {
        if (source == null) return null;
        var key = (source,layer);
        if (gardenMaterials.TryGetValue(key,out var cached)) return cached;
        bool grass = layer == "site_grass" || layer == "floor" && source.name == "BD_GRASS";
        var template = AssetPackStore.LoadNamedMaterial(grass ? "BD_GRASS" : PATH_CONCRETE_MATERIAL);
        if (template == null || !template.HasProperty("_GardenPattern")) return source;
        int pattern = grass ? 1 : layer switch
        {
            "site_paving" => source.name is "BD_WOOD" or "BD_WOOD_CUT" ? 3 : 2,
            "site_gravel" => 4,
            _ => 5
        };
        var mat = new Material(template) { name = source.name + " (Garden)" };
        mat.SetFloat("_GardenPattern",pattern);
        mat.SetFloat("_BumpScale",grass ? 1.28f : .82f);
        if (!grass)
        {
            Color c = source.color.linear;
            mat.color = new Color(c.r/PATH_CONCRETE_MEAN.r,c.g/PATH_CONCRETE_MEAN.g,c.b/PATH_CONCRETE_MEAN.b,1).gamma;
        }
        if (layer != "floor")
        {
            mat.renderQueue = layer == "site_grass" ? 2501 : layer == "site_paving" ? 2503 : 2502;
            mat.SetFloat("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        }
        gardenMaterials.Add(key,mat);
        return mat;
    }

    // 敷地全体の床と部分舗装は同じ地表を使う。どちらもワールド投影と深度補正を持つので
    // 汎用の DepthOffsetLit へ差し替えず、地形に沿って分割した面でも模様を連続させる。
    internal static Material GetSiteMaterial(Material source)
    {
        if (source == null || source == siteAsphalt || source == siteGrass || source.shader == farmGroundShader) return source;
        // 三方向投影の材質は自身で深度を補正する。汎用のシェーダーに替えると岩肌や土の法線が失われる。
        if (triplanarShader == null) triplanarShader = Shader.Find("Custom/PathTriplanarLit");
        if (source.shader == triplanarShader) return source;
        // 砕石と枕木の質感は専用のシェーダーが作る。車両基地の軌道は地面より高いので、深度の補正は要らない。
        // 道床の裾は下の地面が透けるため、地面より後に描く線路と共通の材質を使う。
        if (RoadPath.IsTrackSurface(source)) return RoadPath.GetOrCreateRoadMaterial(source);
        // Stone paving of roads is projected by its own shader, which corrects depth itself.
        if (source.HasProperty("_RoadStone") && source.GetFloat("_RoadStone") > 0f) return RoadPath.GetOrCreateRoadMaterial(source);
        switch (source.name)
        {
            case "PATH_ASPHALT":
            case "BD_ASPHALT_FLOOR":
                if (siteAsphalt == null)
                {
                    siteAsphalt = RoadMarkingSurface.CreateSurfaceMaterial(AssetPackStore.LoadNamedMaterial("PATH_ASPHALT"));
                    if (siteAsphalt != null) siteAsphalt.SetFloat("_SlopeOffset", -1f);
                }
                return siteAsphalt;
            case "BD_GRASS":
                if (siteGrass == null) siteGrass = AssetPackStore.LoadNamedMaterial("BD_GRASS");
                return siteGrass;
            default:
                return null;
        }
    }

    private static readonly Dictionary<Material, Material> depthOffsetMaterials = new Dictionary<Material, Material>();
    private static Shader depthOffsetShader;
    private static Shader foliageShader;
    private static bool depthOffsetShaderMissingWarned;

    internal static bool UsesFoliageShader(Material material)
    {
        if (material == null) return false;
        if (foliageShader == null) foliageShader = Resources.Load<Shader>("Shaders/Foliage");
        return material.shader == foliageShader;
    }

    /// <summary>
    /// Return one DepthOffsetLit version per original material, shared across all buildings.
    /// VisualModeObject changes individual building colors through sharedMaterials replacement and property blocks, so
    /// sharing is safe (never modify each building renderer's .material). Retain across sessions.
    /// The city flag and emblem slot materials resolve to the city's insignia materials instead (<see cref="CityInsignia"/>).
    /// 三方向投影の材質と敷地のアスファルトは専用の深度補正を使う。
    /// </summary>
    internal static Material[] GetSharedDepthOffsetMaterials(Material[] source)
    {
        if (source == null) return null;
        if (depthOffsetShader == null) depthOffsetShader = Shader.Find("Custom/DepthOffsetLit");
        if (depthOffsetShader == null)
        {
            if (!depthOffsetShaderMissingWarned) Debug.LogWarning("BuildingManager: Custom/DepthOffsetLit shader not found");
            depthOffsetShaderMissingWarned = true;
            return source;
        }
        var result = new Material[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            Material src = source[i];
            Material replacement = GetSiteMaterial(src) ?? CityInsignia.MaterialFor(src);
            if (replacement != null)
            {
                result[i] = replacement;
                continue;
            }
            // 樹木の葉の切り抜きと工事中の防護ネットの透過は、それぞれ専用のシェーダーで描く。
            if (src == null || src.shader == depthOffsetShader || UsesFoliageShader(src) || TowerConstructionMesh.IsSafetyMaterial(src))
            {
                result[i] = src;
                continue;
            }
            if (!depthOffsetMaterials.TryGetValue(src, out Material shared) || shared == null)
            {
                shared = new Material(src) { name = src.name + " (DepthOffset)" };
                shared.shader = depthOffsetShader;
                // Shared advertisement/sign materials (built-in Standard) store images and colors in _MainTex/_Color.
                // DepthOffsetLit reads _BaseMap/_BaseColor like URP Lit, so copy the values.
                if (!src.HasProperty("_BaseMap") && src.HasProperty("_MainTex"))
                {
                    shared.SetTexture("_BaseMap", src.GetTexture("_MainTex"));
                    shared.SetTextureScale("_BaseMap", src.GetTextureScale("_MainTex"));
                    shared.SetTextureOffset("_BaseMap", src.GetTextureOffset("_MainTex"));
                    if (src.HasProperty("_Color")) shared.SetColor("_BaseColor", src.GetColor("_Color"));
                }
                depthOffsetMaterials[src] = shared;
            }
            result[i] = shared;
        }
        return result;
    }

    private static Material farBuildingMaterial;
    // 都市ごとにアセットパックを選び直す。芝はパックまたは Resources が所有する。
    static BuildingManager() => AssetPackStore.CityChanging += () =>
    {
        farBuildingMaterial = null;
        if (siteAsphalt != null) Destroy(siteAsphalt);
        foreach (var mat in gardenMaterials.Values) if (mat != null) Destroy(mat);
        gardenMaterials.Clear();
        foreach (var mat in farmMaterials.Values) if (mat != null) Destroy(mat);
        farmMaterials.Clear();
        siteAsphalt = siteGrass = null;
    };

    public static Material GetFarBuildingMaterial()
    {
        if (farBuildingMaterial != null) return farBuildingMaterial;
        var source = BuildingMeshBuilder.GetDefaultBuildingMaterial();
        var shader = Shader.Find("Custom/DepthOffsetLit") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (source == null && shader == null) return null;
        farBuildingMaterial = source != null ? new Material(source) : new Material(shader);
        farBuildingMaterial.name = "FarBuildings";
        if (shader != null) farBuildingMaterial.shader = shader;
        return farBuildingMaterial;
    }

    /// <summary>
    /// Create or update the full-detail building object.
    /// </summary>
    /// <param name="isDynamic">
    /// Whether to generate for a Dynamic cell. When true,
    /// fences and ground panels follow terrain during mesh generation. Pass the tier already determined by the caller
    /// (cellBuildingLod retains the old tier during LOD loading, so reading the table would return the wrong value).
    /// </param>
    /// <param name="forceRebuild">
    /// When true, skip pooled reuse of the existing object and always regenerate the mesh.
    /// Used on tier changes or terrain-following regeneration after dynamic terrain updates.
    /// </param>
    /// <param name="drawLod">Render LOD (Normal / Close). CreateFarBuildingObject handles Far.</param>
    internal void CreateOrUpdateBuildingObject(BuildingSummary buildingData, bool isDynamic, bool forceRebuild = false, DrawLod drawLod = DrawLod.Normal)
    {
        using var scope = createDetailedMarker.Auto();
        if (drawLod == DrawLod.Far || drawLod == DrawLod.Hidden) drawLod = DrawLod.Normal;
        string renderKey = BuildingRenderKey(buildingData, drawLod);
        if (RestoreBuildingLod(buildingData, drawLod, renderKey)) return;
        renderKey = BuildingGenerationKey(buildingData, drawLod, renderKey);
        forceRebuild = true;
        GameObject oldBuilding = null;
        if (buildingObjectsCache.TryGetValue(buildingData.agent_id, out GameObject existingBuilding))
        {
            if (existingBuilding != null)
            {
                var existingIdInfo = existingBuilding.GetComponent<ObjectIdInfo>();
                int currentStatus = existingIdInfo != null ? existingIdInfo.status : 0;
                bool existingIsFar = existingIdInfo != null && existingIdInfo.isFarObject;
                bool sameDrawLod = DrawLodInfo.GetDrawLod(existingBuilding, DrawLod.Normal) == drawLod;
                // Do not reuse Far LOD objects (boxes) for near views.
                // Their mesh detail differs entirely, so destroy and regenerate for near views. The same applies when render LOD differs.
                // forceRebuild explicitly requests mesh regeneration, so do not reuse.
                if (!forceRebuild && currentStatus == buildingData.status && !existingIsFar && sameDrawLod)
                {
                    // Pool reuse: reshow the hidden object and update its position
                    if (!existingBuilding.activeSelf)
                        existingBuilding.SetActive(true);
                    RegisterBuildingDataToCache(buildingData);
                    UpdateBuildingHeight(existingBuilding);
                    RecordBuildingTerrainSignature(buildingData);
                    RegisterBuildingCell(buildingData.agent_id, existingBuilding.transform.position);
                    MarkBuildingDetailed(buildingData.agent_id);
                    VisualModeObject vmo = existingBuilding.GetComponent<VisualModeObject>();
                    if (vmo != null)
                    {
                        vmo.useChildRenderers = true;
                        vmo.InitializeMaterials();
                    }
                    return;
                }
                // On tier or status changes, generate the new mesh before destroying the old one.
                // This prevents brief disappearance (popping) between Destroy and Instantiate.
                oldBuilding = existingBuilding;
            }
            else
            {
                buildingObjectsCache.Remove(buildingData.agent_id);
            }
        }

        RegisterBuildingDataToCache(buildingData);

        int status = buildingData.status;
        GameObject buildingGO = new GameObject($"{BUILDING_PREFIX}{buildingData.agent_id}");
        var idInfo = buildingGO.AddComponent<ObjectIdInfo>();
        idInfo.id = buildingData.agent_id;
        idInfo.status = status;
        idInfo.isFarObject = false;
        Transform container = GetContainer("Buildings");
        if (container != null) buildingGO.transform.SetParent(container);

        buildingGO.tag = BUILDING_TAG;

        MeshFilter mf = buildingGO.AddComponent<MeshFilter>();
        bool selectable = buildingData.suburb_block_id <= 0;
        if (selectable)
        {
            // Add while the MeshFilter is still empty. A MeshCollider added later copies the MeshFilter's render mesh and cooks it
            // on the main thread, only to be replaced by the baked collider mesh (SetColliderAsync).
            buildingGO.AddComponent<MeshCollider>();
        }
        MeshRenderer mr = buildingGO.AddComponent<MeshRenderer>();

        var genWatch = System.Diagnostics.Stopwatch.StartNew();
        // With detailed models off (graphics setting), the object stays a detailed one, selectable through its collider,
        // and only its mesh takes the far shape. Far results carry no collider mesh, so it comes from the footprint.
        bool farShape = !GraphicsConfig.DetailModels;
        BuildingMeshResult meshResult;
        bool groundOpen;
        try
        {
            meshResult = GenerateOpen(buildingData, true, farShape ? DrawLod.Far : drawLod, true, out groundOpen);
            if (buildingData.agent_id == interiorBuildingId)
                BuildingMeshBuilder.OpenInteriorView(meshResult?.Mesh, interiorRight, interiorOpening, interiorForward, interiorBack);
        }
        catch
        {
            Destroy(buildingGO);
            throw;
        }
        Mesh colliderMesh = meshResult?.ColliderMesh;
        if (farShape && colliderMesh == null && meshResult != null) colliderMesh = BuildingMeshBuilder.GenerateFarCollider(buildingData);
        var renderIdentity = buildingGO.AddComponent<RenderCacheIdentity>();
        renderIdentity.key = renderKey;
        renderIdentity.mesh = meshResult?.Mesh;
        renderIdentity.groundOpen = groundOpen;
        renderIdentity.colliderMesh = colliderMesh;
        renderIdentity.windowFlames = BuildingWindowLights.Prepare(meshResult, buildingData, farShape);
        DrawLodStats.AddGenerationMs(DrawLodStats.Category.Building, genWatch.Elapsed.TotalMilliseconds);
        DrawLodInfo lodInfo = DrawLodInfo.Ensure(buildingGO);
        lodInfo.drawLod = drawLod;
        lodInfo.farShape = farShape;
        if (meshResult is not null && meshResult.Mesh != null)
        {
            mf.mesh = meshResult.Mesh;
        }
        else
        {
            mf.mesh = new Mesh();
        }

        Material[] sharedMaterials = meshResult?.Materials;
        if (sharedMaterials != null && sharedMaterials.Length > 0)
        {
            mr.sharedMaterials = sharedMaterials;
        }
        else
        {
            Material fallbackMaterial = BuildingMeshBuilder.GetDefaultBuildingMaterial();
            if (fallbackMaterial != null)
            {
                mr.sharedMaterial = fallbackMaterial;
            }
        }
        ApplyDepthOffsetShader(mr, drawLod);
        if (!farShape && drawLod == DrawLod.Close)
            FacilityNameplate.Attach(mr, meshResult, buildingData);
        ReleaseBuildingCpuCopy(meshResult);

        float[] cp = buildingData.centerPointArray;
        if (cp != null && cp.Length >= 2)
        {
            float cx = cp[0];
            float cz = cp[1];
            ParcelSummary parcel = null;
            if (buildingData.parcel_id > 0)
            {
                ParcelManager parcelManager = GetParcelManager();
                if (parcelManager != null)
                {
                    parcel = parcelManager.GetParcelSummary(buildingData.parcel_id);
                }
            }

            float buildingBaseHeight = ResolveBuildingBaseHeight(parcel, cx, cz);
            buildingGO.transform.position = new Vector3(cx, buildingBaseHeight, cz);
            RecordBuildingTerrainSignature(buildingData);
            RegisterBuildingCell(buildingData.agent_id, buildingGO.transform.position);
        }

        // 敷地内の歩行線は取り付け時にワールド座標へ変換するため、建物の接地後に登録する。
        BuildingAnimations.Attach(buildingGO, meshResult, buildingData);

        if (selectable)
        {
            if (colliderMesh != null)
            {
                // Collider physics data generation (PhysX baking) is expensive, so run it asynchronously on another thread.
                RenderWorkScheduler.Start(this, SetColliderAsync(buildingGO, colliderMesh), "BuildingManager");
            }
            BuildingInputHandler inputHandler = buildingGO.AddComponent<BuildingInputHandler>();
            inputHandler.buildingId = buildingData.agent_id;
        }

        if (meshResult?.ExteriorJobs is BuildingExteriorRenderer.Jobs { Crops: { } crops })
        {
            if (!TryGetComponent(out FarmCropRenderer fields)) fields = gameObject.AddComponent<FarmCropRenderer>();
            fields.Attach(mr, crops.plan, crops.material, meshResult.Materials, drawLod);
        }

        using (visualModeMarker.Auto())
        {
            buildingGO.AddComponent<VisualBuildingStats>().InitFrom(buildingData);
            buildingGO.AddComponent<VisualBuildingObject>();
            VisualModeObject visualModeObject = buildingGO.AddComponent<VisualModeObject>();
            visualModeObject.objectType = InputObjectType.BUILDING;
            visualModeObject.useChildRenderers = true;
            visualModeObject.isSuburbMember = buildingData.suburb_block_id > 0;
            visualModeObject.InitializeMaterials();
            visualModeObject.SetStatus(status);
            // The per-object display filter must also affect buildings generated later through incremental loading,
            // so resolve its initial state here immediately after generation.
            visualModeObject.SetFilterHidden(
                ObjectVisibilityFilter.IsHidden(InputObjectType.BUILDING, buildingData.agent_id));
        }

        if (BuildingExteriorRenderer.HasWork(meshResult?.ExteriorJobs))
        {
            var exterior = buildingGO.AddComponent<BuildingExteriorRenderer>();
            exterior.Area = GetBuildingTerrainBounds(buildingData, GetParcelManager()?.GetParcelSummary(buildingData.parcel_id));
            exterior.Configure(meshResult.ExteriorJobs);
        }

        if (mr != null && (buildingData.status == Constants.STATUS_SCHEDULED_CONSTRUCTION || buildingData.status == Constants.STATUS_PENDING))
        {
            int flags = VisualModeHandler.Instance != null ? VisualModeHandler.Instance.GetFlags(InputObjectType.BUILDING) : VisualFlag.SHOW_PLAN;
            mr.enabled = (flags & VisualFlag.SHOW_PLAN) != 0;
        }
        InstancedPartMember.Add(buildingGO, meshResult?.Scatter);

        // Update the dictionary to the new object immediately.
        // This prevents duplicate objects if the same ID is redrawn again shortly afterward.
        buildingObjectsCache[buildingData.agent_id] = buildingGO;
        MarkBuildingDetailed(buildingData.agent_id);
        DrawLodStats.OnDrawLodChanged(DrawLodStats.Category.Building,
            oldBuilding != null ? DrawLodInfo.GetDrawLod(oldBuilding, DrawLod.Normal) : (DrawLod?)null, drawLod);
        // The detail mesh is generated, so remaining deferred requests are unnecessary.
        FinishDeferredDetail(buildingData.agent_id);

        BuildingPresentation.Replace(buildingGO, oldBuilding, lodCache);
    }

    /// <summary>
    /// Destroy the specified object after a few frames.
    /// Remove the old object after the new one has rendered
    /// to prevent brief disappearance (popping).
    /// The caller updates the dictionary immediately; this coroutine only handles destruction.
    /// </summary>
    private IEnumerator DestroyObjectAfterFrames(GameObject obj)
    {
        return Utils.DestroyObjectAfterFrames(this, obj);
    }

    /// <summary>Refetch one building. Only explosion success notifications add a one-shot effect while switching to rubble.</summary>
    public IEnumerator FetchBuilding(int agentId, bool playExplosion = false)
    {
        if (agentId <= 0 || (playExplosion && !pendingExplosions.Add(agentId))) yield break;
        int generation = explosionGeneration;
        try
        {
            yield return ApiClient.Get<BuildingSummary>(
                $"/buildings/{agentId}",
                building =>
                {
                    // Do not carry requests completed during a session switch into the new city.
                    if (generation != explosionGeneration || building == null)
                        return;
                    if (playExplosion && (building.status != Constants.STATUS_COLLAPSED ||
                        (explodedVersions.TryGetValue(agentId, out int version) && version >= building.version)))
                        return;
                    if (buildingDataCache.TryGetValue(agentId, out var cached) && cached.version > building.version)
                        return;
                    if (!RegisterAndDraw(building)) return;
                    if (playExplosion)
                    {
                        float[] cp = building.centerPointArray;
                        explodedVersions[agentId] = building.version;
                        float radius = FireEffectManager.ResolveFootprintRadius(building);
                        var parcel = building.parcel_id > 0 ? GetParcelManager()?.GetParcelSummary(building.parcel_id) : null;
                        float baseHeight = ResolveBuildingBaseHeight(parcel, cp[0], cp[1]);
                        // 瓦礫に埋もれず、接写の折れた柱の上にも浮かないよう、瓦礫の山の高さを持つ選択用メッシュを使う。
                        float offset = 0.5f;
                        var rubble = GetBuildingObject(agentId);
                        if (GraphicsConfig.DetailModels && rubble != null && rubble.activeInHierarchy
                            && rubble.TryGetComponent(out RenderCacheIdentity owner) && owner.colliderMesh != null)
                            offset = Mathf.Max(offset, owner.colliderMesh.bounds.max.y);
                        // Do not parent to the building, preventing LOD regeneration from cutting off lingering smoke or sound.
                        VisualEffectManager.Instance?.PlayExplosion(new Vector3(cp[0], baseHeight + offset, cp[1]), radius);
                    }
                },
                error => Debug.LogError($"FetchBuilding({agentId}) failed: {error}"));
        }
        finally
        {
            if (playExplosion && generation == explosionGeneration) pendingExplosions.Remove(agentId);
        }
    }

    /// <summary>
    /// Register one building and draw it now. In cells outside the loaded range, only update data unless it is already visible
    /// (merged loading generates it on reentry, and incremental unloading parks visible ones later). False without a position.
    /// </summary>
    public bool RegisterAndDraw(BuildingSummary building)
    {
        CityDataCache.Ensure().Register(building);
        float[] cp = building.centerPointArray;
        if (cp == null || cp.Length < 2) return false;
        int agentId = building.agent_id;
        Vector3 center = new Vector3(cp[0], 0f, cp[1]);
        bool shownOutside = buildingObjectsCache.TryGetValue(agentId, out GameObject shownObj) && shownObj != null && shownObj.activeSelf;
        if (loadedCells.Contains(TerrainManager.WorldToCell(center)) || shownOutside)
        {
            DrawLod lod = GetCurrentDrawLod(agentId);
            if (lod == DrawLod.Far) CreateFarBuildingObject(building);
            else CreateOrUpdateBuildingObject(building, IsBuildingInDynamicCell(building), forceRebuild: true, drawLod: lod);
            buildingVersionCache[agentId] = building.version;
        }
        else
        {
            RegisterBuildingDataToCache(building);
            RegisterBuildingCell(agentId, center, shown: false);
            buildingVersionCache.Remove(agentId);
        }
        return true;
    }

    /// <summary>
    /// Whether the cell containing the building center_point is currently Dynamic.
    /// 一括読込中は受信済みのセルについて新しい区分を優先する。
    /// </summary>
    private bool IsBuildingInDynamicCell(BuildingSummary buildingData)
    {
        float[] cp = buildingData.centerPointArray;
        if (cp == null || cp.Length < 2) return false;
        Vector2Int cell = TerrainManager.WorldToCell(new Vector3(cp[0], 0f, cp[1]));
        return preparedDynamicCells.TryGetValue(cell, out bool isDynamic) ? isDynamic : GetCellLodTier(cell) == LodTier.Dynamic;
    }

    /// <summary>
    /// Generate mesh collider physics data asynchronously on another thread (Physics.BakeMesh),
    /// then assign it to the collider the building object received at creation. Assigning baked data costs almost nothing on the main thread.
    /// </summary>
    private IEnumerator SetColliderAsync(GameObject targetGO, Mesh mesh)
    {
        if (mesh == null) yield break;

        Task bakeTask = MeshBakeService.Bake(mesh);
        yield return Utils.WaitTask(bakeTask);

        if (targetGO != null && targetGO.TryGetComponent(out RenderCacheIdentity owner)
            && owner.colliderMesh == mesh && targetGO.TryGetComponent(out MeshCollider collider))
        {
            using (colliderAssignMarker.Auto())
                collider.sharedMesh = mesh;
        }
    }

    /// <summary>
    /// Return the current LOD tier of the specified cell.
    /// </summary>
    public LodTier GetCellLodTier(Vector2Int cell)
    {
        if (cellBuildingLod.TryGetValue(cell, out LodTier tier))
        {
            return tier;
        }
        return LodTier.Far;
    }

}

/// <summary>
/// Building list API (GET /buildings/) response.
/// The response body is {"buildings": [BuildingSummary, ...]}.
/// </summary>
[Serializable]
public class BuildingsListResponse
{
    public int? next_cursor;
    public List<BuildingSummary> buildings;
}
