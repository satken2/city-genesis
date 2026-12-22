#ifndef CITY_SNOW_LIT_FORWARD_PASS_INCLUDED
#define CITY_SNOW_LIT_FORWARD_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#include "Assets/Shaders/SurfaceSnow.hlsl"

void InitializeSnowSurface(float2 uv, float3 positionWS, half3 normalWS, out SurfaceData surface)
{
    InitializeStandardLitSurfaceData(uv, surface);
    ApplySurfaceSnow(SnowCoverage(positionWS, normalize(normalWS).y, 1), surface);
}

// URP の LitPassFragment 内で法線マップを照明に渡す前に、元の面の傾きで積雪を決める。
#define InitializeStandardLitSurfaceData(uv, surface) InitializeSnowSurface(uv, input.positionWS, input.normalWS.xyz, surface)
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"
#undef InitializeStandardLitSurfaceData

#endif
