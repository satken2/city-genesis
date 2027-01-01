using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Compact top-left toolbar holding the 3D pause toggle and one camera menu button.
/// Clicking the camera menu button expands a horizontal submenu to the right with the camera controls
/// (fly, walk, cinematic, miniature blur, top-down/perspective) so it never overlaps the compass below.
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
    private RectTransform subMenuRect;
    private Image dioramaImage;
    private Image flyImage;
    private Image walkImage;
    private Image cinematicImage;
    private Image cameraModeImage;
    private bool open;
    private bool anyModeActive;

    /// <summary>
    /// Repack the scene-placed buttons into a 2-button toolbar (pause + camera menu) and move the camera buttons
    /// into a collapsible submenu panel.
    /// </summary>
    public void Initialize(
        Button pauseButton,
        Button flyButton,
        Button walkButton,
        Button cinematicButton,
        Button dioramaButton,
        Button cameraModeButton,
        Sprite menuIcon)
    {
        RectTransform panelRect = transform as RectTransform;
        if (panelRect != null)
        {
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(LeftMargin, -TopMargin);
            panelRect.sizeDelta = new Vector2(ButtonStep * 2f, ButtonSize);
        }

        Image panelImage = GetComponent<Image>();
        if (panelImage != null) panelImage.raycastTarget = false;

        if (pauseButton != null)
        {
            PlaceButton(pauseButton.GetComponent<RectTransform>(), transform, ButtonSize * 0.5f);
        }

        // Camera menu toggle button beside pause.
        Button menuButton = CreateButton("CameraMenuButton", menuIcon);
        menuButtonRect = menuButton.GetComponent<RectTransform>();
        menuButtonImage = menuButton.image;
        PlaceButton(menuButtonRect, transform, ButtonStep + ButtonSize * 0.5f);
        menuButton.onClick.AddListener(ToggleMenu);

        // Horizontal submenu expanding to the right of the camera menu button.
        Button[] items = { flyButton, walkButton, cinematicButton, dioramaButton, cameraModeButton };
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
        subMenuRect.anchoredPosition = new Vector2(ButtonStep * 2f + SubMenuGap, 0f);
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
        walkImage = walkButton != null ? walkButton.image : null;
        cinematicImage = cinematicButton != null ? cinematicButton.image : null;
        dioramaImage = dioramaButton != null ? dioramaButton.image : null;
        cameraModeImage = cameraModeButton != null ? cameraModeButton.image : null;

        open = false;
        subMenuRect.gameObject.SetActive(false);
    }

    /// <summary>A white icon button like the scene-placed ones, to be placed by Initialize.</summary>
    public Button CreateButton(string name, Sprite icon)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.layer = gameObject.layer;
        var button = go.GetComponent<Button>();
        button.targetGraphic = go.GetComponent<Image>();
        button.image.sprite = icon;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        return button;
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

    /// <summary>Reflect active camera modes on both the menu button and submenu items.</summary>
    public void UpdateVisuals(bool flyActive, bool walkActive, bool cinematicActive, bool dioramaActive, bool topDownActive)
    {
        anyModeActive = flyActive || walkActive || cinematicActive || dioramaActive || topDownActive;
        RefreshMenuButtonTint();
        if (flyImage != null) flyImage.color = flyActive ? ActiveTint : Color.white;
        if (walkImage != null) walkImage.color = walkActive ? ActiveTint : Color.white;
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
