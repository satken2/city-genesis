using UnityEngine;

/// <summary>
/// Look shared by every road construction preview (placement and rebuild): bright yellow whose glow pulses.
/// All previews use one runtime copy of Resources/PathPreviewMaterial, so the pulse runs once per frame here
/// and the asset itself is never modified. Kept apart from the shavable-parcel yellow by its brightness and glow.
/// </summary>
public class PathPreviewLook : MonoBehaviour
{
    private const float PulsePeriod = 1.6f;
    private const float MinGlow = 0.35f;

    private static Material material;
    private static Color baseEmission;
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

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
