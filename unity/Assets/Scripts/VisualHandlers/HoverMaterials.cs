using System.Collections.Generic;
using UnityEngine;

/// <summary>ホバー用の材質を元材質ごとに共有し、テクスチャ・陰影・道路の白線を保つ。</summary>
public static class HoverMaterials
{
    private static readonly Color Tint = new Color(1.25f, 1.25f, 1.25f, 1f);
    private static readonly Color Emission = new Color(.1f, .1f, .1f, 0f);
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    private static readonly int LegacyColor = Shader.PropertyToID("_Color");
    private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    private static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");
    private static readonly Dictionary<Material, Material> materials = new Dictionary<Material, Material>();

    static HoverMaterials()
    {
        AssetPackStore.CityChanging += Clear;
        Application.quitting += Clear;
    }

    public static Material Get(Material source)
    {
        if (source == null) return null;
        if (materials.TryGetValue(source, out var material) && material != null) return material;
        material = new Material(source) { name = source.name + " (Hover)", hideFlags = HideFlags.DontSave };
        ApplyTint(source, material, Tint, Emission);
        materials[source] = material;
        return material;
    }

    /// <summary>通常の外観を保つ元材質とホバー版を、判定のために複製を作らずに識別する。</summary>
    internal static bool IsOriginalOrHover(Material source, Material current) =>
        source != null && (current == source || (materials.TryGetValue(source, out var hover) && hover != null && current == hover));

    /// <summary>
    /// 元材質の値を実行中に変えたときに、作成済みのホバー材質へ写し直す(都市の市旗・紋章の画像の差し替えなど)。
    /// 同じ実体を更新するので、ホバー中の描画物にもそのまま反映される。
    /// </summary>
    public static void Refresh(Material source)
    {
        if (source == null || !materials.TryGetValue(source, out var material) || material == null) return;
        material.CopyPropertiesFromMaterial(source);
        ApplyTint(source, material, Tint, Emission);
    }

    internal static void ApplyTint(Material source, Material material, Color tint, Color emission)
    {
        int colorProperty = source.HasProperty(BaseColor) ? BaseColor : LegacyColor;
        if (source.HasProperty(colorProperty))
        {
            Color color = source.GetColor(colorProperty);
            material.SetColor(colorProperty, color * tint);
        }
        if (source.HasProperty(EmissionColor) && source.shader.keywordSpace.FindKeyword("_EMISSION").isValid)
        {
            // 既存の発光模様を残し、発光のない材質は全面に弱い光を足す。
            bool emissive = source.IsKeywordEnabled("_EMISSION");
            material.SetColor(EmissionColor, (emissive ? source.GetColor(EmissionColor) : Color.black) + emission);
            if (!emissive && source.HasProperty(EmissionMap)) material.SetTexture(EmissionMap, Texture2D.whiteTexture);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
    }

    internal static void Release(Material source)
    {
        if (source != null && materials.Remove(source, out var material) && material != null)
            Object.Destroy(material);
    }

    public static void Clear()
    {
        foreach (var material in materials.Values) if (material != null) Object.Destroy(material);
        materials.Clear();
    }
}
