#ifndef CITY_GENESIS_FOLIAGE_INCLUDED
#define CITY_GENESIS_FOLIAGE_INCLUDED
#include "Assets/Shaders/SurfaceSnow.hlsl"

// 樹木・植え込みの葉の陰影。Forest(範囲散布の森)と Foliage(それ以外の木)が共有する。
// モデルは樹冠に沿う法線と、奥・下ほど暗くなる明るさの倍率(頂点色R)を持つ。個々の葉は傾きと明るさに差を持たせる。
// 葉群の凹凸・光の回り込み・逆光の透け・1本ごとの色むらは、頂点を増やさず画素の計算で足す。
// 葉の板(頂点色Aが0の面。塊は1)は、葉の房の抜き画像の A で抜き、RGB を葉の色へ掛ける。影も同じ抜き画像で抜く。
// 板は通常・接写のモデルだけが持つ。小さく映る遠景は抜きの縁がちらつくので、板の無い専用の遠景モデルに任せる。

static const float FoliageClumpSize = .7;    // 葉群の大きさ(m)
static const half FoliageClumpShade = .46;   // 葉群の山と谷の明るさの差
static const half FoliageWrap = .5;          // 光が影の側へ回り込む量
static const half FoliageTranslucency = .52; // 逆光で外側の葉が透ける強さ
static const half FoliageTint = .42;         // 1本ごとの明るさと色合いのばらつき
static const float FoliageTextureTile = 2;   // 葉の色画像1枚の大きさ(m)
static const half FoliageCardCutoff = .5;    // 板を抜く A のしきい値。抜き画像の取り込み設定(縮小時に抜きの面積を保つ基準値)と揃える

InputData FoliageInputData(float3 positionWS, float3 normalWS, float4 positionCS)
{
    InputData lighting = (InputData)0;
    lighting.positionWS = positionWS;
    lighting.normalWS = normalize(normalWS);
    lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(positionWS);
    lighting.shadowCoord = TransformWorldToShadowCoord(positionWS);
    lighting.bakedGI = SampleSH(lighting.normalWS);
    lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
    lighting.shadowMask = half4(1,1,1,1);
    return lighting;
}

half3 FoliageLit(InputData lighting, half3 albedo, half smoothness, half metallic)
{
    SurfaceData surface = (SurfaceData)0;
    surface.albedo = albedo;
    surface.metallic = metallic;
    surface.smoothness = smoothness;
    surface.normalTS = half3(0,0,1);
    surface.occlusion = 1;
    surface.alpha = 1;
    return UniversalFragmentPBR(lighting, surface).rgb;
}

// 葉の色画像は位置から3方向に貼る。葉塊の UV は継ぎ目を作らないためだけの平行投影で、そのまま貼ると斜めに伸びる。
// normalWS は正規化済みで、重み(各成分の2乗)の和が1になる。
half3 FoliageAlbedo(TEXTURE2D_PARAM(map, mapSampler), float3 positionWS, float3 normalWS, half twigs)
{
    float3 weight = normalWS * normalWS;
    float3 p = positionWS / lerp(FoliageTextureTile, .64, twigs);
    return SAMPLE_TEXTURE2D(map, mapSampler, p.zy).rgb * weight.x + SAMPLE_TEXTURE2D(map, mapSampler, p.xz).rgb * weight.y
        + SAMPLE_TEXTURE2D(map, mapSampler, p.xy).rgb * weight.z;
}

// 板の面を葉の房の形に抜き、葉の色へ掛ける明るさ(塊は1)を返す。card は 1 - 頂点色A。抜き画像の RGB は平均が0.5。
half3 FoliageCard(TEXTURE2D_PARAM(map, mapSampler), float2 uv, half card)
{
    half4 leaf = SAMPLE_TEXTURE2D(map, mapSampler, uv);
    clip(lerp(1, leaf.a - FoliageCardCutoff, card));
    return lerp(1, leaf.rgb * 2, card);
}

float FoliageHash(float3 p)
{
    p = frac(p * .3183099 + .1) * 17;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float FoliageNoise(float3 p)
{
    float3 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(lerp(FoliageHash(i), FoliageHash(i + float3(1,0,0)), f.x),
                     lerp(FoliageHash(i + float3(0,1,0)), FoliageHash(i + float3(1,1,0)), f.x), f.y),
                lerp(lerp(FoliageHash(i + float3(0,0,1)), FoliageHash(i + float3(1,0,1)), f.x),
                     lerp(FoliageHash(i + float3(0,1,1)), FoliageHash(i + float3(1,1,1)), f.x), f.y), f.z);
}

// 小枝を描いた画像では、葉ごとの明るさを残して房の中にも濃淡を付ける。
half3 TwigColor(half3 leaf, half twigs)
{
    half micro = lerp(.43, 1.25, saturate((leaf.g * .5 - .19) * 2.1));
    return leaf * lerp(1, micro, .71 * twigs);
}

// 地表に描く森では、画素より小さい葉の斑と個体差にそれぞれの平均値を使う。
half3 FoliageCrownTint(half fleck)
{
    return half3(.82,.92,.94) * (.23 + 1.02 * fleck);
}

half3 FoliageHue(half seed)
{
    return lerp(half3(1.03,.85,1.05), half3(1.81,1.26,.71), seed);
}

half3 FoliageLighting(InputData lighting, Light light, half3 color, half3 albedo, half shade, half amount, half tint, half twigs);

// clumpPosition は木に固定した座標(m。葉群が木と一緒に回る)、origin は木の置き場所で色むらと葉群の配置の種になる。
// shade は頂点色R、amount は葉の陰影を掛ける割合(葉は1、幹は0)。分岐せず割合で混ぜ、画面微分を分岐の外に保つ。
// tint は1本ごとの色むらの割合。同じモデルを隙間なく並べる植え込みは0にして、継ぎ目に色の段を作らない。
half3 FoliageShade(InputData lighting, half3 albedo, half smoothness, half metallic, half shade, float3 clumpPosition, float3 origin, half amount, half tint, half twigs, half card)
{
    // 縮小時に板を使わない樹木も、葉のまとまりの細かさと色を近景に合わせる。
    if (twigs > .5 && card < .5)
    {
        float fine = FoliageNoise(clumpPosition * 6.23 + 7.4);
        float medium = FoliageNoise(clumpPosition * 3.06);
        float width = max(length(ddx(clumpPosition)), length(ddy(clumpPosition)));
        float detailWeight = 1 - smoothstep(.17, .55, width);
        float fleck = saturate(.5 + 1.84 * (lerp(medium, fine, .68) - .5) * detailWeight);
        albedo *= FoliageCrownTint(fleck);
        lighting.normalWS = normalize(lighting.normalWS + float3(fine-.5, medium-.5, .5-fine) * (.77 * detailWeight));
    }
    float clumpSize = lerp(FoliageClumpSize, .21, twigs);
    half clumpShade = lerp(FoliageClumpShade, .32, twigs);
    float3 seed = float3(FoliageHash(origin), FoliageHash(origin + 31.7), FoliageHash(origin + 57.3));
    float3 p = clumpPosition / clumpSize + seed * 64;
    float clump = .65 * FoliageNoise(p) + .35 * FoliageNoise(p * 2.3 + 17);
    float3 dpdx = ddx(lighting.positionWS), dpdy = ddy(lighting.positionWS);
    // 葉群が画面上で数画素まで縮んだら濃淡を消す。画面微分で法線を揺らすと2x2画素の粒状ノイズになるため色濃淡だけを使う。
    float detail = saturate((clumpSize / max(max(length(dpdx), length(dpdy)), 1e-5) - 3) / 6);

    albedo *= lerp(1, shade * (1 + 2 * clumpShade * (lerp(.5, clump, detail) - .5)) * (1 + tint * FoliageTint * (seed.x - .5)), amount);
    albedo *= lerp(1, FoliageHue(seed.y), amount * tint);
    half3 color = FoliageLit(lighting, albedo, smoothness, metallic);

    Light light = GetMainLight(lighting.shadowCoord, lighting.positionWS, lighting.shadowMask);
    return FoliageLighting(lighting, light, color, albedo, shade, amount, tint, twigs);
}

half3 FoliageLighting(InputData lighting, Light light, half3 color, half3 albedo, half shade, half amount, half tint, half twigs)
{
    half nl = dot(lighting.normalWS, light.direction);
    half wrap = saturate((nl + FoliageWrap) / (1 + FoliageWrap)) - saturate(nl);
    half back = FoliageTranslucency * shade * pow(saturate(dot(lighting.viewDirectionWS, -light.direction)), 4);
    // 葉の層の奥では空からの青みを残し、露出した枝先には薄い葉を通る黄緑の光を足す。
    half sun = saturate(nl);
    half edge = smoothstep(.22,.89,shade);
    half transmitted = back + tint * edge * (.31 + 1.24 * sun) * light.shadowAttenuation;
    color *= lerp(1, half3(.91,1.05,1.31), amount * tint * (1 - sun * light.shadowAttenuation));
    // 房全体が同じ黄緑に光らないよう、表の透過光を抑えて葉の層を通る拡散光を残す。
    if (twigs > .5)
    {
        half up = lighting.normalWS.y;
        half3 canopy = half3(.76,.95,.65) * (.10 + .19 * edge) * (.32 + .68 * saturate(up + .35));
        half3 bounce = half3(.57,.93,.80) * (.15 + .28 * shade) * (.40 + .60 * saturate(up + .5));
        half3 diffuse = albedo * light.color;
        color = lerp(color, .84 * color + canopy * diffuse, .68);
        color = lerp(color, color * half3(.56,.66,.75) + bounce * diffuse, .71);
        transmitted *= .208;
    }
    color += amount * albedo * light.color * light.distanceAttenuation
        * (wrap * light.shadowAttenuation + half3(1.37,1,.38) * transmitted);
    // 房と遠景の樹冠に共通の苔色を使い、光が届いた葉先ほど黄みを残す。
    if (twigs > .5)
    {
        half sunlit = smoothstep(.035, .24, dot(color, half3(.2126,.7152,.0722)));
        half3 moss = half3(.79,.60,.48);
        color *= lerp(.68 * lerp(moss, moss.ggg, .79), moss, sunlit);
    }
    // 樹冠の上と外側に雪を残す。雪には葉の透過光や色補正を掛けず、幹と葉の抜きはそのまま保つ。
    // 法線は葉一枚の向きより樹冠全体の丸みに近いので、側面の枝先も少し拾う。
    half up = lighting.normalWS.y * .75h + .33h;
    half snow = SnowCoverage(lighting.positionWS, up, amount * smoothstep(.12h, .76h, shade));
    half3 direct = light.color * light.distanceAttenuation * light.shadowAttenuation * sun;
    color = lerp(color, SnowAlbedo * shade * (lighting.bakedGI + direct), snow);
    return color;
}

#endif
