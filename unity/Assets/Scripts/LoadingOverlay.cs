using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Keep the loading overlay visible during initial loading and Tips display; reveal the world on game:reveal.
/// Keep Camera.main enabled during loading because LOD generation uses it, but suppress 3D scene rendering
/// (culling mask, shadows, post-processing) while the opaque overlay covers the viewport.
/// Use CanvasGroup so this component stays enabled and can receive notifications for the next session.
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class LoadingOverlay : MonoBehaviour
{
    private static LoadingOverlay _instance;

    private CanvasGroup _canvasGroup;
    private Camera _cachedCamera;
    private LoadingDust _dust;
    private bool _worldDrawSuppressed;
    private int _savedCullingMask;
    private CameraClearFlags _savedClearFlags;
    private Color _savedBackgroundColor;
    private bool _savedUrpFlags;
    private bool _savedRenderShadows;
    private bool _savedRenderPostProcessing;

    public static void Refresh() => _instance?.SyncVisibility();

    private void Awake()
    {
        _instance = this;
        _canvasGroup = GetComponent<CanvasGroup>();
        if (_canvasGroup == null)
        {
            _canvasGroup = gameObject.AddComponent<CanvasGroup>();
        }
        _cachedCamera = Camera.main;
        _dust = LoadingDust.Create(transform);
        if (!ViewerSession.Enabled)
        {
            // Cover the post-splash viewport with solid black until the opening flow fades in the mayor's office.
            InteriorMode.Ensure().BeginStartupBlackout();
        }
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
            bool shouldShow = AerialPhotoCapture.IsCapturing || InteriorMode.IsLoadingTransition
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
        bool interiorLoading = InteriorMode.IsLoadingTransition;
        bool roomVisible = InteriorMode.IsShowingRoom;
        bool capturing = AerialPhotoCapture.IsCapturing;
        bool shouldShow = capturing || interiorLoading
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
        // The aerial photo renders the world through Camera.main behind the overlay, so it keeps the world drawn.
        bool suppressWorldDraw = !capturing && (InteriorMode.UsesIsolatedCamera
            || interiorLoading
            || (!roomVisible && gameStarted && !GameStateManager.Instance.IsWorldVisible));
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
