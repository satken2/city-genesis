using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;

[Serializable]
public class ResourceItem
{
    public int resource_id;
    public int resource_type;
    public int product_id;
    public string resource_type_label;
    public float resource_amount;
    public float recovery_rate;
    public List<List<float>> polygon;
    public List<float> center_point;
}

[Serializable]
public class ResourcesListResponse
{
    public List<ResourceItem> resources;
}

/// <summary>
/// Manager showing natural resource distribution (oil fields, ore, water sources, etc.) on the ground and the water.
///
/// Areas have no mesh of their own. This bakes all of them into one map of signed distances to their boundaries, and the
/// shaders of the terrain, grass, and water read it at their own positions (Assets/Shaders/ResourceMap.hlsl).
/// An area therefore stays on the water surface where it lies on water, and needs no update when terrain tiles arrive.
/// </summary>
public class ResourceManager : BaseApiDataManager
{
    public static ResourceManager Instance { get; private set; }

    private bool areResourcesLoaded = false;
    private bool isLoadInProgress = false;
    private bool refreshQueued = false;
    private bool isVisible = false;

    private List<ResourceItem> resourceCache = new List<ResourceItem>();
    private string appliedJson = null;

    // Baked map of the current resourceCache; null until the layer is first shown.
    private Texture2D resourceMap;
    private Vector4 resourceMapGrid;
    private Vector4[] resourceInks;
    private int loadGeneration = 0;
    private Coroutine bakeCoroutine;

    private static readonly int ResourceMapId = Shader.PropertyToID("_ResourceMap");
    private static readonly int ResourceMapGridId = Shader.PropertyToID("_ResourceMapGrid");
    private static readonly int ResourceMapSizeId = Shader.PropertyToID("_ResourceMapSize");
    private static readonly int ResourceInksId = Shader.PropertyToID("_ResourceInks");

    // ---- Resource name labels (ScreenSpaceOverlay Canvas, as in ZoneManager) ----

    // Resource label Canvas, separate from ZoneManager's UI Canvas
    // to control resource visibility independently.
    private GameObject uiCanvasRoot;
    private Canvas uiCanvas;
    private RectTransform uiCanvasRect;
    private GraphicRaycaster uiRaycaster;

    // Label GameObject per resource ID.
    private Dictionary<int, GameObject> resourceLabelUIs = new Dictionary<int, GameObject>();

    // Cached center_point (XZ plane) per resource ID, populated during loading
    // to avoid linear resourceCache searches during label position updates.
    private Dictionary<int, Vector2> resourceCentersById = new Dictionary<int, Vector2>();

    // Skip WorldToScreenPoint recalculation for small camera position/rotation changes,
    // reducing CPU cost of label updates. Same thresholds as ZoneManager.
    private Vector3 lastCamPos = Vector3.negativeInfinity;
    private Quaternion lastCamRot = Quaternion.identity;
    private const float CAMERA_POS_THRESHOLD = 1.0f;
    private const float CAMERA_ROT_THRESHOLD = 2.0f;

    // Pattern numbers of ResourceMap.hlsl (RESOURCE_PATTERN_*).
    private const float PATTERN_HATCH = 0f;
    private const float PATTERN_WAVE = 1f;
    private const float PATTERN_CROSS = 2f;
    private const float PATTERN_BLOCK = 3f;

    // Color and pattern by resource product. Colors match the UI legend in resourceColors.ts.
    private static readonly Dictionary<int, (Color color, float pattern)> resourceStyles = new Dictionary<int, (Color, float)>
    {
        { Constants.RESOURCE_OIL, (new Color32(0x26, 0x26, 0x26, 0xff), PATTERN_CROSS) },
        { Constants.RESOURCE_ORE, (new Color32(0xe6, 0x99, 0x1a, 0xff), PATTERN_HATCH) },
        { Constants.RESOURCE_WATER, (new Color32(0x00, 0x99, 0xe6, 0xff), PATTERN_WAVE) },
        { Constants.RESOURCE_NONMETALLIC, (new Color32(0xb0, 0x4f, 0x8a, 0xff), PATTERN_BLOCK) },
    };
    private static readonly (Color color, float pattern) defaultStyle = (new Color32(0x80, 0x80, 0x80, 0xff), PATTERN_HATCH);

    // Smallest texel of the map (m). Areas spread wider than MAP_MAX_TEXELS of these use larger texels.
    private const float MAP_MIN_TEXEL = 5f;
    private const int MAP_MAX_TEXELS = 2048;
    // One channel per resource product present in the city.
    private const int MAP_CHANNELS = 4;
    // Distance to a boundary at which the stored value saturates (m). It also limits how wide the shader can draw the boundary line.
    private const float MAP_DISTANCE_RANGE = 64f;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        DiscardMap();
        if (uiCanvasRoot != null) Destroy(uiCanvasRoot);
    }

    /// <summary>
    /// Toggle resource visibility: the label Canvas, and the map the ground and water shaders read.
    /// The map is baked on first display and reused until resources are reloaded.
    /// </summary>
    public void SetVisible(bool visible)
    {
        if (isVisible == visible) return;
        isVisible = visible;

        // SetActive on the entire Canvas controls every label together
        if (uiCanvasRoot != null)
        {
            uiCanvasRoot.SetActive(visible);
        }

        // Reset camera tracking on visibility enable to guarantee label position updates next frame
        if (visible) lastCamPos = Vector3.negativeInfinity;

        if (visible && areResourcesLoaded && resourceMap == null) RequestBake();
        PublishMap();
    }

    /// <summary>Hand the baked map to the shaders, or hide the layer while it is off or not baked yet.</summary>
    private void PublishMap()
    {
        if (!isVisible || resourceMap == null)
        {
            Shader.SetGlobalVector(ResourceMapGridId, Vector4.zero);
            return;
        }
        Shader.SetGlobalTexture(ResourceMapId, resourceMap);
        Shader.SetGlobalVector(ResourceMapSizeId, new Vector4(resourceMap.width, resourceMap.height, 0f, 0f));
        Shader.SetGlobalVectorArray(ResourceInksId, resourceInks);
        Shader.SetGlobalVector(ResourceMapGridId, resourceMapGrid);
    }

    public bool IsInitialLoadReady => areResourcesLoaded && !isLoadInProgress;

    public override void LoadCells(List<Vector2Int> neededCells, bool isForce)
    {
        if (isForce || !areResourcesLoaded)
        {
            RequestRefresh();
        }
    }

    /// <summary>
    /// Refetch the citywide resource list and rebuild labels and the baked map when geometry or labels changed.
    /// Called by CellDataLoader.ReloadAllData after committed edits (such as placing a resource in scenario mode)
    /// and epoch updates. Queues one follow-up fetch if a request is already in flight.
    /// </summary>
    public void RequestRefresh()
    {
        if (isLoadInProgress)
        {
            refreshQueued = true;
            return;
        }
        StartCoroutine(LoadAllResources());
    }

    protected override void UnloadCell(Vector2Int cellIndex)
    {
        // Global loading only, not per-cell
    }

    public override void ClearAllCells()
    {
        loadGeneration++;
        isLoadInProgress = false;
        refreshQueued = false;
        appliedJson = null;
        resourceCache.Clear();
        areResourcesLoaded = false;
        DiscardMap();
        ClearAllResourceLabels();
    }

    private IEnumerator RetryInitialLoad()
    {
        yield return new WaitForSecondsRealtime(2f);
        if (GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted() && !areResourcesLoaded)
            LoadCells(new List<Vector2Int>(), false);
    }

    private IEnumerator LoadAllResources()
    {
        if (isLoadInProgress) yield break;
        isLoadInProgress = true;
        int requestGeneration = loadGeneration;

        ResourcesListResponse response = null;
        string json = null;
        string error = null;
        yield return ApiClient.GetIfChanged<ResourcesListResponse>(
            "/resources",
            () => appliedJson,
            (res, text) => { response = res; json = text; },
            err => error = err
        );

        if (requestGeneration != loadGeneration) yield break;

        if (!string.IsNullOrEmpty(error))
        {
            Debug.LogError($"ResourceManager: Failed to load resources: {error}");
            areResourcesLoaded = false;
            appliedJson = null;
            StartCoroutine(RetryInitialLoad());
        }
        else if (json != null && response != null && response.resources != null)
        {
            bool visualChanged = !areResourcesLoaded || HasVisualChanges(resourceCache, response.resources);
            appliedJson = json;
            resourceCache = response.resources;
            areResourcesLoaded = true;
            if (visualChanged)
            {
                RebuildResourceLabels();
                // Keep showing the previous map until the new one is baked.
                if (isVisible) RequestBake();
                else DiscardMap();
            }
        }

        isLoadInProgress = false;
        if (refreshQueued)
        {
            refreshQueued = false;
            StartCoroutine(LoadAllResources());
        }
    }

    /// <summary>
    /// Whether any resource's displayed geometry or label changed, ignoring reserve amount updates
    /// that do not affect the baked map or labels.
    /// </summary>
    internal static bool HasVisualChanges(List<ResourceItem> previous, List<ResourceItem> next)
    {
        if (previous == null || next == null) return previous != next;
        if (previous.Count != next.Count) return true;
        for (int i = 0; i < previous.Count; i++)
        {
            ResourceItem a = previous[i];
            ResourceItem b = next[i];
            if (a == null || b == null)
            {
                if (a != b) return true;
                continue;
            }
            if (a.resource_id != b.resource_id
                || a.product_id != b.product_id
                || a.resource_type_label != b.resource_type_label
                || !FloatListsEqual(a.center_point, b.center_point)
                || !PolygonsEqual(a.polygon, b.polygon))
            {
                return true;
            }
        }
        return false;
    }

    private static bool FloatListsEqual(List<float> a, List<float> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    private static bool PolygonsEqual(List<List<float>> a, List<List<float>> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!FloatListsEqual(a[i], b[i])) return false;
        }
        return true;
    }

    // ---- Resource name labels (ScreenSpaceOverlay Canvas, as in ZoneManager) ----

    private void Update()
    {
        Utils.SyncOverlayCanvasClickable(uiRaycaster);

        // Labels project to screen coordinates and need updated positions on camera movement.
        if (!isVisible || !areResourcesLoaded) return;
        if (uiCanvasRoot == null || !uiCanvasRoot.activeSelf) return;
        if (resourceLabelUIs.Count == 0) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        // Skip camera position/rotation changes below thresholds,
        // reducing WorldToScreenPoint calls with the same throttling criteria as ZoneManager.
        Vector3 currentCamPos = cam.transform.position;
        Quaternion currentCamRot = cam.transform.rotation;
        bool posChanged = Vector3.Distance(currentCamPos, lastCamPos) > CAMERA_POS_THRESHOLD;
        bool rotChanged = Quaternion.Angle(currentCamRot, lastCamRot) > CAMERA_ROT_THRESHOLD;
        if (!posChanged && !rotChanged) return;

        lastCamPos = currentCamPos;
        lastCamRot = currentCamRot;

        UpdateResourceLabelPositions(cam);
    }

    /// <summary>
    /// Recalculate screen coordinates for all resource labels and update RectTransform.anchoredPosition.
    /// Project resource center_point world positions at terrain height +2m.
    /// Hide labels behind the camera.
    /// </summary>
    private void UpdateResourceLabelPositions(Camera cam)
    {
        foreach (var kvp in resourceLabelUIs)
        {
            int resourceId = kvp.Key;
            GameObject labelObj = kvp.Value;
            if (labelObj == null) continue;
            if (!resourceCentersById.TryGetValue(resourceId, out Vector2 center)) continue;

            float groundY = Utils.GetGroundHeight(new Vector3(center.x, 1000f, center.y));
            Vector3 worldPos = new Vector3(center.x, groundY + 2f, center.y);
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            bool isBehind = screenPos.z < 0;

            labelObj.SetActive(!isBehind);
            if (!isBehind)
            {
                RectTransform rt = labelObj.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(screenPos.x, screenPos.y);
            }
        }
    }

    /// <summary>
    /// Create a ScreenSpaceOverlay Canvas for resource names as needed.
    /// Separate from ZoneManager's Canvas (sortingOrder=60) to control resource
    /// visibility independently. Resources are display options with lower priority than districts,
    /// so use sortingOrder 55 (district labels appear in front).
    /// </summary>
    private void EnsureUICanvas()
    {
        if (uiCanvasRoot != null) return;

        uiCanvas = Utils.CreateOverlayCanvas("ResourceUICanvas", 55, persistent: true);
        uiCanvasRoot = uiCanvas.gameObject;
        uiCanvasRect = uiCanvasRoot.GetComponent<RectTransform>();
        uiRaycaster = uiCanvasRoot.GetComponent<GraphicRaycaster>();

        // Match current resource visibility
        uiCanvasRoot.SetActive(isVisible);
    }

    /// <summary>
    /// Create one resource name label in 2D UI.
    /// Update positions each frame in Update.
    /// Clicks use Rect bounds, so fit the Rect around text to avoid stealing clicks from buildings/roads underneath.
    /// </summary>
    private void CreateResourceLabelUI(ResourceItem resource)
    {
        EnsureUICanvas();
        if (uiCanvasRect == null) return;

        GameObject labelGO = new GameObject($"ResourceLabelUI_{resource.resource_id}");
        labelGO.transform.SetParent(uiCanvasRect, false);

        Text text = labelGO.AddComponent<Text>();
        text.text = resource.resource_type_label ?? "";
        text.fontSize = 35;
        text.font = UiFontProvider.GetFont(text.fontSize);
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;

        // Add a black text outline for readability.
        // Keep labels legible regardless of area colors (oil=black, water=cyan, etc.).
        Outline outline = labelGO.AddComponent<Outline>();
        outline.effectColor = Color.black;
        outline.effectDistance = new Vector2(2.5f, 2.5f);

        RectTransform rt = text.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(text.preferredWidth, text.preferredHeight);

        // Make clickable to open natural resource details
        Button button = labelGO.AddComponent<Button>();
        int capturedResourceId = resource.resource_id;
        button.onClick.AddListener(() => OnResourceLabelClicked(capturedResourceId));

        resourceLabelUIs[resource.resource_id] = labelGO;
    }

    /// <summary>
    /// Handle natural resource label clicks.
    /// Send an IPC event asking Tauri UI to open resource_detail.
    /// </summary>
    private void OnResourceLabelClicked(int resourceId)
    {
        if (IpcClient.Instance != null)
        {
            IpcClient.Instance.EmitSelectObject("resource_detail", "resource", resourceId.ToString());
        }
    }

    /// <summary>
    /// Rebuild resource name labels from current resourceCache.
    /// Destroy existing labels before creating replacements. Called when LoadAllResources completes.
    /// </summary>
    private void RebuildResourceLabels()
    {
        ClearAllResourceLabels();
        EnsureUICanvas();

        resourceCentersById.Clear();
        foreach (var resource in resourceCache)
        {
            if (resource.center_point == null || resource.center_point.Count < 2) continue;
            resourceCentersById[resource.resource_id] = new Vector2(resource.center_point[0], resource.center_point[1]);
            CreateResourceLabelUI(resource);
        }

        // Reset tracking to guarantee label positions update next frame
        lastCamPos = Vector3.negativeInfinity;
    }

    /// <summary>
    /// Destroy every resource label. Called by ClearAllCells / RebuildResourceLabels.
    /// </summary>
    private void ClearAllResourceLabels()
    {
        foreach (var kvp in resourceLabelUIs)
        {
            if (kvp.Value != null) Destroy(kvp.Value);
        }
        resourceLabelUIs.Clear();
        resourceCentersById.Clear();
    }

    // ---- Resource map ----

    private void StopBake()
    {
        if (bakeCoroutine != null) RenderWorkScheduler.Stop(this, bakeCoroutine);
        bakeCoroutine = null;
    }

    private void DiscardMap()
    {
        StopBake();
        if (resourceMap != null) Destroy(resourceMap);
        resourceMap = null;
        PublishMap();
    }

    private void RequestBake()
    {
        StopBake();
        bakeCoroutine = RenderWorkScheduler.Start(this, BakeMap(), "ResourceManager");
    }

    private IEnumerator BakeMap()
    {
        var channels = new List<int>();
        var areas = new List<(Vector2[] polygon, int channel)>();
        foreach (var resource in resourceCache)
        {
            if (resource.polygon == null || resource.polygon.Count < 3) continue;
            int channel = channels.IndexOf(resource.product_id);
            if (channel < 0)
            {
                if (channels.Count == MAP_CHANNELS)
                {
                    Debug.LogWarning($"ResourceManager: product {resource.product_id} is not shown; the map holds {MAP_CHANNELS} products.");
                    continue;
                }
                channel = channels.Count;
                channels.Add(resource.product_id);
            }
            var polygon = new Vector2[resource.polygon.Count];
            for (int i = 0; i < polygon.Length; i++) polygon[i] = new Vector2(resource.polygon[i][0], resource.polygon[i][1]);
            areas.Add((polygon, channel));
        }
        if (areas.Count == 0)
        {
            bakeCoroutine = null;
            DiscardMap();
            yield break;
        }

        var task = BackgroundWork.Run(() => BakeDistances(areas));
        yield return Utils.WaitTask(task);
        bakeCoroutine = null;
        if (task.IsFaulted) yield break;

        var baked = task.Result;
        var map = new Texture2D(baked.width, baked.height, TextureFormat.RGBA32, false, true) { name = "ResourceMap" };
        map.SetPixelData(baked.data, 0);
        map.Apply(false, true);
        if (resourceMap != null) Destroy(resourceMap);
        resourceMap = map;
        resourceMapGrid = new Vector4(baked.origin.x, baked.origin.y, 1f / baked.texel, MAP_DISTANCE_RANGE);
        resourceInks = new Vector4[MAP_CHANNELS];
        for (int i = 0; i < channels.Count; i++)
        {
            var style = resourceStyles.TryGetValue(channels[i], out var found) ? found : defaultStyle;
            Color ink = style.color.linear;
            resourceInks[i] = new Vector4(ink.r, ink.g, ink.b, style.pattern);
        }
        PublishMap();
    }

    internal struct BakedDistances
    {
        public byte[] data;
        public int width, height;
        public Vector2 origin;
        public float texel;
    }

    /// <summary>
    /// Bake areas into interleaved channels of signed boundary distance (0 = MAP_DISTANCE_RANGE outside, 255 = inside).
    /// The map covers every area plus the range, and overlapping areas of one channel merge. Runs off the main thread.
    /// </summary>
    internal static BakedDistances BakeDistances(IReadOnlyList<(Vector2[] polygon, int channel)> areas)
    {
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var area in areas)
        {
            foreach (var point in area.polygon)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
        }
        var margin = new Vector2(MAP_DISTANCE_RANGE, MAP_DISTANCE_RANGE);
        min -= margin;
        max += margin;
        float texel = Mathf.Max(MAP_MIN_TEXEL, Mathf.Max(max.x - min.x, max.y - min.y) / (MAP_MAX_TEXELS - 1));
        var baked = new BakedDistances
        {
            width = Mathf.Min(MAP_MAX_TEXELS, Mathf.CeilToInt((max.x - min.x) / texel) + 1),
            height = Mathf.Min(MAP_MAX_TEXELS, Mathf.CeilToInt((max.y - min.y) / texel) + 1),
            origin = min,
            texel = texel,
        };
        baked.data = new byte[baked.width * baked.height * MAP_CHANNELS];
        var crossings = new List<float>();
        foreach (var area in areas) BakeArea(area.polygon, area.channel, baked, crossings);
        return baked;
    }

    private static void BakeArea(Vector2[] polygon, int channel, BakedDistances baked, List<float> crossings)
    {
        Vector2 min = polygon[0], max = polygon[0];
        foreach (var point in polygon)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        ToTexels(min, max, baked, out int left, out int bottom, out int right, out int top);
        int width = right - left + 1;
        int height = top - bottom + 1;

        // Texels farther than the range from every edge keep the saturated distance.
        var squared = new float[width * height];
        Array.Fill(squared, MAP_DISTANCE_RANGE * MAP_DISTANCE_RANGE);
        for (int k = 0; k < polygon.Length; k++)
        {
            Vector2 a = polygon[k];
            Vector2 b = polygon[(k + 1) % polygon.Length];
            // Split long edges so that diagonal ones visit only a band of texels around them.
            int pieces = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / (MAP_DISTANCE_RANGE * 2f)));
            for (int piece = 0; piece < pieces; piece++)
            {
                Vector2 from = Vector2.Lerp(a, b, (float)piece / pieces);
                Vector2 to = Vector2.Lerp(a, b, (float)(piece + 1) / pieces);
                ToTexels(Vector2.Min(from, to), Vector2.Max(from, to), baked, out int i0, out int j0, out int i1, out int j1);
                for (int j = j0; j <= j1; j++)
                {
                    for (int i = i0; i <= i1; i++)
                    {
                        var position = baked.origin + new Vector2(i, j) * baked.texel;
                        int index = (j - bottom) * width + (i - left);
                        squared[index] = Mathf.Min(squared[index], PolylineUtils.DistanceToSegmentSq(position, from, to));
                    }
                }
            }
        }

        for (int j = bottom; j <= top; j++)
        {
            crossings.Clear();
            PolygonUtils.AppendRayCrossings(polygon, baked.origin.y + j * baked.texel, crossings);
            crossings.Sort();
            int passed = 0;
            for (int i = left; i <= right; i++)
            {
                float x = baked.origin.x + i * baked.texel;
                while (passed < crossings.Count && crossings[passed] <= x) passed++;
                bool inside = ((crossings.Count - passed) & 1) == 1;
                float distance = Mathf.Sqrt(squared[(j - bottom) * width + (i - left)]) / MAP_DISTANCE_RANGE;
                byte value = (byte)Mathf.RoundToInt(127.5f + 127.5f * (inside ? distance : -distance));
                int target = (j * baked.width + i) * MAP_CHANNELS + channel;
                if (value > baked.data[target]) baked.data[target] = value;
            }
        }
    }

    /// <summary>Texel range covering a rectangle widened by the distance range.</summary>
    private static void ToTexels(Vector2 min, Vector2 max, BakedDistances baked, out int left, out int bottom, out int right, out int top)
    {
        left = Mathf.Max(0, Mathf.CeilToInt((min.x - MAP_DISTANCE_RANGE - baked.origin.x) / baked.texel));
        bottom = Mathf.Max(0, Mathf.CeilToInt((min.y - MAP_DISTANCE_RANGE - baked.origin.y) / baked.texel));
        right = Mathf.Min(baked.width - 1, Mathf.FloorToInt((max.x + MAP_DISTANCE_RANGE - baked.origin.x) / baked.texel));
        top = Mathf.Min(baked.height - 1, Mathf.FloorToInt((max.y + MAP_DISTANCE_RANGE - baked.origin.y) / baked.texel));
    }
}
