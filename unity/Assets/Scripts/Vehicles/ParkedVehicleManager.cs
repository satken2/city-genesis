using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Render the on-street parking stock as instanced stationary vehicles on nearby roads.
/// A road under repair (under_maintenance) shows roadworks in the parking slots instead: the parked vehicles are only left
/// undrawn, and the core's parking counts are untouched.
/// Streets where emergency vehicles gather (IncidentSceneManager) are cleared around them.
/// In unsafe areas (CityDataCache.StreetBlight) rusted wrecks take some of the slots, on top of the parked count.
/// </summary>
public sealed class ParkedVehicleManager : MonoBehaviour
{
    private static ParkedVehicleManager instance;
    private const float Radius = 480f;
    private const float CenterLead = 300f;   // Use the same management center as moving vehicles (VehicleManager.maxCenterLead).
    private const float ScanInterval = .5f;
    // Roadworks models (Models/Props) and their selection weights: mostly stripped pavement and cones, few machines.
    private static readonly (string name, int weight)[] RepairModels =
    {
        ("construction_patch", 5), ("construction_cones", 3), ("construction_material", 2),
        ("construction_roller", 1), ("construction_excavator", 1), ("construction_paver", 1),
    };
    private static readonly string[] WreckModels = { "derelict_car_0", "derelict_car_1" };
    private const float WreckShare = .4f;   // Share of a street's slots that wrecks take where blight is complete.
    private const float WreckSkew = 9f;     // Largest angle a wreck stands off the curb line (degrees).
    private readonly List<ParkedVehicleLayout.Model> models = new();
    private readonly List<int> wreckModels = new();   // Indices into models.
    private readonly List<PropRenderModel> renderModels = new();
    private readonly Dictionary<(Material, int), Material> paints = new();   // Body-paint material per VehiclePaint color index; owned here.
    private readonly Dictionary<int, Road> roads = new();
    private List<Batch> batches = new();
    private PathManager paths;
    private Coroutine worker;
    private int session = -1;
    private float nextScan;
    private Vector3 lastCenter;
    private VehicleModelResolver.InstanceView lastView;
    private bool hasCenter;
    private Vector3 trackedCenter;
    private bool hasTrackedCenter;
    private bool forceRebatch;
    private int incidents;               // IncidentSceneManager.Revision of the current batches.
    private bool modelsReady;

    private sealed class Road
    {
        public PathSummary data;
        public VehiclePolyline line;
        public long geometryRevision = -1;   // PathManager.GetPathGeometryRevision; -1 means unknown, requiring point-list comparison.
        public List<ParkedVehicleLayout.Placement> slots;
        public float width, sidewalk, divider;
        public CurbsideObstacles obstacles;  // Null while nothing stands there. Roadworks do not count: traffic keeps its lanes past them.
        public int lanes, direction, hand, count;
        public bool repair;
        public float wrecks;                 // Share of slots taken by wrecks.
    }

    private sealed class Batch
    {
        public PropRenderModel.Part part;
        public Matrix4x4[] matrices;
        public Bounds bounds;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<ParkedVehicleManager>() == null)
            new GameObject("ParkedVehicleManager").AddComponent<ParkedVehicleManager>();
    }

    private void Awake() => AssetPackStore.CityChanging += ForgetModels;

    private void OnEnable() => instance = this;

    /// <summary>What passing traffic must avoid on a road, or null. It covers the whole road whatever the camera shows, so moving the view never shifts traffic.</summary>
    public static CurbsideObstacles Obstacles(int pathId) =>
        instance != null && instance.roads.TryGetValue(pathId, out var road) ? road.obstacles : null;

    private void Update()
    {
        int currentSession = TransitDataStore.Ensure().Session;
        if (session != currentSession) { Clear(); session = currentSession; }
        if (!GraphicsConfig.Vehicles || GameStateManager.Instance == null || !GameStateManager.Instance.IsGameStarted())
        { Clear(); return; }
        if (paths == null) paths = FindAnyObjectByType<PathManager>();
        if (paths == null || Camera.main == null || CameraCellChecker.Instance == null) return;
        Vector3 center = VehicleManager.ResolveTrafficCenter(CameraCellChecker.Instance, CenterLead);
        // Restart scanning if the center jumps far. Keep roads because placement candidates are independent of center,
        // and continue rendering the old batch until the new one is ready.
        if (hasTrackedCenter && Utils.XZDistanceSquared(center, trackedCenter) > Radius * Radius)
        {
            if (worker != null) { RenderWorkScheduler.Stop(this, worker); worker = null; }
            nextScan = 0; forceRebatch = true;
        }
        trackedCenter = center; hasTrackedCenter = true;
        if (worker == null && Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanInterval;
            // This resident scan restarts every 0.5 seconds, so do not make initial-render completion wait for it.
            worker = RenderWorkScheduler.Start(this, Refresh(center), "parkedVehicles", () => false);
        }
    }

    private void LateUpdate()
    {
        if (VisualModeHandler.Instance != null && VisualModeHandler.Instance.GetMode(InputObjectType.PATH) == VisualMode.MODE_HIDDEN) return;
        var camera = Camera.main;
        if (camera == null) return;
        foreach (var batch in batches)
        {
            var parameters = new RenderParams(batch.part.material) { camera = camera, worldBounds = batch.bounds,
                shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            Graphics.RenderMeshInstanced(parameters, batch.part.mesh, batch.part.submesh, batch.matrices);
        }
    }

    public static bool Eligible(PathSummary path) => path != null && path.path_type == Constants.PATH_STREET
        && path.status == Constants.STATUS_ACTIVE && path.street_parking_capacity > 0
        && (path.parked_cars > 0 || UnderRepair(path) || Wrecks(path) > 0f);

    private static bool UnderRepair(PathSummary path) => path.under_maintenance == 1;

    private static float Wrecks(PathSummary path) =>
        CityDataCache.Instance == null || UnderRepair(path) ? 0f : CityDataCache.Instance.StreetBlight(path.path_id) * WreckShare;

    /// <summary>What stands in slot i of a road: its parked vehicle, a wreck, or nothing (-1). The slot's fixed priority decides, so wrecks stay put.</summary>
    private int Standing(Road road, int i)
    {
        var slot = road.slots[i];
        if (road.wrecks > 0f && wreckModels.Count > 0 && ParkedVehicleLayout.Unit(slot.priority, 1) < road.wrecks)
            return wreckModels[(int)(ParkedVehicleLayout.Unit(slot.priority, 2) * wreckModels.Count)];
        return i < road.count ? slot.model : -1;
    }

    private CurbsideObstacles FindObstacles(Road road)
    {
        var standing = new List<CurbsideObstacles.Standing>();
        for (int i = 0; i < road.slots.Count; i++)
        {
            int index = Standing(road, i);
            if (index < 0) continue;
            var slot = road.slots[i];
            Vector3 size = models[index].size;
            float skew = models[index].type == ParkedVehicleLayout.Wreck ? size.z * Mathf.Sin(WreckSkew * Mathf.Deg2Rad) : 0f;
            standing.Add(new CurbsideObstacles.Standing(slot.side, slot.distance - size.z * .5f, slot.distance + size.z * .5f, slot.offset - (size.x + skew) * .5f));
        }
        return standing.Count > 0 ? new CurbsideObstacles(standing, road.width * .5f - Mathf.Max(0, road.sidewalk), road.divider) : null;
    }

    private IEnumerator Refresh(Vector3 center)
    {
        try
        {
            var candidates = paths.GetPathsNearCircle(center, Radius);
            candidates.RemoveAll(path => !Eligible(path) || ObjectVisibilityFilter.IsHidden(InputObjectType.PATH, path.path_id));
            if (candidates.Count > 0 && !modelsReady)
            {
                if (ModelManager.Instance == null) yield break;
                // Discard partial previous loads. models and renderModels correspond by index, so do not append midway.
                DisposeModels();
                foreach (int type in new[] { Constants.VEHICLE_STANDARD, Constants.VEHICLE_COMMERCIAL, Constants.VEHICLE_TRUCK })
                {
                    var variants = ModelWeights.Models(VehicleModelResolver.Unit(type));
                    for (int i = 0; i < Mathf.Max(1, variants.Count); i++)
                    {
                        int variant = variants.Count > 0 ? variants[i].Id : 0;
                        int weight = variants.Count > 0 ? variants[i].Weight : 1;
                        // Share ground-contact origin, forward-axis, and LOD resolution with moving vehicles. Create no per-entity GameObjects.
                        var template = VehicleModelResolver.CreateInstance(type, variant, transform);
                        var model = new PropRenderModel(template);
                        Destroy(template);
                        renderModels.Add(model);
                        models.Add(new ParkedVehicleLayout.Model { type = type, variant = variant, weight = weight, size = model.bounds.size });
                        yield return RenderWorkScheduler.Continue;
                    }
                }
                foreach (var (name, weight) in RepairModels)
                {
                    var model = new PropRenderModel(name);
                    if (model.normal.Count == 0) { model.Dispose(); continue; }
                    renderModels.Add(model);
                    models.Add(new ParkedVehicleLayout.Model { type = ParkedVehicleLayout.RepairWork, weight = weight, size = model.bounds.size });
                    yield return RenderWorkScheduler.Continue;
                }
                foreach (string name in WreckModels)
                {
                    var model = new PropRenderModel(name);
                    if (model.normal.Count == 0) { model.Dispose(); continue; }
                    wreckModels.Add(models.Count);
                    renderModels.Add(model);
                    models.Add(new ParkedVehicleLayout.Model { type = ParkedVehicleLayout.Wreck, weight = 1, size = model.bounds.size });
                    yield return RenderWorkScheduler.Continue;
                }
                modelsReady = true;
            }
            int currentIncidents = IncidentSceneManager.Revision;
            bool changed = forceRebatch || !hasCenter || currentIncidents != incidents || Utils.XZDistanceSquared(center, lastCenter) > 1f;
            var seen = new HashSet<int>();
            foreach (var candidate in candidates)
            {
                // Always check the latest cache for roads removed or refetched during a yield.
                var data = paths.GetPathData(candidate.path_id);
                if (!Eligible(data) || paths.GetPathObject(data.path_id) == null) continue;
                roads.TryGetValue(data.path_id, out var road);
                long revision = paths.GetPathGeometryRevision(data.path_id);
                VehiclePolyline line;
                if (road != null && revision != -1 && revision == road.geometryRevision && road.data == data) line = road.line;
                else
                {
                    if (!paths.TryGetPathPolyline(data.path_id, out var points)) continue;
                    line = road != null && VehiclePolyline.SameSource(road.line, points) ? road.line : new VehiclePolyline(points);
                }
                if (line.Length <= ParkedVehicleLayout.EndMargin * 2 || line.InsideIntervals(center, Radius).Count == 0) continue;
                RoadPath.GetPathMasterParams(data, out float width, out float sidewalk, out _, out _, out int lanes,
                    out _, out float divider, out _, out _, out _, out _);
                seen.Add(data.path_id);
                int hand = CityInfoStore.TrafficHand;
                bool repair = UnderRepair(data);
                if (road == null || road.width != width || road.sidewalk != sidewalk || road.repair != repair ||
                    road.divider != divider || road.lanes != lanes || road.direction != data.travel_direction || road.hand != hand || road.line != line)
                {
                    road = new Road { data = data, line = line, geometryRevision = revision, width = width, sidewalk = sidewalk, divider = divider,
                        lanes = lanes, direction = data.travel_direction, hand = hand, repair = repair,
                        slots = ParkedVehicleLayout.Build(line, data.path_id, width, sidewalk, divider, lanes, data.travel_direction, hand, models, repair) };
                    roads[data.path_id] = road;
                    changed = true;
                }
                else { road.data = data; road.geometryRevision = revision; }
                int count = repair ? Mathf.CeilToInt(road.slots.Count * ParkedVehicleLayout.RepairFill)
                    : ParkedVehicleLayout.Count(data.parked_cars, road.slots.Count, data.path_id);
                float wrecks = Wrecks(data);
                if (count != road.count || wrecks != road.wrecks)
                {
                    road.count = count;
                    road.wrecks = wrecks;
                    road.obstacles = repair ? null : FindObstacles(road);
                    changed = true;
                }
                yield return RenderWorkScheduler.Continue;
            }
            foreach (int id in new List<int>(roads.Keys))
                if (!seen.Contains(id)) { roads.Remove(id); changed = true; }
            var camera = Camera.main;
            var view = camera == null ? default : new VehicleModelResolver.InstanceView(camera);
            if (!changed && !view.Changed(lastView)) yield break;
            // Row 0 of a model holds every placement; row 1 + c holds those painted with VehiclePaint color c.
            int rows = 1 + VehiclePaint.Colors.Count;
            var placements = new Dictionary<(int model, DrawLod lod), List<Matrix4x4>[]>();
            foreach (var entry in roads)
            {
                if (!Eligible(paths.GetPathData(entry.Key)) || ObjectVisibilityFilter.IsHidden(InputObjectType.PATH, entry.Key)) continue;
                var road = entry.Value;
                for (int i = 0; i < road.slots.Count; i++)
                {
                    var p = road.slots[i];
                    int standing = Standing(road, i);
                    if (standing < 0) continue;
                    bool wreck = models[standing].type == ParkedVehicleLayout.Wreck;
                    if (Utils.XZDistanceSquared(p.position, center) > Radius * Radius || IncidentSceneManager.Clears(p.position)) continue;
                    var rotation = wreck ? p.rotation * Quaternion.Euler(0f, (ParkedVehicleLayout.Unit(p.priority, 3) - .5f) * 2f * WreckSkew, 0f) : p.rotation;
                    var matrix = Matrix4x4.TRS(p.position, rotation, Vector3.one);
                    var lod = road.repair ? DrawLod.Normal : view.SelectRoad(renderModels[standing].bounds, matrix);
                    if (!placements.TryGetValue((standing, lod), out var group))
                        placements[(standing, lod)] = group = new List<Matrix4x4>[rows];
                    (group[0] ??= new List<Matrix4x4>()).Add(matrix);
                    // The slot's fixed priority keeps a parked car's color while counts and the camera change.
                    int paint = wreck ? -1 : VehiclePaint.PickIndex(p.priority);
                    if (paint >= 0) (group[1 + paint] ??= new List<Matrix4x4>()).Add(matrix);
                }
                yield return RenderWorkScheduler.Continue;
            }
            var next = new List<Batch>();
            foreach (var (key, group) in placements)
            foreach (var part in Parts(renderModels[key.model], key.lod))
            {
                bool painted = rows > 1 && VehiclePaint.IsPaint(part.material);
                for (int row = painted ? 1 : 0; row < (painted ? rows : 1); row++)
                {
                    var placed = group[row];
                    if (placed == null) continue;
                    var drawn = painted ? new PropRenderModel.Part { mesh = part.mesh, submesh = part.submesh, local = part.local,
                        material = Paint(part.material, row - 1) } : part;
                    for (int start = 0; start < placed.Count; start += 511)
                    {
                        var batch = new Batch { part = drawn, matrices = new Matrix4x4[Mathf.Min(511, placed.Count - start)] };
                        for (int i = 0; i < batch.matrices.Length; i++)
                        {
                            batch.matrices[i] = placed[start + i] * part.local;
                            var bounds = Utils.TransformBounds(part.mesh.bounds, batch.matrices[i]);
                            if (i == 0) batch.bounds = bounds; else batch.bounds.Encapsulate(bounds);
                        }
                        next.Add(batch);
                        yield return RenderWorkScheduler.Continue;
                    }
                }
            }
            batches = next;
            lastView = view;
            lastCenter = center; hasCenter = true; forceRebatch = false; incidents = currentIncidents;
        }
        finally { worker = null; }
    }

    private static List<PropRenderModel.Part> Parts(PropRenderModel model, DrawLod lod) =>
        lod == DrawLod.Close ? model.close : lod == DrawLod.Far ? model.far : model.normal;

    private Material Paint(Material source, int color)
    {
        if (!paints.TryGetValue((source, color), out var material))
            paints[(source, color)] = material = VehicleRepaint.Tint(source, VehiclePaint.Colors[color]);
        return material;
    }

    /// <summary>Release the models with the paint materials cloned from them.</summary>
    private void DisposeModels()
    {
        foreach (var material in paints.Values) if (material != null) Destroy(material);
        paints.Clear();
        foreach (var model in renderModels) model.Dispose();
        renderModels.Clear(); models.Clear(); wreckModels.Clear();
    }

    private void Clear()
    {
        if (worker != null) RenderWorkScheduler.Stop(this, worker);
        worker = null;
        roads.Clear(); batches.Clear(); hasCenter = false; hasTrackedCenter = false; forceRebatch = false; nextScan = 0;
        if (!modelsReady) DisposeModels();
    }

    private void OnDisable()
    {
        if (instance == this) instance = null;
        Clear();
    }

    private void OnDestroy()
    {
        AssetPackStore.CityChanging -= ForgetModels;
        ForgetModels();
    }

    /// <summary>Release models on city switches and destruction, forcing reload because the city's asset pack may differ.</summary>
    private void ForgetModels()
    {
        Clear();
        DisposeModels();
        modelsReady = false;
    }
}
