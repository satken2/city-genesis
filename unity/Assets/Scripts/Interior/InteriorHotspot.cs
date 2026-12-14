using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Object with a pointer target inside an interior room.
/// Highlights its renderers via HoverMaterials on pointer hover, carries a localized tooltip label,
/// and renders a subtle periodic sheen and breathing rim cue while idle to convey interactivity.
/// </summary>
public sealed class InteriorHotspot : MonoBehaviour
{
    public const float CueCycleDuration = 5.0f;
    public const float ExitHoldDuration = 1f;

    private const string CueShaderPath = "Shaders/InteriorHotspotCue";
    private const string CueShaderName = "CityGenesis/InteriorHotspotCue";
    private const float ShimmerStartDelay = 0.45f;
    private const float ShimmerDuration = 0.88f;
    private const float ShimmerPeakIntensity = 0.34f;
    private const float ShimmerSoftWidth = 0.085f;
    private const float ShimmerCoreWidth = 0.028f;
    private const float RimBaseIntensity = 0.012f;
    private const float RimPeakIntensity = 0.115f;
    private const float RimPower = 3.2f;
    private const float CueFadeSpeed = 5.0f;

    private static readonly Color CueColor = new Color(1.00f, 0.94f, 0.80f, 1f);
    private static readonly int CueColorId = Shader.PropertyToID("_CueColor");
    private static readonly int SweepAxisId = Shader.PropertyToID("_SweepAxis");
    private static readonly int SweepRangeId = Shader.PropertyToID("_SweepRange");
    private static readonly int CueIntensityId = Shader.PropertyToID("_CueIntensity");

    private static Material sharedCueMaterial;
    private static bool cueQuittingHooked;

    public string HotspotId { get; private set; }
    public string TooltipLabel { get; set; }
    public bool Interactable { get; set; } = true;
    public float HoldDuration { get; private set; }
    public bool ShowIdleCue { get; set; }
    public bool HasBillboardLabel { get; private set; }
    public Vector3 BillboardAnchorRoomLocal { get; private set; }
    public string BillboardTextureKey { get; private set; }
    public Texture2D BillboardTexture { get; private set; }
    public int BillboardVersion { get; private set; }

    private readonly List<RendererEntry> entries = new List<RendererEntry>();
    private MaterialPropertyBlock cueProps;
    private float cueVisibility;
    private bool hovered;
    private bool highlightWhenNotInteractable;
    private bool highlightOnHover = true;
    private Material hoverPreview;

    private sealed class RendererEntry
    {
        public Renderer Renderer;
        public MeshFilter MeshFilter;
        public Material[] Originals;
    }

    public void Configure(
        string hotspotId,
        string tooltipLabel,
        bool interactable = true,
        float holdDuration = 0f,
        bool showIdleCue = false,
        bool highlightWhenNotInteractable = false,
        bool highlightOnHover = true)
    {
        HotspotId = hotspotId;
        TooltipLabel = tooltipLabel;
        Interactable = interactable;
        HoldDuration = holdDuration;
        ShowIdleCue = showIdleCue;
        this.highlightWhenNotInteractable = highlightWhenNotInteractable;
        this.highlightOnHover = highlightOnHover;
        CaptureOriginals();
        EnsureColliders();
    }

    /// <summary>
    /// 部屋ローカル座標に常時最前面のビルボードラベルを紐づける。
    /// ブラウザ側で描画した多言語 PNG が渡された場合はそのまま使い、無い場合は TooltipLabel へフォールバックする。
    /// </summary>
    public void ConfigureBillboard(Vector3 roomLocalAnchor, string texturePayloadKey = null, string pngBase64 = null)
    {
        HasBillboardLabel = true;
        BillboardAnchorRoomLocal = roomLocalAnchor;
        BillboardTextureKey = texturePayloadKey;
        if (!string.IsNullOrEmpty(pngBase64))
            UpdateBillboardTexture(pngBase64);
        else
            BillboardVersion++;
    }

    public void UpdateBillboardTexture(string pngBase64)
    {
        if (string.IsNullOrEmpty(pngBase64)) return;
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(pngBase64);
        }
        catch (FormatException e)
        {
            Debug.LogWarning($"InteriorHotspot: invalid billboard base64 for '{HotspotId}': {e.Message}");
            return;
        }

        // 画面空間で等倍表示するためミップマップを無効にし、文字の滲みを防ぐ。
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = $"InteriorBillboard_{HotspotId}",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        if (!tex.LoadImage(bytes))
        {
            Destroy(tex);
            return;
        }
        tex.Apply(false, true);

        if (BillboardTexture != null) Destroy(BillboardTexture);
        BillboardTexture = tex;
        BillboardVersion++;
    }

    public void MarkBillboardDirty()
    {
        if (HasBillboardLabel) BillboardVersion++;
    }

    /// <summary>Recapture base materials after dynamic slot swaps (such as flag or nameplate texture updates).</summary>
    public void RefreshOriginalMaterials()
    {
        bool wasHovered = hovered;
        if (wasHovered) SetHovered(false);
        CaptureOriginals();
        if (wasHovered) SetHovered(true);
    }

    public void SetHovered(bool value)
    {
        bool next = value && (Interactable || highlightWhenNotInteractable);
        if (hovered == next) return;
        hovered = next;
        ApplyHover(updateVisibility: hoverPreview != null);
    }

    // 未解除の展示は当たり判定だけを常に残す。ホバー中に解除された場合も即座に通常表示へ戻す。
    public void SetHoverPreview(Material preview)
    {
        if (hoverPreview == preview) return;
        hoverPreview = preview;
        ApplyHover(updateVisibility: true);
    }

    private void ApplyHover(bool updateVisibility)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            RendererEntry entry = entries[i];
            if (entry.Renderer == null) continue;
            if (updateVisibility) entry.Renderer.enabled = hoverPreview == null || hovered;
            if (!hovered || (!highlightOnHover && hoverPreview == null))
            {
                entry.Renderer.sharedMaterials = entry.Originals;
                continue;
            }
            var highlighted = new Material[entry.Originals.Length];
            for (int m = 0; m < entry.Originals.Length; m++)
            {
                highlighted[m] = hoverPreview != null
                    ? hoverPreview
                    : HoverMaterials.Get(entry.Originals[m]) ?? entry.Originals[m];
            }
            entry.Renderer.sharedMaterials = highlighted;
        }
    }

    /// <summary>
    /// Submit an additive sheen sweep and soft breathing rim pass for this hotspot while idle.
    /// Fades out smoothly on hover or while non-interactable so it never clashes with HoverMaterials or transitions.
    /// </summary>
    public void RenderCue(Camera viewCam, float elapsedTime, float phaseOffset, bool allowCue, float deltaTime)
    {
        bool wantCue = allowCue && ShowIdleCue && Interactable && !hovered && gameObject.activeInHierarchy && entries.Count > 0;
        cueVisibility = Mathf.MoveTowards(cueVisibility, wantCue ? 1f : 0f, CueFadeSpeed * Mathf.Min(deltaTime, 0.1f));
        if (cueVisibility <= 0.001f || viewCam == null) return;

        Material cueMat = GetCueMaterial();
        if (cueMat == null) return;

        if (!TryComputeWorldBounds(out Bounds combinedBounds)) return;

        float shimmer = 0f;
        float sweepPos = -2f;
        float sweepTime = elapsedTime - ShimmerStartDelay - phaseOffset;
        if (sweepTime >= 0f)
        {
            float cycleT = sweepTime % CueCycleDuration;
            if (cycleT < ShimmerDuration)
            {
                float u = cycleT / ShimmerDuration;
                float eased = u * u * (3f - 2f * u);
                sweepPos = Mathf.Lerp(-0.22f, 1.22f, eased);
                shimmer = ShimmerPeakIntensity * Mathf.Pow(Mathf.Sin(u * Mathf.PI), 0.40f);
            }
        }

        float breathPhase = Mathf.Max(0f, elapsedTime - phaseOffset * 0.5f) * (Mathf.PI * 2f / CueCycleDuration);
        float breath01 = 0.5f - 0.5f * Mathf.Cos(breathPhase);
        float rim = Mathf.Lerp(RimBaseIntensity, RimPeakIntensity, breath01 * breath01);

        float vis = cueVisibility * cueVisibility * (3f - 2f * cueVisibility);
        shimmer *= vis;
        rim *= vis;
        if (shimmer <= 1e-4f && rim <= 1e-4f) return;

        // Sweep diagonally in camera-aligned space so horizontal props (desk books + pen stand) and vertical ones
        // (city diorama, bookshelf, wall plaques) all gleam cleanly from lower-left to upper-right.
        Vector3 sweepDir = (viewCam.transform.right * 0.84f + viewCam.transform.up * 0.54f).normalized;
        float centerProj = Vector3.Dot(combinedBounds.center, sweepDir);
        float halfExtentProj =
            Mathf.Abs(sweepDir.x) * combinedBounds.extents.x +
            Mathf.Abs(sweepDir.y) * combinedBounds.extents.y +
            Mathf.Abs(sweepDir.z) * combinedBounds.extents.z;
        float minProj = centerProj - halfExtentProj;
        float invSpan = 1f / Mathf.Max(0.05f, halfExtentProj * 2f);

        cueProps ??= new MaterialPropertyBlock();
        cueProps.SetColor(CueColorId, CueColor);
        cueProps.SetVector(SweepAxisId, new Vector4(sweepDir.x, sweepDir.y, sweepDir.z, 0f));
        cueProps.SetVector(SweepRangeId, new Vector4(minProj, invSpan, sweepPos, ShimmerSoftWidth));
        cueProps.SetVector(CueIntensityId, new Vector4(shimmer, rim, ShimmerCoreWidth, RimPower));

        for (int i = 0; i < entries.Count; i++)
        {
            RendererEntry entry = entries[i];
            if (entry.Renderer == null || !entry.Renderer.enabled || !entry.Renderer.gameObject.activeInHierarchy) continue;
            Mesh mesh = entry.MeshFilter != null ? entry.MeshFilter.sharedMesh : null;
            if (mesh == null) continue;

            var rp = new RenderParams(cueMat)
            {
                camera = viewCam,
                layer = entry.Renderer.gameObject.layer,
                matProps = cueProps,
                worldBounds = entry.Renderer.bounds,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion,
            };
            Matrix4x4 matrix = entry.Renderer.localToWorldMatrix;
            int subMeshCount = mesh.subMeshCount;
            for (int sub = 0; sub < subMeshCount; sub++)
            {
                Graphics.RenderMesh(rp, mesh, sub, matrix);
            }
        }
    }

    private bool TryComputeWorldBounds(out Bounds combined)
    {
        combined = default;
        bool hasAny = false;
        for (int i = 0; i < entries.Count; i++)
        {
            Renderer r = entries[i].Renderer;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (!hasAny)
            {
                combined = r.bounds;
                hasAny = true;
            }
            else
            {
                combined.Encapsulate(r.bounds);
            }
        }
        return hasAny;
    }

    private static Material GetCueMaterial()
    {
        if (sharedCueMaterial != null) return sharedCueMaterial;
        Shader shader = Resources.Load<Shader>(CueShaderPath) ?? Shader.Find(CueShaderName);
        if (shader == null) return null;
        sharedCueMaterial = new Material(shader)
        {
            name = "InteriorHotspotCue (Runtime)",
            hideFlags = HideFlags.DontSave,
        };
        if (!cueQuittingHooked)
        {
            cueQuittingHooked = true;
            Application.quitting += DisposeSharedCueMaterial;
        }
        return sharedCueMaterial;
    }

    private static void DisposeSharedCueMaterial()
    {
        if (sharedCueMaterial != null)
        {
            Destroy(sharedCueMaterial);
            sharedCueMaterial = null;
        }
    }

    private void CaptureOriginals()
    {
        entries.Clear();
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            entries.Add(new RendererEntry
            {
                Renderer = r,
                MeshFilter = r.GetComponent<MeshFilter>(),
                Originals = r.sharedMaterials,
            });
        }
    }

    private void EnsureColliders()
    {
        if (GetComponentInChildren<Collider>(true) != null) return;
        foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            var box = mf.gameObject.AddComponent<BoxCollider>();
            Bounds b = mf.sharedMesh.bounds;
            box.center = b.center;
            // Enforce a minimum thickness so thin plaques or flags remain easy to click.
            box.size = new Vector3(
                Mathf.Max(b.size.x, 0.12f),
                Mathf.Max(b.size.y, 0.12f),
                Mathf.Max(b.size.z, 0.12f));
        }
    }

    private void OnDisable()
    {
        SetHovered(false);
        cueVisibility = 0f;
    }

    private void OnDestroy()
    {
        if (BillboardTexture != null)
        {
            Destroy(BillboardTexture);
            BillboardTexture = null;
        }
    }
}
