using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// Keep the loading overlay visible during startup title presentation, initial loading, and Tips display;
/// reveal the world on game:reveal. Reuses the overlay background (top.png), floating dust, and logo sprite
/// for the post-splash "Press Enter To Start" title screen while the 3D mayor's office builds behind it.
/// Keep Camera.main enabled during loading because LOD generation uses it, but suppress 3D scene rendering
/// (culling mask, shadows, post-processing) while the opaque overlay covers the viewport.
/// Use CanvasGroup so this component stays enabled and can receive notifications for the next session.
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class LoadingOverlay : MonoBehaviour
{
    private const string StartPromptText = "Press Enter To Start";
    private const float PromptFadeInDuration = 0.35f;
    private const float PromptPulseSpeed = 2.6f;

    private static LoadingOverlay _instance;

    private RectTransform _rectTransform;
    private CanvasGroup _canvasGroup;
    private Camera _cachedCamera;
    private LoadingDust _dust;
    private Image _legacyLogo;
    private TMP_Text _legacyText;
    private GameObject _titleRoot;
    private Image _titleLogo;
    private RectTransform _titleLogoRect;
    private RectTransform _promptRootRect;
    private CanvasGroup _promptGroup;
    private TextMeshProUGUI _promptShadow;
    private TextMeshProUGUI _promptLabel;
    private Vector2 _lastLayoutSize;
    private bool _startupTitlePending;
    private bool _startupTitleActive;
    private bool _startupTitleReadyForInput;
    private bool _startupTitleDismissing;
    private float _promptElapsed;
    private bool _worldDrawSuppressed;
    private int _savedCullingMask;
    private CameraClearFlags _savedClearFlags;
    private Color _savedBackgroundColor;
    private bool _savedUrpFlags;
    private bool _savedRenderShadows;
    private bool _savedRenderPostProcessing;

    public static void Refresh() => _instance?.SyncVisibility();
    public static void SetStartupTitleState(bool active, bool readyForInput) => _instance?.ApplyStartupTitleState(active, readyForInput);
    public static void SetStartupTitleDismissing() => _instance?.ApplyStartupTitleDismissing();

    private void Awake()
    {
        _instance = this;
        _rectTransform = transform as RectTransform;
        _canvasGroup = GetComponent<CanvasGroup>();
        if (_canvasGroup == null)
        {
            _canvasGroup = gameObject.AddComponent<CanvasGroup>();
        }
        _cachedCamera = Camera.main;
        _dust = LoadingDust.Create(transform);

        _legacyLogo = transform.Find("LoadingImage")?.GetComponent<Image>();
        _legacyText = transform.Find("Text (TMP)")?.GetComponent<TMP_Text>();
        BuildStartupTitleUi();

        // Start in pending title layout outside viewer mode so the post-splash frame never flashes "Waiting for game to start…".
        _startupTitlePending = !ViewerSession.Enabled;
        SyncTitlePresentation();
    }

    private void OnEnable()
    {
        SubscribeStateEvent();
        UpdateVisibility();
    }

    private void Start()
    {
        SubscribeStateEvent();
        UpdateVisibility();
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
        SetWorldDrawSuppressed(false);
        if (GameStateManager.Instance != null)
        {
            GameStateManager.Instance.OnStateChanged -= HandleStateChanged;
        }
    }

    private void Update()
    {
        if (!_startupTitleActive && !_startupTitlePending) return;
        if (_rectTransform != null && _rectTransform.rect.size != _lastLayoutSize)
        {
            UpdateTitleLayout();
        }
        if (_promptGroup == null) return;
        if (_startupTitleActive && _startupTitleDismissing)
        {
            _promptGroup.alpha = 1f;
        }
        else if (_startupTitleActive && _startupTitleReadyForInput)
        {
            _promptElapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float fadeIn = Mathf.Clamp01(_promptElapsed / PromptFadeInDuration);
            float pulse = _promptElapsed <= PromptFadeInDuration
                ? 1f
                : 0.75f + 0.25f * Mathf.Cos((_promptElapsed - PromptFadeInDuration) * PromptPulseSpeed);
            _promptGroup.alpha = fadeIn * pulse;
        }
        else
        {
            _promptGroup.alpha = 0f;
        }
    }

    private void BuildStartupTitleUi()
    {
        _titleRoot = new GameObject("StartupTitle", typeof(RectTransform));
        _titleRoot.layer = gameObject.layer;
        _titleRoot.transform.SetParent(transform, false);
        var rootRect = _titleRoot.GetComponent<RectTransform>();
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        var logoGo = new GameObject("TitleLogo", typeof(RectTransform), typeof(Image));
        logoGo.layer = gameObject.layer;
        logoGo.transform.SetParent(_titleRoot.transform, false);
        _titleLogoRect = logoGo.GetComponent<RectTransform>();
        _titleLogoRect.anchorMin = new Vector2(0.5f, 0.70f);
        _titleLogoRect.anchorMax = new Vector2(0.5f, 0.70f);
        _titleLogoRect.pivot = new Vector2(0.5f, 0.5f);
        _titleLogoRect.anchoredPosition = Vector2.zero;
        _titleLogo = logoGo.GetComponent<Image>();
        _titleLogo.sprite = _legacyLogo != null ? _legacyLogo.sprite : null;
        _titleLogo.preserveAspect = true;
        _titleLogo.raycastTarget = false;

        var promptGo = new GameObject("PressEnterPrompt", typeof(RectTransform), typeof(CanvasGroup));
        promptGo.layer = gameObject.layer;
        promptGo.transform.SetParent(_titleRoot.transform, false);
        _promptRootRect = promptGo.GetComponent<RectTransform>();
        _promptRootRect.anchorMin = new Vector2(0.5f, 0.24f);
        _promptRootRect.anchorMax = new Vector2(0.5f, 0.24f);
        _promptRootRect.pivot = new Vector2(0.5f, 0.5f);
        _promptRootRect.anchoredPosition = Vector2.zero;
        _promptGroup = promptGo.GetComponent<CanvasGroup>();
        _promptGroup.alpha = 0f;
        _promptGroup.interactable = false;
        _promptGroup.blocksRaycasts = false;

        TMP_FontAsset font = _legacyText != null && _legacyText.font != null
            ? _legacyText.font
            : TMP_Settings.defaultFontAsset;
        _promptShadow = CreatePromptText("Shadow", _promptRootRect, font, new Color(0f, 0f, 0f, 0.75f));
        _promptLabel = CreatePromptText("Label", _promptRootRect, font, new Color(0.98f, 0.99f, 1f, 1f));
    }

    private TextMeshProUGUI CreatePromptText(string name, Transform parent, TMP_FontAsset font, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.layer = gameObject.layer;
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var label = go.GetComponent<TextMeshProUGUI>();
        if (font != null) label.font = font;
        label.text = StartPromptText;
        label.fontStyle = FontStyles.Bold;
        label.characterSpacing = 6f;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.color = color;
        label.raycastTarget = false;
        return label;
    }

    private void UpdateTitleLayout()
    {
        if (_rectTransform == null || _titleLogoRect == null || _promptRootRect == null) return;
        Rect rect = _rectTransform.rect;
        if (rect.width <= 1f || rect.height <= 1f) return;
        _lastLayoutSize = rect.size;

        float spriteAspect = _titleLogo != null && _titleLogo.sprite != null && _titleLogo.sprite.rect.height > 0f
            ? _titleLogo.sprite.rect.width / _titleLogo.sprite.rect.height
            : 2f;
        float logoHeight = Mathf.Min(rect.height * 0.36f, (rect.width * 0.72f) / spriteAspect);
        _titleLogoRect.sizeDelta = new Vector2(logoHeight * spriteAspect, logoHeight);

        float fontSize = Mathf.Clamp(rect.height * 0.034f, 18f, 84f);
        _promptRootRect.sizeDelta = new Vector2(rect.width * 0.85f, fontSize * 2.2f);
        if (_promptLabel != null) _promptLabel.fontSize = fontSize;
        if (_promptShadow != null)
        {
            _promptShadow.fontSize = fontSize;
            float shadowOffset = Mathf.Max(1.5f, rect.height / 1080f * 2.5f);
            _promptShadow.rectTransform.anchoredPosition = new Vector2(0f, -shadowOffset);
        }
    }

    private void ApplyStartupTitleState(bool active, bool readyForInput)
    {
        _startupTitlePending = false;
        if (active && !_startupTitleActive)
        {
            _promptElapsed = 0f;
            _startupTitleDismissing = false;
        }
        _startupTitleActive = active;
        _startupTitleReadyForInput = active && readyForInput;
        if (!active)
        {
            _startupTitleDismissing = false;
            if (_promptGroup != null) _promptGroup.alpha = 0f;
        }
        SyncTitlePresentation();
        SyncVisibility();
    }

    private void ApplyStartupTitleDismissing()
    {
        if (!_startupTitleActive) return;
        _startupTitleDismissing = true;
        if (_promptGroup != null) _promptGroup.alpha = 1f;
    }

    private void SyncTitlePresentation()
    {
        bool showTitle = _startupTitleActive || _startupTitlePending;
        if (_titleRoot != null && _titleRoot.activeSelf != showTitle)
        {
            _titleRoot.SetActive(showTitle);
        }
        if (_legacyLogo != null && _legacyLogo.gameObject.activeSelf == showTitle)
        {
            _legacyLogo.gameObject.SetActive(!showTitle);
        }
        if (_legacyText != null && _legacyText.gameObject.activeSelf == showTitle)
        {
            _legacyText.gameObject.SetActive(!showTitle);
        }
        if (showTitle)
        {
            UpdateTitleLayout();
        }
    }

    /// <summary>
    /// Subscribe to GameStateManager state-change events.
    /// Unsubscribe before registering again to prevent duplicate subscriptions.
    /// </summary>
    private void SubscribeStateEvent()
    {
        if (GameStateManager.Instance == null) return;
        GameStateManager.Instance.OnStateChanged -= HandleStateChanged;
        GameStateManager.Instance.OnStateChanged += HandleStateChanged;
    }

    /// <summary>
    /// Synchronize visibility every frame.
    /// Always check in LateUpdate as a fallback if the event subscription is lost.
    /// </summary>
    private void LateUpdate()
    {
        if (GameStateManager.Instance != null)
        {
            bool shouldShow = (_startupTitleActive || _startupTitlePending)
                || InteriorMode.IsLoadingTransition
                || (!InteriorMode.IsShowingRoom && !GameStateManager.Instance.IsWorldVisible);
            if (shouldShow && _canvasGroup.alpha < 0.01f)
            {
                Debug.LogWarning($"LoadingOverlay: alpha should be 1 but is {_canvasGroup.alpha}. GameState={GameStateManager.Instance.CurrentState}");
            }
        }
        SyncVisibility();
    }

    /// <summary>
    /// Callback for game-state changes.
    /// </summary>
    private void HandleStateChanged(GameStateManager.GameState state)
    {
        SyncVisibility();
    }

    /// <summary>
    /// Immediately apply overlay visibility for the current game state.
    /// </summary>
    private void UpdateVisibility()
    {
        SyncVisibility();
    }

    /// <summary>
    /// Synchronize overlay visibility and camera rendering independently.
    /// </summary>
    private void SyncVisibility()
    {
        if (_cachedCamera == null)
        {
            _cachedCamera = Camera.main != null
                ? Camera.main
                : (CameraController.Instance != null ? CameraController.Instance.GetComponent<Camera>() : null);
        }

        bool gameStarted = GameStateManager.Instance != null && GameStateManager.Instance.IsGameStarted();
        if (gameStarted && (_startupTitlePending || _startupTitleActive))
        {
            _startupTitlePending = false;
            _startupTitleActive = false;
            _startupTitleReadyForInput = false;
            _startupTitleDismissing = false;
            SyncTitlePresentation();
        }

        bool titleVisible = _startupTitleActive || _startupTitlePending;
        bool interiorLoading = InteriorMode.IsLoadingTransition;
        bool roomVisible = InteriorMode.IsShowingRoom;
        bool shouldShow = titleVisible || interiorLoading
            || (!roomVisible && (GameStateManager.Instance == null || !GameStateManager.Instance.IsWorldVisible));
        float targetAlpha = shouldShow ? 1f : 0f;
        if (_canvasGroup.alpha != targetAlpha)
        {
            _canvasGroup.alpha = targetAlpha;
        }
        _canvasGroup.blocksRaycasts = shouldShow;
        if (_dust.enabled != shouldShow) _dust.enabled = shouldShow;

        bool renderWorld = roomVisible || gameStarted;
        if (_cachedCamera != null) _cachedCamera.enabled = renderWorld;

        // While the opaque loading overlay hides the 3D scene or an isolated interior camera renders on top,
        // keep Camera.main enabled for LOD/streaming queries while skipping world draw.
        bool suppressWorldDraw = InteriorMode.UsesIsolatedCamera
            || interiorLoading
            || (!roomVisible && gameStarted && !GameStateManager.Instance.IsWorldVisible);
        SetWorldDrawSuppressed(suppressWorldDraw);
    }

    private void SetWorldDrawSuppressed(bool suppress)
    {
        if (_cachedCamera == null || _worldDrawSuppressed == suppress) return;
        if (suppress)
        {
            _savedCullingMask = _cachedCamera.cullingMask;
            _savedClearFlags = _cachedCamera.clearFlags;
            _savedBackgroundColor = _cachedCamera.backgroundColor;
            _cachedCamera.cullingMask = 0;
            _cachedCamera.clearFlags = CameraClearFlags.SolidColor;
            _cachedCamera.backgroundColor = Color.black;
            if (_cachedCamera.TryGetComponent(out UniversalAdditionalCameraData urp))
            {
                _savedRenderShadows = urp.renderShadows;
                _savedRenderPostProcessing = urp.renderPostProcessing;
                urp.renderShadows = false;
                urp.renderPostProcessing = false;
                _savedUrpFlags = true;
            }
            _worldDrawSuppressed = true;
        }
        else
        {
            _cachedCamera.cullingMask = _savedCullingMask;
            _cachedCamera.clearFlags = _savedClearFlags;
            _cachedCamera.backgroundColor = _savedBackgroundColor;
            if (_savedUrpFlags && _cachedCamera.TryGetComponent(out UniversalAdditionalCameraData urp))
            {
                urp.renderShadows = _savedRenderShadows;
                urp.renderPostProcessing = _savedRenderPostProcessing;
                _savedUrpFlags = false;
            }
            _worldDrawSuppressed = false;
        }
    }
}
