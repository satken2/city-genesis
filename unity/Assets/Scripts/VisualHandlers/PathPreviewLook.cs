using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敷設プレビューの発光と、変更工事プレビューの材質別の色調を管理する。
/// </summary>
public class PathPreviewLook : MonoBehaviour
{
    private const float PulsePeriod = 1.6f;
    private const float MinGlow = 0.35f;

    private static Material material;
    private static Color baseEmission;
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private static readonly Color RebuildTint = new Color(1.45f, 1.38f, 1.10f, 1f);
    private static readonly Color RebuildGlow = new Color(.055f, .045f, .006f, 0f);
    private static readonly Dictionary<Material, Material> rebuildMaterials = new Dictionary<Material, Material>();

    static PathPreviewLook()
    {
        AssetPackStore.CityChanging += ClearRebuildMaterials;
        Application.quitting += ClearRebuildMaterials;
    }

    /// <summary>元のシェーダーとテクスチャを保ち、白線や材質ごとの違いが分かる強さで暖色を足す。</summary>
    public static Material GetRebuildTint(Material source)
    {
        if (source == null) return null;
        if (rebuildMaterials.TryGetValue(source, out Material tinted) && tinted != null) return tinted;
        tinted = new Material(source) { name = source.name + " (Rebuild preview)", hideFlags = HideFlags.DontSave };
        HoverMaterials.ApplyTint(source, tinted, RebuildTint, RebuildGlow);
        rebuildMaterials[source] = tinted;
        return tinted;
    }

    internal static void RefreshRebuildTint(Material source)
    {
        if (!rebuildMaterials.TryGetValue(source, out Material tinted) || tinted == null) return;
        tinted.CopyPropertiesFromMaterial(source);
        HoverMaterials.ApplyTint(source, tinted, RebuildTint, RebuildGlow);
    }

    private static void ClearRebuildMaterials()
    {
        foreach (Material tinted in rebuildMaterials.Values) if (tinted != null) Destroy(tinted);
        rebuildMaterials.Clear();
    }

    public static Material Material
    {
        get
        {
            if (material != null) return material;
            Material source = Resources.Load<Material>("PathPreviewMaterial");
            if (source == null) return null;
            material = new Material(source) { name = source.name };
            baseEmission = material.GetColor(EmissionColorId);
            var runner = new GameObject(nameof(PathPreviewLook)) { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(runner);
            runner.AddComponent<PathPreviewLook>();
            return material;
        }
    }

    private void Update()
    {
        if (material == null) return;
        float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (2f * Mathf.PI / PulsePeriod));
        material.SetColor(EmissionColorId, baseEmission * Mathf.Lerp(MinGlow, 1f, wave));
    }
}
