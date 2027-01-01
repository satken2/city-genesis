#ifndef CITY_ROAD_RELIEF_INCLUDED
#define CITY_ROAD_RELIEF_INCLUDED

// Photographed stone and soil for surfaces seen from eye height. Relief maps hold the normal's XY in RG and the height in B (build_road_look_textures.py).

static const float ReliefNear = 16, ReliefFar = 34;     // Distance (m) at which the relief starts to fade, and where it is gone.
static const float DirtTone = .4;                       // Mean of the dirt tone maps, which store color relative to their own average.
static const int ReliefSteps = 12;

TEXTURE2D(_PackedTone);
TEXTURE2D(_PackedRelief);
TEXTURE2D(_LooseTone);
TEXTURE2D(_LooseRelief);

float ReliefFade(float distanceToCamera)
{
    return 1 - smoothstep(ReliefNear, ReliefFar, distanceToCamera);
}

float3 ReliefNormal(float2 packed)
{
    float2 n = packed * 2 - 1;
    return float3(n, sqrt(saturate(1 - dot(n, n))));
}

// Follows the line of sight down into the height map. q is the position on the map (m) and is moved to where the sight meets the relief.
// VIEW points to the camera, with XY along the axes of q and Z off the surface. HEIGHT is the height (0-1) at q, sampled with explicit gradients.
#define RELIEF_PARALLAX(q, VIEW, DEPTH, HEIGHT) \
{ \
    float2 reliefStep = (VIEW).xy / max((VIEW).z, .22) * (DEPTH) / ReliefSteps; \
    float reliefLevel = 1, reliefHeight = HEIGHT, reliefGap = 0; \
    [loop] for (int reliefIndex = 0; reliefIndex < ReliefSteps && reliefHeight < reliefLevel; reliefIndex++) \
    { \
        reliefGap = reliefLevel - reliefHeight; \
        reliefLevel -= 1.0 / ReliefSteps; \
        q -= reliefStep; \
        reliefHeight = HEIGHT; \
    } \
    float reliefOver = max(0, reliefHeight - reliefLevel); \
    q += reliefStep * (reliefOver / max(reliefOver + reliefGap, .0001)); \
}

// Ground seen from eye height: fine soil where wheels pack it, and crushed stone everywhere else, in world axes like the soil at a distance.
// Color is relative to its own average, so the road keeps its color on approach. slope has the strength of a full normal map.
// dx and dy are the gradients of positionWS.xz, taken outside the caller's branch.
void DirtRelief(SAMPLER(dirtSampler), float3 positionWS, float3 normalWS, float packed, float2 dx, float2 dy, out float3 tone, out float2 slope)
{
    static const float Scale = .5;
    static const float LooseDepth = .030, PackedDepth = .011;
    float2 q = positionWS.xz;
    dx *= Scale;
    dy *= Scale;
    float range = distance(positionWS, GetCameraPositionWS());
    UNITY_BRANCH if (range < ReliefNear)
    {
        float3 eye = GetWorldSpaceNormalizeViewDir(positionWS);
        float3 view = float3(eye.x, eye.z, dot(eye, normalWS));
        float depth = lerp(LooseDepth, PackedDepth, packed) * (1 - smoothstep(ReliefNear * .6, ReliefNear, range));
        RELIEF_PARALLAX(q, view, depth, lerp(SAMPLE_TEXTURE2D_GRAD(_LooseRelief, dirtSampler, q * Scale, dx, dy).b,
            SAMPLE_TEXTURE2D_GRAD(_PackedRelief, dirtSampler, q * Scale, dx, dy).b, packed))
    }
    float3 loose = SAMPLE_TEXTURE2D_GRAD(_LooseRelief, dirtSampler, q * Scale, dx, dy).rgb;
    float3 fine = SAMPLE_TEXTURE2D_GRAD(_PackedRelief, dirtSampler, q * Scale, dx, dy).rgb;
    // Stones stand out of the packed soil before it covers them.
    float cover = saturate((packed - .5) * 2.6 + .5 + (fine.b - loose.b) * .9);
    float3 relief = lerp(loose, fine, cover);
    float3 n = ReliefNormal(relief.rg);
    slope = n.xy / max(n.z, .35);
    tone = lerp(SAMPLE_TEXTURE2D_GRAD(_LooseTone, dirtSampler, q * Scale, dx, dy).rgb,
        SAMPLE_TEXTURE2D_GRAD(_PackedTone, dirtSampler, q * Scale, dx, dy).rgb, cover) / DirtTone * lerp(.66, 1.04, smoothstep(0, .36, relief.b));
}

#endif
