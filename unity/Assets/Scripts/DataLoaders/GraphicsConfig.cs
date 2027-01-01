using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public enum GraphicsQuality { Low, Standard, High }

/// <summary>
/// 描画だけに使う設定。Tauri の設定画面から IPC (`graphics:set`) で受け取った値を適用して graphics_settings.json にも保存し、
/// 起動時や観察専用モード(--viewer)でも AppRoot で読み込む。
/// 画質を切り替えても各機能のスイッチと距離倍率は保持する。
/// </summary>
public static class GraphicsConfig
{
    public static GraphicsQuality Quality = GraphicsQuality.Standard;
    public static bool RedBlueIndicators { get; private set; }

    // 木の詳細距離(m)、太陽の影の解像度(px)、窓の反射の解像度(px)・更新間隔(秒)・複数フレームへの分散。
    private static (float trees, int shadows, (int resolution, float interval, bool spreadFaces) windows) Profile => Quality switch
    {
        GraphicsQuality.Low => (50f, 1024, default),
        GraphicsQuality.Standard => (100f, 2048, (256, 1.5f, true)),
        GraphicsQuality.High => (200f, 4096, (512, 0.5f, false)),
        _ => throw new ArgumentOutOfRangeException(nameof(Quality)),
    };

    public static float TreeDetailDistance => Profile.trees;
    public static (int resolution, float interval, bool spreadFaces) WindowReflections => DetailModels ? Profile.windows : default;

    public static bool SunShadows = true;       // Sun shadow maps: four cascades drawing every shadow caster.
    public static bool SoftShadows = true;      // 太陽の影の輪郭をぼかす。
    public static bool PropShadows = true;      // Tree and prop shadows within the shadow distance.
    public static bool Grass = true;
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
    public static bool CarYielding = true;        // Cars and buses near the camera wait for each other at junctions and narrow stretches.
    public static bool Pedestrians = true;        // Pedestrians, including people at stations and stops.
    private static bool signText = true;
    public static bool SignText
    {
        get => signText;
        set
        {
            if (signText == value) return;
            signText = value;
            if (value) FacilityNameplate.EnableText();
            else { SignBoards.Clear(); FacilityNameplate.Clear(); }
        }
    }

    /// <summary>Advanced by ApplyDistances when a value deciding drawing LOD changed. LOD workers that wait for camera movement also reevaluate when it changes.</summary>
    public static int DistanceVersion { get; private set; }
    public static event Action DistancesChanged;

    private const string FILE_NAME = "graphics_settings.json";
    private const int MsaaSamples = 4;
    private const float StreetShadowDistance = 250f;

    private static readonly Dictionary<ScriptableRendererFeature, bool> originalAmbientOcclusion = new Dictionary<ScriptableRendererFeature, bool>();
    private static readonly Dictionary<UniversalRenderPipelineAsset, int> originalMsaa = new Dictionary<UniversalRenderPipelineAsset, int>();
    private static readonly Dictionary<UniversalRenderPipelineAsset, int> originalShadowResolution = new Dictionary<UniversalRenderPipelineAsset, int>();
    private static readonly Dictionary<UniversalRenderPipelineAsset, float> originalShadowDistance = new Dictionary<UniversalRenderPipelineAsset, float>();
    private static float? originalLodBias;

    /// <summary>
    /// Saved form of the switches. Fields start from the current values, so keys missing from the file keep them.
    /// </summary>
    private sealed class Snapshot
    {
        public GraphicsQuality Quality = GraphicsConfig.Quality;
        public bool SunShadows = GraphicsConfig.SunShadows;
        public bool SoftShadows = GraphicsConfig.SoftShadows;
        public bool PropShadows = GraphicsConfig.PropShadows;
        public bool Grass = GraphicsConfig.Grass;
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
        public bool CarYielding = GraphicsConfig.CarYielding;
        public bool Pedestrians = GraphicsConfig.Pedestrians;
        public bool SignText = GraphicsConfig.SignText;
        public bool RedBlueIndicators = GraphicsConfig.RedBlueIndicators;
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
            Quality = Enum.IsDefined(typeof(GraphicsQuality), saved.Quality) ? saved.Quality : GraphicsQuality.Standard;
            SunShadows = saved.SunShadows;
            SoftShadows = saved.SoftShadows;
            PropShadows = saved.PropShadows;
            Grass = saved.Grass;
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
            CarYielding = saved.CarYielding;
            Pedestrians = saved.Pedestrians;
            SignText = saved.SignText;
            RedBlueIndicators = saved.RedBlueIndicators;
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

    /// <summary>Apply graphics settings sent from Tauri (`graphics:set`), refresh Unity rendering, and persist for viewer launches.</summary>
    public static void ApplyPayload(Dictionary<string, object> payload)
    {
        if (payload == null) return;

        if (payload.TryGetValue("quality", out var qObj) && qObj != null
            && Enum.TryParse(qObj.ToString(), true, out GraphicsQuality parsed)
            && Enum.IsDefined(typeof(GraphicsQuality), parsed))
        {
            Quality = parsed;
        }

        SunShadows = ReadBool(payload, "sun_shadows", SunShadows);
        SoftShadows = ReadBool(payload, "soft_shadows", SoftShadows);
        PropShadows = ReadBool(payload, "prop_shadows", PropShadows);
        Grass = ReadBool(payload, "grass", Grass);
        AmbientOcclusion = ReadBool(payload, "ambient_occlusion", AmbientOcclusion);
        Smaa = ReadBool(payload, "smaa", Smaa);
        Msaa = ReadBool(payload, "msaa", Msaa);
        MotionBlur = ReadBool(payload, "motion_blur", MotionBlur);
        CloseModels = ReadBool(payload, "close_models", CloseModels);
        DetailModels = ReadBool(payload, "detail_models", DetailModels);
        BuildingAnimations = ReadBool(payload, "building_animations", BuildingAnimations);
        BuildingFade = ReadBool(payload, "building_fade", BuildingFade);
        Vehicles = ReadBool(payload, "vehicles", Vehicles);
        CarYielding = ReadBool(payload, "car_yielding", CarYielding);
        Pedestrians = ReadBool(payload, "pedestrians", Pedestrians);
        SignText = ReadBool(payload, "sign_text", SignText);
        bool redBlue = ReadBool(payload, "red_blue_indicators", RedBlueIndicators);
        if (RedBlueIndicators != redBlue)
        {
            RedBlueIndicators = redBlue;
            VisualModeHandler.Instance?.RefreshIndicatorColors();
        }
        PropDistanceScale = Mathf.Clamp(ReadFloat(payload, "prop_distance_scale", PropDistanceScale), 0.25f, 2f);
        FarDistanceScale = Mathf.Clamp(ReadFloat(payload, "far_distance_scale", FarDistanceScale), 0.25f, 2f);

        ApplyAmbientOcclusion();
        ApplyAntiAliasing();
        ApplyQuality();
        Save();
    }

    private static bool ReadBool(Dictionary<string, object> payload, string key, bool fallback)
    {
        if (!payload.TryGetValue(key, out var raw) || raw == null) return fallback;
        if (raw is bool b) return b;
        return bool.TryParse(raw.ToString(), out var parsed) ? parsed : fallback;
    }

    private static float ReadFloat(Dictionary<string, object> payload, string key, float fallback)
    {
        if (!payload.TryGetValue(key, out var raw) || raw == null) return fallback;
        try { return Convert.ToSingle(raw, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return fallback; }
    }

    // パイプラインごとの上限を守り、エディターの再生終了時にアセットの値を戻す。
    public static void ApplyQuality()
    {
        Shader.SetGlobalFloat("_RetainingWallQuality", (int)Quality);
        var asset = UniversalRenderPipeline.asset;
        if (asset != null)
        {
            if (originalShadowResolution.Count == 0) Application.quitting += RestoreShadowResolution;
            if (!originalShadowResolution.ContainsKey(asset)) originalShadowResolution.Add(asset, asset.mainLightShadowmapResolution);
            asset.mainLightShadowmapResolution = Mathf.Min(originalShadowResolution[asset], Profile.shadows);
        }
        ApplyDistances();
    }

    private static void RestoreShadowResolution()
    {
        Application.quitting -= RestoreShadowResolution;
        foreach (var pair in originalShadowResolution)
            if (pair.Key != null) pair.Key.mainLightShadowmapResolution = pair.Value;
        originalShadowResolution.Clear();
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
    /// Draw the sun's shadows less far from street level, where buildings close the view: every caster within the distance is drawn for them whichever way
    /// the camera looks, and the same shadow map gets finer close by. The distance changes gradually up to the lowest height of the overhead camera,
    /// so that going down to the street does not make shadows jump. Restored on quit like the values above. The aerial photo sets its own.
    /// </summary>
    public static void ApplyShadowDistance()
    {
        var asset = UniversalRenderPipeline.asset;
        if (asset == null || AerialPhotoCapture.IsCapturing) return;
        if (!originalShadowDistance.TryGetValue(asset, out float full)) full = asset.shadowDistance;
        float height = LodCamera.Orthographic ? float.PositiveInfinity : LodCamera.Height;
        float distance = Mathf.Lerp(Mathf.Min(StreetShadowDistance, full), full, Mathf.InverseLerp(LodCamera.StreetHeight, CameraController.LowestHeight, height));
        if (asset.shadowDistance == distance) return;
        if (originalShadowDistance.Count == 0) Application.quitting += RestoreShadowDistance;
        originalShadowDistance.TryAdd(asset, full);
        asset.shadowDistance = distance;
    }

    private static void RestoreShadowDistance()
    {
        Application.quitting -= RestoreShadowDistance;
        foreach (var pair in originalShadowDistance)
            if (pair.Key != null) pair.Key.shadowDistance = pair.Value;
        originalShadowDistance.Clear();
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
        // 地表の森も、立体の木が非表示になる距離までに切り替えを終える。
        Shader.SetGlobalFloat("_ForestModelDistance", DrawLodConfig.PropHiddenEnterDistance);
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
