using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 空の暗さを星空・窓・街灯・前照灯で共有する。パスのガラスと旅客機の客室窓は描画用の材質で発光を調整する。
/// </summary>
public static class NightLights
{
    private static readonly Color WindowLight = new Color(1f, 0.8f, 0.55f);
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    private static readonly int LevelId = Shader.PropertyToID("_NightLightLevel");
    private static readonly HashSet<Material> lights = new();
    public static float Level { get; private set; }

    // 都市やプレビューで共有する原本は変更しない。
    public static void Adopt(Material copy, Material source)
    {
        if (copy == null || !IsWindow(source)) return;
        if (!copy.HasProperty(EmissionColorId) || !copy.shader.keywordSpace.FindKeyword("_EMISSION").isValid) return;
        copy.SetTexture(EmissionMapId, Texture2D.whiteTexture);
        copy.EnableKeyword("_EMISSION");
        copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        lights.Add(copy);
        Apply(copy);
    }

    /// <summary>Lights from 0 (day) to 1 (night). Changes below 1/256 are skipped.</summary>
    public static void SetLevel(float value)
    {
        float next = Mathf.Round(Mathf.Clamp01(value) * 256f) / 256f;
        if (next == Level) return;
        Level = next;
        Shader.SetGlobalFloat(LevelId, next);
        lights.RemoveWhere(material => material == null);
        foreach (var material in lights) Apply(material);
    }

    internal static bool IsWindow(Material source) =>
        source != null && (source.name.Contains("WINDOW") || source.name.Contains("GLASS"));

    /// <remarks>_EmissionColor is an [HDR] property: SetColor passes it to the shader as linear without conversion.</remarks>
    private static void Apply(Material material)
    {
        material.SetColor(EmissionColorId, WindowLight * Level);
        HoverMaterials.Refresh(material);
        PreviewLook.RefreshTint(material);
    }
}
