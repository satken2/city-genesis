using UnityEngine;
using UnityEngine.UI;

/// <summary>Cuts to black and fades back in, covering a jump of the camera to another place.</summary>
public sealed class ViewCut : MonoBehaviour
{
    private const float FadeSeconds = .6f;
    private const int CanvasSortingOrder = 80;

    private static ViewCut instance;
    private CanvasGroup group;

    public static void Play()
    {
        if (instance == null) instance = Create();
        instance.group.alpha = 1f;
        instance.gameObject.SetActive(true);
    }

    private static ViewCut Create()
    {
        var root = new GameObject("ViewCut");
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;
        var cut = root.AddComponent<ViewCut>();
        cut.group = root.AddComponent<CanvasGroup>();
        cut.group.blocksRaycasts = false;
        cut.group.interactable = false;
        var image = new GameObject("Black", typeof(RectTransform)).AddComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = false;
        image.rectTransform.SetParent(root.transform, false);
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
        return cut;
    }

    private void Update()
    {
        // The first frame after a jump can be long; do not let it swallow the fade.
        group.alpha -= Mathf.Min(Time.unscaledDeltaTime, .05f) / FadeSeconds;
        if (group.alpha <= 0f) gameObject.SetActive(false);
    }
}
