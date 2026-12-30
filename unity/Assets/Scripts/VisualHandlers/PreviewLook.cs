using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Look of construction previews (path placement and rebuilds, building construction). Each source material gets one
/// shared copy brightened with a warm tint that keeps its shader, textures, and colors, and the copies' emission pulses.
/// Only the simple input-time bands, which have no materials of their own, use a single-color material.
/// </summary>
public class PreviewLook : MonoBehaviour
{
    // 照明用のビットは残し、街の減彩後に元の色を戻すプレビューだけを識別する。
    internal const uint PreviewLayer = 1u << 2;
    internal static void MarkPreview(Renderer renderer) => renderer.renderingLayerMask |= PreviewLayer;

    private const float PulsePeriod = 1.6f;
    private const float MinGlow = 0.35f;

    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private static readonly Color Tint = new Color(1.45f, 1.38f, 1.10f, 1f);
    private static readonly Color Glow = new Color(.055f, .045f, .006f, 0f);
    private static readonly Dictionary<Material, Material> tinted = new Dictionary<Material, Material>();
    // Materials whose emission pulses, with their emission at the peak of the pulse.
    private static readonly Dictionary<Material, Color> peakEmissions = new Dictionary<Material, Color>();
    private static Material bandMaterial;
    private static PreviewLook runner;

    static PreviewLook()
    {
        AssetPackStore.CityChanging += ClearTints;
        Application.quitting += ClearTints;
    }

    /// <summary>Brightened, glowing copy of a source material. The warm tint is mild enough to keep lane markings and material differences visible.</summary>
    public static Material GetTint(Material source)
    {
        if (source == null) return null;
        if (tinted.TryGetValue(source, out Material copy) && copy != null) return copy;
        copy = new Material(source) { name = source.name + " (Preview)", hideFlags = HideFlags.DontSave };
        ApplyTint(source, copy);
        tinted[source] = copy;
        return copy;
    }

    /// <summary>Replaces every material slot of the renderer with the copy of its own material.</summary>
    public static void ApplyTo(Renderer renderer)
    {
        MarkPreview(renderer);
        Material[] materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++) materials[i] = GetTint(materials[i]);
        renderer.sharedMaterials = materials;
    }

    internal static void RefreshTint(Material source)
    {
        if (!tinted.TryGetValue(source, out Material copy) || copy == null) return;
        copy.CopyPropertiesFromMaterial(source);
        ApplyTint(source, copy);
    }

    private static void ApplyTint(Material source, Material copy)
    {
        HoverMaterials.ApplyTint(source, copy, Tint, Glow);
        Pulse(copy);
    }

    /// <summary>Single-color material for the simple input-time bands, which have no materials of their own.</summary>
    public static Material BandMaterial
    {
        get
        {
            if (bandMaterial != null) return bandMaterial;
            Material source = Resources.Load<Material>("PathPreviewMaterial");
            if (source == null) return null;
            bandMaterial = new Material(source) { name = source.name };
            Pulse(bandMaterial);
            return bandMaterial;
        }
    }

    private static void Pulse(Material material)
    {
        if (!material.HasProperty(EmissionColorId)) return;
        peakEmissions[material] = material.GetColor(EmissionColorId);
        if (runner != null) return;
        var host = new GameObject(nameof(PreviewLook)) { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(host);
        runner = host.AddComponent<PreviewLook>();
    }

    private static void ClearTints()
    {
        foreach (Material copy in tinted.Values)
        {
            if (copy == null) continue;
            peakEmissions.Remove(copy);
            Destroy(copy);
        }
        tinted.Clear();
    }

    private void Update()
    {
        float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (2f * Mathf.PI / PulsePeriod));
        float glow = Mathf.Lerp(MinGlow, 1f, wave);
        foreach (KeyValuePair<Material, Color> pair in peakEmissions)
        {
            if (pair.Key != null) pair.Key.SetColor(EmissionColorId, pair.Value * glow);
        }
    }
}
