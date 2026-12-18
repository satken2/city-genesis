using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Player graphics settings: on/off switches for costly rendering features and visual effects, and multipliers on render distances.
/// Everything here changes only what is drawn. The city's results come from the core, so no combination of these values changes them.
/// Defaults keep full quality and the standard distances.
/// GraphicsSettingsPanel writes these values and saves them to graphics_settings.json in the user directory; AppRoot loads them at startup.
/// Values without an Apply method are read where they apply.
/// </summary>
public static class GraphicsConfig
{
    public static bool SunShadows = true;       // Sun shadow maps: four cascades drawing every shadow caster.
    public static bool SoftShadows = true;      // 7x7 filtering of sun shadow edges.
    public static bool PropShadows = true;      // Tree and prop shadows within the shadow distance.
    public static bool AmbientOcclusion = true; // SSAO and its depth-normals prepass. Takes effect through ApplyAmbientOcclusion.
    public static bool Smaa = true;             // Post-processing SMAA on the scene camera. Takes effect through ApplyAntiAliasing.
    public static bool Msaa = true;             // 4x MSAA outdoors. Takes effect through ApplyAntiAliasing; InteriorMode forces it on while a room is shown.
    public static bool MotionBlur = true;
    public static float PropDistanceScale = 1f; // Multiplier on the camera distance beyond which props are not drawn. Takes effect through ApplyDistances.
    public static float FarDistanceScale = 1f;  // Multiplier on the distance at which objects switch to far models. Takes effect through ApplyDistances.
    public static bool CloseModels = true;        // Close-up drawing LOD. Takes effect through ApplyDistances.
    public static bool DetailModels = true;       // オフで接写を止め、差し替えに対応する物体を遠景相当の形状で描く。ApplyDistances で反映する。
    public static bool BuildingAnimations = true; // Motion of buildings (BuildingAnimation). Off leaves every animation at rest.
    public static bool BuildingFade = true;       // 建物の入れ替えと後から出る部品を網点で徐々に出す(BuildingPresentation)。オフでは一度に切り替える。
    public static bool Vehicles = true;           // Cars moving on roads and parked along streets.
    public static bool Pedestrians = true;        // Pedestrians, including people at stations and stops.
    public static bool SignText = true;           // District and firm names on placed signs at close range (SignBoards). Off keeps each model's fixed image.

    /// <summary>Advanced by ApplyDistances when a value deciding drawing LOD changed. LOD workers that wait for camera movement also reevaluate when it changes.</summary>
    public static int DistanceVersion { get; private set; }
    public static event Action DistancesChanged;

    private const string FILE_NAME = "graphics_settings.json";
    private const int MsaaSamples = 4;

    private static readonly Dictionary<ScriptableRendererFeature, bool> originalAmbientOcclusion = new Dictionary<ScriptableRendererFeature, bool>();
    private static readonly Dictionary<UniversalRenderPipelineAsset, int> originalMsaa = new Dictionary<UniversalRenderPipelineAsset, int>();
    private static float? originalLodBias;

    /// <summary>
    /// Saved form of the switches. Fields start from the current values, so keys missing from the file keep them.
    /// </summary>
    private sealed class Snapshot
    {
        public bool SunShadows = GraphicsConfig.SunShadows;
        public bool SoftShadows = GraphicsConfig.SoftShadows;
        public bool PropShadows = GraphicsConfig.PropShadows;
        public bool AmbientOcclusion = GraphicsConfig.AmbientOcclusion;
        public bool Smaa = GraphicsConfig.Smaa;
        public bool Msaa = GraphicsConfig.Msaa;
        public bool MotionBlur = GraphicsConfig.MotionBlur;
        public float PropDistanceScale = GraphicsConfig.PropDistanceScale;
        public float FarDistanceScale = GraphicsConfig.FarDistanceScale;
        public bool CloseModels = GraphicsConfig.CloseModels;
        public bool DetailModels = GraphicsConfig.DetailModels;
        public bool BuildingAnimations = GraphicsConfig.BuildingAnimations;
        public bool BuildingFade = GraphicsConfig.BuildingFade;
        public bool Vehicles = GraphicsConfig.Vehicles;
        public bool Pedestrians = GraphicsConfig.Pedestrians;
        public bool SignText = GraphicsConfig.SignText;
    }

    /// <summary>
    /// Read the saved switches. Without a user directory (browser build) or a readable file, the defaults stay.
    /// </summary>
    public static void Load()
    {
        if (UserDataDir.Root == null) return;
        string path = Path.Combine(UserDataDir.Root, FILE_NAME);
        if (!File.Exists(path)) return;
        try
        {
            var saved = JsonConvert.DeserializeObject<Snapshot>(File.ReadAllText(path));
            if (saved == null) return;
            SunShadows = saved.SunShadows;
            SoftShadows = saved.SoftShadows;
            PropShadows = saved.PropShadows;
            AmbientOcclusion = saved.AmbientOcclusion;
            Smaa = saved.Smaa;
            Msaa = saved.Msaa;
            MotionBlur = saved.MotionBlur;
            PropDistanceScale = saved.PropDistanceScale;
            FarDistanceScale = saved.FarDistanceScale;
            CloseModels = saved.CloseModels;
            DetailModels = saved.DetailModels;
            BuildingAnimations = saved.BuildingAnimations;
            BuildingFade = saved.BuildingFade;
            Vehicles = saved.Vehicles;
            Pedestrians = saved.Pedestrians;
            SignText = saved.SignText;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
        {
            Debug.LogWarning($"GraphicsConfig: {path} を読めません。既定のグラフィック設定で描きます: {e.Message}");
        }
    }

    public static void Save()
    {
        if (UserDataDir.Root == null) return;
        string path = Path.Combine(UserDataDir.Root, FILE_NAME);
        try
        {
            Directory.CreateDirectory(UserDataDir.Root);
            File.WriteAllText(path, JsonConvert.SerializeObject(new Snapshot(), Formatting.Indented));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Debug.LogWarning($"GraphicsConfig: {path} に保存できません: {e.Message}");
        }
    }

    /// <summary>
    /// Reflect AmbientOcclusion in the active pipeline's SSAO features. Feature state is serialized in the renderer asset,
    /// so restore it on quit; otherwise an Editor play session would leave the asset rewritten.
    /// </summary>
    public static void ApplyAmbientOcclusion()
    {
        var asset = UniversalRenderPipeline.asset;
        if (asset == null) return;
        foreach (var data in asset.rendererDataList)
        {
            if (data == null) continue;
            foreach (var feature in data.rendererFeatures)
            {
                if (feature is not ScreenSpaceAmbientOcclusion || feature.isActive == AmbientOcclusion) continue;
                if (originalAmbientOcclusion.Count == 0) Application.quitting += RestoreAmbientOcclusion;
                if (!originalAmbientOcclusion.ContainsKey(feature)) originalAmbientOcclusion.Add(feature, feature.isActive);
                feature.SetActive(AmbientOcclusion);
            }
        }
    }

    /// <summary>
    /// Reflect MSAA on the active pipeline asset and SMAA on the active scene cameras.
    /// MSAA is automatically enabled while an interior room is shown; outdoors it follows <see cref="Msaa"/>.
    /// Restore pipeline MSAA on quit so an Editor play session does not leave the URP asset rewritten.
    /// </summary>
    public static void ApplyAntiAliasing()
    {
        var asset = UniversalRenderPipeline.asset;
        if (asset != null)
        {
            int targetMsaa = (InteriorMode.IsShowingRoom || Msaa) ? MsaaSamples : 1;
            if (asset.msaaSampleCount != targetMsaa)
            {
                if (originalMsaa.Count == 0) Application.quitting += RestoreAntiAliasing;
                if (!originalMsaa.ContainsKey(asset)) originalMsaa.Add(asset, asset.msaaSampleCount);
                asset.msaaSampleCount = targetMsaa;
            }
        }

        ApplyCameraAntiAliasing(ResolveMainCamera());
        ApplyCameraAntiAliasing(InteriorMode.IsolatedCamera);
    }

    /// <summary>Reflect <see cref="Smaa"/> on a single camera (such as a newly created isolated interior camera).</summary>
    public static void ApplyCameraAntiAliasing(Camera camera)
    {
        if (camera == null) return;
        var data = camera.GetUniversalAdditionalCameraData();
        if (data == null) return;
        data.antialiasing = Smaa ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : AntialiasingMode.None;
        data.antialiasingQuality = AntialiasingQuality.High;
    }

    private static Camera ResolveMainCamera()
    {
        if (Camera.main != null) return Camera.main;
        return CameraController.Instance != null ? CameraController.Instance.GetComponent<Camera>() : null;
    }

    /// <summary>
    /// Reflect the values deciding drawing LOD. DrawLodConfig and DrawLodEvaluator read them directly; LODGroups switch through QualitySettings.lodBias,
    /// so scale the quality level's own bias by FarDistanceScale. Restore the bias on quit so an Editor play session does not leave the project's quality settings rewritten.
    /// </summary>
    public static void ApplyDistances()
    {
        DistanceVersion++;
        if (originalLodBias == null)
        {
            originalLodBias = QualitySettings.lodBias;
            Application.quitting += RestoreLodBias;
        }
        QualitySettings.lodBias = originalLodBias.Value * FarDistanceScale;
        DistancesChanged?.Invoke();
    }

    private static void RestoreLodBias()
    {
        Application.quitting -= RestoreLodBias;
        if (originalLodBias != null) QualitySettings.lodBias = originalLodBias.Value;
        originalLodBias = null;
    }

    private static void RestoreAmbientOcclusion()
    {
        Application.quitting -= RestoreAmbientOcclusion;
        foreach (var pair in originalAmbientOcclusion)
            if (pair.Key != null) pair.Key.SetActive(pair.Value);
        originalAmbientOcclusion.Clear();
    }

    private static void RestoreAntiAliasing()
    {
        Application.quitting -= RestoreAntiAliasing;
        foreach (var pair in originalMsaa)
            if (pair.Key != null) pair.Key.msaaSampleCount = pair.Value;
        originalMsaa.Clear();
    }
}
