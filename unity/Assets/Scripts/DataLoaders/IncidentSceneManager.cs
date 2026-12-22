using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Emergency vehicles gathered on the street in front of burning buildings and crime scenes: fire engines throwing water on the
/// fire, police cars around a cordoned sidewalk, with flashing beacons and sirens. The flames themselves are FireEffectManager's.
/// AlertManager passes the same alert response here; nothing is asked of the core and nothing is reported back.
///
/// A scene is laid out once the road in front of the building is drawn, and again only when that road's shape changes.
/// While it stands, parked cars around it are not drawn (<see cref="Clears"/>), ordinary cars stay off its road
/// (<see cref="Closes"/>), and pedestrians do not show inside the cordon (<see cref="Passage"/>).
/// Buildings no road reaches have no scene. Follows the Vehicles graphics setting.
/// </summary>
public sealed class IncidentSceneManager : MonoBehaviour
{
    public static IncidentSceneManager Instance { get; private set; }

    private const float MaxDistance = 1000f;       // From the camera to the building (m).
    private const float ScanInterval = .25f;
    private const int MaxLights = 4;               // Scenes nearest the camera that light their surroundings at night.
    private const float BeaconRate = 2.2f;         // Alternations of a vehicle's two lamps per second.

    private const float StandGap = 2f;             // Between vehicles, and from the road's ends (m).
    private const float StandReach = 45f;          // Farthest a vehicle stands along the road from the front of the building (m).
    private const float CurbMargin = .1f;
    private const float PoliceYaw = 9f;            // Largest angle a police car stands off the curb line (degrees).
    private const float ClearMargin = 25f;         // Parked cars are cleared this far beyond the vehicles, on the street and on sites (m).

    private const float WaterReach = 60f;          // Farthest an engine throws water (m).
    private const float LadderPitch = 60f;         // LADDER_PITCH of the model job: the basket is level at this angle.
    private const float LadderTip = 7.8f;          // Horizontal reach of the raised ladder with its basket (m).
    private const float LadderTop = 14f;           // Height of the basket above the road (m). It swings clear of buildings taller than this.

    private const float CordonHalf = 14f;          // Longest cordoned stretch either side of the middle of the frontage (m).
    private const float CordonSpan = 2.6f;         // Spacing of the cordon's posts (m).
    private const float CordonModelLength = 2f;

    private const string EnginePath = "Models/Props/fire_engine_0", LadderEnginePath = "Models/Props/fire_engine_1";
    private const string LadderPath = "Models/Props/fire_ladder", PolicePath = "Models/Props/police_car";
    private const string CordonPath = "Models/Props/cordon_tape";

    private enum Kind { Fire, Crime }

    private struct Beacon
    {
        public Vector3 position;
        public bool red, odd;
        public float phase;
    }

    private sealed class Scene
    {
        public Kind kind;
        public AlertItem item;
        public Vector3 center;                     // Building center (y is unused).
        public bool ready, visible;
        public int path, side;
        public (long revision, int variant, int direction, int hand) road;
        public bool refused;                       // No vehicle fits on the road in this state.
        public GameObject root;
        public Light light;
        public Vector3 middle;                     // Of the vehicles.
        public float clearRadius;
        public float cordonFrom, cordonTo;
        public readonly List<(float from, float to)> stands = new();
        public readonly List<Beacon> beacons = new();
        public readonly List<ParticleSystem> water = new();
    }

    private static readonly List<Scene> standing = new();   // Scenes laid out now.
    private readonly Dictionary<(Kind, int), Scene> scenes = new();
    private readonly HashSet<(Kind, int)> seen = new();
    private readonly List<(Kind, int)> stale = new();
    private readonly List<Scene> waiting = new(), lit = new();
    private readonly List<Matrix4x4> red = new(), blue = new();
    private readonly RoadLightBatch redLamps = new(RoadLightBatch.Kind.BeaconRed), blueLamps = new(RoadLightBatch.Kind.BeaconBlue);
    private PathManager paths;
    private float nextScan;

    /// <summary>Changes whenever the areas cleared of parked cars change.</summary>
    public static int Revision { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance == null) new GameObject("IncidentSceneManager").AddComponent<IncidentSceneManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        AssetPackStore.CityChanging += ClearAll;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        AssetPackStore.CityChanging -= ClearAll;
        ClearAll();
        redLamps.Dispose();
        blueLamps.Dispose();
        Instance = null;
    }

    /// <summary>Whether parked cars at a position give way to emergency vehicles.</summary>
    public static bool Clears(Vector3 position)
    {
        foreach (var scene in standing)
            if (Utils.XZDistanceSquared(position, scene.middle) < scene.clearRadius * scene.clearRadius) return true;
        return false;
    }

    /// <summary>Whether emergency vehicles close a road to ordinary cars.</summary>
    public static bool Closes(int pathId)
    {
        foreach (var scene in standing) if (scene.path == pathId) return true;
        return false;
    }

    /// <summary>How much of a pedestrian shows at distance s on one side of a road: 0 inside a cordon, 1 from a meter outside it.</summary>
    public static float Passage(int pathId, int side, float s)
    {
        float open = 1f;
        foreach (var scene in standing)
            if (scene.path == pathId && scene.side == side && scene.cordonTo > scene.cordonFrom)
                open = Mathf.Min(open, Mathf.Clamp01(Mathf.Max(scene.cordonFrom - s, s - scene.cordonTo)));
        return open;
    }

    public void ApplyAlerts(List<AlertItem> agents)
    {
        seen.Clear();
        if (agents != null)
            foreach (var item in agents)
            {
                if (item.center_point == null || item.center_point.Count < 2) continue;
                if (FireEffectManager.ResolveKind(item) == FireEffectFactory.PlumeKind.Blaze) Keep(Kind.Fire, item);
                if ((item.alert & Constants.ALERT_AGENT_CRIME) != 0) Keep(Kind.Crime, item);
            }
        stale.Clear();
        foreach (var key in scenes.Keys) if (!seen.Contains(key)) stale.Add(key);
        foreach (var key in stale)
        {
            Dismiss(scenes[key]);
            scenes.Remove(key);
        }
        nextScan = 0f;
    }

    private void Keep(Kind kind, AlertItem item)
    {
        seen.Add((kind, item.id));
        if (!scenes.TryGetValue((kind, item.id), out var scene)) scenes.Add((kind, item.id), scene = new Scene { kind = kind });
        scene.item = item;
        scene.center = new Vector3(item.center_point[0], 0f, item.center_point[1]);
    }

    public void ClearAll()
    {
        foreach (var scene in scenes.Values) Dismiss(scene);
        scenes.Clear();
    }

    /// <summary>Send a scene's vehicles away. It is laid out again if the scene stays.</summary>
    private static void Dismiss(Scene scene)
    {
        if (!scene.ready) return;
        Show(scene, false);
        if (scene.root != null) Destroy(scene.root);
        scene.root = null;
        scene.light = null;
        scene.ready = false;
        scene.cordonFrom = scene.cordonTo = 0f;
        scene.stands.Clear();
        scene.beacons.Clear();
        scene.water.Clear();
        standing.Remove(scene);
        ClearingChanged(scene);
    }

    private static void ClearingChanged(Scene scene)
    {
        Revision++;
        InstancedPartRenderer.MarkDirty(scene.middle, scene.clearRadius);
    }

    private void Update()
    {
        if (scenes.Count == 0 || Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + ScanInterval;
        var camera = Camera.main;
        if (paths == null) paths = FindAnyObjectByType<PathManager>();
        if (camera == null || paths == null || CityDataCache.Instance == null || ModelManager.Instance == null) return;
        Vector3 eye = camera.transform.position;
        bool show = GraphicsConfig.Vehicles && !UndergroundView.IsActive
            && (GameStateManager.Instance == null || GameStateManager.Instance.IsWorldVisible)
            && (VisualModeHandler.Instance == null || VisualModeHandler.Instance.GetMode(InputObjectType.PATH) != VisualMode.MODE_HIDDEN);
        waiting.Clear();
        foreach (var scene in scenes.Values)
        {
            if (scene.ready && (!GraphicsConfig.Vehicles || !Current(scene))) Dismiss(scene);
            if (!scene.ready && show && Near(scene, eye)) waiting.Add(scene);
        }
        // One scene per scan, nearest first, spreads the work when many come into range together.
        waiting.Sort((a, b) => (a.center - eye).sqrMagnitude.CompareTo((b.center - eye).sqrMagnitude));
        foreach (var scene in waiting) if (LayOut(scene)) break;
        lit.Clear();
        foreach (var scene in standing)
        {
            var road = paths.GetPathObject(scene.path);
            Show(scene, show && Near(scene, eye) && road != null && road.activeInHierarchy
                && !ObjectVisibilityFilter.IsHidden(InputObjectType.PATH, scene.path));
            if (scene.visible) lit.Add(scene);
        }
        lit.Sort((a, b) => (a.middle - eye).sqrMagnitude.CompareTo((b.middle - eye).sqrMagnitude));
        for (int i = 0; i < lit.Count; i++) lit[i].light.enabled = i < MaxLights && NightLights.Level > 0f;
    }

    private static bool Near(Scene scene, Vector3 eye) => (scene.center - eye).sqrMagnitude <= MaxDistance * MaxDistance;

    /// <summary>Whether the road still has the shape the scene was laid out on. A road that is not drawn keeps its scene, hidden.</summary>
    private bool Current(Scene scene)
    {
        var road = paths.GetPathData(scene.path);
        return road == null || paths.GetPathObject(scene.path) == null || RoadState(road) == scene.road;
    }

    private (long, int, int, int) RoadState(PathSummary road) =>
        (paths.GetPathGeometryRevision(road.path_id), road.path_variant, road.travel_direction, CityInfoStore.TrafficHand);

    private static void Show(Scene scene, bool visible)
    {
        if (scene.visible == visible) return;
        scene.visible = visible;
        if (scene.root != null) scene.root.SetActive(visible);
        var sound = scene.kind == Kind.Fire ? ConstructionAmbience.Kind.Fire : ConstructionAmbience.Kind.Crime;
        if (!visible) { ConstructionAmbience.Unregister(sound, scene.item.id); return; }
        ConstructionAmbience.Register(sound, scene.item.id, new[] { scene.middle });
        foreach (var system in scene.water) PauseableParticles.Play(system);
    }

    /// <summary>Lay a scene out on the road its building fronts. False while that road, or a model, is not available.</summary>
    private bool LayOut(Scene scene)
    {
        var cache = CityDataCache.Instance;
        if (!cache.TryGetBuilding(scene.item.id, out var building) || !cache.TryGetParcel(building.parcel_id, out var parcel)) return false;
        var road = paths.GetPathData(parcel.front_path_id);
        if (road == null || road.status != Constants.STATUS_ACTIVE || road.path_type is not (Constants.PATH_STREET or Constants.PATH_WALKWAY)
            || paths.GetPathObject(road.path_id) == null) return false;
        var state = RoadState(road);
        if ((scene.refused && state == scene.road) || !paths.TryGetPathPolyline(road.path_id, out var points)) return false;
        var line = new VehiclePolyline(points);
        RoadPath.GetPathMasterParams(road, out float width, out float sidewalk, out _, out _, out _, out _, out _, out _, out _, out _, out _);
        sidewalk = Mathf.Max(0f, sidewalk);
        bool fronting = RoadsideAccess.TryGetFrontage(line, width * .5f, parcel, out float from, out float to, out float side);
        if (!fronting)
        {
            from = to = line.Project(scene.center);
            line.Sample(from, true, out var foot, out var tangent);
            side = Vector3.Dot(Vector3.Cross(Vector3.up, tangent), scene.center - foot) < 0f ? -1f : 1f;
        }
        FireEffectManager.TryResolvePlacement(scene.item, BuildingManager.Instance?.GetBuildingObject(scene.item.id), out var ground, out float radius, out float height);

        scene.path = road.path_id;
        scene.side = (int)side;
        scene.road = state;
        float front = (from + to) * .5f, curb = width * .5f - sidewalk;
        var parts = new List<InstancedPartRenderer.Instance>();
        var poses = new List<(string path, Matrix4x4 pose)>();
        foreach (string path in Vehicles(scene.kind, scene.item.id, radius))
        {
            var model = InstancedPartRenderer.GetModel(path, road: true);
            if (model?.render == null || model.render.normal.Count == 0) { scene.stands.Clear(); return false; }
            Vector3 size = model.render.bounds.size;
            if (!TryStand(scene, line, front, size.z, out float s)) break;
            scene.stands.Add((s - size.z * .5f, s + size.z * .5f));
            bool forward = road.travel_direction == Constants.DIR_FORWARD || (road.travel_direction == Constants.DIR_BOTH
                && scene.side == (CityInfoStore.TrafficHand == Constants.TRAFFIC_HAND_LEFT ? -1 : 1));
            line.Sample(s, true, out var center, out var tangent);
            Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
            float yaw = scene.kind == Kind.Crime ? (ParkedVehicleLayout.Unit((uint)scene.item.id, (uint)poses.Count) - .5f) * 2f * PoliceYaw : 0f;
            var pose = Matrix4x4.TRS(
                center + right * (side * Mathf.Max(0f, curb - CurbMargin - size.x * .5f)) + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE,
                Quaternion.LookRotation(forward ? tangent : -tangent, Vector3.up) * Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            poses.Add((path, pose));
            parts.Add(new InstancedPartRenderer.Instance { path = path, local = pose });
        }
        scene.refused = poses.Count == 0;
        if (scene.refused) return false;

        scene.root = new GameObject($"IncidentScene_{scene.kind}_{scene.item.id}");
        scene.root.transform.SetParent(transform, false);
        scene.root.SetActive(false);
        Vector3 middle = Vector3.zero;
        foreach (var (_, pose) in poses) middle += (Vector3)pose.GetColumn(3) / poses.Count;
        scene.middle = middle;
        foreach (var (path, pose) in poses)
        {
            float phase = ParkedVehicleLayout.Unit((uint)scene.item.id, (uint)(20 + scene.beacons.Count));
            foreach (var (name, at) in Marks(path))
            {
                if (name.StartsWith("beacon_"))
                    scene.beacons.Add(new Beacon { position = pose.MultiplyPoint3x4(at), red = name.StartsWith("beacon_red"),
                        odd = (name[name.LastIndexOf('_') + 1] & 1) != 0, phase = phase });
                else if (name.StartsWith("nozzle")) Spray(scene, building, pose.MultiplyPoint3x4(at), ground.y + Mathf.Clamp(height * .65f, 2f, 26f), .1f);
                else if (name.StartsWith("ladder")) RaiseLadder(scene, building, pose.MultiplyPoint3x4(at), ground.y, height, parts);
            }
        }
        if (scene.kind == Kind.Crime && fronting) Cordon(scene, line, road, width, sidewalk, from, to, parts);
        InstancedPartMember.Add(scene.root, parts, road: true);

        scene.light = new GameObject("BeaconLight").AddComponent<Light>();
        scene.light.transform.SetParent(scene.root.transform, false);
        scene.light.transform.position = middle + Vector3.up * 5f;
        scene.light.type = LightType.Point;
        scene.light.range = 30f;
        scene.light.intensity = 6f;
        scene.light.shadows = LightShadows.None;
        scene.light.enabled = false;

        scene.clearRadius = ClearMargin;
        foreach (var (_, pose) in poses) scene.clearRadius = Mathf.Max(scene.clearRadius, Vector3.Distance(middle, pose.GetColumn(3)) + ClearMargin);
        scene.ready = true;
        standing.Add(scene);
        ClearingChanged(scene);
        return true;
    }

    /// <summary>Vehicles that come, in the order they take their places from the front of the building outward.</summary>
    private static IEnumerable<string> Vehicles(Kind kind, int id, float radius)
    {
        int count = kind == Kind.Fire ? Mathf.Clamp(2 + Mathf.FloorToInt(radius / 12f), 2, 4) : 2 + (id & 1);
        for (int i = 0; i < count; i++)
            yield return kind == Kind.Crime ? PolicePath : i == 1 ? LadderEnginePath : EnginePath;
    }

    /// <summary>Nearest free place along the curb to the front of the building. Neighboring scenes share the same curb.</summary>
    private static bool TryStand(Scene scene, VehiclePolyline line, float front, float length, out float s)
    {
        float half = length * .5f;
        for (float d = 0f; d <= StandReach; d += .5f)
            for (int sign = 1; sign >= -1; sign -= 2)
            {
                s = front + sign * d;
                if (s - half < StandGap || s + half > line.Length - StandGap || Taken(scene, s, half)) continue;
                bool free = true;
                foreach (var other in standing)
                    if (other.path == scene.path && other.side == scene.side && Taken(other, s, half)) { free = false; break; }
                if (free) return true;
            }
        s = 0f;
        return false;
    }

    private static bool Taken(Scene scene, float s, float half)
    {
        foreach (var (from, to) in scene.stands) if (s + half + StandGap > from && s - half - StandGap < to) return true;
        return false;
    }

    /// <summary>Marker empties of a vehicle model (beacons, nozzles, the ladder's pivot), relative to the model's origin.</summary>
    private static IEnumerable<(string name, Vector3 at)> Marks(string path)
    {
        var prefab = ModelManager.Instance.GetModel(path, true);
        if (prefab == null) yield break;
        foreach (var node in prefab.GetComponentsInChildren<Transform>(true))
            if (node != prefab.transform) yield return (node.name, prefab.transform.InverseTransformPoint(node.position));
    }

    /// <summary>Throw water from a nozzle onto the building, inward of its nearest wall by the share depth of the way to the center.</summary>
    private static void Spray(Scene scene, BuildingSummary building, Vector3 nozzle, float height, float depth)
    {
        Vector3 aim = Vector3.Lerp(NearestWall(building, scene.center, nozzle), scene.center, depth);
        aim.y = height;
        if (Utils.XZDistanceSquared(nozzle, aim) > WaterReach * WaterReach) return;
        FireEffectFactory.CreateWaterJet(nozzle, aim, scene.root.transform).GetComponentsInChildren(true, found);
        scene.water.AddRange(found);
    }

    private static readonly List<ParticleSystem> found = new();

    /// <summary>
    /// Raise the ladder toward the building and throw water down from its basket. In front of a building taller than the ladder,
    /// swing it along the road just far enough to keep the basket out of the wall.
    /// </summary>
    private static void RaiseLadder(Scene scene, BuildingSummary building, Vector3 pivot, float ground, float height, List<InstancedPartRenderer.Instance> parts)
    {
        Vector3 wall = NearestWall(building, scene.center, pivot) - pivot;
        wall.y = 0f;
        float room = wall.magnitude - 1f;
        Quaternion heading = wall.sqrMagnitude > .01f ? Quaternion.LookRotation(wall) : Quaternion.identity;
        if (height > LadderTop - 2f && room < LadderTip)
        {
            float swing = Mathf.Acos(Mathf.Clamp01(room / LadderTip)) * Mathf.Rad2Deg;
            Vector3 toCenter = scene.center - pivot;
            heading *= Quaternion.Euler(0f, Vector3.Dot(heading * Vector3.right, toCenter) < 0f ? -swing : swing, 0f);
        }
        var pose = Matrix4x4.TRS(pivot, heading * Quaternion.Euler(-LadderPitch, 0f, 0f), Vector3.one);
        parts.Add(new InstancedPartRenderer.Instance { path = LadderPath, local = pose });
        foreach (var (name, at) in Marks(LadderPath))
            if (name.StartsWith("nozzle"))
            {
                Vector3 nozzle = pose.MultiplyPoint3x4(at);
                Spray(scene, building, nozzle, Mathf.Min(ground + height * .9f, nozzle.y + 3f), .4f);
            }
    }

    /// <summary>Nearest point of the building's outline to a position. y is unused.</summary>
    private static Vector3 NearestWall(BuildingSummary building, Vector3 center, Vector3 position)
    {
        var outline = building.polygonArray;
        if (outline == null || outline.Length < 3) return center;
        var from = new Vector2(position.x - center.x, position.z - center.z);
        Vector2 best = Vector2.zero;
        float nearest = float.MaxValue;
        for (int i = 0; i < outline.Length; i++)
        {
            float[] a = outline[i], b = outline[(i + 1) % outline.Length];
            var point = PolylineUtils.ClosestPointOnSegment(from, new Vector2(a[0], a[1]), new Vector2(b[0], b[1]));
            float distance = (point - from).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            best = point;
        }
        return center + new Vector3(best.x, 0f, best.y);
    }

    /// <summary>Tape off the sidewalk in front of the site: out from the site to the curb, along it, and back. Without a sidewalk, along the site only.</summary>
    private static void Cordon(Scene scene, VehiclePolyline line, PathSummary road, float width, float sidewalk, float from, float to,
        List<InstancedPartRenderer.Instance> parts)
    {
        float middle = (from + to) * .5f;
        from = Mathf.Max(from, middle - CordonHalf);
        to = Mathf.Min(to, middle + CordonHalf);
        PedestrianManager.ResolveBand(road.path_type, road.path_variant, width, sidewalk, 0f, 0f, out _, out _, out float surface, out _);
        float site = width * .5f - .15f, curb = width * .5f - sidewalk + .35f;
        bool around = site - curb > .8f;
        var posts = new List<Vector3>();
        void Post(float s, float lateral)
        {
            line.Sample(s, true, out var center, out var tangent);
            posts.Add(center + Vector3.Cross(Vector3.up, tangent).normalized * (scene.side * lateral) + Vector3.up * surface);
        }
        if (around) Post(from, site);
        int spans = Mathf.Max(1, Mathf.CeilToInt((to - from) / CordonSpan));
        for (int i = 0; i <= spans; i++) Post(Mathf.Lerp(from, to, i / (float)spans), around ? curb : site);
        if (around) Post(to, site);
        for (int i = 1; i < posts.Count; i++)
        {
            Vector3 span = posts[i] - posts[i - 1];
            parts.Add(new InstancedPartRenderer.Instance { path = CordonPath, local = Matrix4x4.TRS((posts[i] + posts[i - 1]) * .5f,
                Quaternion.LookRotation(span), new Vector3(1f, 1f, span.magnitude / CordonModelLength)) });
        }
        if (around) { scene.cordonFrom = from; scene.cordonTo = to; }
    }

    private void LateUpdate()
    {
        var camera = Camera.main;
        if (standing.Count == 0 || camera == null) return;
        red.Clear();
        blue.Clear();
        foreach (var scene in standing)
        {
            if (!scene.visible) continue;
            foreach (var beacon in scene.beacons)
                if (Odd(beacon.phase) == beacon.odd) (beacon.red ? red : blue).Add(Matrix4x4.Translate(beacon.position));
            if (scene.light.enabled) scene.light.color = scene.kind == Kind.Crime && Odd(0f) ? new Color(.2f, .4f, 1f) : new Color(1f, .1f, .06f);
            if (scene.kind == Kind.Fire && scene.light.enabled) scene.light.intensity = Odd(0f) ? 6f : 1.5f;
        }
        redLamps.Draw(camera, red);
        blueLamps.Draw(camera, blue);
    }

    /// <summary>Which of a vehicle's two lamps is on now: false for the even one, true for the odd one.</summary>
    private static bool Odd(float phase) => Mathf.Repeat(TrafficClock.Time * BeaconRate * .5f + phase, 1f) >= .5f;
}
