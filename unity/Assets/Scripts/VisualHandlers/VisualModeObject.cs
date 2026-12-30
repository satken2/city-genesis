using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Receives VisualModeHandler notifications and updates each object's display state.
/// </summary>
using TMPro;

public class VisualModeObject : MonoBehaviour, IVisualModeHandler
{
    [Tooltip("このオブジェクトの種類(InputObjectType)を指定します")]
    public int objectType;

    [Tooltip("境界・所有者の強調表示に使用するマテリアル")]
    [SerializeField] private Material highlightMaterial;

    [Tooltip("仮配置用の赤いマテリアル")]
    [SerializeField] private Material pendingMaterial;

    [Tooltip("着工予定の計画を示す半透明の青いマテリアル")]
    [SerializeField] private Material plannedMaterial;

    [Tooltip("constructionステータス用の黄色いマテリアル")]
    [SerializeField] private Material constructionMaterial;

    [Tooltip("道路などの干渉警告に使用する白色ベースマテリアル")]
    [SerializeField] private Material pathColorMaterial;

    [Tooltip("建物の数値ベース色分けに使用する白色ベースマテリアル。未設定の場合はResourcesから読み込む。")]
    [SerializeField] private Material buildingColorMaterial;

    [Tooltip("このオブジェクトのマテリアルを一切変更しない（表示/非表示のみ制御する）")]
    public bool preventMaterialChange = false;

    // 航路の案内線は実体を持たないため、計画中かどうかにかかわらず専用の表示フラグに従う。
    public bool navigationGuideOnly = false;

    // 郊外住宅地に所属する建物・道路・交差点は、未編入の計画状態を白い半透明で示す。
    public bool isSuburbMember = false;

    [Header("Renderer Configuration")]
    [Tooltip("子オブジェクトのRendererも対象にするか")]
    public bool useChildRenderers = false;
    [Tooltip("自分自身のRendererを対象外にするか")]
    public bool ignoreSelfRenderer = false;

    // Holds a Renderer and its original materials.
    private class RendererInfo
    {
        public Renderer renderer;
        public Material[] originalMaterials;
        public bool preventMaterialChange;

        public RendererInfo(Renderer r, bool preventChange)
        {
            renderer = r;
            originalMaterials = r.sharedMaterials;
            preventMaterialChange = preventChange;
        }
    }

    private List<RendererInfo> targetRenderers = new List<RendererInfo>();
    private RendererInfo coloredSlab;
    private UndergroundGhostObject undergroundGhost;
    /// <summary>Visibility resolved from display mode and status. Associated screen icons follow the same conditions.</summary>
    public bool IsVisualVisible { get; private set; }
    private int objectStatus = Constants.STATUS_ACTIVE; // Object status.

    private bool isHovered = false;
    private bool rebuildPreview;
    // Whether ObjectVisibilityFilter hides this object.
    // Independent of color modes/flags, taking highest priority while set.
    private bool isFilterHidden = false;
    // Path-interference highlight color; when set, overrides all non-preview appearances.
    // HighlightManager sets it on buildings and existing paths interfering with planned paths.
    private Color? interferenceColor = null;
    private ObjectIdInfo idInfo;

    private void Awake()
    {
        LoadDefaultMaterials();
        InitializeMaterials();
    }

    private void Start()
    {
        // Set default materials loaded from resources.
        LoadDefaultMaterials();

        // Register automatically with VisualModeHandler.
        if (VisualModeHandler.Instance != null)
        {
            VisualModeHandler.Instance.RegisterObject(objectType, this);
        }
    }

    private void OnDestroy()
    {
        // Unregister automatically from VisualModeHandler.
        if (VisualModeHandler.Instance != null)
        {
            VisualModeHandler.Instance.UnregisterObject(objectType, this);
        }
    }

    /// <summary>
    /// Initialize or refresh material information, recording current sharedMaterials as originals for restoration after highlighting.
    /// Call after replacing meshes/materials. Calling while planned-object colors or other overlays are applied would retain them as originals,
    /// so use RefreshMaterials when adding Renderers after generation.
    /// </summary>
    public void InitializeMaterials()
    {
        coloredSlab = null;
        CollectMaterials(false);
        undergroundGhost?.Refresh();
    }

    /// <summary>Include added parts while retaining existing Renderers' original materials, then apply the current appearance.</summary>
    public void RefreshMaterials()
    {
        CollectMaterials(true);
        UpdateVisuals();
    }

    private void CollectMaterials(bool preserveOriginals)
    {
        undergroundGhost?.RestoreMaterials();
        var originals = new Dictionary<Renderer, RendererInfo>();
        if (preserveOriginals)
            foreach (var info in targetRenderers)
                if (info.renderer != null) originals[info.renderer] = info;
        targetRenderers.Clear();

        // This object.
        if (!ignoreSelfRenderer)
        {
            var selfRenderer = GetComponent<Renderer>();
            if (selfRenderer != null)
            {
                bool prevent = ShouldPreventMaterialChange(selfRenderer);
                targetRenderers.Add(originals.TryGetValue(selfRenderer, out var original) ? original : new RendererInfo(selfRenderer, prevent));
            }
        }

        // Child objects.
        if (useChildRenderers)
        {
            var childRenderers = GetComponentsInChildren<Renderer>(true);
            foreach (var r in childRenderers)
            {
                if (r.gameObject == this.gameObject) continue;
                bool prevent = ShouldPreventMaterialChange(r);
                targetRenderers.Add(originals.TryGetValue(r, out var original) ? original : new RendererInfo(r, prevent));
            }
        }
    }

    private bool ShouldPreventMaterialChange(Renderer r)
    {
        if (r is SpriteRenderer) return true;
        // Particles such as chimney smoke are effects, not surfaces, so only their visibility follows the body.
        if (r is ParticleSystemRenderer) return true;
        if (r.GetComponent<TextMeshPro>() != null) return true;
        if (r.GetComponent<OverlayMeshRenderer>() != null) return true;
        // 一方通行の方向矢印は案内用の色を保ち、ホバーや計画中の材質では上書きしない。
        if (r.GetComponent<TrackDirectionArrows>() != null) return true;
        return false;
    }

    /// <summary>
    /// Load each named default material from Resources only once, avoiding about 10 repeated Resources.Load calls per detailed-building generation/restoration.
    /// Cache missing names as real nulls without retrying. Reload only destroyed references detected by Unity null semantics.
    /// </summary>
    private static readonly Dictionary<string, Material> defaultMaterials = new Dictionary<string, Material>();
    internal static Material BuildingFadeMaterial => LoadDefault("BuildingColorFadeMaterial");

    private static Material LoadDefault(string name)
    {
        if (defaultMaterials.TryGetValue(name, out Material material) && (ReferenceEquals(material, null) || material != null)) return material;
        material = Resources.Load<Material>(name);
        defaultMaterials[name] = material;
        return material;
    }

    // Planned buildings, roads, and intersections share the same translucent shader.
    // Provisional (ungraded) suburbs and deferred buildings use red, finalized unannexed suburbs use white,
    // and regular plans use blue so near and far rendering stay consistent.
    internal static Material BuildingPlanMaterial(int status, bool suburbMember = false) =>
        PlanMaterial(InputObjectType.BUILDING, status, suburbMember);

    internal static Material PlanMaterial(int objectType, int status, bool suburbMember = false) =>
        LoadDefault(suburbMember ? (status == Constants.STATUS_PENDING ? "DeferredBuildingMaterial" : "SuburbPlanMaterial")
            : objectType == InputObjectType.BUILDING && status == Constants.STATUS_PENDING ? "DeferredBuildingMaterial"
            : "PlannedMaterial");

    private void LoadDefaultMaterials()
    {
        if (highlightMaterial == null) highlightMaterial = LoadDefault("HighlightMaterial");
        if (pendingMaterial == null) pendingMaterial = LoadDefault("PendingMaterial");
        if (plannedMaterial == null) plannedMaterial = LoadDefault("PlannedMaterial");
        if (constructionMaterial == null) constructionMaterial = LoadDefault("ConstructionMaterial");

        // Material for numeric road color modes.
        if (pathColorMaterial == null) pathColorMaterial = LoadDefault("PathColorMaterial");

        // Material for numeric building color modes.
        // Load from Resources if not assigned in the Inspector.
        if (buildingColorMaterial == null)
        {
            buildingColorMaterial = LoadDefault("BuildingColorMaterial");
        }
        // Fall back to BuildingMaterial if also absent from Resources.
        // BuildingMaterial uses the DepthOffsetLit shader,
        // giving it the same Z-fighting protection as buildings.
        if (buildingColorMaterial == null)
        {
            buildingColorMaterial = LoadDefault("BuildingMaterial");
        }
    }

    public void SetStatus(int status)
    {
        objectStatus = status;
        UpdateVisuals();
    }

    /// <summary>
    /// Set the path-interference highlight color; null clears it.
    /// HighlightManager uses warning colors for buildings/existing paths interfering with planned paths.
    /// Overrides all non-preview appearances: hover, status, and data visualization.
    /// </summary>
    public void SetInterferenceHighlight(Color? color)
    {
        // Use Color? equality to avoid unnecessary redraws.
        if (interferenceColor == color) return;
        interferenceColor = color;
        UpdateVisuals();
    }

    /// <summary>変更工事のプレビューを通常の色分けより優先して表示する。</summary>
    public void SetRebuildPreview()
    {
        rebuildPreview = true;
        UpdateVisuals();
    }

    /// <summary>
    /// Set hidden state from per-object filtering.
    /// Dedicated to construction-project tag/object visibility toggles via ObjectVisibilityFilter,
    /// working independently of color modes and planned-object flags.
    /// </summary>
    public void SetFilterHidden(bool hidden)
    {
        if (isFilterHidden == hidden) return;
        isFilterHidden = hidden;
        UpdateVisuals();
    }

    /// <summary>
    /// Set hover state.
    /// </summary>
    public void SetHover(bool hover)
    {
        if (isHovered != hover)
        {
            isHovered = hover;
            UpdateVisuals();
        }
    }

    // IVisualModeHandler implementation.
    public void ApplyVisualMode(int mode)
    {
        // Store the current mode and update.
        UpdateVisuals(mode);
    }

    /// <summary>
    /// Update appearance from the current state.
    /// </summary>
    private void UpdateVisuals(int? modeOverride = null)
    {
        bool surfaceObject = objectType == InputObjectType.BUILDING || objectType == InputObjectType.PATH;
        if (surfaceObject && UndergroundView.IsActive && undergroundGhost == null)
            undergroundGhost = gameObject.AddComponent<UndergroundGhostObject>();
        undergroundGhost?.RestoreMaterials();
        try { UpdateVisualsCore(modeOverride); }
        finally { undergroundGhost?.Refresh(); }
    }

    private void UpdateVisualsCore(int? modeOverride)
    {
        if (targetRenderers == null || targetRenderers.Count == 0) return;

        if (coloredSlab != null)
        {
            RestoreRenderer(coloredSlab);
            coloredSlab = null;
        }

        // Get mode and flags.
        // currentMode is one exclusive color mode; flags is an independent set of visibility toggles.
        int currentMode = modeOverride ?? (VisualModeHandler.Instance != null ? VisualModeHandler.Instance.GetMode(objectType) : VisualMode.MODE_NORMAL);
        int flags = VisualModeHandler.Instance != null ? VisualModeHandler.Instance.GetFlags(objectType) : VisualFlag.SHOW_PLAN;
        int visibilityFlag = navigationGuideOnly ? VisualFlag.SHOW_NAVIGATION_GUIDES : VisualFlag.SHOW_PLAN;

        // 0. Per-object visibility filter, highest priority.
        // The player explicitly hid this building/road, so override all rendering,
        // including always-visible construction/plans and highlights. Disable picking as well.
        if (isFilterHidden || (UndergroundView.IsActive && currentMode == VisualMode.MODE_HIDDEN))
        {
            SetRenderersEnabled(false);
            EnableCollider(false);
            return;
        }

        // 1. Preview mode.
        if (rebuildPreview)
        {
            SetRenderersEnabled(true);
            if (!preventMaterialChange) ApplyMappedMaterials(PreviewLook.GetTint);
            return;
        }

        // 1.5. Path-interference highlight, overriding all non-preview appearances.
        // Paint interfering buildings/existing paths with warning colors, overriding other colors.
        if (interferenceColor.HasValue && !preventMaterialChange)
        {
            SetRenderersEnabled(true);
            if (objectType == InputObjectType.BUILDING)
            {
                ApplyBuildingColorOverlay(interferenceColor.Value);
            }
            else
            {
                ApplyColorToRenderers(interferenceColor.Value);
            }
            return;
        }

        // 案内線は完成後も専用フラグに従い、非表示中はクリック対象からも外す。
        if (navigationGuideOnly)
        {
            bool visible = (flags & visibilityFlag) != 0 && currentMode != VisualMode.MODE_HIDDEN;
            EnableCollider(visible);
            if (!visible)
            {
                SetRenderersEnabled(false);
                return;
            }
        }

        // 2. Construction/demolition/collapse statuses.
        // Always display these with their dedicated mesh appearance:
        // construction/demolition = dirt mound/strip + scaffolding + construction machinery + pillars + portals;
        // collapse = rubble and sand piles. Apply no color-mode overlay,
        // preserving the original construction/rubble appearance that recoloring would erase.
        // Highlight on hover as for normal statuses.
        if (objectStatus == Constants.STATUS_CONSTRUCTING
            || objectStatus == Constants.STATUS_DEMOLISHING
            || objectStatus == Constants.STATUS_COLLAPSED)
        {
            SetRenderersEnabled(true);
            if (!preventMaterialChange)
            {
                if (isHovered)
                {
                    ApplyHoverMaterials();
                }
                else
                {
                    RestoreOriginalMaterials();
                }
            }
            return;
        }

        // 3. Planned statuses (Pending/Planned).
        // Use a single material for all submeshes. Plans (PlannedMaterial) are translucent so what stands behind them stays visible;
        // PlanSurface.shader colors only their nearest surface, so inner walls and part seams do not show through.
        // Temporary placements (PendingMaterial) are opaque.
        if (objectStatus == Constants.STATUS_TEMPORARY || objectStatus == Constants.STATUS_SCHEDULED_CONSTRUCTION || objectStatus == Constants.STATUS_PENDING)
        {
            // 案内線と実体の計画はそれぞれのフラグに従う。レイヤーを隠した場合は両方とも表示しない。
            if ((flags & visibilityFlag) != 0 && currentMode != VisualMode.MODE_HIDDEN)
            {
                SetRenderersEnabled(true);
                EnableCollider(true);

                if (!preventMaterialChange)
                {
                    Material targetMat = objectStatus == Constants.STATUS_TEMPORARY ? pendingMaterial
                        : isSuburbMember || objectType == InputObjectType.BUILDING ? PlanMaterial(objectType, objectStatus, isSuburbMember)
                        : plannedMaterial;
                    ApplyMaterialToAllSubmeshes(targetMat);
                }
            }
            else
            {
                SetRenderersEnabled(false);
                EnableCollider(false);
            }
            return;
        }

        // 4. Normal status (ACTIVE).
        // Do not handle VisualFlag.HIGHLIGHT_PUBLIC here.
        // PublicFacilityGlowOverlay independently draws light along site-parcel shapes
        // rather than changing building materials, allowing coexistence with every color mode.
        EnableCollider(true);

        // While coverage is displayed, inside/outside colors override building color modes except hidden mode.
        if (objectType == InputObjectType.BUILDING && currentMode != VisualMode.MODE_HIDDEN && TryGetCoverageColor(out Color coverageColor))
        {
            SetRenderersEnabled(true);
            if (!preventMaterialChange)
            {
                if (isHovered)
                {
                    ApplyHoverMaterials();
                }
                else
                {
                    ApplyBuildingColorOverlay(coverageColor);
                }
            }
            return;
        }

        if (objectType == InputObjectType.PATH && VisualModePath.IsColorMode(currentMode))
        {
            SetRenderersEnabled(true);
            ApplyPathColors(currentMode);
            return;
        }

        switch (currentMode)
        {
            case VisualMode.MODE_HIDDEN:
                SetRenderersEnabled(false);
                EnableCollider(false);
                break;

            case VisualMode.MODE_BOUNDARY:
                if (objectType == InputObjectType.PARCEL)
                {
                    SetRenderersEnabled(false);
                }
                else
                {
                    SetRenderersEnabled(true);
                    if (!preventMaterialChange) ApplyMaterialToAllSubmeshes(highlightMaterial);
                }
                break;

            case VisualMode.MODE_HIGHLIGHT_OWNER:
                SetRenderersEnabled(true);
                if (!preventMaterialChange) ApplyMaterialToAllSubmeshes(highlightMaterial);
                break;

            case int buildingMode when objectType == InputObjectType.BUILDING &&
                (VisualModeBuilding.IsColorMode(buildingMode) || VisualModeBuilding.FadeForRoads(buildingMode)):
                SetRenderersEnabled(true);
                if (preventMaterialChange) break;
                if (isHovered)
                {
                    ApplyHoverMaterials();
                    break;
                }
                var material = VisualModeBuilding.FadeForRoads(buildingMode)
                    ? BuildingFadeMaterial : GetComponent<VisualBuildingObject>()?.GetOverlayMaterial(buildingMode);
                ApplyMaterialToAllSubmeshes(material, useOriginalIfNull: true);
                // 直前の施設カバー範囲や干渉色が共有材質の指標色を上書きしないようにする。
                foreach (var info in targetRenderers)
                    if (info.renderer != null && !info.preventMaterialChange) info.renderer.SetPropertyBlock(null);
                break;

            case VisualMode.MODE_NORMAL:
            default:
                SetRenderersEnabled(true);

                if (!preventMaterialChange)
                {
                    if (isHovered)
                    {
                        ApplyHoverMaterials();
                    }
                    else
                    {
                        RestoreOriginalMaterials();
                    }
                }
                break;
        }
    }

    /// <summary>一時的な色分けを解除してから、元の材質の明るい共有版へ切り替える。</summary>
    private void ApplyHoverMaterials() => ApplyMappedMaterials(HoverMaterials.Get);

    private void ApplyMappedMaterials(System.Func<Material, Material> map)
    {
        RestoreOriginalMaterials();
        foreach (var info in targetRenderers)
        {
            if (info.renderer == null || info.preventMaterialChange) continue;
            var materials = new Material[info.originalMaterials.Length];
            for (int i = 0; i < materials.Length; i++) materials[i] = map(info.originalMaterials[i]);
            info.renderer.sharedMaterials = materials;
        }
    }

    private bool TryGetCoverageColor(out Color color)
    {
        color = default;
        if (idInfo == null) idInfo = GetComponent<ObjectIdInfo>();
        return idInfo != null && ServiceCoverageOverlay.TryGetBuildingColor(idInfo.id, out color);
    }

    private void SetRenderersEnabled(bool enabled)
    {
        IsVisualVisible = enabled;
        foreach (var info in targetRenderers)
        {
            if (info.renderer != null)
                info.renderer.enabled = enabled && (UndergroundView.IsActive || info.renderer.GetComponentInParent<PathSection>()?.UndergroundViewOnly != true);
        }
        InstancedPartMember.RefreshObject(gameObject);
    }

    /// <summary>
    /// Apply the specified material to all submeshes.
    /// </summary>
    /// <param name="mat">Material to apply; null uses the original.</param>
    /// <param name="useOriginalIfNull">Whether to restore originals when mat is null.</param>
    private void ApplyMaterialToAllSubmeshes(Material mat, bool useOriginalIfNull = false)
    {
        if (mat == null && useOriginalIfNull)
        {
            RestoreOriginalMaterials();
            return;
        }

        if (mat == null) return;

        foreach (var info in targetRenderers)
        {
            if (info.renderer == null) continue;
            if (info.preventMaterialChange) continue;

            int count = info.originalMaterials != null ? info.originalMaterials.Length : 1;
            Material[] newMaterials = new Material[count];
            for (int i = 0; i < count; i++)
            {
                newMaterials[i] = mat;
            }
            info.renderer.sharedMaterials = newMaterials;
        }
    }

    /// <summary>
    /// Restore original materials.
    /// Also clear MaterialPropertyBlock.
    /// </summary>
    private void RestoreOriginalMaterials()
    {
        foreach (var info in targetRenderers) RestoreRenderer(info);
    }

    private static void RestoreRenderer(RendererInfo info)
    {
        if (info.renderer == null || info.originalMaterials == null) return;
        info.renderer.sharedMaterials = info.originalMaterials;
        info.renderer.SetPropertyBlock(null);
        RoadMarkingSurface.Restore(info.renderer);
    }

    /// <summary>
    /// Apply an opaque building-color overlay.
    /// Apply buildingColorMaterial, an opaque white material, to all submeshes,
    /// then set per-object _BaseColor and _Color through MaterialPropertyBlock.
    /// </summary>
    private void ApplyBuildingColorOverlay(Color color)
    {
        Material baseMat = buildingColorMaterial;

        if (baseMat != null)
        {
            ApplyMaterialToAllSubmeshes(baseMat);
        }

        MaterialPropertyBlock props = new MaterialPropertyBlock();
        props.SetColor("_BaseColor", color);
        // Backward compatibility: also set _Color for older shaders using it.
        props.SetColor("_Color", color);

        foreach (var info in targetRenderers)
        {
            if (info.renderer == null || info.preventMaterialChange) continue;

            if (baseMat != null)
            {
                info.renderer.SetPropertyBlock(props);
            }
            else
            {
                // Fallback when no base material exists:
                // directly overwrite existing material colors.
                int count = info.originalMaterials != null ? info.originalMaterials.Length : 0;
                if (count > 0)
                {
                    Material[] mats = info.renderer.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] != null) mats[i].color = color;
                    }
                    info.renderer.sharedMaterials = mats;
                }
            }
        }
    }

    /// <summary>
    /// 干渉警告は道路の指標色より優先する。
    /// Apply pathColorMaterial to all submeshes,
    /// then set per-object colors through MaterialPropertyBlock.
    /// URP shaders render with _BaseColor instead of _Color,
    /// so set both for backward compatibility.
    /// If pathColorMaterial is unassigned, fall back
    /// to changing original material colors directly.
    /// </summary>
    private void ApplyColorToRenderers(Color color)
    {
        MaterialPropertyBlock props = new MaterialPropertyBlock();
        props.SetColor("_BaseColor", color);
        props.SetColor("_Color", color);

        if (pathColorMaterial != null)
        {
            ApplyMaterialToAllSubmeshes(pathColorMaterial);
        }

        foreach (var info in targetRenderers)
        {
            if (info.renderer == null || info.preventMaterialChange) continue;

            if (pathColorMaterial != null)
            {
                info.renderer.SetPropertyBlock(props);
            }
            else
            {
                int count = info.originalMaterials != null ? info.originalMaterials.Length : 0;
                if (count > 0)
                {
                    Material[] mats = info.renderer.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] != null) mats[i].color = color;
                    }
                    info.renderer.sharedMaterials = mats;
                }
            }
        }
    }

    private void ApplyPathColors(int mode)
    {
        var stats = GetComponent<VisualPathStats>();
        if (preventMaterialChange && (stats == null || !stats.IsIntersection)) return;
        if (isHovered && !preventMaterialChange)
        {
            ApplyHoverMaterials();
            return;
        }

        var material = VisualModeHandler.Instance?.PathColorMaterial;
        var block = new MaterialPropertyBlock();
        if (stats == null || material == null || !stats.SetColors(block, mode))
        {
            if (!preventMaterialChange) RestoreOriginalMaterials();
            return;
        }

        if (stats.IsIntersection)
        {
            // 交差点は親の路面だけを対象とし、信号・踏切・歩道などの子には材質変更の禁止を保つ。
            coloredSlab = targetRenderers[0];
            coloredSlab.renderer.sharedMaterial = material;
            coloredSlab.renderer.SetPropertyBlock(block);
            return;
        }
        ApplyMaterialToAllSubmeshes(material);
        foreach (var info in targetRenderers)
            if (info.renderer != null && !info.preventMaterialChange) info.renderer.SetPropertyBlock(block);
    }

    private void EnableCollider(bool enabled)
    {
        var col = GetComponent<Collider>();
        if (col != null)
        {
            col.enabled = enabled;
        }
    }

}
