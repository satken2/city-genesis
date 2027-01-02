using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Compact top-left toolbar holding the 3D pause toggle, the Tauri UI visibility toggle, and one camera menu button.
/// Clicking the camera menu button expands a horizontal submenu to the right with the four camera controls
/// (fly, cinematic, miniature blur, top-down/perspective) so it never overlaps the compass below.
/// </summary>
public sealed class CameraToolbarMenu : MonoBehaviour
{
    private const float LeftMargin = 10f;
    private const float TopMargin = 12.5f;
    private const float ButtonSize = 25f;
    private const float ButtonStep = 30f;
    private const float SubMenuGap = 6f;
    private const float SubMenuPaddingX = 4f;
    private const float SubMenuPaddingY = 3f;

    private static readonly Color ActiveTint = new Color(0.45f, 0.85f, 1f, 1f);
    private static readonly Color SubMenuBg = new Color(0.10f, 0.12f, 0.15f, 0.84f);

    private RectTransform menuButtonRect;
    private Image menuButtonImage;
    private Image uiToggleImage;
    private RectTransform subMenuRect;
    private Image dioramaImage;
    private Image flyImage;
    private Image cinematicImage;
    private Image cameraModeImage;
    private bool open;
    private bool anyModeActive;

    /// <summary>
    /// Repack the scene-placed buttons into a 3-button toolbar (pause + UI visibility + camera menu) and move the four camera buttons
    /// into a collapsible submenu panel.
    /// </summary>
    public void Initialize(
        Button pauseButton,
        Button flyButton,
        Button cinematicButton,
        Button dioramaButton,
        Button cameraModeButton,
        Sprite menuIcon,
        UnityAction toggleUi)
    {
        RectTransform panelRect = transform as RectTransform;
        if (panelRect != null)
        {
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(LeftMargin, -TopMargin);
            panelRect.sizeDelta = new Vector2(ButtonStep * 3f, ButtonSize);
        }

        Image panelImage = GetComponent<Image>();
        if (panelImage != null) panelImage.raycastTarget = false;

        if (pauseButton != null)
        {
            PlaceButton(pauseButton.GetComponent<RectTransform>(), transform, ButtonSize * 0.5f);
        }

        uiToggleImage = CreateButton("UiVisibilityButton", ButtonStep + ButtonSize * 0.5f, toggleUi);
        // Last in the row, because the submenu opens to its right.
        menuButtonImage = CreateButton("CameraMenuButton", ButtonStep * 2f + ButtonSize * 0.5f, ToggleMenu);
        menuButtonImage.sprite = menuIcon;
        menuButtonRect = menuButtonImage.rectTransform;

        // Horizontal submenu expanding to the right of the camera menu button.
        Button[] items = { flyButton, cinematicButton, dioramaButton, cameraModeButton };
        int count = 0;
        foreach (Button item in items)
            if (item != null) count++;

        var subGo = new GameObject("CameraSubMenu", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        subGo.layer = gameObject.layer;
        subMenuRect = subGo.GetComponent<RectTransform>();
        subMenuRect.SetParent(transform, false);
        subMenuRect.anchorMin = new Vector2(0f, 0.5f);
        subMenuRect.anchorMax = new Vector2(0f, 0.5f);
        subMenuRect.pivot = new Vector2(0f, 0.5f);
        subMenuRect.anchoredPosition = new Vector2(ButtonStep * 3f + SubMenuGap, 0f);
        float width = count > 0 ? SubMenuPaddingX * 2f + ButtonStep * (count - 1) + ButtonSize : ButtonSize;
        subMenuRect.sizeDelta = new Vector2(width, ButtonSize + SubMenuPaddingY * 2f);
        Image subBg = subGo.GetComponent<Image>();
        subBg.color = SubMenuBg;
        subBg.raycastTarget = true;

        int index = 0;
        foreach (Button item in items)
        {
            if (item == null) continue;
            float x = SubMenuPaddingX + ButtonSize * 0.5f + ButtonStep * index++;
            PlaceButton(item.GetComponent<RectTransform>(), subMenuRect, x);
            item.navigation = new Navigation { mode = Navigation.Mode.None };
            item.onClick.AddListener(CloseMenu);
        }

        flyImage = flyButton != null ? flyButton.image : null;
        cinematicImage = cinematicButton != null ? cinematicButton.image : null;
        dioramaImage = dioramaButton != null ? dioramaButton.image : null;
        cameraModeImage = cameraModeButton != null ? cameraModeButton.image : null;

        open = false;
        subMenuRect.gameObject.SetActive(false);
    }

    public void ToggleMenu()
    {
        open = !open;
        if (subMenuRect != null) subMenuRect.gameObject.SetActive(open);
        RefreshMenuButtonTint();
        EventSystem.current?.SetSelectedGameObject(null);
    }

    public void CloseMenu()
    {
        if (!open) return;
        open = false;
        if (subMenuRect != null) subMenuRect.gameObject.SetActive(false);
        RefreshMenuButtonTint();
    }

    /// <summary>Reflect active camera modes on both the menu button and submenu items, and the visibility of Tauri's UI on its toggle.</summary>
    public void UpdateVisuals(bool flyActive, bool cinematicActive, bool dioramaActive, bool topDownActive, Sprite uiToggleIcon)
    {
        if (uiToggleImage != null) uiToggleImage.sprite = uiToggleIcon;
        anyModeActive = flyActive || cinematicActive || dioramaActive || topDownActive;
        RefreshMenuButtonTint();
        if (flyImage != null) flyImage.color = flyActive ? ActiveTint : Color.white;
        if (cinematicImage != null) cinematicImage.color = cinematicActive ? ActiveTint : Color.white;
        if (dioramaImage != null) dioramaImage.color = dioramaActive ? ActiveTint : Color.white;
        if (cameraModeImage != null) cameraModeImage.color = topDownActive ? ActiveTint : Color.white;
    }

    private void RefreshMenuButtonTint()
    {
        if (menuButtonImage != null) menuButtonImage.color = anyModeActive || open ? ActiveTint : Color.white;
    }

    private void Update()
    {
        if (!open) return;
        if (!InputUtil.LeftMouseWasPressedThisFrame && !InputUtil.RightMouseWasPressedThisFrame) return;
        Vector2 pointer = InputUtil.MousePosition;
        bool insideMenu = subMenuRect != null && RectTransformUtility.RectangleContainsScreenPoint(subMenuRect, pointer, null);
        bool insideToggle = menuButtonRect != null && RectTransformUtility.RectangleContainsScreenPoint(menuButtonRect, pointer, null);
        if (!insideMenu && !insideToggle) CloseMenu();
    }

    private Image CreateButton(string objectName, float centerX, UnityAction onClick)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.layer = gameObject.layer;
        PlaceButton(go.GetComponent<RectTransform>(), transform, centerX);
        var image = go.GetComponent<Image>();
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(onClick);
        return image;
    }

    private static void PlaceButton(RectTransform rect, Transform parent, float centerX)
    {
        if (rect == null) return;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(centerX, 0f);
        rect.sizeDelta = new Vector2(ButtonSize, ButtonSize);
    }
}
