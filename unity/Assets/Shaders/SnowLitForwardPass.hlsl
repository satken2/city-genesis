#ifndef CITY_SNOW_LIT_FORWARD_PASS_INCLUDED
#define CITY_SNOW_LIT_FORWARD_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#include "Assets/Shaders/SurfaceSnow.hlsl"

void InitializeSnowSurface(float2 uv, float3 positionWS, half3 normalWS, out SurfaceData surface)
{
    InitializeStandardLitSurfaceData(uv, surface);
    #if defined(CITY_BUILDING_PANE)
        // 傷みや落書きを下地に反映してから、面の傾きに応じて雪で覆う。
        BuildingSurface(CITY_BUILDING_PANE, surface.albedo, surface.smoothness, surface.metallic);
    #endif
    half retention = CITY_ROAD_SNOW ? .75h : 1;
    half threshold = CITY_ROAD_SNOW ? RoadSnowThreshold : 0;
    ApplySurfaceSnow(SnowCoverage(positionWS, normalize(normalWS).y, retention, threshold), surface);
}

// URP の LitPassFragment 内で法線マップを照明に渡す前に、元の面の傾きで積雪を決める。
#define InitializeStandardLitSurfaceData(uv, surface) InitializeSnowSurface(uv, input.positionWS, input.normalWS.xyz, surface)
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"
#undef InitializeStandardLitSurfaceData

#endif
