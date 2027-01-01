using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Leaves out of the picture what nearby buildings hide from a camera near the ground (<see cref="LodCamera.Street"/>), where they close most of the view.
/// Hidden things keep casting shadows, which reach past the corner of the building that hides them.
/// Buildings are switched here. Renderers that submit many placements at once ask for each of them (<see cref="InstanceSet"/>).
/// Runs after the cameras of rides and before those renderers, so that all of them see the eye of the frame being drawn.
/// </summary>
[DefaultExecutionOrder(105)]
public sealed class StreetOcclusion : MonoBehaviour
{
    private const float SolidReach = 300f;
    private const float ScanInterval = .25f;
    private const float EyeStep = .25f;        // The skyline serves until the eye is this far away. Solids are drawn in by as much to make up for it.
    private const float TunnelCover = 5f;      // A road could pass under a building standing higher than this above the eye.
    private const long SolidBudgetMs = 2;

    private static readonly Skyline skyline = new();
    private static StreetOcclusion instance;

    /// <summary>What is shown of one building, or of a batch of distant ones, switched as a whole so that it never hides parts of itself.</summary>
    private sealed class View
    {
        public GameObject shown;
        public int scan, children = -1;
        public bool hidden, solved;
        public Bounds bounds;
        public Vector2[] solid;                // World XZ, or null for a building that can be seen through.
        public float height;
        private readonly List<MeshRenderer> renderers = new();
        private readonly List<ShadowCastingMode> shadows = new();

        /// <summary>Follow the parts added after the body, such as the site, and those in motion.</summary>
        public void Refresh()
        {
            int count = shown.transform.childCount;
            if (children != count)
            {
                Show(true);
                children = count;
                shown.GetComponentsInChildren(false, renderers);
            }
            bool any = false;
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                if (any) bounds.Encapsulate(renderer.bounds); else bounds = renderer.bounds;
                any = true;
            }
        }

        public void Show(bool visible)
        {
            if (hidden != visible) return;
            hidden = !visible;
            if (hidden) shadows.Clear();
            for (int i = 0; i < renderers.Count; i++)
            {
                var renderer = renderers[i];
                if (hidden) shadows.Add(renderer != null ? renderer.shadowCastingMode : ShadowCastingMode.Off);
                if (renderer == null) continue;
                if (shadows[i] == ShadowCastingMode.Off) renderer.forceRenderingOff = hidden;
                else renderer.shadowCastingMode = hidden ? ShadowCastingMode.ShadowsOnly : shadows[i];
            }
        }
    }

    private readonly Dictionary<GameObject, View> views = new();
    private readonly List<View> solids = new();
    private readonly List<GameObject> gone = new();
    private readonly List<GameObject> batches = new();
    private readonly List<int> detailed = new();
    private Vector3 eye;
    private float nextScan;
    private int scan;

    public static bool Active { get; private set; }
    /// <summary>Advances whenever the answers of <see cref="Hides(Bounds)"/> may have changed.</summary>
    public static int Version { get; private set; }

    // For the statistics overlay.
    public static int SolidCount { get; private set; }
    public static int HiddenBuildings { get; private set; }
    public static int HiddenInstances { get; internal set; }

    public static bool Hides(Bounds bounds) => Active && Hides(Footing(bounds));

    /// <summary>Whether the displayed object of a building is switched off now.</summary>
    public static bool IsHidden(GameObject building) => Active && instance != null && instance.views.TryGetValue(building, out var view) && view.hidden;

    /// <summary>The upright cylinder around bounds: center (x, z), radius, and top.</summary>
    internal static Vector4 Footing(Bounds bounds)
    {
        Vector3 center = bounds.center, extents = bounds.extents;
        return new Vector4(center.x, center.z, new Vector2(extents.x, extents.z).magnitude, center.y + extents.y);
    }

    internal static bool Hides(Vector4 footing) => skyline.Hides(footing.x, footing.y, footing.z, footing.w);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<StreetOcclusion>() == null)
            new GameObject("StreetOcclusion").AddComponent<StreetOcclusion>();
    }

    private void OnEnable() => instance = this;

    private void LateUpdate()
    {
        HiddenInstances = 0;
        var camera = Camera.main;
        var buildings = BuildingManager.Instance;
        if (camera == null || buildings == null || !LodCamera.Street || !BuildingsOpaque() || IsUnderground(camera.transform.position))
        {
            Stop();
            return;
        }
        Vector3 position = camera.transform.position;
        bool scanned = Time.unscaledTime >= nextScan;
        if (scanned) Scan(buildings, position);
        if (!scanned && Active && (position - eye).sqrMagnitude < EyeStep * EyeStep) return;
        Look(position);
    }

    private static bool BuildingsOpaque() => !UndergroundView.IsActive
        && (VisualModeHandler.Instance == null || !VisualModeHandler.Instance.DrawFadedBuildings);

    private static bool IsUnderground(Vector3 position) => position.y < Utils.GetGroundHeight(position);

    private void Look(Vector3 position)
    {
        eye = position;
        Active = true;
        Version++;
        skyline.Begin(eye);
        foreach (var view in solids)
        {
            float ground = view.shown != null ? view.shown.transform.position.y : float.PositiveInfinity;
            if (ground < eye.y + TunnelCover) skyline.Add(view.solid, ground + view.height);
        }
        HiddenBuildings = 0;
        foreach (var view in views.Values)
        {
            bool hidden = Hides(Footing(view.bounds));
            view.Show(!hidden);
            if (hidden) HiddenBuildings++;
        }
    }

    /// <summary>Find the buildings shown around the eye. New ones wait for the next frame once the time for working out their solids is used up.</summary>
    private void Scan(BuildingManager buildings, Vector3 position)
    {
        nextScan = Time.unscaledTime + ScanInterval;
        scan++;
        solids.Clear();
        var timer = Stopwatch.StartNew();
        // Distant buildings are switched with their batch, and are no solids: their parts may not be loaded yet.
        detailed.Clear();
        buildings.CollectDetailedBuildingIds(detailed);
        foreach (int id in detailed)
        {
            var data = buildings.GetBuildingSummary(id);
            var shown = BuildingPresentation.Displayed(buildings.GetBuildingObject(id));
            if (data == null || shown == null || !shown.activeInHierarchy) continue;
            var view = Follow(shown);
            var center = data.centerPointArray;
            if (center == null || center.Length < 2 || !Stands(data.status) || !shown.TryGetComponent(out MeshRenderer body) || !body.enabled) continue;
            if (new Vector2(center[0] - position.x, center[1] - position.z).sqrMagnitude > SolidReach * SolidReach) continue;
            if (!view.solved)
            {
                if (timer.ElapsedMilliseconds >= SolidBudgetMs) { nextScan = 0f; continue; }
                view.solved = true;
                view.solid = ModularBuildingMeshBuilder.ResolveSolid(data, EyeStep, out view.height);
                for (int i = 0; view.solid != null && i < view.solid.Length; i++) view.solid[i] += new Vector2(center[0], center[1]);
            }
            if (view.solid != null) solids.Add(view);
        }
        batches.Clear();
        FarBuildingBatcher.CollectBatches(batches);
        foreach (var batch in batches) Follow(batch);
        gone.Clear();
        foreach (var (shown, view) in views)
            if (view.scan != scan) gone.Add(shown);
        foreach (var shown in gone)
        {
            views[shown].Show(true);
            views.Remove(shown);
        }
        SolidCount = solids.Count;
    }

    private View Follow(GameObject shown)
    {
        if (!views.TryGetValue(shown, out var view)) views.Add(shown, view = new View { shown = shown });
        view.scan = scan;
        view.Refresh();
        return view;
    }

    private static bool Stands(int status) => status is Constants.STATUS_ACTIVE or Constants.STATUS_PAUSED
        or Constants.STATUS_SCHEDULED_DEMOLITION or Constants.STATUS_PENDING_ACTIVATION;

    private void Stop()
    {
        if (!Active) return;
        Active = false;
        Version++;
        nextScan = 0f;
        foreach (var view in views.Values) view.Show(true);
        views.Clear();
        solids.Clear();
        SolidCount = HiddenBuildings = 0;
    }

    private void OnDisable() => Stop();
}
