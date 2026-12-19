using System;
using UnityEngine;

/// <summary>
/// Ground appearance profiles for each ground cover type (Constants.GROUND_COVER_*).
/// TerrainManager selects the profile matching city ground_cover (GET /api/v1/city)
/// and passes identical values to terrain tiles, overview terrain, and outside-city background materials (shader: TerrainSurfaceAppearance.hlsl).
/// Adjust in Resources/Terrain/GroundCoverPalette.asset; if the asset or type is missing,
/// render with <see cref="GroundCoverProfile.CreateDefaults"/> values.
/// </summary>
[CreateAssetMenu(fileName = "GroundCoverPalette", menuName = "City Genesis/Ground Cover Palette")]
public class GroundCoverPalette : ScriptableObject
{
    public const string ResourcePath = "Terrain/GroundCoverPalette";

    /// <summary>Notification when Inspector values change, used to update terrain materials immediately during Play.</summary>
    public static event Action Changed;

    public GroundCoverProfile[] profiles = GroundCoverProfile.CreateDefaults();

    /// <summary>Profile for the specified type, or null if absent.</summary>
    public GroundCoverProfile Find(int groundCover)
    {
        if (profiles == null) return null;
        foreach (GroundCoverProfile profile in profiles)
        {
            if (profile != null && profile.groundCover == groundCover) return profile;
        }
        return null;
    }

    private void Reset()
    {
        profiles = GroundCoverProfile.CreateDefaults();
    }

    private void OnValidate()
    {
        Changed?.Invoke();
    }
}

/// <summary>
/// Appearance for one ground cover type. Colors use gamma-space values as in the Inspector; Material.SetColor converts them to linear.
/// Includes both pre-lighting surface properties (textures, procedural colors, relief, rock) and post-lighting overlays (large-scale shading and color correction).
/// </summary>
[Serializable]
public class GroundCoverProfile
{
    [Tooltip("地表種別(Constants.GROUND_COVER_*)")]
    public int groundCover = Constants.GROUND_COVER_GRASSLAND;
    public bool HasGrass => groundCover == Constants.GROUND_COVER_GRASSLAND ||
        groundCover == Constants.GROUND_COVER_LUSH || groundCover == Constants.GROUND_COVER_SEMI_ARID;

    [Header("Ground Texture")]
    [Tooltip("Resources 基準の地面テクスチャのパス。見つからなければ下地色Aの単色で描く")]
    public string textureResource = "";
    [Tooltip("テクスチャ1枚が覆う大きさ(m)")]
    public Vector2 textureTileSize = new Vector2(10f, 10f);
    [Tooltip("テクスチャの色をそのまま混ぜる割合。0 なら色を持ち込まず、明るさの濃淡だけを下地色へ掛ける")]
    [Range(0f, 1f)] public float textureColorWeight = 1f;
    [Tooltip("テクスチャの平均輝度(リニア)。濃淡を掛けるときの基準で、これより明るい画素が下地色を明るくする")]
    public float textureLuminance = 0.25f;
    [Tooltip("濃淡を掛けるときの強調倍率。砂のように色の差が小さいテクスチャで上げる")]
    public float textureContrast = 1f;
    [Tooltip("地面のスムースネス")]
    [Range(0f, 1f)] public float smoothness = 0.15f;

    [Header("Procedural Ground")]
    [Tooltip("手続きの下地色とテクスチャの混合率。1 でテクスチャの寄与が無くなる")]
    [Range(0f, 1f)] public float proceduralBlend = 0.85f;
    [Tooltip("下地色AとBを切り替える大きなパッチの周期(m)")]
    public float proceduralScale = 40f;
    [Tooltip("下地色A(ベース)")]
    public Color groundColorA = Color.white;
    [Tooltip("下地色B(大きなパッチ)")]
    public Color groundColorB = Color.white;
    [Tooltip("下地色C(細かい斑)")]
    public Color groundColorC = Color.white;

    [Header("Surface Relief")]
    [Tooltip("平地の細かい凹凸の法線の強度")]
    [Range(0f, 1f)] public float detailNormalStrength = 0.25f;
    [Tooltip("風紋(一方向に並ぶ細かい波)の法線の強度。0 で無効。カメラから約90mより遠くでは描かない")]
    [Range(0f, 1f)] public float rippleStrength = 0f;
    [Tooltip("風紋の波長(m)")]
    public float rippleWavelength = 0.6f;

    [Header("Macro Variation (after lighting)")]
    [Range(0f, 0.5f)] public float macroVariationStrength = 0.12f;
    public Color macroVariationTint = Color.white;

    [Header("Color Grade (after lighting)")]
    [Range(0f, 1f)] public float colorGradeStrength = 0.2f;
    [Tooltip("低地のティント(乗算。1付近で明度を保つ)")]
    public Color lowColor = Color.white;
    [Tooltip("高地のティント")]
    public Color highColor = Color.white;
    [Tooltip("急斜面のティント")]
    public Color slopeColor = Color.white;

    [Header("Rock And Shore")]
    [Tooltip("崖・波打ち際の岩の色に掛ける色。白で岩テクスチャのまま")]
    [ColorUsage(false, true)] public Color rockTint = Color.white;
    [Tooltip("岩が混ざり始める斜面の角度(度)")]
    [Range(0f, 90f)] public float rockStartAngle = 56.633f;
    [Tooltip("完全に岩になる斜面の角度(度)")]
    [Range(0f, 90f)] public float rockFullAngle = 68.284f;
    [Tooltip("沿岸の低地(砂浜・海底)の砂の平均の色。砂テクスチャの濃淡を掛けて描く")]
    public Color shoreSandColor = new Color(0.80f, 0.72f, 0.56f, 1f);
    [Tooltip("沿岸の低地で砂浜に岩が混ざり始める斜面の角度(度)")]
    [Range(0f, 90f)] public float shoreRockStartAngle = 10f;
    [Tooltip("沿岸の低地が完全に岩になる斜面の角度(度)")]
    [Range(0f, 90f)] public float shoreRockFullAngle = 20f;

    private static readonly int MacroVariationStrengthId = Shader.PropertyToID("_TerrainMacroVariationStrength");
    private static readonly int MacroVariationTintId = Shader.PropertyToID("_TerrainMacroVariationTint");
    private static readonly int ColorGradeStrengthId = Shader.PropertyToID("_TerrainColorGradeStrength");
    private static readonly int LowColorId = Shader.PropertyToID("_TerrainLowColor");
    private static readonly int HighColorId = Shader.PropertyToID("_TerrainHighColor");
    private static readonly int SlopeColorId = Shader.PropertyToID("_TerrainSlopeColor");
    private static readonly int DetailNormalStrengthId = Shader.PropertyToID("_TerrainDetailNormalStrength");
    private static readonly int RippleStrengthId = Shader.PropertyToID("_GroundRippleStrength");
    private static readonly int RippleWavelengthId = Shader.PropertyToID("_GroundRippleWavelength");
    private static readonly int ProceduralBlendId = Shader.PropertyToID("_ProceduralGroundBlend");
    private static readonly int ProceduralScaleId = Shader.PropertyToID("_ProceduralGroundScale");
    private static readonly int GroundColorAId = Shader.PropertyToID("_TerrainGroundColorA");
    private static readonly int GroundColorBId = Shader.PropertyToID("_TerrainGroundColorB");
    private static readonly int GroundColorCId = Shader.PropertyToID("_TerrainGroundColorC");
    private static readonly int TextureColorWeightId = Shader.PropertyToID("_GroundTextureColorWeight");
    private static readonly int TextureLuminanceId = Shader.PropertyToID("_GroundTextureLuminance");
    private static readonly int TextureContrastId = Shader.PropertyToID("_GroundTextureContrast");
    private static readonly int RockTintId = Shader.PropertyToID("_CliffRockTint");
    private static readonly int RockSlopeThresholdId = Shader.PropertyToID("_CliffSlopeThreshold");
    private static readonly int RockSlopeBlendId = Shader.PropertyToID("_CliffSlopeBlend");
    private static readonly int ShoreSandColorId = Shader.PropertyToID("_ShoreSandColor");
    private static readonly int ShoreRockSlopeThresholdId = Shader.PropertyToID("_ShoreRockSlopeThreshold");
    private static readonly int ShoreRockSlopeBlendId = Shader.PropertyToID("_ShoreRockSlopeBlend");

    /// <summary>
    /// Set type-specific values on terrain shader materials
    /// (Custom/DepthOffsetTerrainLit and Custom/DepthOffsetSimpleLitFar). TerrainLayer controls ground textures and smoothness
    /// (_BaseMap/_Smoothness for Far), so callers set these. Shared by TerrainManager and Tests/TerrainAppearance.
    /// </summary>
    public void ApplyTo(Material material)
    {
        material.SetFloat(MacroVariationStrengthId, macroVariationStrength);
        material.SetColor(MacroVariationTintId, macroVariationTint);
        material.SetFloat(ColorGradeStrengthId, colorGradeStrength);
        material.SetColor(LowColorId, lowColor);
        material.SetColor(HighColorId, highColor);
        material.SetColor(SlopeColorId, slopeColor);
        material.SetFloat(DetailNormalStrengthId, detailNormalStrength);
        material.SetFloat(RippleStrengthId, rippleStrength);
        material.SetFloat(RippleWavelengthId, Mathf.Max(0.05f, rippleWavelength));
        material.SetFloat(ProceduralBlendId, proceduralBlend);
        material.SetFloat(ProceduralScaleId, Mathf.Max(1f, proceduralScale));
        material.SetColor(GroundColorAId, groundColorA);
        material.SetColor(GroundColorBId, groundColorB);
        material.SetColor(GroundColorCId, groundColorC);
        material.SetFloat(TextureColorWeightId, textureColorWeight);
        material.SetFloat(TextureLuminanceId, Mathf.Max(0.001f, textureLuminance));
        material.SetFloat(TextureContrastId, textureContrast);
        material.SetColor(RockTintId, rockTint);
        float rockStart = SlopeOfAngle(rockStartAngle);
        material.SetFloat(RockSlopeThresholdId, rockStart);
        material.SetFloat(RockSlopeBlendId, SlopeOfAngle(rockFullAngle) - rockStart);
        material.SetColor(ShoreSandColorId, shoreSandColor);
        float shoreRockStart = SlopeOfAngle(shoreRockStartAngle);
        material.SetFloat(ShoreRockSlopeThresholdId, shoreRockStart);
        material.SetFloat(ShoreRockSlopeBlendId, SlopeOfAngle(shoreRockFullAngle) - shoreRockStart);
    }

    /// <summary>The shader measures slope as 1 - normalWS.y, so convert angles to that measure.</summary>
    private static float SlopeOfAngle(float degrees)
    {
        return 1f - Mathf.Cos(degrees * Mathf.Deg2Rad);
    }

    /// <summary>
    /// Defaults for all ground cover types. Grassland uses the values already tuned in the scene (GameScene.unity), preserving its prior appearance.
    /// The other types start from brightness values compatible with the same lighting and tone mapping, intended for refinement in the running game.
    /// </summary>
    public static GroundCoverProfile[] CreateDefaults()
    {
        const string grassTexture = "grass-2500-mm-architextures";
        const string sandTexture = "Textures/ground-sand-albedo";
        const string dryGrassTexture = "Textures/ground-dry-grass-albedo";
        const string gridTexture = "Textures/ground-grid-albedo";
        return new[]
        {
            new GroundCoverProfile
            {
                groundCover = Constants.GROUND_COVER_GRASSLAND,
                textureResource = grassTexture, textureTileSize = new Vector2(10f, 10f),
                textureColorWeight = 1f, textureLuminance = 0.264f, textureContrast = 1f, smoothness = 0.15f,
                proceduralBlend = 0.84957576f, proceduralScale = 40f,
                groundColorA = new Color(0.20203808f, 0.3301887f, 0.03893734f),
                groundColorB = new Color(0.15074529f, 0.26415092f, 0.051085785f),
                groundColorC = new Color(0.3477889f, 0.4056604f, 0.109069064f),
                detailNormalStrength = 0.25f, rippleStrength = 0f, rippleWavelength = 0.6f,
                macroVariationStrength = 0.28f, macroVariationTint = new Color(0.45633167f, 0.5754717f, 0.33388218f),
                colorGradeStrength = 0.22f,
                lowColor = new Color(0.3660866f, 0.49056602f, 0.26148093f),
                highColor = new Color(0.90f, 0.92f, 0.98f),
                slopeColor = new Color(0.55f, 0.40f, 0.25f),
                rockTint = Color.white, shoreSandColor = new Color(0.80f, 0.72f, 0.56f),
                rockStartAngle = 56.633f, rockFullAngle = 68.284f, shoreRockStartAngle = 10f, shoreRockFullAngle = 20f,
            },
            new GroundCoverProfile
            {
                groundCover = Constants.GROUND_COVER_DESERT,
                textureResource = sandTexture, textureTileSize = new Vector2(10f, 10f),
                textureColorWeight = 0f, textureLuminance = 0.244f, textureContrast = 3f, smoothness = 0.10f,
                proceduralBlend = 0.75f, proceduralScale = 60f,
                groundColorA = new Color(0.66f, 0.51f, 0.31f),
                groundColorB = new Color(0.57f, 0.41f, 0.25f),
                groundColorC = new Color(0.76f, 0.63f, 0.44f),
                detailNormalStrength = 0.12f, rippleStrength = 0.35f, rippleWavelength = 0.6f,
                macroVariationStrength = 0.18f, macroVariationTint = new Color(1.00f, 0.88f, 0.72f),
                colorGradeStrength = 0.15f,
                lowColor = new Color(1.00f, 0.95f, 0.88f),
                highColor = new Color(0.96f, 0.92f, 0.88f),
                slopeColor = new Color(0.86f, 0.66f, 0.50f),
                rockTint = new Color(1.12f, 0.92f, 0.74f), shoreSandColor = new Color(0.78f, 0.68f, 0.50f),
                rockStartAngle = 56.633f, rockFullAngle = 68.284f, shoreRockStartAngle = 56.633f, shoreRockFullAngle = 68.284f, // Dry coasts stay sandy up to cliff angles
            },
            new GroundCoverProfile
            {
                groundCover = Constants.GROUND_COVER_LUSH,
                textureResource = grassTexture, textureTileSize = new Vector2(10f, 10f),
                textureColorWeight = 1f, textureLuminance = 0.264f, textureContrast = 1f, smoothness = 0.12f,
                proceduralBlend = 0.85f, proceduralScale = 30f,
                groundColorA = new Color(0.09f, 0.22f, 0.05f),
                groundColorB = new Color(0.06f, 0.16f, 0.05f),
                groundColorC = new Color(0.16f, 0.30f, 0.08f),
                detailNormalStrength = 0.35f, rippleStrength = 0f, rippleWavelength = 0.6f,
                macroVariationStrength = 0.25f, macroVariationTint = new Color(0.40f, 0.62f, 0.40f),
                colorGradeStrength = 0.22f,
                lowColor = new Color(0.34f, 0.50f, 0.32f),
                highColor = new Color(0.86f, 0.92f, 0.96f),
                slopeColor = new Color(0.50f, 0.42f, 0.30f),
                rockTint = new Color(0.86f, 0.94f, 0.82f), shoreSandColor = new Color(0.80f, 0.72f, 0.56f),
                rockStartAngle = 56.633f, rockFullAngle = 68.284f, shoreRockStartAngle = 10f, shoreRockFullAngle = 20f,
            },
            new GroundCoverProfile
            {
                groundCover = Constants.GROUND_COVER_SNOW,
                textureResource = sandTexture, textureTileSize = new Vector2(16f, 16f),
                textureColorWeight = 0f, textureLuminance = 0.244f, textureContrast = 1.5f, smoothness = 0.35f,
                proceduralBlend = 0.88f, proceduralScale = 50f,
                groundColorA = new Color(0.83f, 0.87f, 0.92f),
                groundColorB = new Color(0.70f, 0.77f, 0.87f),
                groundColorC = new Color(0.90f, 0.92f, 0.95f),
                detailNormalStrength = 0.10f, rippleStrength = 0.10f, rippleWavelength = 1.2f,
                macroVariationStrength = 0.10f, macroVariationTint = new Color(0.90f, 0.94f, 1.00f),
                colorGradeStrength = 0.18f,
                lowColor = new Color(0.97f, 0.98f, 1.00f),
                highColor = new Color(0.92f, 0.95f, 1.00f),
                slopeColor = new Color(0.72f, 0.74f, 0.80f),
                rockTint = new Color(0.78f, 0.80f, 0.85f), shoreSandColor = new Color(0.80f, 0.72f, 0.56f),
                rockStartAngle = 25f, rockFullAngle = 30f, // Snow slides off slopes steeper than about 30°, exposing dark rock
                shoreRockStartAngle = 10f, shoreRockFullAngle = 20f,
            },
            new GroundCoverProfile
            {
                groundCover = Constants.GROUND_COVER_SEMI_ARID,
                textureResource = dryGrassTexture, textureTileSize = new Vector2(3f, 3f),
                textureColorWeight = 0f, textureLuminance = 0.327f, textureContrast = 1.4f, smoothness = 0.12f,
                proceduralBlend = 0.70f, proceduralScale = 25f,
                groundColorA = new Color(0.36f, 0.35f, 0.17f),
                groundColorB = new Color(0.30f, 0.27f, 0.14f), // 乾いた土とステップ草地の落ち着いた濃淡。
                groundColorC = new Color(0.45f, 0.42f, 0.23f),
                detailNormalStrength = 0.25f, rippleStrength = 0f, rippleWavelength = 0.6f,
                macroVariationStrength = 0.18f, macroVariationTint = new Color(0.72f, 0.66f, 0.42f),
                colorGradeStrength = 0.18f,
                lowColor = new Color(0.78f, 0.75f, 0.58f),
                highColor = new Color(0.88f, 0.88f, 0.90f),
                slopeColor = new Color(0.70f, 0.58f, 0.44f),
                rockTint = new Color(1.05f, 0.99f, 0.90f), shoreSandColor = new Color(0.80f, 0.72f, 0.56f),
                rockStartAngle = 56.633f, rockFullAngle = 68.284f, shoreRockStartAngle = 56.633f, shoreRockFullAngle = 68.284f, // Dry coasts stay sandy up to cliff angles
            },
            new GroundCoverProfile
            {
                groundCover = Constants.GROUND_COVER_GRID,
                // 50m tile divides CellSize (500m) evenly so Terrain tiles and Far/Background meshes align seamlessly.
                textureResource = gridTexture, textureTileSize = new Vector2(50f, 50f),
                textureColorWeight = 1f, textureLuminance = 0.646f, textureContrast = 1f, smoothness = 0.08f,
                proceduralBlend = 0f, proceduralScale = 50f,
                groundColorA = new Color(0.81f, 0.825f, 0.845f),
                groundColorB = new Color(0.79f, 0.805f, 0.825f),
                groundColorC = new Color(0.84f, 0.855f, 0.875f),
                detailNormalStrength = 0f, rippleStrength = 0f, rippleWavelength = 0.6f,
                macroVariationStrength = 0f, macroVariationTint = Color.white,
                colorGradeStrength = 0f,
                lowColor = Color.white,
                highColor = Color.white,
                slopeColor = new Color(0.75f, 0.77f, 0.80f),
                rockTint = new Color(0.82f, 0.84f, 0.87f), shoreSandColor = new Color(0.78f, 0.80f, 0.82f),
                rockStartAngle = 56.633f, rockFullAngle = 68.284f, shoreRockStartAngle = 56.633f, shoreRockFullAngle = 68.284f,
            },
        };
    }

    /// <summary>Defaults for the specified type. Null for unknown types.</summary>
    public static GroundCoverProfile CreateDefault(int groundCover)
    {
        foreach (GroundCoverProfile profile in CreateDefaults())
        {
            if (profile.groundCover == groundCover) return profile;
        }
        return null;
    }
}
