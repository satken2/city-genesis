using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>Guidance and input constraints kept out of city data. Tauri owns scenario progression.</summary>
public sealed class TutorialRuntime : MonoBehaviour
{
    [Serializable] public sealed class PathRule { public float[][] points; public float radius; public int variant; public string bind; public bool auto; }
    [Serializable] public sealed class BuildingRule { public float[] point; public float radius; public int variant; }
    [Serializable] public sealed class CameraRule
    {
        public float[] target;
        public float distance, yaw, pitch;
        public bool lookUp;
        public int accidentPath;
    }
    [Serializable] public sealed class WorldRule { public string mode; public float[][] markers; public PathRule path; public BuildingRule building; public CameraRule camera; public bool night; }
    [Serializable] public sealed class Directive { public bool active; public string runId; public int revision; public WorldRule world; }
    public static TutorialRuntime Instance { get; private set; }
    private Directive current;
    private readonly HashSet<string> retiredRuns = new HashSet<string>();
    private OverlayMeshRenderer overlay;
    // Resending the same guidance target after a step change or reconnection preserves the player's view instead of moving the camera.
    private string lastCameraKey;
    private CameraRule pendingCamera;
    // Only the night view this guidance turned on is turned off, leaving one the player chose untouched.
    private bool nightShown;
    private const float CameraMoveSeconds = 1.5f;
    // Linear-space overlay vertex colors chosen to stay vivid and high-contrast against bright terrain and water.
    private static readonly Color MarkerColor = new Color(1f, 0.015f, 0.015f);
    private static readonly Color StartMarkerColor = new Color(0f, 0.03f, 0.68f);
    public static bool BlocksWorldInput => Instance != null && Instance.current?.active == true && Instance.current.world.mode == "blocked";
    public static bool PathRestricted => Instance != null && Instance.current?.active == true && Instance.current.world.path != null;
    public static PathRule CurrentPath => PathRestricted ? Instance.current.world.path : null;
    public static bool BuildingRestricted => Instance != null && Instance.current?.active == true && Instance.current.world.building != null;
    /// <summary>Whether guidance places this building variant (freely, onto the guided point).</summary>
    public static bool GuidesBuilding(int variant) => BuildingRestricted && Instance.current.world.building.variant == variant;

    public static void ApplyFromIpc(Dictionary<string, object> data)
    {
        var directive = JsonConvert.DeserializeObject<Directive>(JsonConvert.SerializeObject(data));
        if (Instance == null)
        {
            if (directive == null || !directive.active) return;
            var go = new GameObject("TutorialRuntime");
            DontDestroyOnLoad(go);
            go.AddComponent<TutorialRuntime>();
        }
        Instance.Apply(directive);
    }
    private void Awake() { Instance = this; }
    public void Apply(Directive directive)
    {
        if (directive == null || string.IsNullOrEmpty(directive.runId)) return;
        if (retiredRuns.Contains(directive.runId)) return;
        if (current != null && current.runId == directive.runId && directive.revision <= current.revision) return;
        if (!directive.active && current != null && current.runId != directive.runId) return;
        if (directive.active && !Valid(directive.world)) { Debug.LogError("TutorialRuntime: invalid directive"); Clear(); return; }
        if (current != null && current.runId != directive.runId) retiredRuns.Add(current.runId);
        current = directive;
        if (!directive.active) { retiredRuns.Add(directive.runId); HideOverlay(); ShowNight(false); return; }
        ShowNight(directive.world.night);
        if (PathRestricted) FindAnyObjectByType<RoadPlanManager>()?.ApplyTutorialPathSettings();
        if (BuildingRestricted) FindAnyObjectByType<BuildingPlanManager>()?.ApplyTutorialPlacement();
        RequestCamera(directive.world.camera);
        IpcClient.Instance?.EmitTutorialApplied(directive.runId, directive.revision);
    }
    private static bool ValidPoint(float[] p) => p != null && p.Length == 3 && Array.TrueForAll(p, n => !float.IsNaN(n) && !float.IsInfinity(n));
    private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
    public static bool Valid(WorldRule rule)
    {
        if (rule == null || (rule.mode != "observe" && rule.mode != "blocked" && rule.mode != "path")) return false;
        if (rule.markers != null && !Array.TrueForAll(rule.markers, ValidPoint)) return false;
        if (rule.camera != null && !(ValidPoint(rule.camera.target) && Finite(rule.camera.distance) && rule.camera.distance > 0
            && Finite(rule.camera.yaw) && rule.camera.pitch >= 5 && rule.camera.pitch <= 89)) return false;
        if (rule.mode == "path" && rule.path == null) return false;
        if (rule.building != null && !(ValidPoint(rule.building.point) && rule.building.radius > 0
            && !float.IsInfinity(rule.building.radius) && rule.building.variant > 0)) return false;
        return rule.path == null || (rule.path.points?.Length == 2 && Array.TrueForAll(rule.path.points, ValidPoint)
            && rule.path.radius > 0 && !float.IsInfinity(rule.path.radius) && rule.path.variant > 0
            && Vector2.Distance(new Vector2(rule.path.points[0][0], rule.path.points[0][2]), new Vector2(rule.path.points[1][0], rule.path.points[1][2])) >= 1);
    }
    /// <summary>Guide heights share the base plane of path relative Y (the water surface over water), so guided points match placed path points.</summary>
    private static Vector3 SurfacePoint(float[] p) { var pos = new Vector3(p[0], 0, p[2]); pos.y = Utils.GetPathSurfaceHeight(pos); return pos; }
    private static Vector3 GroundPoint(float[] p) => SurfacePoint(p) + Vector3.up * p[1];
    /// <summary>Surface-relative height of the next point (0=start, 1=end). Start and end may differ.</summary>
    public static float PointHeight(int index) => PathRestricted ? CurrentPath.points[Mathf.Clamp(index, 0, 1)][1] : 0f;
    /// <summary>Place start/end points with left-click, then confirm the shape with right-click after both are placed.</summary>
    public static bool AllowRoadClick(Vector3 raw, int count, bool rightClick, int variant, bool placing)
    {
        if (!PathRestricted) return !BlocksWorldInput;
        if (Instance.current.world.mode != "path" || variant != CurrentPath.variant || !placing) return false;
        // Right-click confirms the already placed endpoint, so do not constrain pointer position.
        if (rightClick) return count == 2;
        if (count < 0 || count > 1) return false;
        return TrySnap(raw, count, out _);
    }
    public static bool TrySnap(Vector3 raw, int index, out Vector3 position)
    {
        position = raw;
        if (!PathRestricted || index < 0 || index > 1) return false;
        var p = CurrentPath.points[index];
        if (Vector2.Distance(new Vector2(raw.x, raw.z), new Vector2(p[0], p[2])) > CurrentPath.radius) return false;
        position = GroundPoint(p); return true;
    }
    /// <summary>While a building is guided, only the guided variant may be placed, and only within the radius around the guided point.</summary>
    public static bool AllowBuildingClick(Vector3 raw, int variant)
    {
        if (!BuildingRestricted) return !BlocksWorldInput;
        return GuidesBuilding(variant) && TrySnapBuilding(raw, out _);
    }
    public static bool TrySnapBuilding(Vector3 raw, out Vector3 position)
    {
        position = raw;
        if (!BuildingRestricted) return false;
        var p = Instance.current.world.building.point;
        if (Vector2.Distance(new Vector2(raw.x, raw.z), new Vector2(p[0], p[2])) > Instance.current.world.building.radius) return false;
        position = GroundPoint(p); return true;
    }
    public static bool AcceptsPath(IList<PathBuildPoint> points, int variant, bool curved)
    {
        if (!PathRestricted) return !BlocksWorldInput;
        if (Instance.current.world.mode != "path" || variant != CurrentPath.variant) return false;
        // An automatic route may take any shape between the guided ends.
        if (!CurrentPath.auto && (points.Count != 2 || curved)) return false;
        if (points.Count < 2) return false;
        for (int i = 0; i < 2; i++)
        {
            var point = points[i == 0 ? 0 : points.Count - 1];
            if (Vector3.Distance(point.position, GroundPoint(CurrentPath.points[i])) > .05f || Mathf.Abs(point.embankmentHeight) > .001f) return false;
        }
        return true;
    }
    /// <summary>Move the camera to a step's guidance target only when it differs from the previous target.</summary>
    private void RequestCamera(CameraRule rule)
    {
        if (rule == null) return;
        string key = string.Join(",", rule.target) + $"|{rule.distance}|{rule.yaw}|{rule.pitch}|{rule.lookUp}|{rule.accidentPath}";
        if (key == lastCameraKey) return;
        lastCameraKey = key;
        pendingCamera = rule;
    }
    /// <summary>Wait for camera readiness before moving, ensuring this runs after the saved view is restored just after loading.</summary>
    private void ApplyPendingCamera()
    {
        var controller = CameraController.Instance;
        if (pendingCamera == null || controller == null || !controller.IsSessionCameraReady) return;
        if (InteriorMode.IsActive) return;
        if (GameStateManager.Instance != null && !GameStateManager.Instance.IsGameStarted()) return;
        var rule = pendingCamera;
        var target = GroundPoint(rule.target);
        // 事故車の生成前や事故解消後には、教材が指定した道路区間を見せる。
        var accidents = TrafficAccidentEffectManager.Instance;
        if (rule.accidentPath > 0 && accidents != null && accidents.TryGetVehicleCenter(rule.accidentPath, out var center))
            target = center;
        controller.FocusOn(target, rule.distance, rule.yaw, rule.lookUp ? -rule.pitch : rule.pitch, CameraMoveSeconds);
        pendingCamera = null;
    }
    private void LateUpdate()
    {
        if (current?.active == true) ApplyPendingCamera();
        if (current?.active != true || Camera.main == null) { HideOverlay(); return; }
        if (overlay == null)
        {
            overlay = OverlayMeshRenderer.Create("TutorialMarkers", true, transform);
            OverlayMeshRenderer.PlacementWarnings.Add(overlay);
        }
        overlay.gameObject.SetActive(true);
        overlay.BeginFrame();
        if (current.world.path != null)
        {
            // Draw the actual acceptance radius on the surface, rather than a fixed screen size. Even for elevated points, acceptance uses horizontal distance.
            for (int index = 0; index < 2; index++)
                AddRing(SurfacePoint(current.world.path.points[index]) + Vector3.up * .1f, current.world.path.radius, index == 0 ? StartMarkerColor : MarkerColor);
            // A straight guide line would contradict an automatic route.
            if (!current.world.path.auto) overlay.AddDashedLine(GroundPoint(current.world.path.points[0]) + Vector3.up * .1f, GroundPoint(current.world.path.points[1]) + Vector3.up * .1f, MarkerColor, 3);
        }
        else foreach (var marker in current.world.markers ?? Array.Empty<float[]>()) overlay.AddCircle(GroundPoint(marker) + Vector3.up * .1f, 14f, MarkerColor);
        if (current.world.building != null) AddRing(SurfacePoint(current.world.building.point) + Vector3.up * .1f, current.world.building.radius, MarkerColor);
        overlay.EndFrame(Camera.main);
    }
    private void AddRing(Vector3 center, float radius, Color color)
    {
        for (int i = 0; i < 48; i++)
        {
            float a = i * Mathf.PI * 2 / 48, b = (i + 1) * Mathf.PI * 2 / 48;
            overlay.AddSolidLine(center + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radius,
                center + new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) * radius, color, 3);
        }
    }
    private void HideOverlay() { if (overlay != null) overlay.gameObject.SetActive(false); }
    public static void Clear()
    {
        if (Instance == null) return;
        if (Instance.current != null) Instance.retiredRuns.Add(Instance.current.runId);
        Instance.current = null;
        Instance.pendingCamera = null;
        Instance.lastCameraKey = null;
        Instance.HideOverlay();
        Instance.ShowNight(false);
    }
    private void ShowNight(bool night)
    {
        if (night == nightShown) return;
        nightShown = night;
        WeatherController.Instance?.SetNightView(night);
    }
    private void OnDisable() { Clear(); }
    private void OnDestroy() { if (Instance == this) Instance = null; }
}
