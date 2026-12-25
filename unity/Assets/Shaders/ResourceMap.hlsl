#ifndef RESOURCE_MAP_INCLUDED
#define RESOURCE_MAP_INCLUDED

// ================================================================
// Natural resource areas painted onto the ground and the water
// ================================================================
// ResourceManager bakes every area of the city into one map: each channel holds, for one resource product, the signed
// distance to the nearest area boundary (positive inside). Every surface standing for the ground or the water reads the
// same map at its own position, so an area crossing a shore stays continuous without a mesh following either surface.
//
// The surroundings are muted to a pale gray while the layer is on. Areas get a thin fill, a pattern per product and a
// boundary line, so products stay distinguishable without relying on color (water sources lie on water).
// ================================================================

TEXTURE2D(_ResourceMap);
float4 _ResourceMapGrid;   // xy=position of texel (0,0) (m), z=texels per meter (0 hides the layer), w=distance at which a channel saturates (m)
float4 _ResourceMapSize;   // xy=texel count
float4 _ResourceInks[4];   // rgb=linear color of the product in the channel, a=pattern (RESOURCE_PATTERN_*)

#define RESOURCE_PATTERN_HATCH 0.0
#define RESOURCE_PATTERN_WAVE 1.0
#define RESOURCE_PATTERN_CROSS 2.0
#define RESOURCE_PATTERN_BLOCK 3.0

#define RESOURCE_MUTE 0.7
#define RESOURCE_PALE half3(0.30, 0.31, 0.32)
#define RESOURCE_PALE_AMOUNT 0.35
#define RESOURCE_RIM_COLOR half3(0.85, 0.87, 0.9)
#define RESOURCE_FILL 0.42
#define RESOURCE_INK 0.85
#define RESOURCE_LINE_PIXELS 3.0
#define RESOURCE_RIM_PIXELS 1.5
#define RESOURCE_PERIOD_PIXELS 26.0
#define RESOURCE_MIN_PERIOD 6.0

// Interpolate with loads because the terrain shaders are close to the sampler limit.
float4 ResourceDistances(float2 xz)
{
    float2 texel = (xz - _ResourceMapGrid.xy) * _ResourceMapGrid.z;
    float2 last = _ResourceMapSize.xy - 1.0;
    float2 inside = step(0.0, texel) * step(texel, last);
    texel = min(max(texel, 0.0), last);
    int2 a = int2(texel);
    int2 b = min(a + 1, int2(last));
    float2 t = texel - float2(a);
    float4 value = lerp(
        lerp(LOAD_TEXTURE2D(_ResourceMap, a), LOAD_TEXTURE2D(_ResourceMap, int2(b.x, a.y)), t.x),
        lerp(LOAD_TEXTURE2D(_ResourceMap, int2(a.x, b.y)), LOAD_TEXTURE2D(_ResourceMap, b), t.x), t.y);
    return (value * inside.x * inside.y * 2.0 - 1.0) * _ResourceMapGrid.w;
}

// Ground length covered by one pixel facing the camera. Unlike derivatives it is continuous across meshes and grass blades.
float ResourcePixelSize(float3 positionWS)
{
    float size = 2.0 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
    return unity_OrthoParams.w > 0.5 ? size : size * distance(_WorldSpaceCameraPos, positionWS);
}

// Share of stripes inside a box of the given width around x (both in periods). Settles to the average when stripes are
// narrower than a pixel, so distant patterns do not shimmer.
float ResourceStripe(float x, float width, float duty)
{
    width = max(width, 0.001);
    float2 ends = frac(x) + float2(-0.5, 0.5) * width;
    float2 area = floor(ends) * duty + min(frac(ends), duty);
    return (area.y - area.x) / width;
}

float ResourcePattern(float pattern, float2 xz, float period)
{
    float2 diagonal = float2(xz.x + xz.y, xz.x - xz.y) * 0.7071;
    float wave = xz.y + sin(xz.x * 4.0 / period) * period * 0.16;
    float2 widths = fwidth(diagonal) / period;
    if (pattern == RESOURCE_PATTERN_WAVE)
        return ResourceStripe(wave / period, fwidth(wave) / period, 0.24);
    if (pattern == RESOURCE_PATTERN_CROSS)
        return max(ResourceStripe(diagonal.x / period, widths.x, 0.16), ResourceStripe(diagonal.y / period, widths.y, 0.16));
    if (pattern == RESOURCE_PATTERN_BLOCK)
        return ResourceStripe(diagonal.x / period, widths.x, 0.45) * ResourceStripe(diagonal.y / period, widths.y, 0.45);
    return ResourceStripe(diagonal.x / period, widths.x, 0.24);
}

// Paint of the areas alone (rgb premultiplied, a=coverage). Zero outside areas and while the layer is hidden.
half4 ResourcePaint(float3 positionWS)
{
    half4 paint = half4(0.0, 0.0, 0.0, 0.0);
    if (_ResourceMapGrid.z <= 0.0)
        return paint;

    float2 xz = positionWS.xz;
    float4 distances = ResourceDistances(xz);
    float4 smoothing = max(fwidth(distances), 0.001);
    float pixel = ResourcePixelSize(positionWS);

    // Double the period in steps with distance and cross-fade, keeping the pattern fixed to the ground.
    float level = max(log2(pixel * RESOURCE_PERIOD_PIXELS / RESOURCE_MIN_PERIOD), 0.0);
    float period = RESOURCE_MIN_PERIOD * exp2(floor(level));
    float coarser = smoothstep(0.3, 0.7, frac(level));
    float lineWidth = min(pixel * RESOURCE_LINE_PIXELS, _ResourceMapGrid.w * 0.6);
    float rimWidth = min(pixel * RESOURCE_RIM_PIXELS, _ResourceMapGrid.w * 0.3);

    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float pattern = _ResourceInks[i].a;
        float marks = lerp(ResourcePattern(pattern, xz, period), ResourcePattern(pattern, xz, period * 2.0), coarser);
        float inside = saturate(distances[i] / smoothing[i] + 0.5);
        float body = saturate((distances[i] - lineWidth) / smoothing[i] + 0.5);
        float rim = saturate((distances[i] + rimWidth) / smoothing[i] + 0.5) - inside;
        float ink = inside * lerp(RESOURCE_INK, lerp(RESOURCE_FILL, RESOURCE_INK * 0.75, marks), body);
        // The pale rim keeps dark products visible on deep water.
        paint = lerp(paint, half4(RESOURCE_RIM_COLOR, 1.0), rim * 0.8);
        paint = lerp(paint, half4(_ResourceInks[i].rgb, 1.0), ink);
    }
    return paint;
}

// Paint the lit, fogged color of a ground or water surface.
half3 ApplyResourceMap(half3 color, float3 positionWS)
{
    if (_ResourceMapGrid.z <= 0.0)
        return color;

    half gray = dot(color, half3(0.2126, 0.7152, 0.0722));
    color = lerp(color, half3(gray, gray, gray), RESOURCE_MUTE);
    color = lerp(color, RESOURCE_PALE, RESOURCE_PALE_AMOUNT);
    half4 paint = ResourcePaint(positionWS);
    return color * (1.0 - paint.a) + paint.rgb;
}

#endif // RESOURCE_MAP_INCLUDED
