using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Unity rolls each accident's look and keeps it across display eviction within the same epoch.
/// The core flags at most one accident per road, so draw one wrecked car per road, independent of moving traffic.
/// </summary>
public sealed class TrafficAccidentEffectManager : MonoBehaviour
{
    public static TrafficAccidentEffectManager Instance { get; private set; }
    private const float MaxDistance = 1000f;
    private static readonly int[] VehicleTypes = { Constants.VEHICLE_STANDARD, Constants.VEHICLE_COMMERCIAL, Constants.VEHICLE_TRUCK };
    // 四輪・側面・屋根のどれかで支えられる姿勢だけを選ぶ。左右の横転は等確率。
    private static readonly float[] Rolls = { 0f, 0f, 0f, 90f, 180f };
    private readonly System.Random random = new();
    private readonly Dictionary<int, Accident> accidents = new();
    private readonly HashSet<int> pending = new();
    private readonly HashSet<int> seen = new();
    private readonly List<int> stale = new();
    private PathManager paths;
    private Coroutine worker;
    private int? epoch;
    private float nextCull;

    private sealed class Accident
    {
        public int Type, ModelSeed;
        public float Progress, Lane, Yaw, Roll;
        public bool Forward, Underground, Ready;
        public GameObject Root, Car, Fire;
        public Bounds Bounds;
        public PathSummary Data;
        public long Revision = -1;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance == null) new GameObject("TrafficAccidentEffectManager").AddComponent<TrafficAccidentEffectManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        paths = FindAnyObjectByType<PathManager>();
        AssetPackStore.CityChanging += ClearAll;
        UndergroundView.Changed += RefreshVisibility;
    }

    private void OnDestroy()
    {
        AssetPackStore.CityChanging -= ClearAll;
        UndergroundView.Changed -= RefreshVisibility;
        if (Instance == this) Instance = null;
    }

    private void OnDisable()
    {
        if (worker != null) { RenderWorkScheduler.Stop(this, worker); worker = null; }
    }

    public void ApplyAlerts(List<AlertItem> items, int? resultEpoch)
    {
        if (epoch != resultEpoch) { ClearAll(); epoch = resultEpoch; }
        seen.Clear();
        if (items != null)
        {
            foreach (var item in items)
            {
                if ((item.alert & Constants.ALERT_PATH_ACCIDENT) == 0 || item.status != Constants.STATUS_ACTIVE) continue;
                seen.Add(item.id);
                if (!accidents.ContainsKey(item.id))
                {
                    accidents.Add(item.id, new Accident
                    {
                        Type = VehicleTypes[random.Next(VehicleTypes.Length)], ModelSeed = random.Next(),
                        Progress = (float)random.NextDouble(), Lane = (float)random.NextDouble(),
                        Forward = random.Next(2) == 0, Yaw = (18f + (float)random.NextDouble() * 47f) * (random.Next(2) == 0 ? -1 : 1),
                        Roll = Rolls[random.Next(Rolls.Length)] * (random.Next(2) == 0 ? -1 : 1),
                    });
                }
                pending.Add(item.id);
            }
        }
        stale.Clear();
        foreach (int id in accidents.Keys) if (!seen.Contains(id)) stale.Add(id);
        foreach (int id in stale)
        {
            DestroyRoot(accidents[id]);
            accidents.Remove(id);
            pending.Remove(id);
        }
        RefreshVisibility();
    }

    /// <summary>道路の公開・退避・再生成の通知をまとめ、事故のある道路だけを次の描画予算で合わせる。</summary>
    public void RefreshPath(int id)
    {
        if (accidents.ContainsKey(id)) pending.Add(id);
    }

    // 事故の位置と姿勢は描画時の抽選で決まる。道路の中央やモデルの原点と車体の中心は一致しない。
    internal bool TryGetVehicleCenter(int pathId, out Vector3 center)
    {
        center = default;
        if (!accidents.TryGetValue(pathId, out var accident) || !accident.Ready || accident.Car == null) return false;
        center = accident.Car.transform.TransformPoint(accident.Bounds.center);
        return true;
    }

    public void ClearAll()
    {
        if (worker != null) { RenderWorkScheduler.Stop(this, worker); worker = null; }
        foreach (var accident in accidents.Values) DestroyRoot(accident);
        accidents.Clear(); pending.Clear(); epoch = null;
    }

    private static void DestroyRoot(Accident accident)
    {
        if (accident.Root == null) return;
        accident.Root.SetActive(false);
        Destroy(accident.Root);
    }

    private void Update()
    {
        if (worker == null && pending.Count > 0 && paths != null)
            worker = RenderWorkScheduler.Start(this, Synchronize(), "trafficAccidents", () => pending.Count > 0);
        if (Time.unscaledTime >= nextCull)
        {
            nextCull = Time.unscaledTime + .25f;
            RefreshVisibility();
        }
    }

    private IEnumerator Synchronize()
    {
        try
        {
            while (pending.Count > 0)
            {
                int id;
                using (var iterator = pending.GetEnumerator()) { iterator.MoveNext(); id = iterator.Current; }
                pending.Remove(id);
                if (accidents.TryGetValue(id, out var accident)) Synchronize(id, accident);
                yield return RenderWorkScheduler.Continue;
            }
            RefreshVisibility();
        }
        finally { worker = null; }
    }

    private void Synchronize(int id, Accident accident)
    {
        var data = paths.GetPathData(id);
        if (data == null || data.status != Constants.STATUS_ACTIVE || paths.GetPathObject(id) == null)
        {
            accident.Ready = false;
            if (accident.Root != null) accident.Root.SetActive(false);
            return;
        }
        long revision = paths.GetPathGeometryRevision(id);
        if (accident.Ready && revision != -1 && revision == accident.Revision && accident.Data == data) return;
        if (!paths.TryGetPathPolyline(id, out var points)) return;
        if (accident.Root == null)
        {
            accident.Root = new GameObject($"TrafficAccident_{id}");
            accident.Root.transform.SetParent(transform, false);
            accident.Root.SetActive(false);
            int variant = VehicleModelResolver.PickVariantId(accident.Type, accident.ModelSeed);
            accident.Car = VehicleModelResolver.CreateInstance(accident.Type, variant, accident.Root.transform);
            accident.Bounds = VehicleModelResolver.ModelBounds(accident.Car.transform);
            foreach (var collider in accident.Car.GetComponentsInChildren<Collider>(true)) Destroy(collider);
            accident.Car.SetActive(true);
        }
        RoadPath.GetPathMasterParams(data, out float width, out float sidewalk, out float side, out _, out int lanes,
            out _, out float divider, out _, out _, out _, out _);
        var layout = new RoadLaneLayout(width, sidewalk, side, divider, lanes, data.travel_direction);
        accident.Ready = TryPlacement(new VehiclePolyline(points), layout, data.travel_direction, CityInfoStore.TrafficHand,
            accident, out var surface, out var position, out var rotation);
        if (!accident.Ready) { accident.Root.SetActive(false); return; }
        accident.Root.transform.position = position;
        accident.Car.transform.localRotation = rotation;
        accident.Data = data; accident.Revision = revision;
        bool allowed = FireAllowed(data, surface, out accident.Underground);
        UpdateFire(accident, allowed, rotation);
    }

    private static bool FireAllowed(PathSummary data, Vector3 surface, out bool underground)
    {
        underground = TunnelSectionUtil.IsTunnelPoint(surface, TunnelSectionUtil.GetClearanceHeight(data.path_variant));
        return !underground && !TunnelSectionUtil.IsUndergroundPath(data);
    }

    private static void UpdateFire(Accident accident, bool allowed, Quaternion rotation)
    {
        if (!allowed)
        {
            if (accident.Fire != null) accident.Fire.SetActive(false);
            return;
        }
        var bounds = accident.Bounds;
        if (accident.Fire == null)
        {
            accident.Fire = FireEffectFactory.CreateVehicleFire(accident.Root.transform, bounds.size.x);
        }
        // 発生位置だけを車体に追従させる。横転・転覆時には上を向いた側面・底面から鉛直に立ち上げる。
        Vector3 front = bounds.center + Vector3.forward * (bounds.extents.z * .76f);
        float top = Mathf.Abs(accident.Roll) == 90f ? bounds.extents.x : bounds.extents.y;
        Vector3 up = rotation * (Quaternion.AngleAxis(-accident.Roll, Vector3.forward) * Vector3.up);
        accident.Fire.transform.localPosition = rotation * front + up * top * (accident.Roll == 0 ? .35f : .95f);
        accident.Fire.SetActive(true);
        FireEffectFactory.PlayPlume(accident.Fire);
    }

    private static bool TryPlacement(VehiclePolyline line, RoadLaneLayout lanes, int direction, int trafficHand,
        Accident accident, out Vector3 surface, out Vector3 position, out Quaternion rotation)
    {
        surface = position = default; rotation = Quaternion.identity;
        var half = accident.Bounds.extents;
        bool onSide = Mathf.Abs(accident.Roll) == 90f;
        float halfWidth = onSide ? half.y : half.x;
        float halfHeight = onSide ? half.x : half.y;
        // 長い車体でも狭い車道に収まるまで進行方向に戻す。路面に対する傾きは変えない。
        float yaw = accident.Yaw;
        float space, margin;
        while (true)
        {
            float angle = Mathf.Abs(yaw) * Mathf.Deg2Rad;
            float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
            space = lanes.Outer - (halfWidth * cos + half.z * sin);
            margin = half.z * cos + halfWidth * sin + 1f;
            if (space >= 0 || yaw == 0) break;
            yaw = Mathf.MoveTowards(yaw, 0, 5f);
        }
        if (space < 0 || line.Length < margin * 2f) return false;
        float distance = Mathf.Lerp(margin, line.Length - margin, accident.Progress);
        bool forward = direction == Constants.DIR_FORWARD || (direction == Constants.DIR_BOTH && accident.Forward);
        line.SampleOffsetPose(distance, forward, 0, accident.Bounds.size.z, out surface, out var tangent);
        Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
        Vector3 normal = Vector3.Cross(tangent, right).normalized;
        rotation = Quaternion.LookRotation(tangent, normal) * Quaternion.Euler(0, yaw, accident.Roll);
        int lane = Mathf.Min(lanes.Count - 1, Mathf.FloorToInt(accident.Lane * lanes.Count));
        float offset = Mathf.Clamp(lanes.Center(lane, trafficHand), -space, space);
        position = surface + right * offset + normal * halfHeight - rotation * accident.Bounds.center
            + Vector3.up * RoadPartHeights.BODY_ABOVE_SPLINE;
        return true;
    }

    private void RefreshVisibility()
    {
        Camera camera = Camera.main;
        bool show = camera != null
            && (GameStateManager.Instance == null || GameStateManager.Instance.IsWorldVisible)
            && (VisualModeHandler.Instance == null || VisualModeHandler.Instance.GetMode(InputObjectType.PATH) != VisualMode.MODE_HIDDEN);
        foreach (var pair in accidents)
        {
            var accident = pair.Value;
            if (accident.Root == null) continue;
            GameObject road = paths != null ? paths.GetPathObject(pair.Key) : null;
            bool visible = show && accident.Ready && (!accident.Underground || UndergroundView.IsActive)
                && road != null && road.activeInHierarchy
                && !ObjectVisibilityFilter.IsHidden(InputObjectType.PATH, pair.Key)
                && (accident.Root.transform.position - camera.transform.position).sqrMagnitude <= MaxDistance * MaxDistance;
            if (accident.Root.activeSelf == visible) continue;
            accident.Root.SetActive(visible);
            if (visible && accident.Fire != null) FireEffectFactory.PlayPlume(accident.Fire);
        }
    }
}
