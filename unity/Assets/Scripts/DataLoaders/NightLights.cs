using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 空の暗さを星空・窓・街灯・前照灯で共有する。パスのガラスと旅客機の客室窓は描画用の材質で発光を調整する。
/// </summary>
public static class NightLights
{
    private static readonly Color WindowLight = new Color(1f, 0.8f, 0.55f);
    // 青い反射を描いたガラスは、その濃淡を残しながら室内の電球色に寄せる。係数はリニア空間。
    private static readonly Color CurtainLight = new Color(11f, 3.1f, 1.12f);
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    private static readonly int LevelId = Shader.PropertyToID("_NightLightLevel");
    private static readonly HashSet<Material> lights = new();
    public static float Level { get; private set; }

    // 都市やプレビューで共有する原本は変更しない。
    public static void Adopt(Material copy, Material source)
    {
        if (copy == null || source == null || (!IsWindow(source) && source.name != "MAT_COVE_LIGHT")) return;
        Illuminate(copy, source.name == "MAT_GLASS_CURTAIN" && source.mainTexture != null
            ? source.mainTexture : Texture2D.whiteTexture);
    }

    // 駅名板は地色と文字の明暗を保つ。表示名の切替時には発光にも同じ絵柄を渡す。
    internal static void Illuminate(Material copy, Texture image)
    {
        if (!copy.HasProperty(EmissionColorId) || !copy.shader.keywordSpace.FindKeyword("_EMISSION").isValid) return;
        copy.SetTexture(EmissionMapId, image);
        copy.EnableKeyword("_EMISSION");
        copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        lights.Add(copy);
        Apply(copy);
    }

    internal static void Forget(Material copy) => lights.Remove(copy);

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
        var tint = material.name == "MAT_GLASS_CURTAIN" && material.mainTexture != null ? CurtainLight : WindowLight;
        material.SetColor(EmissionColorId, tint * Level);
        HoverMaterials.Refresh(material);
        PreviewLook.RefreshTint(material);
    }
}
