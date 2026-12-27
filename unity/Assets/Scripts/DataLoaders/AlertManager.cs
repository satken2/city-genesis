using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Alert manager.
///
/// Responsibilities
/// ----
/// Fetch buildings (agents) and roads (paths) with alert bits set
/// from the backend GET /api/v1/alerts endpoint, and display an icon
/// for each bit type at the site center or the reported point.
/// The same API provides L1 spatial warnings for resources, buildings, and residential parcels.
/// These depend only on the alert filter, independent of resource/parcel render objects and visibility.
///
/// Since alert is not versioned (it is absent from VERSION_TRIGGER_PROPS),
/// BuildingManager / PathManager do not load it through version-based updates;
/// this manager independently observes GET /api/v1/alerts and updates icons.
///
/// Display method
/// --------
/// Place Images on a ScreenSpaceOverlay Canvas, as ZoneManager / ResourceManager do.
/// LateUpdate() uses Camera.WorldToScreenPoint to convert world coordinates to screen coordinates
/// and updates RectTransform.anchoredPosition. Icons therefore **always retain a constant
/// screen size regardless of camera distance**. They are not children of buildings/roads, so
/// VisualModeObject status changes and LOD unloading do not affect them.
/// Hide the icon Canvas while InteriorMode is active so outdoor 2D icons do not bleed over room views.
///
/// When several alert bits are set on one object, display the icons side by side.
/// Center the fan-out with (i - (count-1)/2f) * spacing, as in ZoneManager.cs:763.
///
/// Screen-space clustering
/// -----------------------
/// When the camera pulls back, nearby icons of the same visual kind (matching Sprite) merge into
/// non-overlapping clusters on screen so dense districts remain legible. Each cluster displays one
/// representative icon at the member centroid and, when count >= 2, a count badge at its bottom-right.
/// Clustering uses each icon's fanned-out screen position, so distinct alert types on the same building
/// stay side by side even when clustered with neighboring buildings.
///
/// Selecting icon Sprites
/// --------------------
/// AlertIconFactory holds the bit-to-Sprite mapping. This manager calls
/// AlertIconFactory.Instance.GetIconForAgent(bit) / GetIconForPath(bit)
/// to obtain the appropriate Sprite. An unconfigured bit has a null Sprite, so
/// its icon is skipped.
///
/// Bits represented without icons
/// --------------------------
/// Fire (ALERT_AGENT_ON_FIRE) has no icon; FireEffectManager draws flames and smoke. Traffic accidents get an icon
/// plus a wrecked car from TrafficAccidentEffectManager. IncidentSceneManager gathers emergency vehicles at fires and crimes.
/// All receive the same response but are 3D scenery, so they ignore this manager's visibility toggle and filter.
///
/// Display filter
/// ------------
/// The UI (the Alerts tab of the display panel) sends a bitmask in sub_mode of view:change_view.
/// ALERT_AGENT_* and ALERT_PATH_* share bit values, so the mask shifts path bits
/// upward by Constants.ALERT_PATH_MASK_SHIFT to separate their namespaces.
/// L1 warnings use the display-only ALERT_DISPLAY_*_WARNING region.
///
/// Refresh timing
/// --------------------
/// - ReloadAllData / ForceReloadAllData (including after an epoch or edit): CellDataLoader calls Refresh().
/// - Display filter changes: Refresh(forceRefresh: true).
/// - Camera cell changes: CellDataLoader calls RefreshPositions(). Alerts change only during epochs and edits,
///   so no HTTP request is made; the last response is reapplied to adjust icon heights and fire effect sizes
///   to the loaded terrain and buildings.
/// - Building batch application: BuildingManager.ApplyLodCellChanges calls RefreshPositions() to refresh site data and fire effects.
/// - Terrain tiles for resident cells become ready: CellDataLoader calls RefreshPositions(). Buildings are placed using overview
///   heights without waiting for tiles, so realign them to the terrain heights once ready.
/// - Refresh / RefreshPositions retain requests during cooldowns or fetches, coalescing them into one later Update call.
///
/// Performance design
/// ------------------
/// - No version cache is held (there is no differential skip as in BuildingManager/PathManager).
///   Each response is scanned in full. Reuse icon GameObjects and update only positions when the displayed bit set
///   and ruin visibility match the previous response. Destroy entries absent from the response.
/// - Recalculate screen coordinates and scale only when the camera or screen size changes, or immediately after applying a response.
///   Deactivate icons behind the camera or offscreen to exclude their bobbing updates and Canvas rebatching.
/// </summary>
public class AlertManager : MonoBehaviour
{
    public static AlertManager Instance { get; private set; }

    /// <summary>
    /// Icon bits for buildings (agents), also defining their display order.
    /// Use the shared constants synchronized to Constants.cs; do not redeclare them here.
    /// The backend GET /api/v1/alerts uses the same list to filter results, so both always agree.
    /// </summary>
    private static readonly int[] AGENT_ALERT_BITS = Constants.ALERT_AGENT_ICON_BITS;

    /// <summary>Icon bits for roads (paths), also defining their display order.</summary>
    private static readonly int[] PATH_ALERT_BITS = Constants.ALERT_PATH_ICON_BITS;

    /// <summary>Filter mask that shows every type. Used until the UI specifies a value.</summary>
    public static readonly int DefaultFilterMask = BuildFullFilterMask();

    private static int BuildFullFilterMask()
    {
        int mask = Constants.ALERT_DISPLAY_RUIN;
        foreach (int bit in AGENT_ALERT_BITS) mask |= bit;
        foreach (int bit in PATH_ALERT_BITS) mask |= bit << Constants.ALERT_PATH_MASK_SHIFT;
        foreach (int bit in Constants.ALERT_WARNING_DISPLAY_BITS) mask |= bit;
        return mask;
    }

    // Display filter: ALERT_AGENT_* in the low bits and ALERT_PATH_* shifted up by ALERT_PATH_MASK_SHIFT.
    // This separates the overlapping agent/path bit namespaces; the UI (DisplayOptionsPanel) constructs its mask using the same convention.
    private int _filterMask = DefaultFilterMask;

    public void SetFilterMask(int mask)
    {
        if (_filterMask == mask) return;
        _filterMask = mask;
        Refresh(forceRefresh: true);
    }

    private bool _isVisible = true;

    // Suppress 2D overlay icons while inside a room without changing the user's toggle.
    private bool ShouldShowIcons => _isVisible && !InteriorMode.IsActive;

    /// <summary>
    /// Gets or sets alert visibility.
    /// </summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value) return;
            _isVisible = value;
            SyncIconCanvasVisibility();
        }
    }

    private void SyncIconCanvasVisibility()
    {
        if (_uiCanvasRoot == null) return;
        bool show = ShouldShowIcons;
        if (_uiCanvasRoot.activeSelf == show) return;
        _uiCanvasRoot.SetActive(show);
        // Reproject immediately on reveal because camera pose may have changed while hidden.
        if (show) _screenDirty = true;
    }

    /// <summary>
    /// Toggles alert visibility.
    /// </summary>
    public void ToggleVisibility()
    {
        IsVisible = !IsVisible;
    }

    [Header("Icon")]
    [Tooltip("アイコンのスクリーン上のサイズ(px)。距離に依存せず常にこの大きさで表示される。")]
    public float alertIconSize = 100f;

    [Tooltip("建物以外のアイコンを地表から浮かせる高さ(m)。")]
    public float alertIconYOffset = 3f;
    private const float BuildingIconHeight = 10f;

    [Tooltip("1オブジェクトに複数ビットが立っている場合のアイコン水平間隔(px)。")]
    public float alertIconHorizontalSpacing = 110f;

    [Header("Distance Scaling")]
    [Tooltip("距離によるスケールを有効にするか")]
    public bool useDistanceScaling = true;

    [Tooltip("スケールが1.0（等倍）になる基準距離(m)")]
    public float scaleReferenceDistance = 100f;

    [Tooltip("最小スケール倍率")]
    public float minScale = 0.3f;

    [Tooltip("最大スケール倍率")]
    public float maxScale = 1.5f;

    [Header("Clustering")]
    [Tooltip("画面上で重なり合う同種アイコンを統合するか")]
    public bool useClustering = true;

    [Tooltip("表示アイコンサイズに対する統合距離の倍率")]
    public float clusterDistanceMultiplier = 1.15f;

    [Tooltip("遠景でもバッジ込みで重ならないための最小統合距離(px)")]
    public float minClusterDistance = 60f;

    [Header("Bobbing Effect")]
    [Tooltip("ふわふわ上下エフェクトを有効にするか")]
    public bool useBobbing = true;

    [Tooltip("上下する振幅(px)")]
    public float bobbingAmplitude = 10f;

    [Tooltip("上下する速度(周波数)")]
    public float bobbingSpeed = 3f;

    [Header("Canvas")]
    [Tooltip("ScreenSpaceOverlay Canvas の sortingOrder。ZoneManager(60)・ConstructionWarning旧(65)より前面、Tooltip(100)より奥。70を既定とする。")]
    public int canvasSortingOrder = 70;

    [Header("Refresh")]
    [Tooltip("連続リフレッシュの最小間隔(秒)。カメラ移動等で頻発する呼び出しを間引く。")]
    public float refreshCooldownSeconds = 0.5f;

    private GameObject _uiCanvasRoot;
    private Canvas _uiCanvas;
    private RectTransform _uiCanvasRect;
    private RectTransform _iconLayer;
    private RectTransform _badgeLayer;

    // Render badge text at one fixed font size and scale the RectTransform to avoid dynamic font atlas churn.
    private const int BadgeBaseFontSize = 24;
    private const float BadgeBaseHeight = 32f;
    private const float BadgeHorizontalPadding = 16f;
    private const float BadgeHeightRatio = 0.42f;
    private const float BadgeMinHeight = 16f;
    private const float BadgeMaxHeight = 28f;
    private const int BadgeMaxDisplayCount = 999;

    private static Sprite _badgeSprite;

    /// <summary>Icons and cached screen layout for one alert target (key entityType:id).</summary>
    private sealed class AlertIcon
    {
        public readonly List<RectTransform> icons = new();
        public readonly List<EntityId> iconTypes = new(); // Sprite entity ID per icon, parallel to icons
        public string key;
        public int bits;         // Displayed alert bits after filtering. Reuse GameObjects when the set is unchanged.
        public int warningBits;  // L1 spatial warning, in a separate namespace from entity alerts.
        public bool ruin;        // Whether the ruin icon is displayed
        public Vector3 world;
        public Vector2 screen;
        public float scale = 1f; // Distance scale computed from camera pose
        public float phase;      // Bobbing phase derived from the key hash to keep icons from moving in sync
        public bool shown = true;
    }

    private struct IconSample
    {
        public RectTransform rect;
        public Vector2 screen;
        public float scale;
        public float mergeRadius;
        public float phase;
    }

    private struct SeedCluster
    {
        public int seedIndex;
        public Vector2 seedScreen;
        public float seedRadius;
        public Vector2 sumScreen;
        public float sumScale;
        public int count;
    }

    private sealed class CountBadge
    {
        public GameObject root;
        public RectTransform rect;
        public Text text;
        public int lastCount = -1;
        public float baseWidth = BadgeBaseHeight;
        public float appliedScale = -1f;
        public Vector2 offsetFromIcon;
    }

    private struct ActiveCluster
    {
        public RectTransform icon;
        public Vector2 screen;
        public float phase;
        public CountBadge badge;
    }

    private readonly Dictionary<string, AlertIcon> _entries = new();
    private readonly List<AlertIcon> _orderedEntries = new();
    private bool _orderedEntriesDirty = true;
    private readonly HashSet<string> _seenKeys = new();
    private readonly Dictionary<string, int> _warningMasks = new();
    private readonly List<string> _staleKeys = new();

    private readonly Dictionary<EntityId, List<IconSample>> _samplesByType = new();
    private readonly List<EntityId> _activeTypes = new();
    private readonly List<SeedCluster> _seeds = new();
    private readonly Dictionary<long, List<int>> _seedGrid = new();
    private readonly Stack<List<int>> _gridCellPool = new();
    private readonly List<ActiveCluster> _activeClusters = new();
    private readonly List<CountBadge> _badgePool = new();
    private int _usedBadgeCount;

    private bool _isRefreshing;
    private float _lastRefreshTime = -1f;
    private bool _refreshQueued;
    private bool _queuedForce;
    // Generation advanced by ClearAll and disabling, to discard older in-flight responses.
    private int _generation;

    private AlertsResponse _lastResponse;
    private bool _positionsQueued;
    private float _lastPositionsTime = -1f;

    // Throttle UI position updates by detecting camera changes (same criteria as ZoneManager).
    private Vector3 _lastCamPos = Vector3.negativeInfinity;
    private Quaternion _lastCamRot = Quaternion.identity;
    private float _lastCamFov = -1f;
    private int _lastScreenWidth = -1;
    private int _lastScreenHeight = -1;
    private bool _screenDirty = true;
    private const float CAMERA_POS_THRESHOLD = 0.005f;
    private const float CAMERA_ROT_THRESHOLD = 0.01f;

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
        if (Instance == this) Instance = null;
    }

    private void OnDisable()
    {
        // If deactivating the GameObject stops RefreshCoroutine, _isRefreshing is never reset, so
        // discard the in-flight generation and fetch again from Update after reactivation.
        if (!_isRefreshing) return;
        _generation++;
        _isRefreshing = false;
        _refreshQueued = true;
    }

    /// <summary>
    /// Fetch /alerts again and update alert icons.
    /// Called by ReloadAllData / ForceReloadAllData and display filter changes.
    /// Retain requests made during cooldown (when forceRefresh=false), fetching, or inactivity;
    /// coalesce them into one fetch when Update can execute it. forceRefresh bypasses the cooldown.
    /// </summary>
    public void Refresh(bool forceRefresh = false)
    {
        if (_isRefreshing || !isActiveAndEnabled
            || (!forceRefresh && Time.time - _lastRefreshTime < refreshCooldownSeconds))
        {
            _refreshQueued = true;
            _queuedForce |= forceRefresh;
            return;
        }
        StartRefresh();
    }

    /// <summary>
    /// Reapply the last /alerts response to icon heights and fire effects as the visible area changes.
    /// Called on camera cell changes and building batch application. No HTTP request is made; Update coalesces work per cooldown.
    /// If no response is available (for example, the last fetch failed), request a fetch instead.
    /// </summary>
    public void RefreshPositions()
    {
        if (_lastResponse == null) { Refresh(); return; }
        _positionsQueued = true;
    }

    /// <summary>
    /// すべてのアラート表現（アイコン・火災・事故車・緊急車両）を消去する。
    /// Called by ForceReloadAllData and session resets; also discard in-flight responses and pending requests.
    /// </summary>
    public void ClearAll()
    {
        _generation++;
        _isRefreshing = false;
        _refreshQueued = false;
        _queuedForce = false;
        _lastResponse = null;
        _positionsQueued = false;
        ClearIcons();
        if (FireEffectManager.Instance != null)
        {
            FireEffectManager.Instance.ClearAll();
        }
        TrafficAccidentEffectManager.Instance?.ClearAll();
        IncidentSceneManager.Instance?.ClearAll();
    }

    /// <summary>Clear icons only. FireEffectManager retains fire effects separately.</summary>
    private void ClearIcons()
    {
        foreach (var entry in _entries.Values)
        {
            DestroyIconObjects(entry);
        }
        _entries.Clear();
        _orderedEntries.Clear();
        _orderedEntriesDirty = true;
        _activeClusters.Clear();
        DestroyBadges();
    }

    private void StartRefresh()
    {
        _lastRefreshTime = Time.time;
        _isRefreshing = true;
        StartCoroutine(RefreshCoroutine(_generation));
    }

    private IEnumerator RefreshCoroutine(int generation)
    {
        AlertsResponse response = null;
        string errorMsg = null;
        yield return ApiClient.GetBulk<AlertsResponse>(
            "/alerts/",
            r => response = r,
            e => errorMsg = e,
            timingLabel: "/alerts",
            isCanceled: () => generation != _generation
        );

        // The caller that advanced the generation (ClearAll / OnDisable) has already reset _isRefreshing.
        if (generation != _generation) yield break;
        _isRefreshing = false;

        if (errorMsg != null)
        {
            // Use Warning level because returning 503 before loading save data is an expected path.
            Debug.LogWarning($"Alert refresh failed: {errorMsg}");
        }
        else if (response != null)
        {
            // Applying the new response resolves icon heights again, so pending reapplication is unnecessary.
            _positionsQueued = false;
            ApplyAlerts(response);
        }
    }

    /// <summary>Process pending fetch and reapplication requests once execution becomes possible.</summary>
    private void ProcessQueuedRequests()
    {
        if (_refreshQueued && !_isRefreshing
            && (_queuedForce || Time.time - _lastRefreshTime >= refreshCooldownSeconds))
        {
            _refreshQueued = false;
            _queuedForce = false;
            StartRefresh();
        }

        if (_positionsQueued && _lastResponse != null && !_isRefreshing
            && Time.time - _lastPositionsTime >= refreshCooldownSeconds)
        {
            _positionsQueued = false;
            _lastPositionsTime = Time.time;
            ApplyAlerts(_lastResponse);
        }
    }

    private void ApplyAlerts(AlertsResponse response)
    {
        _lastResponse = response;

        // 3D effects depend on neither the icon Canvas nor AlertIconFactory, so
        // synchronize them first regardless of whether the icon prerequisites are ready.
        FireEffectManager.Instance?.ApplyAlerts(response.agents);
        TrafficAccidentEffectManager.Instance?.ApplyAlerts(response.paths, response.epoch);
        IncidentSceneManager.Instance?.ApplyAlerts(response.agents);

        EnsureUICanvas();
        if (_uiCanvasRect == null) return;

        if (AlertIconFactory.Instance == null)
        {
            // Icons cannot be displayed without AlertIconFactory in the scene.
            ClearIcons();
            return;
        }

        _seenKeys.Clear();
        _warningMasks.Clear();
        if (response.warnings != null)
        {
            foreach (var item in response.warnings)
            {
                string key = MakeKey(item.entity_type, item.id);
                _warningMasks.TryGetValue(key, out int current);
                _warningMasks[key] = current | item.warning;
            }
        }
        if (response.agents != null)
        {
            foreach (var item in response.agents)
            {
                string key = MakeKey("agent", item.id);
                _seenKeys.Add(key);
                _warningMasks.TryGetValue(key, out int warnings);
                UpdateIcons(key, item, "agent", warnings);
            }
        }
        if (response.paths != null)
        {
            foreach (var item in response.paths)
            {
                string key = MakeKey("path", item.id);
                _seenKeys.Add(key);
                UpdateIcons(key, item, "path");
            }
        }

        // Merge building warnings into the existing alert row. Resources and parcels require no render objects;
        // their warnings use only API positions and remain visible when their layers are hidden.
        if (response.warnings != null)
        {
            foreach (var item in response.warnings)
            {
                string key = MakeKey(item.entity_type, item.id);
                if (!_seenKeys.Add(key)) continue;
                var target = new AlertItem { id = item.id, center_point = item.center_point };
                UpdateIcons(key, target, item.entity_type, _warningMasks[key]);
            }
        }
        _warningMasks.Clear();

        // Destroy icons no longer needed (targets whose alerts have cleared)
        _staleKeys.Clear();
        foreach (var key in _entries.Keys)
        {
            if (!_seenKeys.Contains(key)) _staleKeys.Add(key);
        }
        foreach (var key in _staleKeys)
        {
            DestroyIcons(key);
        }
        _staleKeys.Clear();
        _seenKeys.Clear();

        if (_entries.Count == 0)
        {
            _activeClusters.Clear();
            DeactivateBadgesFrom(0);
        }

        _screenDirty = true;
    }

    /// <summary>Destroy icons for the specified key and remove the entry, including its screen layout cache.</summary>
    private void DestroyIcons(string key)
    {
        if (!_entries.TryGetValue(key, out var entry)) return;
        DestroyIconObjects(entry);
        _entries.Remove(key);
        _orderedEntriesDirty = true;
    }

    private static void DestroyIconObjects(AlertIcon entry)
    {
        foreach (var rt in entry.icons)
        {
            if (rt != null) Destroy(rt.gameObject);
        }
        entry.icons.Clear();
        entry.iconTypes.Clear();
    }

    private void UpdateIcons(string key, AlertItem item, string entityType, int warningMask = 0)
    {
        if (item.center_point == null || item.center_point.Count < 2) return;

        // Ruin (collapse) icons come from status, not alert bits. They persist until removal, so
        // the dedicated ALERT_DISPLAY_RUIN display filter bit toggles both agent/path icons together.
        bool isRuin = (entityType == "agent" || entityType == "path") && item.status == Constants.STATUS_COLLAPSED;
        bool showRuin = isRuin && (_filterMask & Constants.ALERT_DISPLAY_RUIN) != 0;
        int[] targetBits = AlertBitsFor(entityType);
        int bits = ActiveBitMask(item.alert, entityType);
        int warningBits = warningMask & _filterMask;

        // If no items are visible (including when filtering removes all), destroy remaining icons and return.
        if (!showRuin && bits == 0 && warningBits == 0)
        {
            DestroyIcons(key);
            return;
        }

        // 建物は階数や描画の詳細度でアイコンが動かないよう、敷地中央の地表を基準にする。
        // 区画がまだ読み込まれていない場合や直接配置の建物では配信された中心を使う。
        float x = item.center_point[0];
        float z = item.center_point[1];
        bool building = entityType == "agent";
        var cache = CityDataCache.Instance;
        if (building && cache != null && cache.TryGetBuilding(item.id, out var data)
            && cache.TryGetParcel(data.parcel_id, out var parcel) && parcel.center_point?.Count >= 2)
        {
            x = GeneratedModelUtils.ToFloat(parcel.center_point[0]);
            z = GeneratedModelUtils.ToFloat(parcel.center_point[1]);
        }
        float groundHeight = Utils.GetGroundHeight(new Vector3(x, 1000f, z));
        Vector3 worldPos = new Vector3(x, groundHeight + (building ? BuildingIconHeight : alertIconYOffset), z);

        if (_entries.TryGetValue(key, out var entry))
        {
            if (entry.bits == bits && entry.warningBits == warningBits && entry.ruin == showRuin && entry.icons.Count > 0)
            {
                entry.world = worldPos;
                return;
            }
            DestroyIconObjects(entry);
        }
        else
        {
            // Keep the phase shift within [0, 2π] to avoid jitter from loss of precision.
            entry = new AlertIcon
            {
                key = key,
                phase = (Mathf.Abs(key.GetHashCode()) % 1000) / 1000f * Mathf.PI * 2f,
            };
            _entries[key] = entry;
            _orderedEntriesDirty = true;
        }

        entry.bits = bits;
        entry.warningBits = warningBits;
        entry.ruin = showRuin;
        entry.world = worldPos;
        entry.scale = 1f;
        entry.shown = true;

        // Ruin icon.
        if (showRuin)
        {
            Sprite collapsedSprite = AlertIconFactory.Instance.GetIconForStatusCollapsed(entityType);
            if (collapsedSprite != null)
            {
                AddIcon(entry, $"Status_{entityType}_{item.id}_collapsed", collapsedSprite);
            }
        }

        // Alert bit icons, ordered by targetBits.
        foreach (int bit in targetBits)
        {
            if ((bits & bit) == 0) continue;
            Sprite sprite = entityType == "agent"
                ? AlertIconFactory.Instance.GetIconForAgent(bit)
                : AlertIconFactory.Instance.GetIconForPath(bit);
            if (sprite == null) continue; // Skip if no Sprite is configured for the bit

            AddIcon(entry, $"Alert_{entityType}_{item.id}_bit{bit}", sprite);
        }

        foreach (int bit in Constants.ALERT_WARNING_DISPLAY_BITS)
        {
            if ((warningBits & bit) == 0) continue;
            Sprite sprite = AlertIconFactory.Instance.GetIconForWarning(bit);
            if (sprite != null)
                AddIcon(entry, $"Warning_{entityType}_{item.id}_bit{bit}", sprite, isWarning: true);
        }

        if (entry.icons.Count == 0)
        {
            // Remove the entire entry if no icons were created, for example when every bit has no Sprite.
            DestroyIcons(key);
        }
    }

    private void AddIcon(AlertIcon entry, string name, Sprite sprite, bool isWarning = false)
    {
        entry.icons.Add(CreateIconObject(name, sprite, isWarning));
        entry.iconTypes.Add(sprite.GetEntityId());
    }

    /// <summary>
    /// Create an icon GameObject and attach it to the Canvas.
    /// </summary>
    private RectTransform CreateIconObject(string name, Sprite sprite, bool isWarning = false)
    {
        var iconGO = new GameObject(name);
        iconGO.transform.SetParent(_iconLayer != null ? _iconLayer : _uiCanvasRect, false);

        var image = iconGO.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false; // Do not interfere with InputHandler RaycastAll
        if (isWarning)
        {
            // Add a white outline so black resource icons remain legible over dark terrain.
            var outline = iconGO.AddComponent<Outline>();
            outline.effectColor = Color.white;
            outline.effectDistance = new Vector2(1.5f, -1.5f);
        }

        var rt = image.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(alertIconSize, alertIconSize);

        return rt;
    }

    /// <summary>
    /// Return the union of alert bits that are set and enabled in the display filter.
    /// Path filter bits sit ALERT_PATH_MASK_SHIFT bits up, so shift the mask down before comparing.
    /// Ruin icons based on STATUS_* are handled by UpdateIcons, not here.
    /// </summary>
    private int ActiveBitMask(int alert, string entityType)
    {
        bool isAgent = entityType == "agent";
        int[] targetBits = AlertBitsFor(entityType);
        int filter = isAgent ? _filterMask : (_filterMask >> Constants.ALERT_PATH_MASK_SHIFT);

        int bits = 0;
        foreach (int bit in targetBits)
        {
            if ((alert & bit) != 0 && (filter & bit) != 0) bits |= bit;
        }
        return bits;
    }

    private static int[] AlertBitsFor(string entityType)
    {
        return entityType == "agent" ? AGENT_ALERT_BITS
            : entityType == "path" ? PATH_ALERT_BITS : Array.Empty<int>();
    }

    private void Update()
    {
        ProcessQueuedRequests();
    }

    private void LateUpdate()
    {
        // Sync after InteriorMode updates/coroutines so enter and exit transitions never flash icons for one frame.
        SyncIconCanvasVisibility();

        if (_uiCanvasRoot == null || !_uiCanvasRoot.activeSelf) return;
        if (_entries.Count == 0)
        {
            if (_activeClusters.Count > 0 || _usedBadgeCount > 0)
            {
                _activeClusters.Clear();
                DeactivateBadgesFrom(0);
            }
            return;
        }

        Camera cam = Camera.main;
        if (cam == null) return;

        // 1. If the camera or screen size changes, project onscreen icons and cluster overlapping same-kind alerts.
        Vector3 currentCamPos = cam.transform.position;
        Quaternion currentCamRot = cam.transform.rotation;
        float currentFov = cam.orthographic ? cam.orthographicSize : cam.fieldOfView;
        int screenWidth = Screen.width;
        int screenHeight = Screen.height;
        bool camChanged = _screenDirty
            || screenWidth != _lastScreenWidth
            || screenHeight != _lastScreenHeight
            || currentFov != _lastCamFov
            || Vector3.Distance(currentCamPos, _lastCamPos) > CAMERA_POS_THRESHOLD
            || Quaternion.Angle(currentCamRot, _lastCamRot) > CAMERA_ROT_THRESHOLD;

        if (camChanged)
        {
            _screenDirty = false;
            _lastCamPos = currentCamPos;
            _lastCamRot = currentCamRot;
            _lastCamFov = currentFov;
            _lastScreenWidth = screenWidth;
            _lastScreenHeight = screenHeight;

            RebuildClusters(cam, currentCamPos, screenWidth, screenHeight);
        }

        // 2. Update visible representative icons and their count badges when bobbing is active or layout changed.
        if ((useBobbing && !TrafficClock.Paused) || camChanged)
        {
            float bobbingTime = TrafficClock.Time * bobbingSpeed;
            for (int i = 0; i < _activeClusters.Count; i++)
            {
                ActiveCluster cluster = _activeClusters[i];
                if (cluster.icon == null) continue;

                float bobbingOffset = useBobbing ? Mathf.Sin(bobbingTime + cluster.phase) * bobbingAmplitude : 0f;
                Vector2 pos = new Vector2(cluster.screen.x, cluster.screen.y + bobbingOffset);
                cluster.icon.anchoredPosition = pos;
                if (cluster.badge != null && cluster.badge.rect != null)
                {
                    cluster.badge.rect.anchoredPosition = pos + cluster.badge.offsetFromIcon;
                }
            }
        }
    }

    private void RebuildClusters(Camera cam, Vector3 currentCamPos, int screenWidth, int screenHeight)
    {
        EnsureOrderedEntries();

        for (int i = 0; i < _activeTypes.Count; i++)
        {
            _samplesByType[_activeTypes[i]].Clear();
        }
        _activeTypes.Clear();
        _activeClusters.Clear();

        int prevUsedBadges = _usedBadgeCount;
        _usedBadgeCount = 0;

        float mergeMultiplier = Mathf.Max(0f, clusterDistanceMultiplier);
        float minMerge = Mathf.Max(0f, minClusterDistance);

        for (int e = 0; e < _orderedEntries.Count; e++)
        {
            AlertIcon entry = _orderedEntries[e];
            Vector3 screenPos = cam.WorldToScreenPoint(entry.world);
            entry.screen = new Vector2(screenPos.x, screenPos.y);

            float scale = 1f;
            if (useDistanceScaling)
            {
                float dist = Vector3.Distance(currentCamPos, entry.world);
                scale = Mathf.Clamp(scaleReferenceDistance / Mathf.Max(dist, 0.1f), minScale, maxScale);
            }
            entry.scale = scale;

            // Include the row edges, bobbing amplitude, and cluster reach so icons near the viewport border stay stable.
            float margin = Mathf.Max(
                (alertIconSize + alertIconHorizontalSpacing * entry.icons.Count) * Mathf.Max(1f, scale) + bobbingAmplitude,
                minMerge);
            bool visible = screenPos.z >= 0f
                           && screenPos.x >= -margin && screenPos.x <= screenWidth + margin
                           && screenPos.y >= -margin && screenPos.y <= screenHeight + margin;
            entry.shown = visible;

            int count = entry.icons.Count;
            if (!visible)
            {
                for (int i = 0; i < count; i++)
                {
                    RectTransform rt = entry.icons[i];
                    if (rt != null && rt.gameObject.activeSelf) rt.gameObject.SetActive(false);
                }
                continue;
            }

            float mergeRadius = 0.5f * Mathf.Max(minMerge, alertIconSize * scale * mergeMultiplier);
            for (int i = 0; i < count; i++)
            {
                RectTransform rt = entry.icons[i];
                if (rt == null) continue;

                float offsetX = (i - (count - 1) / 2f) * alertIconHorizontalSpacing * scale;
                EntityId typeId = entry.iconTypes[i];
                if (!_samplesByType.TryGetValue(typeId, out var list))
                {
                    list = new List<IconSample>();
                    _samplesByType[typeId] = list;
                }
                if (list.Count == 0) _activeTypes.Add(typeId);
                list.Add(new IconSample
                {
                    rect = rt,
                    screen = new Vector2(entry.screen.x + offsetX, entry.screen.y),
                    scale = scale,
                    mergeRadius = mergeRadius,
                    phase = entry.phase,
                });
            }
        }

        for (int t = 0; t < _activeTypes.Count; t++)
        {
            List<IconSample> samples = _samplesByType[_activeTypes[t]];
            int n = samples.Count;
            if (!useClustering || n <= 1)
            {
                for (int i = 0; i < n; i++)
                {
                    IconSample s = samples[i];
                    AddActiveCluster(s.rect, s.screen, s.scale, s.phase, count: 1);
                }
                continue;
            }

            ClusterSamples(samples);
        }

        DeactivateBadgesFrom(_usedBadgeCount, prevUsedBadges);
    }

    /// <summary>
    /// Group overlapping same-kind icons into non-chaining local clusters in two O(N) passes:
    /// 1) Select deterministic seeds in key order so no two seeds lie within their combined merge radii.
    /// 2) Assign every sample to its nearest covering seed and place the representative at the centroid.
    /// </summary>
    private void ClusterSamples(List<IconSample> samples)
    {
        int n = samples.Count;
        float maxRadius = 0f;
        for (int i = 0; i < n; i++)
        {
            if (samples[i].mergeRadius > maxRadius) maxRadius = samples[i].mergeRadius;
        }
        if (maxRadius <= 0f)
        {
            for (int i = 0; i < n; i++)
            {
                IconSample s = samples[i];
                AddActiveCluster(s.rect, s.screen, s.scale, s.phase, count: 1);
            }
            return;
        }

        float invCellSize = 1f / (maxRadius * 2f);
        _seeds.Clear();
        ClearSeedGrid();

        // Pass 1: select seeds using a 3x3 spatial hash neighborhood (cell width >= 2 * maxRadius guarantees no misses).
        for (int i = 0; i < n; i++)
        {
            IconSample s = samples[i];
            int cx = Mathf.FloorToInt(s.screen.x * invCellSize);
            int cy = Mathf.FloorToInt(s.screen.y * invCellSize);
            bool covered = false;
            for (int dy = -1; dy <= 1 && !covered; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_seedGrid.TryGetValue(PackCell(cx + dx, cy + dy), out var cell)) continue;
                    for (int j = 0; j < cell.Count; j++)
                    {
                        SeedCluster seed = _seeds[cell[j]];
                        float threshold = s.mergeRadius + seed.seedRadius;
                        if ((s.screen - seed.seedScreen).sqrMagnitude <= threshold * threshold)
                        {
                            covered = true;
                            break;
                        }
                    }
                    if (covered) break;
                }
            }
            if (covered) continue;

            int seedIdx = _seeds.Count;
            _seeds.Add(new SeedCluster
            {
                seedIndex = i,
                seedScreen = s.screen,
                seedRadius = s.mergeRadius,
            });
            long cellKey = PackCell(cx, cy);
            if (!_seedGrid.TryGetValue(cellKey, out var bucket))
            {
                bucket = _gridCellPool.Count > 0 ? _gridCellPool.Pop() : new List<int>(4);
                _seedGrid[cellKey] = bucket;
            }
            bucket.Add(seedIdx);
        }

        // Pass 2: assign every sample to its nearest covering seed (Voronoi partition) and hide non-seed icons.
        for (int i = 0; i < n; i++)
        {
            IconSample s = samples[i];
            int cx = Mathf.FloorToInt(s.screen.x * invCellSize);
            int cy = Mathf.FloorToInt(s.screen.y * invCellSize);
            int bestSeed = -1;
            float bestDistSqr = float.PositiveInfinity;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_seedGrid.TryGetValue(PackCell(cx + dx, cy + dy), out var cell)) continue;
                    for (int j = 0; j < cell.Count; j++)
                    {
                        int idx = cell[j];
                        SeedCluster seed = _seeds[idx];
                        float threshold = s.mergeRadius + seed.seedRadius;
                        float distSqr = (s.screen - seed.seedScreen).sqrMagnitude;
                        if (distSqr <= threshold * threshold && distSqr < bestDistSqr)
                        {
                            bestDistSqr = distSqr;
                            bestSeed = idx;
                        }
                    }
                }
            }
            if (bestSeed < 0) continue;

            SeedCluster chosen = _seeds[bestSeed];
            chosen.sumScreen += s.screen;
            chosen.sumScale += s.scale;
            chosen.count++;
            _seeds[bestSeed] = chosen;

            if (chosen.seedIndex != i && s.rect != null && s.rect.gameObject.activeSelf)
            {
                s.rect.gameObject.SetActive(false);
            }
        }

        for (int j = 0; j < _seeds.Count; j++)
        {
            SeedCluster cluster = _seeds[j];
            if (cluster.count <= 0) continue;
            IconSample rep = samples[cluster.seedIndex];
            float invCount = 1f / cluster.count;
            AddActiveCluster(rep.rect, cluster.sumScreen * invCount, cluster.sumScale * invCount, rep.phase, cluster.count);
        }
    }

    private void AddActiveCluster(RectTransform icon, Vector2 screen, float scale, float phase, int count)
    {
        if (icon == null) return;
        if (!icon.gameObject.activeSelf) icon.gameObject.SetActive(true);
        if (Mathf.Abs(icon.localScale.x - scale) > 1e-4f)
        {
            icon.localScale = new Vector3(scale, scale, 1f);
        }

        CountBadge badge = null;
        if (count > 1)
        {
            badge = AcquireBadge();
            ConfigureBadge(badge, count, scale);
        }

        _activeClusters.Add(new ActiveCluster
        {
            icon = icon,
            screen = screen,
            phase = phase,
            badge = badge,
        });
    }

    private void EnsureOrderedEntries()
    {
        if (!_orderedEntriesDirty) return;
        _orderedEntriesDirty = false;
        _orderedEntries.Clear();
        foreach (var entry in _entries.Values)
        {
            _orderedEntries.Add(entry);
        }
        _orderedEntries.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
    }

    private void ClearSeedGrid()
    {
        foreach (var list in _seedGrid.Values)
        {
            list.Clear();
            _gridCellPool.Push(list);
        }
        _seedGrid.Clear();
    }

    private static long PackCell(int cx, int cy)
    {
        return ((long)cx << 32) | (uint)cy;
    }

    private CountBadge AcquireBadge()
    {
        CountBadge badge;
        if (_usedBadgeCount < _badgePool.Count)
        {
            badge = _badgePool[_usedBadgeCount];
        }
        else
        {
            badge = CreateBadgeObject();
            _badgePool.Add(badge);
        }
        _usedBadgeCount++;
        if (badge.root != null && !badge.root.activeSelf) badge.root.SetActive(true);
        return badge;
    }

    private CountBadge CreateBadgeObject()
    {
        var root = new GameObject("AlertCountBadge");
        root.transform.SetParent(_badgeLayer != null ? _badgeLayer : _uiCanvasRect, false);

        var bg = root.AddComponent<Image>();
        bg.sprite = GetOrCreateBadgeSprite();
        bg.type = Image.Type.Sliced;
        bg.color = Color.white;
        bg.raycastTarget = false;

        var rt = bg.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(BadgeBaseHeight, BadgeBaseHeight);

        var textGO = new GameObject("Count");
        textGO.transform.SetParent(rt, false);
        var text = textGO.AddComponent<Text>();
        text.font = UiFontProvider.GetFont(BadgeBaseFontSize);
        text.fontSize = BadgeBaseFontSize;
        text.fontStyle = FontStyle.Bold;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        var textRt = text.rectTransform;
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;

        return new CountBadge { root = root, rect = rt, text = text };
    }

    private void ConfigureBadge(CountBadge badge, int count, float iconScale)
    {
        if (badge.lastCount != count)
        {
            badge.lastCount = count;
            badge.text.text = count > BadgeMaxDisplayCount ? $"{BadgeMaxDisplayCount}+" : count.ToString();
            badge.baseWidth = Mathf.Max(BadgeBaseHeight, badge.text.preferredWidth + BadgeHorizontalPadding);
            badge.rect.sizeDelta = new Vector2(badge.baseWidth, BadgeBaseHeight);
        }

        float displaySize = alertIconSize * iconScale;
        float targetHeight = Mathf.Clamp(displaySize * BadgeHeightRatio, BadgeMinHeight, BadgeMaxHeight);
        float badgeScale = targetHeight / BadgeBaseHeight;
        if (Mathf.Abs(badge.appliedScale - badgeScale) > 1e-4f)
        {
            badge.appliedScale = badgeScale;
            badge.rect.localScale = new Vector3(badgeScale, badgeScale, 1f);
        }

        // Anchor near the icon's bottom-right corner without obscuring the icon center at minScale.
        float halfIcon = displaySize * 0.5f;
        float actualWidth = badge.baseWidth * badgeScale;
        badge.offsetFromIcon = new Vector2(
            halfIcon * 0.55f + actualWidth * 0.35f,
            -(halfIcon * 0.55f + targetHeight * 0.15f));
    }

    private void DeactivateBadgesFrom(int startIndex, int endIndex = -1)
    {
        int limit = endIndex >= 0 ? Mathf.Min(endIndex, _badgePool.Count) : _badgePool.Count;
        for (int i = startIndex; i < limit; i++)
        {
            CountBadge badge = _badgePool[i];
            if (badge.root != null && badge.root.activeSelf) badge.root.SetActive(false);
        }
        if (startIndex < _usedBadgeCount) _usedBadgeCount = startIndex;
    }

    private void DestroyBadges()
    {
        for (int i = 0; i < _badgePool.Count; i++)
        {
            if (_badgePool[i].root != null) Destroy(_badgePool[i].root);
        }
        _badgePool.Clear();
        _usedBadgeCount = 0;
    }

    /// <summary>
    /// Generate a 9-sliced pill badge Sprite with a dark fill and light border at runtime
    /// so counts remain legible over both bright snow and dark night terrain without extra assets.
    /// </summary>
    private static Sprite GetOrCreateBadgeSprite()
    {
        if (_badgeSprite != null) return _badgeSprite;

        const int size = 34;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;

        const float outerR = 15.5f;
        const float innerR = 13.5f;
        const float cy = (size - 1) * 0.5f;
        Color fill = new Color(0.11f, 0.13f, 0.18f, 0.94f);
        Color border = new Color(1f, 1f, 1f, 0.9f);

        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x, 16f, 17f);
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(cx, cy));
                float outerAlpha = Mathf.Clamp01(outerR - d + 0.5f);
                float borderBlend = Mathf.Clamp01(d - innerR + 0.5f);
                Color c = Color.Lerp(fill, border, borderBlend);
                c.a *= outerAlpha;
                pixels[y * size + x] = c;
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();

        _badgeSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0u,
            SpriteMeshType.FullRect,
            new Vector4(16f, 16f, 16f, 16f));
        return _badgeSprite;
    }

    /// <summary>
    /// Create a ScreenSpaceOverlay Canvas.
    /// SpriteRenderer + Billboard could be used without a Canvas, but ScreenSpaceOverlay is suited to
    /// keeping a constant display size regardless of distance.
    /// </summary>
    private void EnsureUICanvas()
    {
        if (_uiCanvasRoot != null) return;

        // If a scene transition or similar event destroyed the Canvas, its child icons are gone too; discard entries so they can be recreated.
        ClearIcons();
        _screenDirty = true;
        _uiCanvas = Utils.CreateOverlayCanvas("AlertUICanvas", canvasSortingOrder, persistent: false); // In front of ZoneManager (60)
        _uiCanvasRoot = _uiCanvas.gameObject;
        _uiCanvasRect = _uiCanvasRoot.GetComponent<RectTransform>();
        _iconLayer = CreateFullStretchLayer("AlertIconLayer", _uiCanvasRect);
        _badgeLayer = CreateFullStretchLayer("AlertBadgeLayer", _uiCanvasRect);
        _uiCanvasRoot.SetActive(ShouldShowIcons);
    }

    private static RectTransform CreateFullStretchLayer(string name, RectTransform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return rt;
    }

    private static string MakeKey(string entityType, int id)
    {
        return entityType + ":" + id;
    }
}

/// <summary>One alert target, shared by buildings (agents) and roads (paths).</summary>
[Serializable]
public class AlertItem
{
    public int id;
    public string name;
    public List<float> center_point;
    public int status;
    public int alert;   // Union of ALERT_AGENT_* / ALERT_PATH_* bits
}

/// <summary>Alert API (/api/v1/alerts) response.</summary>
[Serializable]
public class AlertsResponse
{
    /// <summary>アラートの結果世代。道路の描画用versionとは独立して更新される。</summary>
    public int? epoch;
    public List<AlertItem> agents;
    public List<AlertItem> paths;
    public List<SpatialWarningItem> warnings;
}

/// <summary>L1 spatial warning. Position is [x,z]; warning is a union of display-filter-only bits.</summary>
[Serializable]
public class SpatialWarningItem
{
    public string entity_type;
    public int id;
    public List<float> center_point;
    public int warning;
}
