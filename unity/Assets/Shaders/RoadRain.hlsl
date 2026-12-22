#ifndef CITY_ROAD_RAIN_INCLUDED
#define CITY_ROAD_RAIN_INCLUDED

float _RoadRain;

// 舗装と土で共通の粒度テクスチャを粗い縮尺で読み、低い場所から水が広がるようにする。
// ワールド座標に固定し、曲がり角・交差点・描画区間の境目で水たまりを分断しない。
void ApplyRoadRain(TEXTURE2D_PARAM(grain, grainSampler), float2 position, float distanceToCamera,
    half3 geomNormal, half exposure, inout SurfaceData surface, inout half3 normalWS)
{
    UNITY_BRANCH if (_RoadRain <= 0 || distanceToCamera >= 190) return;

    float2 rotated = mul(float2x2(.8, -.6, .6, .8), position);
    float height = SAMPLE_TEXTURE2D_LOD(grain, grainSampler, position * .0093, 2).b;
    height += (SAMPLE_TEXTURE2D_LOD(grain, grainSampler, rotated * .037, 1).b - .5) * .26;
    float level = lerp(.29, .475, _RoadRain * (1.5 - .5 * _RoadRain));
    half detail = 1 - smoothstep(65, 190, distanceToCamera);
    half wet = saturate(_RoadRain * 1.65h) * detail * exposure;
    half pool = (1 - smoothstep(level - .022, level + .022, height)) * wet;
    // 坂道では濡れた質感だけを残す。水のある所は凹凸を弱め、通常の路面と同じ環境反射を使う。
    pool *= smoothstep(.994h, .9995h, geomNormal.y);
    surface.albedo *= 1 - wet * .32h - pool * .26h;
    // 見下ろすと鏡面反射が弱いので、天気が霧に渡す地平線の色で空の映り込みを補う。
    surface.emission += unity_FogColor.rgb * (.1h * pool);
    surface.smoothness = lerp(lerp(surface.smoothness, .45h, wet), .86h, pool);
    normalWS = normalize(lerp(normalWS, geomNormal, pool * .94h));
}
#endif
