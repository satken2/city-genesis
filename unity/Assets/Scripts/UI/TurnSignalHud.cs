using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Turn signal of the vehicle driven by the player (<see cref="VehicleRide.Signal"/>): an arrow blinking at the bottom of the screen on the signalled side,
/// with a relay click at every change.
/// </summary>
public sealed class TurnSignalHud : MonoBehaviour
{
    private const string ClickSound = "Audio/Effects/turn-signal";
    private const float HalfPeriod = .35f;    // Seconds lit and seconds dark: about 85 blinks a minute, as in real cars.
    private const float DarkPitch = .85f;     // The relay sounds lower when it opens.
    private const int CanvasSortingOrder = 90;
    private static readonly Vector2 ArrowSize = new Vector2(110f, 84f);
    private static readonly Vector2 ArrowPosition = new Vector2(130f, 210f);   // From the bottom center of the screen, above Tauri's cockpit. Mirrored for the left arrow.

    private TurnSignalArrow arrow;
    private AudioSource audioSource;
    private AudioClip click;
    private IpcClient ipc;
    private float volume, nextChange;
    private int shown;
    private bool lit;

    private void Awake()
    {
        var root = new GameObject("TurnSignalCanvas");
        root.transform.SetParent(transform, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = CanvasSortingOrder;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = .5f;

        var body = new GameObject("Arrow", typeof(RectTransform));
        body.transform.SetParent(root.transform, false);
        arrow = body.AddComponent<TurnSignalArrow>();
        arrow.raycastTarget = false;
        var rect = arrow.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0f);
        rect.pivot = Vector2.one * .5f;
        rect.sizeDelta = ArrowSize;
        body.SetActive(false);

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
        click = Resources.Load<AudioClip>(ClickSound);
        if (click == null) Debug.LogError("TurnSignalHud: missing sound " + ClickSound);
    }

    private void Update()
    {
        if (ipc != IpcClient.Instance)
        {
            if (ipc != null) ipc.OnAmbienceVolume -= SetVolume;
            ipc = IpcClient.Instance;
            if (ipc != null) ipc.OnAmbienceVolume += SetVolume;
        }
        int signal = VehicleRide.Signal;
        if (signal != shown)
        {
            shown = signal;
            lit = false; nextChange = 0f;
            arrow.gameObject.SetActive(signal != 0);
            arrow.rectTransform.anchoredPosition = new Vector2(ArrowPosition.x * signal, ArrowPosition.y);
        }
        if (signal == 0 || Time.unscaledTime < nextChange) return;
        nextChange = Time.unscaledTime + HalfPeriod;
        lit = !lit;
        arrow.Set(signal, lit);
        if (click == null || volume <= 0f) return;
        audioSource.pitch = lit ? 1f : DarkPitch;
        audioSource.PlayOneShot(click, volume);
    }

    private void SetVolume(float value) => volume = float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);

    private void OnDestroy()
    {
        if (ipc != null) ipc.OnAmbienceVolume -= SetVolume;
    }
}

/// <summary>Arrow of a dashboard turn signal, outlined so that it stands out against both bright and dark scenery.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TurnSignalArrow : MaskableGraphic
{
    private const float Outline = 5f;
    private static readonly Color32 LitColor = new Color32(70, 230, 95, 255);
    private static readonly Color32 DarkColor = new Color32(30, 62, 38, 200);
    private static readonly Color32 OutlineColor = new Color32(12, 18, 14, 220);

    private int side = 1;
    private bool lit;

    public void Set(int side, bool lit)
    {
        this.side = side; this.lit = lit;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = GetPixelAdjustedRect();
        AddArrow(mesh, rect, 0f, OutlineColor);
        AddArrow(mesh, rect, Outline, lit ? LitColor : DarkColor);
    }

    /// <summary>Block arrow filling rect, with every edge moved inward by inset.</summary>
    private void AddArrow(VertexHelper mesh, Rect rect, float inset, Color32 color)
    {
        float half = rect.width * .5f, height = rect.height * .5f, neck = rect.width * .02f;   // The head starts just left of the center.
        float length = half + neck, slope = height / length;
        float tip = half - inset * Mathf.Sqrt(1f + slope * slope) / slope, back = -neck + inset;
        float wing = (tip - back) * slope, shaft = height * .45f - inset;
        int start = mesh.currentVertCount;
        void Vertex(float x, float y) => mesh.AddVert(new Vector3(rect.center.x + x * side, rect.center.y + y), color, Vector2.zero);
        Vertex(tip, 0f); Vertex(back, wing); Vertex(back, -wing);
        Vertex(back, shaft); Vertex(-half + inset, shaft); Vertex(-half + inset, -shaft); Vertex(back, -shaft);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start + 3, start + 4, start + 5);
        mesh.AddTriangle(start + 3, start + 5, start + 6);
    }
}
