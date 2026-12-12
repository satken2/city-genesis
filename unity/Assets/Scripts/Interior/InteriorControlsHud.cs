using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Frameless, transparent top-left controls hint shown while inside any interactive interior room.
/// Places a single compact horizontal row directly over the scene:
/// [W][A][S][D] Move   [Right-Click Mouse] Drag to Rotate (fixed English labels).
/// All icon textures are procedurally generated with no external asset dependencies.
/// </summary>
public sealed class InteriorControlsHud
{
    private const int CanvasSortingOrder = 80;
    private const float MarginLeft = 12f;
    private const float MarginTop = 12f;
    private const float KeySize = 20f;
    private const float KeyGap = 2f;
    private const float IconLabelGap = 6f;
    private const float GroupGap = 16f;
    private const float MouseWidth = 16f;
    private const float MouseHeight = 22f;
    private const int KeyFontSize = 11;
    private const int LabelFontSize = 14;

    private static readonly Color KeyLetterColor = new Color(0.14f, 0.16f, 0.20f, 1f);
    private static readonly Color LabelColor = Color.white;
    private static readonly Color TextShadowColor = new Color(0f, 0f, 0f, 0.75f);

    private readonly GameObject canvasRoot;
    private readonly CanvasGroup canvasGroup;
    private readonly Texture2D keycapTex;
    private readonly Sprite keycapSprite;
    private readonly Texture2D mouseTex;
    private readonly Sprite mouseSprite;
    private bool visible;

    public InteriorControlsHud(Transform parent)
    {
        keycapTex = BuildKeycapTexture(64);
        keycapSprite = Sprite.Create(
            keycapTex,
            new Rect(0f, 0f, keycapTex.width, keycapTex.height),
            new Vector2(0.5f, 0.5f),
            100f);

        mouseTex = BuildRightClickMouseTexture(64, 88);
        mouseSprite = Sprite.Create(
            mouseTex,
            new Rect(0f, 0f, mouseTex.width, mouseTex.height),
            new Vector2(0.5f, 0.5f),
            100f);

        canvasRoot = new GameObject("InteriorControlsHud", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        canvasRoot.transform.SetParent(parent, false);

        var canvas = canvasRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;

        // No GraphicRaycaster so clicks, right-drags, and hotspot hover pass straight through.
        canvasGroup = canvasRoot.GetComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        BuildRow(canvasRoot.transform);
        canvasRoot.SetActive(false);
    }

    public void SetVisible(bool show)
    {
        if (canvasRoot == null || visible == show) return;
        visible = show;
        canvasGroup.alpha = show ? 1f : 0f;
        canvasRoot.SetActive(show);
    }

    public void Dispose()
    {
        if (canvasRoot != null) Object.Destroy(canvasRoot);
        if (keycapSprite != null) Object.Destroy(keycapSprite);
        if (keycapTex != null) Object.Destroy(keycapTex);
        if (mouseSprite != null) Object.Destroy(mouseSprite);
        if (mouseTex != null) Object.Destroy(mouseTex);
    }

    private void BuildRow(Transform canvasTransform)
    {
        float rowHeight = Mathf.Max(KeySize, MouseHeight);

        RectTransform row = NewRect("Row", canvasTransform);
        row.anchorMin = new Vector2(0f, 1f);
        row.anchorMax = new Vector2(0f, 1f);
        row.pivot = new Vector2(0f, 1f);
        row.anchoredPosition = new Vector2(MarginLeft, -MarginTop);

        float x = 0f;

        // 1. Single-row WASD keycaps.
        string[] keys = { "W", "A", "S", "D" };
        for (int i = 0; i < keys.Length; i++)
        {
            AddKeycap(row, keys[i], x);
            x += KeySize + (i < keys.Length - 1 ? KeyGap : 0f);
        }
        x += IconLabelGap;

        // 2. "Move" label.
        AddLabel(row, "MoveLabel", "Move", x, rowHeight, out float moveWidth);
        x += moveWidth + GroupGap;

        // 3. Compact right-click mouse icon.
        RectTransform mouseRect = NewRect("RightClickMouseIcon", row);
        PlaceMiddleLeft(mouseRect, x, MouseWidth, MouseHeight);
        Image mouseImg = mouseRect.gameObject.AddComponent<Image>();
        mouseImg.sprite = mouseSprite;
        mouseImg.preserveAspect = true;
        mouseImg.raycastTarget = false;
        x += MouseWidth + IconLabelGap;

        // 4. "Drag to Rotate" label.
        AddLabel(row, "RotateLabel", "Drag to Rotate", x, rowHeight, out float rotateWidth);
        x += rotateWidth;

        row.sizeDelta = new Vector2(x, rowHeight);
    }

    private void AddKeycap(RectTransform row, string letter, float x)
    {
        RectTransform keyRect = NewRect($"Key_{letter}", row);
        PlaceMiddleLeft(keyRect, x, KeySize, KeySize);

        Image cap = keyRect.gameObject.AddComponent<Image>();
        cap.sprite = keycapSprite;
        cap.raycastTarget = false;

        RectTransform textRect = NewRect("Text", keyRect);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        // Nudge slightly up so the glyph centers on the raised keycap face above its bottom bevel.
        textRect.offsetMin = new Vector2(0f, 2f);
        textRect.offsetMax = new Vector2(0f, 0f);

        Text label = textRect.gameObject.AddComponent<Text>();
        label.font = UiFontProvider.GetFont(KeyFontSize);
        label.fontSize = KeyFontSize;
        label.fontStyle = FontStyle.Bold;
        label.color = KeyLetterColor;
        label.alignment = TextAnchor.MiddleCenter;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
        label.text = letter;
    }

    private static Text AddLabel(RectTransform row, string name, string content, float x, float height, out float width)
    {
        RectTransform rect = NewRect(name, row);
        PlaceMiddleLeft(rect, x, 10f, height);

        Text label = rect.gameObject.AddComponent<Text>();
        label.font = UiFontProvider.GetFont(LabelFontSize);
        label.fontSize = LabelFontSize;
        label.fontStyle = FontStyle.Normal;
        label.color = LabelColor;
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
        label.text = content;

        // Subtle text shadow keeps frameless white labels legible over bright or dark room areas.
        Shadow shadow = rect.gameObject.AddComponent<Shadow>();
        shadow.effectColor = TextShadowColor;
        shadow.effectDistance = new Vector2(1f, -1f);

        width = label.preferredWidth > 1f ? Mathf.Ceil(label.preferredWidth) : Mathf.Ceil(content.Length * LabelFontSize * 0.58f);
        rect.sizeDelta = new Vector2(width, height);
        return label;
    }

    private static void PlaceMiddleLeft(RectTransform rect, float x, float width, float height)
    {
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(x, 0f);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static Texture2D BuildKeycapTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "InteriorControlsKeycap",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        var pixels = new Color[size * size];
        float half = size * 0.5f;
        float outerHalf = half - 2f;
        float outerR = 9f;
        float faceOffsetY = 2.5f;
        float faceHW = 22f;
        float faceHH = 20.5f;
        float faceR = 6.5f;

        Color topSkirt = new Color(0.84f, 0.86f, 0.89f, 1f);
        Color sideSkirt = new Color(0.74f, 0.76f, 0.80f, 1f);
        Color bottomSkirt = new Color(0.61f, 0.64f, 0.69f, 1f);
        Color outlineColor = new Color(0.32f, 0.35f, 0.40f, 1f);
        Color faceTop = new Color(0.98f, 0.98f, 0.99f, 1f);
        Color faceBottom = new Color(0.89f, 0.90f, 0.93f, 1f);

        for (int y = 0; y < size; y++)
        {
            float py = y + 0.5f - half;
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f - half;
                float dOuter = SdfRoundedBox(px, py, outerHalf, outerHalf, outerR);
                float outerCov = SmoothCoverage(-dOuter, 1.0f);
                if (outerCov <= 0f)
                {
                    pixels[y * size + x] = Color.clear;
                    continue;
                }

                float ny = Mathf.Clamp01((py + outerHalf) / (outerHalf * 2f));
                Color skirt = ny < 0.5f
                    ? Color.Lerp(bottomSkirt, sideSkirt, ny * 2f)
                    : Color.Lerp(sideSkirt, topSkirt, (ny - 0.5f) * 2f);

                float dFace = SdfRoundedBox(px, py - faceOffsetY, faceHW, faceHH, faceR);
                float faceBlend = SmoothCoverage(-dFace, 2.2f);
                float faceGrad = Mathf.Clamp01((py - faceOffsetY + faceHH) / (faceHH * 2f));
                Color faceColor = Color.Lerp(faceBottom, faceTop, faceGrad);
                Color col = Color.Lerp(skirt, faceColor, faceBlend);

                float rimCov = SmoothCoverage(dOuter + 2.2f, 0.9f);
                col = Color.Lerp(col, outlineColor, rimCov * 0.85f);
                col.a = outerCov;
                pixels[y * size + x] = col;
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildRightClickMouseTexture(int width, int height)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "InteriorControlsRightClickMouse",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        var pixels = new Color[width * height];
        float halfW = width * 0.5f;
        float halfH = height * 0.5f;

        // Pixel-space geometry (+py is up in Texture2D coordinates, +px is right).
        float bodyHW = 25f;
        float bodyHH = 38f;
        float bodyR = 24f;
        float stroke = 5.2f;
        float splitY = 6f;
        float halfDiv = 2.2f;
        float wheelCenterY = 22f;
        float wheelHW = 4.0f;
        float wheelHH = 8.0f;
        float wheelR = 4.0f;
        float wheelMoat = 3.0f;

        Color baseFill = new Color(0.10f, 0.12f, 0.16f, 0.55f);
        Color rmbTop = new Color(0.42f, 0.80f, 1.00f, 1f);
        Color rmbBottom = new Color(0.24f, 0.64f, 0.98f, 1f);
        Color lineColor = new Color(0.97f, 0.98f, 1.00f, 1f);

        for (int y = 0; y < height; y++)
        {
            float py = y + 0.5f - halfH;
            for (int x = 0; x < width; x++)
            {
                float px = x + 0.5f - halfW;
                float dOuter = SdfRoundedBox(px, py, bodyHW, bodyHH, bodyR);
                float outerCov = SmoothCoverage(-dOuter, 1.0f);
                if (outerCov <= 0f)
                {
                    pixels[y * width + x] = Color.clear;
                    continue;
                }

                float dInner = dOuter + stroke;
                float dWheel = SdfRoundedBox(px, py - wheelCenterY, wheelHW, wheelHH, wheelR);
                float dWheelMoat = dWheel - wheelMoat;

                Color col = new Color(baseFill.r, baseFill.g, baseFill.b, baseFill.a * outerCov);

                // Highlighted right mouse button quadrant (top-right inside cavity, clear of dividers and scroll wheel).
                float dRmb = Mathf.Max(
                    Mathf.Max(dInner, (splitY + halfDiv) - py),
                    Mathf.Max(halfDiv - px, -dWheelMoat));
                float rmbCov = SmoothCoverage(-dRmb, 0.9f);
                if (rmbCov > 0f)
                {
                    float grad = Mathf.Clamp01((py - splitY) / (bodyHH - splitY));
                    Color rmb = Color.Lerp(rmbBottom, rmbTop, grad);
                    col = AlphaOver(col, new Color(rmb.r, rmb.g, rmb.b, rmb.a * rmbCov));
                }

                // Crisp white mouse outline, horizontal button split, vertical L/R divider, and scroll wheel.
                float outlineCov = SmoothCoverage(dInner, 0.9f) * outerCov;
                float hDivCov = SmoothCoverage(halfDiv - Mathf.Abs(py - splitY), 0.9f) * outerCov;
                float vDivD = Mathf.Max(Mathf.Abs(px) - halfDiv, Mathf.Max(splitY - py, -dWheelMoat));
                float vDivCov = SmoothCoverage(-vDivD, 0.9f) * outerCov;
                float wheelCov = SmoothCoverage(-dWheel, 0.9f);
                float inkCov = Mathf.Max(Mathf.Max(outlineCov, hDivCov), Mathf.Max(vDivCov, wheelCov));
                if (inkCov > 0f)
                {
                    col = AlphaOver(col, new Color(lineColor.r, lineColor.g, lineColor.b, lineColor.a * inkCov));
                }

                pixels[y * width + x] = col;
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(false, true);
        return tex;
    }

    private static float SdfRoundedBox(float px, float py, float hw, float hh, float r)
    {
        float qx = Mathf.Abs(px) - (hw - r);
        float qy = Mathf.Abs(py) - (hh - r);
        float ox = Mathf.Max(qx, 0f);
        float oy = Mathf.Max(qy, 0f);
        return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
    }

    private static float SmoothCoverage(float signedInside, float feather)
    {
        float t = Mathf.Clamp01((signedInside + feather) / (2f * feather));
        return t * t * (3f - 2f * t);
    }

    private static Color AlphaOver(Color dst, Color src)
    {
        float outA = src.a + dst.a * (1f - src.a);
        if (outA <= 1e-5f) return Color.clear;
        float invOut = 1f / outA;
        return new Color(
            (src.r * src.a + dst.r * dst.a * (1f - src.a)) * invOut,
            (src.g * src.a + dst.g * dst.a * (1f - src.a)) * invOut,
            (src.b * src.a + dst.b * dst.a * (1f - src.a)) * invOut,
            outA);
    }
}
