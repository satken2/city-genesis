#ifndef CITY_ROAD_SURFACE_INCLUDED
#define CITY_ROAD_SURFACE_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Shaders/RendererFade.hlsl"
#include "Assets/Shaders/RoadRain.hlsl"
#include "Assets/Shaders/SurfaceSnow.hlsl"

TEXTURE2D(_RoadPageTable); SAMPLER(sampler_RoadPageTable);
TEXTURE2D_ARRAY(_RoadMarkingAtlas0); SAMPLER(sampler_RoadMarkingAtlas0);
TEXTURE2D_ARRAY(_RoadMarkingAtlas1); SAMPLER(sampler_RoadMarkingAtlas1);
TEXTURE2D_ARRAY(_RoadMarkingAtlas2); SAMPLER(sampler_RoadMarkingAtlas2);
float4 _RoadPageGrid;
float4 _RoadBands[32];
float4 _RoadBandSpans[32];
float4 _RoadDistances; // 区間長、破線の位相、舗装半幅、雨の対象か。交差点は最後の値だけを使う。
float4 _RoadApproaches;
float _RoadBandCount, _RoadPaintEnabled;
TEXTURE2D(_RoadGrain); SAMPLER(sampler_RoadGrain);
float4 _RoadWheelCenters, _RoadWearLimits, _DirtVergeColor;
float _RoadAsphalt;

struct RoadAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    float2 uv : TEXCOORD0;
    float4 paint : TEXCOORD3;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct RoadVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    half3 normalWS : TEXCOORD1;
    half4 tangentWS : TEXCOORD2;
    float2 uv : TEXCOORD3;
    float4 paint : TEXCOORD4;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

RoadVaryings RoadVertex(RoadAttributes input)
{
    RoadVaryings output = (RoadVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
    VertexNormalInputs normal = GetVertexNormalInputs(input.normalOS, input.tangentOS);
    output.positionCS = position.positionCS; output.positionWS = position.positionWS;
    output.normalWS = normal.normalWS;
    output.tangentWS = half4(normal.tangentWS, input.tangentOS.w * GetOddNegativeScale());
    output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
    output.paint = input.paint;
    return output;
}

float RoadMask(float2 coordinate)
{
    if (_RoadPageGrid.z < .5) return 0;
    float2 page = floor(coordinate / 32.0) - _RoadPageGrid.xy;
    if (any(page < 0) || any(page >= _RoadPageGrid.zw)) return 0;
    float2 address = SAMPLE_TEXTURE2D_LOD(_RoadPageTable, sampler_RoadPageTable, (page + .5) / _RoadPageGrid.zw, 0).rg;
    if (address.x < .5) return 0;
    float size = address.y < .5 ? 256 : address.y < 1.5 ? 512 : 1024;
    float scale = (size - 4) / size;
    float2 uv = frac(coordinate / 32.0) * scale + 2 / size;
    // fracの境界を微分するとミップが過度に粗くなるため、連続座標から勾配を渡す。
    float2 dx = ddx(coordinate / 32.0) * scale, dy = ddy(coordinate / 32.0) * scale;
    if (address.y < .5) return SAMPLE_TEXTURE2D_ARRAY_GRAD(_RoadMarkingAtlas0, sampler_RoadMarkingAtlas0, uv, address.x - 1, dx, dy).r;
    if (address.y < 1.5) return SAMPLE_TEXTURE2D_ARRAY_GRAD(_RoadMarkingAtlas1, sampler_RoadMarkingAtlas1, uv, address.x - 1, dx, dy).r;
    return SAMPLE_TEXTURE2D_ARRAY_GRAD(_RoadMarkingAtlas2, sampler_RoadMarkingAtlas2, uv, address.x - 1, dx, dy).r;
}

float RoadLines(float2 st)
{
    float coverage = 0;
    float across = max(fwidth(st.y), .0001);
    float along = max(fwidth(st.x), .0001);
    bool junction = st.x < _RoadApproaches.x || _RoadDistances.x - st.x < _RoadApproaches.y;
    bool crossing = st.x < _RoadApproaches.z || _RoadDistances.x - st.x < _RoadApproaches.w;
    for (int i = 0; i < min(32, (int)_RoadBandCount); i++)
    {
        float4 band = _RoadBands[i];
        float4 span = _RoadBandSpans[i];
        // 区間で描き分けた線(高速道路の合流区間の路側線など)は、担当する距離の範囲だけに描く。
        if (st.x < span.x || st.x > span.y) continue;
        float bandCoverage = saturate((band.y * .5 - abs(st.y - band.x)) / across + .5);
        if (band.w > .5 && crossing) bandCoverage = 0;
        if (band.z > .5 && !junction)
        {
            float phase = frac((st.x + _RoadDistances.y) / 4.0);
            float edge = abs(phase - .25) - .25;
            float dash = saturate(.5 - edge * 4.0 / along);
            // 周期自体が画素より細かくなったら、被覆率へ収束させる。
            bandCoverage *= lerp(dash, .5, saturate(along / 4.0 - .5));
        }
        coverage = max(coverage, bandCoverage);
    }
    return coverage;
}

// SplineMesh による伸縮や UV0 を持たない交差点メッシュでもアスファルト・コンクリートの
// 粒度と法線が均一に連続するよう、ワールド空間の三方向(トライプラナー)で投影する。
half3 RoadTriplanarWeights(half3 normalWS)
{
    half3 w = pow(abs(normalWS), 4.0h);
    return w / max(w.x + w.y + w.z, 1e-4h);
}

half3 SampleRoadTriplanarAlbedo(float3 posWS, half3 weights)
{
    float2 uvX = posWS.zy * _BaseMap_ST.xy + _BaseMap_ST.zw;
    float2 uvY = posWS.xz * _BaseMap_ST.xy + _BaseMap_ST.zw;
    float2 uvZ = posWS.xy * _BaseMap_ST.xy + _BaseMap_ST.zw;
    half3 cX = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX).rgb;
    half3 cY = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY).rgb;
    half3 cZ = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ).rgb;
    return cX * weights.x + cY * weights.y + cZ * weights.z;
}

half3 SampleRoadTriplanarNormalWS(float3 posWS, half3 normalWS, half3 weights)
{
    float2 uvX = posWS.zy * _BaseMap_ST.xy + _BaseMap_ST.zw;
    float2 uvY = posWS.xz * _BaseMap_ST.xy + _BaseMap_ST.zw;
    float2 uvZ = posWS.xy * _BaseMap_ST.xy + _BaseMap_ST.zw;

    half3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvX), _BumpScale);
    half3 nY = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvY), _BumpScale);
    half3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvZ), _BumpScale);

    half3 wX = half3(nX.z * normalWS.x, nX.y + normalWS.y, nX.x + normalWS.z);
    half3 wY = half3(nY.x + normalWS.x, nY.z * normalWS.y, nY.y + normalWS.z);
    half3 wZ = half3(nZ.x + normalWS.x, nZ.y + normalWS.y, nZ.z * normalWS.z);
    return normalize(wX * weights.x + wY * weights.y + wZ * weights.z);
}

// 舗装の粒・色むらは交差点と同じワールド座標。車線に沿う摩耗だけをスプライン座標で求める。
half RoadWear(float3 position, float4 st, float distanceToCamera, inout SurfaceData surface, inout half3 normalWS)
{
    float detail = 1 - smoothstep(65, 190, distanceToCamera);
    float2 p = position.xz;
    float3 grit = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, p * .53).rgb - .5;
    float2 rotated = mul(float2x2(.8,-.6,.6,.8), p);
    float scatter = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, rotated * .085).b - .5;
    float patch = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, p * .0093).b - .5;
    if (st.w > 0 && _RoadDistances.z > 0)
    {
        float soil = saturate(st.w * 1.65 + scatter * 1.6 + grit.b * .85);
        half3 earth = half3(.155,.117,.080) * (1 + scatter * 1.8 + grit.b * 1.65);
        half3 verge = _DirtVergeColor.rgb * max(.4, 1 + scatter + grit.b * 2.4);
        surface.albedo = lerp(earth, verge, soil * .93 * _DirtVergeColor.a);
        surface.smoothness = .095;
        normalWS = normalize(normalWS + float3(grit.r,0,grit.g) * .9 * detail);
        return 1;
    }
    if (_RoadAsphalt < .5) return 1;
    surface.albedo *= max(.5, 1 + patch * .48 + (scatter * .48 + grit.b * .76) * detail);
    surface.smoothness = saturate(surface.smoothness + patch * .18 + scatter * .11);
    if (_RoadDistances.z <= 0 || st.z < .99) return .67h;

    // 路面はへこませず、左右の車輪の通る部分だけ少し暗く滑らかにする。
    float across = abs(st.y);
    float drift = patch * .22 + scatter * .045;
    float4 wheel = abs(abs(across - _RoadWheelCenters + drift) - .74);
    float d = min(min(wheel.x, wheel.y), min(wheel.z, wheel.w));
    float wear = 1 - smoothstep(.045, .39, d + grit.b * .075);
    float approach = min(st.x - _RoadWearLimits.x, _RoadWearLimits.y - st.x);
    float streak = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, float2(st.y * .63, (st.x + _RoadDistances.y) * .022)).b - .5;
    wear *= smoothstep(0, 5, approach) * detail * saturate(.82 + patch * 1.3 + scatter + streak * 1.8);
    float dust = 1 - smoothstep(.02, .36, _RoadDistances.z - across + grit.b * .24 + scatter * .38);
    surface.albedo *= 1 - wear * .38;
    surface.albedo = lerp(surface.albedo, half3(.205,.172,.126) * (1 + grit.b * 1.65), dust * .58 * detail);
    surface.smoothness = saturate(surface.smoothness + wear * .055 - dust * .08 * detail);
    // 路肩に雪が残り、舗装の摩耗と同じ位置に轍が見える。交差点と遠景では均一な残り方に戻す。
    return lerp(.67h, 1, dust * detail) * (1 - .95h * wear);
}

half4 RoadFragment(RoadVaryings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    RendererFadeClip(input.positionCS);
    half3 geomNormalWS = normalize(input.normalWS);
    half3 weights = RoadTriplanarWeights(geomNormalWS);

    SurfaceData surface = (SurfaceData)0;
    surface.albedo = SampleRoadTriplanarAlbedo(input.positionWS, weights) * _BaseColor.rgb;
    surface.alpha = 1.0h;
    surface.metallic = _Metallic;
    surface.smoothness = _Smoothness;
    surface.occlusion = 1.0h;
    surface.normalTS = half3(0, 0, 1);
    surface.emission = SampleEmission(input.uv, _EmissionColor.rgb, TEXTURE2D_ARGS(_EmissionMap, sampler_EmissionMap));

    half3 normalWS = SampleRoadTriplanarNormalWS(input.positionWS, geomNormalWS, weights);

    float distanceToCamera = distance(input.positionWS, GetCameraPositionWS());
    half retention = 1;
    if (_RoadAsphalt > .5 || input.paint.w > 0)
        retention = RoadWear(input.positionWS, input.paint, distanceToCamera, surface, normalWS);
    float fade = 1 - smoothstep(400, 540, distanceToCamera);
    float paint = 0;
    if (_RoadPaintEnabled > .5 && input.paint.z > .99)
        paint = max(RoadLines(input.paint.xy), RoadMask(input.paint.xy)) * fade;
    surface.albedo = lerp(surface.albedo, half3(.78,.78,.72), paint);
    surface.smoothness = lerp(surface.smoothness, .28, paint);
    normalWS = normalize(lerp(normalWS, geomNormalWS, paint * 0.4h));
    // 舗装の外側の土は隣接する草地と一緒に白くなる。
    half threshold = input.paint.w > 0 && _RoadDistances.z > 0 ? 0 : RoadSnowThreshold;
    half snow = SnowCoverage(input.positionWS, geomNormalWS.y, retention, threshold);
    if (_RoadAsphalt > .5 && _RoadDistances.w > .5 && input.paint.z > .99)
        ApplyRoadRain(TEXTURE2D_ARGS(_RoadGrain, sampler_RoadGrain), input.positionWS.xz, distanceToCamera,
            geomNormalWS, (1 - paint * .65h) * (1 - snow), surface, normalWS);
    ApplyWorldSnow(snow, geomNormalWS, surface, normalWS);

    InputData data = (InputData)0;
    data.positionWS = input.positionWS;
    data.normalWS = normalWS;
    data.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
    data.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
    data.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    data.bakedGI = SampleSH(data.normalWS); data.shadowMask = half4(1,1,1,1);
    data.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1), 0);
    half4 color = UniversalFragmentPBR(data, surface);
    color.rgb = MixFog(color.rgb, data.fogCoord); color.a = 1;
    return color;
}
#endif
