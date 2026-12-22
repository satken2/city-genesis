using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Litter and garbage near the camera, drawn from the core's results without storing anything.
/// Unsafe areas (<see cref="CityDataCache.ParcelBlight"/>) have litter lying about on sidewalks and on the open ground of built sites;
/// parcels with an unsanitary load have garbage piled up along the curb in front of them, more and larger as the load grows.
/// Every spot has a fixed rank and shows while the level exceeds it, so spots only fill up or clear as levels change. Vacant lots stay as they are.
/// </summary>
public sealed class StreetLitterManager : MonoBehaviour
{
    private const float Radius = 480f;
    private const float CenterLead = 300f;        // Same management center as vehicles and parked cars.
    private const float ScanInterval = .5f, WaitInterval = 2f;   // Scans while something changes, and while streets are still loading.
    private static readonly string[] LitterModels = { "litter_0", "litter_1", "litter_2", "litter_3" };
    private static readonly string[] PileModels = { "garbage_pile_0", "garbage_pile_1", "garbage_pile_2" };

    private const int Levels = 12;                // Steps of blight and filth; spots are laid out again only when a step changes.
    private const float SiteCell = 4.2f, SiteFill = .55f;
    private const int MaxSiteSpots = 60;
    private const float WalkPitch = 4f, WalkFill = .9f;
    private const float PilePitch = 5f;
    private const float CleanLoad = .15f;         // Unsanitary load below which no garbage piles up.
    private const float LitterLift = .04f;        // Keeps the flat pictures off the ground they lie on (m).
    private const float FrontReach = 6f;          // Farthest a parcel corner stands from the road's edge to count as fronting it (m).
    private const float BandMargin = .3f, Shoulder = 1.2f;   // As for pedestrians: the walking band's margin, and its width without a sidewalk (m).

    private readonly List<PropRenderModel> models = new();   // LitterModels, then PileModels.
    private readonly Dictionary<int, Patch> patches = new();
    private readonly Dictionary<int, (long revision, VehiclePolyline line)> lines = new();
    private List<Batch> batches = new();
    private PathManager paths;
    private TerrainManager terrain;
    private Coroutine worker;
    private bool modelsReady;
    private int session = -1;
    private float nextScan;
    private (Vector3 center, int city, long terrain, VehicleModelResolver.InstanceView view) last;
    private bool hasLast, awaitsRoads;

    /// <summary>The spots of one parcel and what they were laid out for.</summary>
    private sealed class Patch
    {
        public (ParcelSummary parcel, BuildingSummary building, long road, int blight, int filth) source;
        public long terrain = long.MinValue;   // Terrain revision the ground heights were read at.
        public readonly List<Spot> spots = new();

        public void Settle(long revision)
        {
            if (terrain == revision) return;
            terrain = revision;
            for (int i = 0; i < spots.Count; i++)
            {
                var spot = spots[i];
                if (!spot.onGround) continue;
                spot.position.y = LitterLift + Utils.GetGroundHeight(new Vector3(spot.position.x, 1000f, spot.position.z));
                spots[i] = spot;
            }
        }
    }

    private struct Spot
    {
        public int model;
        public Vector3 position;
        public bool onGround;         // Lies on the terrain (Patch.Settle) rather than on a street.
        public float heading, scale;
    }

    private sealed class Batch
    {
        public PropRenderModel.Part part;
        public Matrix4x4[] matrices;
        public Bounds bounds;
        public bool shadows;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<StreetLitterManager>() == null)
            new GameObject("StreetLitterManager").AddComponent<StreetLitterManager>();
    }

    private void Awake() => AssetPackStore.CityChanging += ForgetModels;

    private void Update()
    {
        int currentSession = TransitDataStore.Ensure().Session;
        if (session != currentSession) { Clear(); session = currentSession; }
        if (!GraphicsConfig.DetailModels || GameStateManager.Instance == null || !GameStateManager.Instance.IsGameStarted())
        { Clear(); return; }
        if (paths == null) paths = FindAnyObjectByType<PathManager>();
        if (terrain == null) terrain = FindAnyObjectByType<TerrainManager>();
        if (paths == null || terrain == null || Camera.main == null || CameraCellChecker.Instance == null || CityDataCache.Instance == null) return;
        if (worker != null || Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + ScanInterval;
        var now = (VehicleManager.ResolveTrafficCenter(CameraCellChecker.Instance, CenterLead), CityDataCache.Instance.Revision,
            terrain.SignatureRevision, new VehicleModelResolver.InstanceView(Camera.main));
        if (hasLast && now.Item2 == last.city && now.Item3 == last.terrain && !now.Item4.Changed(last.view)
            && Utils.XZDistanceSquared(now.Item1, last.center) <= 1f)
        {
            if (!awaitsRoads) return;
            nextScan = Time.unscaledTime + WaitInterval;
        }
        // A resident scan, so it does not hold up the completion of the initial load.
        worker = RenderWorkScheduler.Start(this, Refresh(now), "streetLitter", () => false, RenderWorkPriority.Low);
    }

    private void LateUpdate()
    {
        if (batches.Count == 0 || UndergroundView.IsActive || InteriorMode.IsShowingRoom) return;
        if (VisualModeHandler.Instance != null && VisualModeHandler.Instance.GetMode(InputObjectType.PATH) == VisualMode.MODE_HIDDEN) return;
        var camera = Camera.main;
        if (camera == null) return;
        foreach (var batch in batches)
        {
            var parameters = new RenderParams(batch.part.material) { camera = camera, worldBounds = batch.bounds, receiveShadows = true,
                shadowCastingMode = batch.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off };
            Graphics.RenderMeshInstanced(parameters, batch.part.mesh, batch.part.submesh, batch.matrices);
        }
    }

    private IEnumerator Refresh((Vector3 center, int city, long terrain, VehicleModelResolver.InstanceView view) now)
    {
        try
        {
            var cache = CityDataCache.Instance;
            var seen = new HashSet<int>();
            var streets = new HashSet<int>();
            bool waiting = false;
            var placements = new Dictionary<(int model, DrawLod lod), List<Matrix4x4>>();
            var area = new Rect(now.center.x - Radius, now.center.z - Radius, Radius * 2f, Radius * 2f);
            foreach (var parcel in cache.ParcelsIn(area))
            {
                int blight = Mathf.CeilToInt(cache.ParcelBlight(parcel.parcel_id) * Levels);
                int filth = Mathf.CeilToInt(Mathf.InverseLerp(CleanLoad, 1f, parcel.sanitation_load) * Levels);
                if ((blight == 0 && filth == 0) || parcel.status != Constants.STATUS_ACTIVE || parcel.parcel_type == Constants.PARCEL_WATER) continue;
                if (!modelsReady)
                {
                    if (ModelManager.Instance == null) yield break;
                    DisposeModels();
                    foreach (var names in new[] { LitterModels, PileModels })
                        foreach (string name in names) { models.Add(new PropRenderModel(name)); yield return RenderWorkScheduler.Continue; }
                    modelsReady = true;
                }
                cache.TryGetBuilding(parcel.usage_id, out var building);
                long road = parcel.front_path_id > 0 && paths.GetPathObject(parcel.front_path_id) != null
                    ? paths.GetPathGeometryRevision(parcel.front_path_id) : -2;
                if (!patches.TryGetValue(parcel.parcel_id, out var patch)) patches.Add(parcel.parcel_id, patch = new Patch());
                seen.Add(parcel.parcel_id);
                streets.Add(parcel.front_path_id);
                waiting |= road == -2 && parcel.front_path_id > 0;
                if (patch.source != (parcel, building, road, blight, filth))
                {
                    patch.source = (parcel, building, road, blight, filth);
                    patch.spots.Clear();
                    patch.terrain = long.MinValue;
                    if (blight > 0 && building != null) LitterSite(patch.spots, parcel, building, blight / (float)Levels);
                    if (road != -2) LineFrontage(patch.spots, parcel, blight / (float)Levels, filth / (float)Levels);
                }
                patch.Settle(now.terrain);
                foreach (var spot in patch.spots)
                {
                    if (models[spot.model].normal.Count == 0 || Utils.XZDistanceSquared(spot.position, now.center) > Radius * Radius) continue;
                    var matrix = Matrix4x4.TRS(spot.position, Quaternion.Euler(0f, spot.heading, 0f), Vector3.one * spot.scale);
                    var key = (spot.model, now.view.Select(models[spot.model].bounds, matrix));
                    if (!placements.TryGetValue(key, out var group)) placements.Add(key, group = new List<Matrix4x4>());
                    group.Add(matrix);
                }
                yield return RenderWorkScheduler.Continue;
            }
            foreach (int id in new List<int>(patches.Keys))
                if (!seen.Contains(id)) patches.Remove(id);
            foreach (int id in new List<int>(lines.Keys))
                if (!streets.Contains(id)) lines.Remove(id);
            var next = new List<Batch>();
            foreach (var ((model, lod), group) in placements)
            {
                var parts = lod == DrawLod.Close ? models[model].close : lod == DrawLod.Far ? models[model].far : models[model].normal;
                foreach (var part in parts)
                    for (int start = 0; start < group.Count; start += 511)
                    {
                        var batch = new Batch { part = part, matrices = new Matrix4x4[Mathf.Min(511, group.Count - start)], shadows = model >= LitterModels.Length };
                        for (int i = 0; i < batch.matrices.Length; i++)
                        {
                            batch.matrices[i] = group[start + i] * part.local;
                            var bounds = Utils.TransformBounds(part.mesh.bounds, batch.matrices[i]);
                            if (i == 0) batch.bounds = bounds; else batch.bounds.Encapsulate(bounds);
                        }
                        next.Add(batch);
                        yield return RenderWorkScheduler.Continue;
                    }
            }
            batches = next;
            last = now;
            hasLast = true;
            awaitsRoads = waiting;
        }
        finally { worker = null; }
    }

    /// <summary>Litter over the site's open ground: one spot at most per cell of a world-fixed grid, clear of the building's walls.</summary>
    private static void LitterSite(List<Spot> spots, ParcelSummary parcel, BuildingSummary building, float blight)
    {
        if (building.status is not (Constants.STATUS_ACTIVE or Constants.STATUS_PAUSED or Constants.STATUS_SCHEDULED_DEMOLITION)) return;
        var site = parcel.GetPolygonArray();
        if (site == null || site.Length < 3) return;
        int modelType = BuildingMeshBuilder.GetModelType(building);
        // Such footprints are ground with things standing on it, not the outline of a building.
        bool open = BuildingMeshBuilder.HasGroundSite(modelType) || modelType == Constants.MODEL_PORT || building.sub_buildings is { Count: > 0 };
        Vector2[] footprint = !open && building.polygonArray is { Length: >= 3 } ? BuildingMeshUtils.GetFootprint(building) : null;
        var center = building.centerPointArray is { Length: >= 2 } c ? new Vector2(c[0], c[1]) : Vector2.zero;
        Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
        foreach (var p in site)
        {
            min = Vector2.Min(min, new Vector2(p[0], p[1]));
            max = Vector2.Max(max, new Vector2(p[0], p[1]));
        }
        float cell = Mathf.Max(SiteCell, Mathf.Sqrt((max.x - min.x) * (max.y - min.y) * SiteFill / MaxSiteSpots));
        for (int row = Mathf.FloorToInt(min.y / cell); row <= Mathf.FloorToInt(max.y / cell); row++)
            for (int column = Mathf.FloorToInt(min.x / cell); column <= Mathf.FloorToInt(max.x / cell); column++)
            {
                var point = PropGeometry.Sample(column, row, cell, 911);
                if (point.edgeRank >= blight * SiteFill || !PolygonUtils.Contains(site, point.position.x, point.position.y)) continue;
                if (footprint != null && PolygonUtils.Contains(footprint, point.position - center, 1f)) continue;
                spots.Add(new Spot { model = (int)(point.waterRank * LitterModels.Length), onGround = true, heading = point.rotation, scale = point.scale,
                    position = new Vector3(point.position.x, 0f, point.position.y) });
            }
    }

    /// <summary>Along the street in front of the parcel: litter on the sidewalk, garbage at the curb.</summary>
    private void LineFrontage(List<Spot> spots, ParcelSummary parcel, float blight, float filth)
    {
        var road = paths.GetPathData(parcel.front_path_id);
        if (road == null || road.status != Constants.STATUS_ACTIVE || road.path_type is not (Constants.PATH_STREET or Constants.PATH_WALKWAY)) return;
        if (!TryGetLine(road.path_id, out var line)) return;
        RoadPath.GetPathMasterParams(road, out float width, out float sidewalk, out _, out _, out _, out _, out _, out _, out _, out _, out _);
        float halfWidth = width * .5f, from = float.MaxValue, to = float.MinValue, sideSum = 0f;
        foreach (var corner in parcel.GetPolygonArray() ?? System.Array.Empty<float[]>())
        {
            var at = new Vector3(corner[0], parcel.altitude, corner[1]);
            float s = line.Project(at);
            line.Sample(s, true, out var center, out var tangent);
            Vector3 offset = at - center;
            offset.y = 0f;
            if (offset.magnitude > halfWidth + FrontReach) continue;
            from = Mathf.Min(from, s);
            to = Mathf.Max(to, s);
            sideSum += Vector3.Dot(Vector3.Cross(Vector3.up, tangent), offset);
        }
        if (to - from < 2f) return;
        float side = sideSum < 0f ? -1f : 1f;
        PedestrianManager.ResolveBand(road.path_type, road.path_variant, width, sidewalk, BandMargin, Shoulder,
            out float inner, out float outer, out float surface, out _);
        uint seed = (uint)road.path_id * 2u + (side > 0f ? 1u : 0u);

        void Place(int model, float s, float lateral, float height, float heading, float scale)
        {
            line.Sample(Mathf.Clamp(s, 0f, line.Length), true, out var center, out var tangent);
            Vector3 outward = Vector3.Cross(Vector3.up, tangent).normalized * side;
            float toRoad = Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg;
            spots.Add(new Spot { model = model, position = center + outward * lateral + Vector3.up * height, heading = toRoad + heading, scale = scale });
        }

        for (int i = Mathf.CeilToInt(from / WalkPitch); i * WalkPitch < to && blight > 0f; i++)
        {
            if (Unit(seed, i, 0) >= blight * WalkFill) continue;
            Place((int)(Unit(seed, i, 1) * LitterModels.Length), (i + Unit(seed, i, 2) * .6f) * WalkPitch, Mathf.Lerp(inner, outer, Unit(seed, i, 3)),
                surface + LitterLift, Unit(seed, i, 4) * 360f, .5f + Unit(seed, i, 5) * .3f);
        }
        float curb = halfWidth - sidewalk;
        for (int i = Mathf.CeilToInt(from / PilePitch); i * PilePitch < to && filth > 0f; i++)
        {
            if (Unit(seed, i, 6) >= .25f + .7f * filth) continue;
            int size = Mathf.Clamp((int)((filth * 1.15f + (Unit(seed, i, 7) - .5f) * .5f) * PileModels.Length), 0, PileModels.Length - 1);
            // Small piles keep to the sidewalk. Large ones slump over the curb, so they stand at the height of the roadway.
            bool spill = sidewalk <= 0f || size == PileModels.Length - 1;
            float lateral = sidewalk <= 0f ? halfWidth - .7f : spill ? curb + .1f : curb + .8f;
            Place(LitterModels.Length + size, (i + .5f) * PilePitch, lateral, spill ? RoadPartHeights.BODY_ABOVE_SPLINE : surface,
                (Unit(seed, i, 8) - .5f) * 30f, .9f + Unit(seed, i, 9) * .25f);
        }
    }

    private bool TryGetLine(int pathId, out VehiclePolyline line)
    {
        long revision = paths.GetPathGeometryRevision(pathId);
        line = null;
        if (revision != -1 && lines.TryGetValue(pathId, out var known) && known.revision == revision) { line = known.line; return true; }
        if (!paths.TryGetPathPolyline(pathId, out var points) || points.Count < 2) return false;
        line = new VehiclePolyline(points);
        lines[pathId] = (revision, line);
        return true;
    }

    /// <summary>Fixed draw n (0-1) of spot i along one side of a street.</summary>
    private static float Unit(uint street, int i, uint n) => ParkedVehicleLayout.Unit(street * 7919u + (uint)i, n);

    private void Clear()
    {
        if (worker != null) RenderWorkScheduler.Stop(this, worker);
        worker = null;
        patches.Clear(); lines.Clear(); batches.Clear();
        hasLast = false;
        nextScan = 0f;
        if (!modelsReady) DisposeModels();
    }

    private void DisposeModels()
    {
        foreach (var model in models) model.Dispose();
        models.Clear();
    }

    private void OnDisable() => Clear();

    private void OnDestroy()
    {
        AssetPackStore.CityChanging -= ForgetModels;
        ForgetModels();
    }

    /// <summary>Release models on city switches, since the city's asset pack may differ.</summary>
    private void ForgetModels()
    {
        Clear();
        DisposeModels();
        modelsReady = false;
    }
}
