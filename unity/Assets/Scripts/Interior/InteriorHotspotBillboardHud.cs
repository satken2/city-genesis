using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 室内ホットスポットの常時最前面ビルボードラベルを描画する表示専用のオーバーレイ HUD。
/// Tauri 側で描画した多言語 PNG を優先表示し、未到着時やオフライン実行時は Unity フォントへフォールバックする。
/// </summary>
public sealed class InteriorHotspotBillboardHud
{
    private const int CanvasSortingOrder = 70;
    private const float ReferenceScreenHeight = 1080f;
    private const float MinUiScale = 0.72f;
    private const float MaxUiScale = 1.50f;
    private const float ReferenceDistance = 2.56f;
    private const float MinDistanceScale = 0.72f;
    private const float MaxDistanceScale = 1.25f;
    private const float TextureDpiScale = 0.5f;
    private const float FloatAmplitudeWorld = 0.014f;
    private const float FloatPeriodSeconds = 3.6f;
    private const float FloatPhaseStep = 0.85f;
    private const float HoverScaleBoost = 1.07f;
    private const float HoverLerpSpeed = 8.0f;
    private const int FallbackFontSize = 21;
    private const float FallbackHeight = 42f;
    private const float FallbackMinWidth = 108f;
    private const float FallbackPadX = 36f;

    // RawImage.color は [0, 1] にクランプされるため、通常時をわずかに抑えてホバー時に白で引き立てる。
    private static readonly Color NormalImageTint = new Color(0.88f, 0.87f, 0.85f, 0.94f);
    private static readonly Color HoverImageTint = Color.white;
    private static readonly Color FallbackBgNormal = new Color(0.11f, 0.07f, 0.04f, 0.88f);
    private static readonly Color FallbackBgHover = new Color(0.18f, 0.12f, 0.07f, 0.96f);
    private static readonly Color FallbackBorderNormal = new Color(0.84f, 0.69f, 0.39f, 0.82f);
    private static readonly Color FallbackBorderHover = new Color(0.98f, 0.86f, 0.56f, 1.00f);
    private static readonly Color FallbackTextNormal = new Color(0.95f, 0.86f, 0.62f, 1.00f);
    private static readonly Color FallbackTextHover = new Color(1.00f, 0.96f, 0.84f, 1.00f);

    private readonly GameObject canvasRoot;
    private readonly Canvas canvas;
    private readonly CanvasGroup canvasGroup;
    private readonly Dictionary<InteriorHotspot, BillboardItem> items = new Dictionary<InteriorHotspot, BillboardItem>();
    private readonly List<InteriorHotspot> pruneBuffer = new List<InteriorHotspot>();
    private readonly HashSet<InteriorHotspot> activeSpots = new HashSet<InteriorHotspot>();
    private float floatElapsed;
    private bool visible;

    private sealed class BillboardItem
    {
        public InteriorHotspot Spot;
        public RectTransform Root;
        public RawImage TextureImage;
        public GameObject FallbackRoot;
        public Image FallbackBg;
        public Outline FallbackBorder;
        public Text FallbackText;
        public int AppliedVersion = -1;
        public Vector2 LogicalSize;
        public float HoverT;
        public float BaseScale = 1f;
        public bool Visible;
    }

    public InteriorHotspotBillboardHud(Transform parent)
    {
        canvasRoot = new GameObject(
            "InteriorHotspotBillboardHud",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(CanvasGroup));
        canvasRoot.transform.SetParent(parent, false);

        canvas = canvasRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;

        var scaler = canvasRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;

        // GraphicRaycaster を持たない表示専用オーバーレイとし、クリックや右ドラッグを一切妨げない。
        canvasGroup = canvasRoot.GetComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        canvasRoot.SetActive(false);
    }

    /// <summary>カメラ姿勢・浮遊アニメ・ホバー状態に合わせて各ビルボードの画面座標と見た目を更新する。</summary>
    public void Sync(
        Transform roomRoot,
        Camera viewCam,
        List<InteriorHotspot> hotspots,
        InteriorHotspot hovered,
        float deltaTime)
    {
        if (canvasRoot == null || roomRoot == null || viewCam == null || hotspots == null)
        {
            HideAllItems();
            SetVisible(false);
            return;
        }

        float dt = Mathf.Min(Mathf.Max(0f, deltaTime), 0.1f);
        floatElapsed += dt;
        float angularTime = floatElapsed * (Mathf.PI * 2f / FloatPeriodSeconds);
        float hoverStep = HoverLerpSpeed * dt;

        activeSpots.Clear();
        bool anyVisible = false;
        float viewW = viewCam.pixelWidth > 0 ? viewCam.pixelWidth : Screen.width;
        float viewH = viewCam.pixelHeight > 0 ? viewCam.pixelHeight : Screen.height;
        float uiScale = Mathf.Clamp(viewH / ReferenceScreenHeight, MinUiScale, MaxUiScale);
        float canvasScale = canvas.scaleFactor > 0.001f ? canvas.scaleFactor : 1f;

        int billboardIndex = 0;
        for (int i = 0; i < hotspots.Count; i++)
        {
            InteriorHotspot spot = hotspots[i];
            if (spot == null || !spot.HasBillboardLabel) continue;
            activeSpots.Add(spot);

            if (!items.TryGetValue(spot, out BillboardItem item))
            {
                item = CreateItem(spot);
                items[spot] = item;
            }

            if (item.AppliedVersion != spot.BillboardVersion)
            {
                ApplyContent(item, spot);
            }

            int phaseIndex = billboardIndex++;
            bool canShow = spot.Interactable && spot.gameObject.activeInHierarchy && item.LogicalSize.x > 1f;
            if (!canShow)
            {
                SetItemVisible(item, false);
                continue;
            }

            Vector3 localAnchor = spot.BillboardAnchorRoomLocal;
            localAnchor.y += Mathf.Sin(angularTime + phaseIndex * FloatPhaseStep) * FloatAmplitudeWorld;
            Vector3 worldPos = roomRoot.TransformPoint(localAnchor);
            Vector3 screenPos = viewCam.WorldToScreenPoint(worldPos);
            if (screenPos.z <= 0.05f)
            {
                SetItemVisible(item, false);
                continue;
            }

            float distScale = Mathf.Clamp(ReferenceDistance / Mathf.Max(0.4f, screenPos.z), MinDistanceScale, MaxDistanceScale);
            float scale = uiScale * distScale;
            float halfW = item.LogicalSize.x * scale * 0.5f;
            float halfH = item.LogicalSize.y * scale * 0.5f;
            if (screenPos.x + halfW < 0f || screenPos.x - halfW > viewW
                || screenPos.y + halfH < 0f || screenPos.y - halfH > viewH)
            {
                SetItemVisible(item, false);
                continue;
            }

            item.BaseScale = scale;
            item.Root.anchoredPosition = new Vector2(screenPos.x / canvasScale, screenPos.y / canvasScale);
            SetItemVisible(item, true);

            float targetHover = spot == hovered ? 1f : 0f;
            item.HoverT = hoverStep > 0f ? Mathf.MoveTowards(item.HoverT, targetHover, hoverStep) : targetHover;
            ApplyHoverVisual(item);
            anyVisible = true;
        }

        PruneRemovedItems();
        SetVisible(anyVisible);
    }

    public bool IsVisibleFor(InteriorHotspot spot)
    {
        return visible && spot != null && items.TryGetValue(spot, out BillboardItem item) && item.Visible;
    }

    public void SetVisible(bool show)
    {
        if (canvasRoot == null) return;
        if (!show) HideAllItems();
        if (visible == show) return;
        visible = show;
        canvasGroup.alpha = show ? 1f : 0f;
        canvasRoot.SetActive(show);
    }

    public void Clear()
    {
        foreach (BillboardItem item in items.Values)
        {
            if (item?.Root != null) Object.Destroy(item.Root.gameObject);
        }
        items.Clear();
        activeSpots.Clear();
        pruneBuffer.Clear();
        floatElapsed = 0f;
        SetVisible(false);
    }

    public void Dispose()
    {
        Clear();
        if (canvasRoot != null) Object.Destroy(canvasRoot);
    }

    private BillboardItem CreateItem(InteriorHotspot spot)
    {
        var rootGo = new GameObject($"Billboard_{spot.HotspotId}", typeof(RectTransform));
        var root = rootGo.GetComponent<RectTransform>();
        root.SetParent(canvasRoot.transform, false);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(0.5f, 0.5f);

        var rawGo = new GameObject("PlaqueTexture", typeof(RectTransform), typeof(RawImage));
        var rawRect = rawGo.GetComponent<RectTransform>();
        rawRect.SetParent(root, false);
        rawRect.anchorMin = Vector2.zero;
        rawRect.anchorMax = Vector2.one;
        rawRect.offsetMin = Vector2.zero;
        rawRect.offsetMax = Vector2.zero;
        var rawImage = rawGo.GetComponent<RawImage>();
        rawImage.raycastTarget = false;
        rawImage.color = NormalImageTint;

        var fbGo = new GameObject("FallbackBadge", typeof(RectTransform), typeof(Image), typeof(Outline));
        var fbRect = fbGo.GetComponent<RectTransform>();
        fbRect.SetParent(root, false);
        fbRect.anchorMin = Vector2.zero;
        fbRect.anchorMax = Vector2.one;
        fbRect.offsetMin = Vector2.zero;
        fbRect.offsetMax = Vector2.zero;
        var fbBg = fbGo.GetComponent<Image>();
        fbBg.color = FallbackBgNormal;
        fbBg.raycastTarget = false;
        var fbBorder = fbGo.GetComponent<Outline>();
        fbBorder.effectColor = FallbackBorderNormal;
        fbBorder.effectDistance = new Vector2(1.5f, -1.5f);

        var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(Shadow));
        var textRect = textGo.GetComponent<RectTransform>();
        textRect.SetParent(fbRect, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        var text = textGo.GetComponent<Text>();
        text.font = UiFontProvider.GetFont(FallbackFontSize);
        text.fontSize = FallbackFontSize;
        text.fontStyle = FontStyle.Bold;
        text.color = FallbackTextNormal;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        var shadow = textGo.GetComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
        shadow.effectDistance = new Vector2(0f, -1.5f);

        rootGo.SetActive(false);
        return new BillboardItem
        {
            Spot = spot,
            Root = root,
            TextureImage = rawImage,
            FallbackRoot = fbGo,
            FallbackBg = fbBg,
            FallbackBorder = fbBorder,
            FallbackText = text,
        };
    }

    private static void ApplyContent(BillboardItem item, InteriorHotspot spot)
    {
        item.AppliedVersion = spot.BillboardVersion;
        if (spot.BillboardTexture != null)
        {
            item.TextureImage.texture = spot.BillboardTexture;
            item.TextureImage.gameObject.SetActive(true);
            item.FallbackRoot.SetActive(false);

            float w = spot.BillboardTexture.width * TextureDpiScale;
            float h = spot.BillboardTexture.height * TextureDpiScale;
            item.LogicalSize = new Vector2(w, h);
        }
        else
        {
            item.TextureImage.texture = null;
            item.TextureImage.gameObject.SetActive(false);
            string label = spot.TooltipLabel ?? "";
            bool hasText = !string.IsNullOrEmpty(label);
            item.FallbackRoot.SetActive(hasText);
            item.FallbackText.text = label;
            if (hasText)
            {
                float textW = item.FallbackText.preferredWidth > 1f
                    ? item.FallbackText.preferredWidth
                    : label.Length * FallbackFontSize * 0.65f;
                float w = Mathf.Max(FallbackMinWidth, Mathf.Ceil(textW + FallbackPadX));
                item.LogicalSize = new Vector2(w, FallbackHeight);
            }
            else
            {
                item.LogicalSize = Vector2.zero;
            }
        }

        item.Root.sizeDelta = item.LogicalSize;
        ApplyHoverVisual(item);
    }

    private static void ApplyHoverVisual(BillboardItem item)
    {
        float t = item.HoverT * item.HoverT * (3f - 2f * item.HoverT);
        float scale = item.BaseScale * Mathf.Lerp(1f, HoverScaleBoost, t);
        item.Root.localScale = new Vector3(scale, scale, 1f);
        item.TextureImage.color = Color.Lerp(NormalImageTint, HoverImageTint, t);
        item.FallbackBg.color = Color.Lerp(FallbackBgNormal, FallbackBgHover, t);
        item.FallbackBorder.effectColor = Color.Lerp(FallbackBorderNormal, FallbackBorderHover, t);
        item.FallbackText.color = Color.Lerp(FallbackTextNormal, FallbackTextHover, t);
    }

    private static void SetItemVisible(BillboardItem item, bool show)
    {
        if (item.Visible == show) return;
        item.Visible = show;
        if (!show) item.HoverT = 0f;
        if (item.Root != null) item.Root.gameObject.SetActive(show);
    }

    private void HideAllItems()
    {
        foreach (BillboardItem item in items.Values)
        {
            if (item != null) SetItemVisible(item, false);
        }
    }

    private void PruneRemovedItems()
    {
        pruneBuffer.Clear();
        foreach (InteriorHotspot spot in items.Keys)
        {
            if (spot == null || !activeSpots.Contains(spot))
                pruneBuffer.Add(spot);
        }
        for (int i = 0; i < pruneBuffer.Count; i++)
        {
            InteriorHotspot spot = pruneBuffer[i];
            if (items.TryGetValue(spot, out BillboardItem item) && item?.Root != null)
                Object.Destroy(item.Root.gameObject);
            items.Remove(spot);
        }
    }
}
