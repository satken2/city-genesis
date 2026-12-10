using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Full-screen blue border shown while the user manually pauses the 3D world, and per-frame driver
/// that publishes the paused world clock to shaders (_WorldAnimTime).
/// Built in code as a non-blocking ScreenSpaceOverlay Canvas so it works across desktop and Web builds
/// without scene edits and never appears in CameraCaptureUtil thumbnails.
/// </summary>
public sealed class PauseFrameOverlay : MonoBehaviour
{
    private const int CanvasSortingOrder = 90;
    private const float BorderThickness = 6f;
    private static readonly Color BorderColor = new Color(0.22f, 0.58f, 0.98f, 0.88f);

    private static PauseFrameOverlay instance;
    private CanvasGroup canvasGroup;
    private bool visible;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("PauseFrameOverlay");
        DontDestroyOnLoad(go);
        go.AddComponent<PauseFrameOverlay>();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        BuildCanvas();
        TrafficClock.SyncShaderTime();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        TrafficClock.SyncShaderTime();

        bool shouldShow = TrafficClock.ManualPaused
            && !OpeningMovie.IsVisible
            && (GameStateManager.Instance == null || GameStateManager.Instance.IsWorldVisible);
        if (shouldShow == visible) return;
        visible = shouldShow;
        if (canvasGroup != null) canvasGroup.alpha = visible ? 1f : 0f;
    }

    private void BuildCanvas()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGroup = gameObject.AddComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        // Place left/right strips inside top/bottom strips so corners never double-blend.
        CreateEdge("Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -BorderThickness), Vector2.zero);
        CreateEdge("Bottom", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, BorderThickness));
        CreateEdge("Left", Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, BorderThickness), new Vector2(BorderThickness, -BorderThickness));
        CreateEdge("Right", new Vector2(1f, 0f), Vector2.one, new Vector2(-BorderThickness, BorderThickness), new Vector2(0f, -BorderThickness));
    }

    private void CreateEdge(string edgeName, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var go = new GameObject(edgeName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(transform, false);
        var image = go.GetComponent<Image>();
        image.color = BorderColor;
        image.raycastTarget = false;
        var rect = image.rectTransform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }
}
