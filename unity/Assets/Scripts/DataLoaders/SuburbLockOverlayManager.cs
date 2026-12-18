using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Displays a clickable bobbing padlock icon above every un-annexed suburb block
/// whenever the planned buildings/roads layer flag (VisualFlag.SHOW_PLAN) is enabled.
/// Clicking the padlock opens SuburbDetailPanel via IPC (select_object -> suburb_detail).
/// </summary>
public sealed class SuburbLockOverlayManager : MonoBehaviour
{
    public static SuburbLockOverlayManager Instance { get; private set; }

    private const float IconBaseSize = 72f;
    private const float IconWorldYOffset = 14f;
    private const float ReferenceDistance = 160f;
    private const float MinScale = 0.45f;
    private const float MaxScale = 1.25f;
    private const float BobbingAmplitude = 8f;
    private const float BobbingSpeed = 2.8f;

    private GameObject canvasRoot;
    private RectTransform canvasRect;
    private Texture2D lockTexture;
    private Sprite lockSprite;

    private sealed class LockMarker
    {
        public int blockId;
        public GameObject go;
        public RectTransform rect;
        public Vector3 worldPos;
        public float phase;
    }

    private readonly Dictionary<int, LockMarker> markers = new();
    private int lastCacheRevision = -1;
    private bool lastShowPlan = false;

    public static SuburbLockOverlayManager Ensure()
    {
        if (Instance == null)
        {
            var go = new GameObject("SuburbLockOverlayManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SuburbLockOverlayManager>();
        }
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        EnsureCanvasAndSprite();
    }

    private void OnDestroy()
    {
        ClearAll();
        if (lockSprite != null) Destroy(lockSprite);
        if (lockTexture != null) Destroy(lockTexture);
        if (canvasRoot != null) Destroy(canvasRoot);
        if (Instance == this) Instance = null;
    }

    public void ClearAll()
    {
        foreach (var marker in markers.Values)
        {
            if (marker.go != null) Destroy(marker.go);
        }
        markers.Clear();
        lastCacheRevision = -1;
    }

    public void Refresh()
    {
        lastCacheRevision = -1;
    }

    private void LateUpdate()
    {
        bool showPlan = ShouldShowLockMarkers();
        var cache = CityDataCache.Instance;
        int revision = cache != null ? cache.Revision : -1;

        if (canvasRoot != null && canvasRoot.activeSelf != showPlan)
        {
            canvasRoot.SetActive(showPlan);
        }
        if (!showPlan)
        {
            lastShowPlan = false;
            return;
        }

        if (!lastShowPlan || revision != lastCacheRevision)
        {
            RebuildMarkers(cache);
            lastCacheRevision = revision;
            lastShowPlan = true;
        }

        if (markers.Count == 0) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        float t = Time.unscaledTime;
        foreach (var marker in markers.Values)
        {
            if (marker.go == null) continue;
            Vector3 screen = cam.WorldToScreenPoint(marker.worldPos);
            bool inView = screen.z > 0f
                && screen.x >= -IconBaseSize && screen.x <= Screen.width + IconBaseSize
                && screen.y >= -IconBaseSize && screen.y <= Screen.height + IconBaseSize;
            if (marker.go.activeSelf != inView)
            {
                marker.go.SetActive(inView);
            }
            if (!inView) continue;

            float dist = Mathf.Max(1f, Vector3.Distance(cam.transform.position, marker.worldPos));
            float scale = Mathf.Clamp(ReferenceDistance / dist, MinScale, MaxScale);
            float bob = Mathf.Sin(t * BobbingSpeed + marker.phase) * BobbingAmplitude * scale;
            marker.rect.position = new Vector3(screen.x, screen.y + bob, 0f);
            marker.rect.localScale = new Vector3(scale, scale, 1f);
        }
    }

    private static bool ShouldShowLockMarkers()
    {
        if (InteriorMode.IsActive) return false;
        if (GameStateManager.Instance != null && !GameStateManager.Instance.IsGameStarted()) return false;
        if (VisualModeHandler.Instance == null) return true;
        int buildingMode = VisualModeHandler.Instance.GetMode(InputObjectType.BUILDING);
        if (buildingMode == VisualMode.MODE_HIDDEN) return false;
        return (VisualModeHandler.Instance.GetFlags(InputObjectType.BUILDING) & VisualFlag.SHOW_PLAN) != 0;
    }

    private void RebuildMarkers(CityDataCache cache)
    {
        EnsureCanvasAndSprite();
        if (cache == null)
        {
            ClearAll();
            return;
        }

        var desired = new HashSet<int>();
        foreach (var kv in cache.SuburbVisualBlocks)
        {
            SuburbVisualBlock block = kv.Value;
            if (block == null) continue;

            bool isAnnexed = block.is_annexed;
            if (cache.TryGetBuilding(block.block_agent_id, out BuildingSummary liveParent) && liveParent != null)
            {
                isAnnexed = liveParent.status == Constants.STATUS_ACTIVE;
            }
            if (isAnnexed) continue;

            float[] cp = GeneratedModelUtils.ToFloatArray(block.center_point);
            if (cp == null || cp.Length < 2) continue;

            int blockId = block.block_agent_id;
            desired.Add(blockId);

            float groundY = Utils.GetGroundHeight(new Vector3(cp[0], 0f, cp[1]));
            Vector3 worldPos = new Vector3(cp[0], groundY + IconWorldYOffset, cp[1]);

            if (!markers.TryGetValue(blockId, out LockMarker marker) || marker.go == null)
            {
                marker = CreateMarker(blockId, worldPos);
                markers[blockId] = marker;
            }
            else
            {
                marker.worldPos = worldPos;
            }
        }

        var stale = new List<int>();
        foreach (int id in markers.Keys)
        {
            if (!desired.Contains(id)) stale.Add(id);
        }
        foreach (int id in stale)
        {
            if (markers[id].go != null) Destroy(markers[id].go);
            markers.Remove(id);
        }
    }

    private LockMarker CreateMarker(int blockId, Vector3 worldPos)
    {
        var go = new GameObject($"SuburbLock_{blockId}");
        go.transform.SetParent(canvasRoot.transform, false);

        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(IconBaseSize, IconBaseSize);

        var image = go.AddComponent<Image>();
        image.sprite = lockSprite;
        image.raycastTarget = true;

        var button = go.AddComponent<Button>();
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.96f, 0.78f, 1f);
        colors.pressedColor = new Color(0.88f, 0.78f, 0.55f, 1f);
        button.colors = colors;

        int capturedId = blockId;
        button.onClick.AddListener(() =>
        {
            IpcClient.Instance?.EmitSelectObject("suburb_detail", "agent", capturedId.ToString());
        });

        return new LockMarker
        {
            blockId = blockId,
            go = go,
            rect = rect,
            worldPos = worldPos,
            phase = (blockId * 1.37f) % (Mathf.PI * 2f),
        };
    }

    private void EnsureCanvasAndSprite()
    {
        if (canvasRoot == null)
        {
            canvasRoot = new GameObject("SuburbLockOverlayCanvas");
            DontDestroyOnLoad(canvasRoot);
            var canvas = canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 72;
            canvasRoot.AddComponent<CanvasScaler>();
            canvasRoot.AddComponent<GraphicRaycaster>();
            canvasRect = canvasRoot.GetComponent<RectTransform>();
        }

        if (lockSprite == null)
        {
            lockTexture = BuildPadlockTexture(64);
            lockSprite = Sprite.Create(lockTexture, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 64f);
        }
    }

    /// <summary>Procedurally draws a crisp amber badge with a white padlock silhouette.</summary>
    private static Texture2D BuildPadlockTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        float half = size * 0.5f;
        float outerR = size * 0.45f;
        float borderR = size * 0.40f;

        Color clear = new Color(0f, 0f, 0f, 0f);
        Color rim = new Color(0.20f, 0.14f, 0.05f, 0.95f);
        Color fill = new Color(0.95f, 0.68f, 0.16f, 0.95f);
        Color icon = Color.white;
        Color keyhole = new Color(0.25f, 0.17f, 0.05f, 1f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                Color c = clear;
                if (dist <= outerR)
                {
                    c = dist <= borderR ? fill : rim;
                }

                // Padlock body (bottom half rectangle)
                float u = dx / size;
                float v = dy / size;
                bool inBody = Mathf.Abs(u) <= 0.20f && v >= -0.24f && v <= 0.03f;
                // Shackle arch (top half U-shape)
                float sx = u;
                float sy = v - 0.03f;
                float sr = Mathf.Sqrt(sx * sx + sy * sy);
                bool inShackleArch = sy >= 0f && sr >= 0.09f && sr <= 0.16f;
                bool inShackleLegs = v >= 0.0f && v <= 0.04f && Mathf.Abs(u) >= 0.09f && Mathf.Abs(u) <= 0.16f;

                if (inBody || inShackleArch || inShackleLegs)
                {
                    c = icon;
                }

                // Keyhole dot + slot
                float kx = u;
                float ky = v + 0.08f;
                if (Mathf.Sqrt(kx * kx + ky * ky) <= 0.045f || (Mathf.Abs(u) <= 0.022f && v >= -0.18f && v <= -0.08f))
                {
                    c = keyhole;
                }

                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        return tex;
    }
}
