#ifndef CITY_BUILDING_WEAR_INCLUDED
#define CITY_BUILDING_WEAR_INCLUDED

// Per-building states that change without rebuilding meshes, and the wear they put on building surfaces: weathering that grows as
// durability falls, graffiti on ground-floor walls and site fences in unsafe areas, and the shutters of closed buildings.
//
// BuildingWindowLights writes the states (one texel per building: R lit windows, G power, B weathering, A graffiti) and UV4:
//   z  state texel of the building (0 = no building data, negative = lit sports ground, which reads its texel from w)
//   w  -0.2 fence (graffiti only), 0 wall, 0.2 roof, 0.4 ground (never worn), 1-5 window pattern (negative = distant wall with painted windows), 6 shutter
//   xy wall and shutter: distance along the wall and height above the building's origin (m); roof: local XZ (m);
//      fence: wall coordinates scaled to the height of the fence before terrain deformation; windows: distance along the wall and height in floors
// The fractional codes stay below 0.5, so a surface curving from wall to roof never interpolates through a window pattern.

Texture2D<float4> _BuildingStates;
Texture2D _GraffitiAtlas;
SamplerState sampler_GraffitiAtlas;

static const float ShutterCode = 6;
static const float FloorMetres = 3.5;   // Nominal floor height that turns a distant wall's floors into metres.

float4 BuildingState(float slot)
{
    int i = (int)round(slot);
    return _BuildingStates.Load(int3(i % 1024, i / 1024, 0));
}

bool IsWindowPane(float4 pane)
{
    float kind = abs(pane.w);
    return pane.z > 0 && kind > 0.5 && kind < ShutterCode - 0.5;
}

float WearHash(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float WearNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(WearHash(i), WearHash(i + float2(1, 0)), f.x),
                lerp(WearHash(i + float2(0, 1)), WearHash(i + 1), f.x), f.y);
}

// One layer of graffiti: the wall is cut into cells along its length and each cell holds one tag or none.
// Metres run to the viewer's left along the wall, so the picture is mirrored back to read correctly.
void Graffiti(float2 wall, float2 dx, float2 dy, float seed, float amount, inout half3 albedo, inout half smoothness)
{
    const float cell = 5.2;
    float column = floor(wall.x / cell);
    float pick = WearHash(float2(column + seed * 7.13, seed * 1.71 + 3.7));
    if (pick >= amount) return;
    float turn = WearHash(float2(seed * 2.37 + 11.9, column * 1.37 + 5.1));
    float width = lerp(2.6, 4.6, frac(turn * 7.31));
    float2 size = float2(width, width * 0.5);
    float2 corner = float2(column * cell + frac(turn * 13.7) * (cell - width), 0.25 + frac(turn * 23.9) * 0.5);
    float2 uv = (wall - corner) / size;
    if (any(uv < 0) || any(uv > 1)) return;
    uv.x = 1 - uv.x;
    int art = (int)(turn * 15.999);
    float2 atlas = (float2(art % 4, 3 - art / 4) + uv) * 0.25;
    float2 scale = float2(-0.25, 0.25) / size;
    half4 paint = _GraffitiAtlas.SampleGrad(sampler_GraffitiAtlas, atlas, dx * scale, dy * scale);
    albedo = lerp(albedo, paint.rgb * 0.82h, paint.a * 0.94h);
    smoothness = lerp(smoothness, 0.32h, paint.a);
}

void BuildingSurface(float4 pane, inout half3 albedo, inout half smoothness, inout half metallic)
{
    float2 dx = ddx(pane.xy), dy = ddy(pane.xy);
    float pixel = max(length(dx), length(dy));   // Metres per pixel. Detail finer than a pixel fades to its mean.
    if (pane.z < 0.5 || IsWindowPane(float4(pane.xyz, max(pane.w, 0))) || (pane.w > 0.3 && pane.w < 0.5)) return;

    float slot = round(pane.z);
    float4 state = BuildingState(pane.z);
    bool shutter = pane.w > ShutterCode - 0.5;
    if (shutter)
    {
        float tone = WearHash(float2(slot, 17.3));
        half3 paint = tone < 0.45 ? half3(0.50, 0.51, 0.51) : tone < 0.75 ? half3(0.53, 0.49, 0.40) : half3(0.24, 0.32, 0.30);
        float slats = 0.5 + 0.5 * cos(pane.y * 6.28318 / 0.13);
        float joint = abs(frac(pane.x / 2.8) - 0.5) > 0.485;
        paint *= lerp(0.84, 0.66 + 0.36 * slats, saturate(1.4 - pixel / 0.05));
        albedo = paint * (1 - 0.45 * joint * saturate(1.5 - pixel / 0.08));
        smoothness = 0.36h;
        metallic = 0;
    }

    float wear = state.b;
    bool fence = pane.w > -0.5 && pane.w < -0.1;
    if (wear > 0 && !fence)
    {
        float dirt;
        if (pane.w > 0.1 && !shutter)
        {
            // Each octave turns the lattice, so the stains do not line up into squares.
            float2 turned = float2(pane.x * 0.80 - pane.y * 0.60, pane.x * 0.60 + pane.y * 0.80);
            float2 back = float2(pane.x * 0.45 + pane.y * 0.89, pane.y * 0.45 - pane.x * 0.89);
            float blotch = WearNoise(turned * 0.19 + slot) * 0.46 + WearNoise(back * 0.57 + slot * 1.7) * 0.32
                + lerp(0.5, WearNoise(turned * 1.55 + slot * 2.3), saturate(1.3 - pixel * 1.6)) * 0.22;
            dirt = 0.18 + 0.68 * smoothstep(0.32, 0.70, blotch);
        }
        else
        {
            float2 wall = float2(pane.x, pane.w < 0 ? pane.y * FloorMetres : pane.y);
            // Rain streaks run down the wall; splashed mud darkens its foot.
            float streak = WearNoise(float2(wall.x * 0.62 + slot, wall.y * 0.10)) * 0.55
                + lerp(0.5, WearNoise(float2(wall.x * 2.7 + slot * 1.3, wall.y * 0.21)), saturate(1.3 - pixel * 3)) * 0.45;
            float blotch = WearNoise(wall * 0.27 + slot * 0.7);
            dirt = 0.14 + 0.62 * smoothstep(0.44, 0.76, streak) + 0.22 * blotch + 0.42 * exp2(-max(wall.y, 0) / 0.8);
        }
        half grey = dot(albedo, half3(0.2126, 0.7152, 0.0722));
        albedo = lerp(albedo, grey * half3(1.04, 0.99, 0.90) + 0.02h, 0.5h * wear);
        albedo *= lerp(half3(1, 1, 1), half3(0.40, 0.35, 0.28), saturate(dirt * wear));
        smoothness *= 1 - 0.6h * wear;
    }

    if (state.a > 0 && pane.w > -0.5 && (pane.w < 0.1 || shutter) && pane.y > 0.1 && pane.y < 3.2)
    {
        // 正面の壁と手前の柵で、同じ列に同じ絵柄が並ばないようにする。
        float seed = fence ? slot + 0.25 : slot;
        Graffiti(pane.xy, dx, dy, seed, state.a * 0.85, albedo, smoothness);
        // The worst streets are painted over a second time.
        Graffiti(pane.xy + float2(2.6, 0), dx, dy, seed + 0.5, saturate(state.a - 0.45) * 1.2, albedo, smoothness);
    }
}

#endif
