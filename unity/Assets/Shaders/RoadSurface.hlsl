#ifndef CITY_ROAD_SURFACE_INCLUDED
#define CITY_ROAD_SURFACE_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Shaders/RendererFade.hlsl"
#include "Assets/Shaders/RoadRain.hlsl"
#include "Assets/Shaders/RoadSoil.hlsl"
#include "Assets/Shaders/RoadRelief.hlsl"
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
TEXTURE2D(_StoneRelief); // Sampled as _BaseMap is, since the lighting already takes most of the samplers.
float _RoadStone;
float4 _JunctionSoil, _JunctionBank;
float _JunctionNoiseScale;

struct RoadAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    float2 uv : TEXCOORD0;
    float4 paint : TEXCOORD3;
    float3 condition : TEXCOORD5;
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
    float3 state : TEXCOORD5;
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
    output.state = RoadState(input.condition);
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

// 遠景の区画線。UV3 は PathFarModel.LineCoordinates の値で、破線も実線で描く。
float RoadFarLines(float4 paint)
{
    float fromFirst = abs(paint.y) - paint.w;
    float offset = abs(fromFirst - paint.x * max(0, round(fromFirst / paint.x)));
    float across = max(fwidth(paint.y), .0001);
    // 隣の線とつながって路面全体が白くなる前に消す。
    return saturate((.075 - offset) / across + .5) * (1 - smoothstep(.3, .7, across / paint.x));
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

// 亀甲状の割れ目。近い二つの種までの距離が等しい所を割る。
// 種と路盤の露出位置をワールドに固定し、耐久度で変えるのは進行範囲と幅だけにする。
float RoadFissure(float2 p)
{
    float2 cell = floor(p), local = frac(p);
    float first = 8, second = 8;
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
    {
        float2 offset = float2(x,y);
        float3 h = frac((cell + offset).xyx * float3(.1031,.1030,.0973));
        h += dot(h, h.yzx + 33.33);
        float2 seed = frac((h.xx + h.yz) * h.zy);
        float2 v = offset + .08 + seed * .84 - local;
        float r = dot(v,v);
        second = min(second, max(first, r));
        first = min(first, r);
    }
    return sqrt(second) - sqrt(first);
}

// 轍の周りから枝分かれし、傷みが進むと割れた舗装の塊ごと剥がれて砕石が見える。
// 戻り値は白線の残り具合。凹みは光と雨にだけ使い、道路の高さは変えない。
half RoadDecay(float2 p, float damage, float tire, float end, float margin, float detail,
    float3 grit, float scatter, float patch, inout SurfaceData surface, inout half3 normalWS, out half depression)
{
    depression = 0;
    UNITY_BRANCH if (damage <= 0 && end > 3) return 1;
    float stress = 1 - smoothstep(.06, .73, tire);
    float coarse = SAMPLE_TEXTURE2D_LOD(_RoadGrain, sampler_RoadGrain, p * .019, 2).b - .5;
    float field = patch * .96 + coarse * .9 + scatter * .6;
    float damageHere = damage + field * .82 + stress * .17;
    float edge = end - .78 * (1 - smoothstep(0, 1.4, margin)) + field * 1.25 + grit.b * .65;
    float rubble = 1 - smoothstep(.42, 1.35, edge);
    float pit = smoothstep(.79, .88, damageHere + grit.b * .26) * smoothstep(.34,.58,damage);
    float broken = max(pit, rubble);
    float bleaching = smoothstep(0, .56, damage);
    surface.albedo = lerp(surface.albedo, half3(.175,.166,.151), bleaching * saturate(.48 + field));
    surface.smoothness *= 1 - .42 * bleaching;
    float crack = 0;
    UNITY_BRANCH if (detail > 0 && damage > .065)
    {
        float2 warp = SAMPLE_TEXTURE2D_LOD(_RoadGrain, sampler_RoadGrain, p * .12, 2).rg - .5;
        float2 q = p * 2.6 + warp * .5 + float2(scatter, coarse) * .92 + grit.rg * .08;
        float gap = RoadFissure(q);
        float network = smoothstep(.44, .66, damageHere + grit.b * .16) * smoothstep(.12, .32, damage);
        float branch = 1 - smoothstep(.009, .046 + damage * .12 + saturate(.45 + field + grit.b) * .065, gap);
        float seam = abs(tire - .13 + scatter * .33 + patch * .44 + grit.b * .05);
        float longitudinal = (1 - smoothstep(.003, .012 + damage * .042, seam)) * smoothstep(.29,.52,damageHere);
        crack = max(network * branch, longitudinal) * smoothstep(.065,.18,damage) * detail;
        surface.albedo *= 1 - .88 * crack;
    }
    float lip = 4 * pit * (1 - pit);
    float cavity = smoothstep(.94, 1.1, damageHere + scatter * .36) * (1 - smoothstep(.74, 1, damage));
    float rut = stress * damage;
    half3 stones = lerp(half3(.123,.103,.081), half3(.31,.245,.16), saturate(.48 + field * 1.9));
    stones *= max(.18, 1 + scatter * 1.45 + grit.b * 2.4 - rut * .48) * (1 - .66 * cavity);
    surface.albedo = lerp(surface.albedo, stones, broken);
    surface.albedo *= 1 - lip * .77;
    float grass = (1 - smoothstep(.16, .92, edge)) * _DirtVergeColor.a;
    surface.albedo = lerp(surface.albedo, _DirtVergeColor.rgb * max(.4, 1.3 + scatter + grit.b * 2.4), grass);
    surface.smoothness = lerp(surface.smoothness, .065, broken);
    normalWS = normalize(normalWS + float3(grit.r,0,grit.g) * (broken * 1.6 + crack + lip) * detail);
    depression = saturate(pit * (.36 + .52 * rut + cavity) + crack * .45);
    float flake = smoothstep(.45, .71, damage + field * .93 + grit.b * .85);
    return (1 - broken) * (1 - crack) * (1 - flake) * (1 - smoothstep(.04, .85, damage) * .8);
}

// 舗装の粒・色むらは交差点と同じワールド座標。車線に沿う摩耗だけをスプライン座標で求める。
half RoadWear(float3 position, float4 st, float3 state, float distanceToCamera, inout SurfaceData surface,
    inout half3 normalWS, out half paintLeft, out half depression)
{
    paintLeft = 1;
    depression = 0;
    float detail = 1 - smoothstep(65, 190, distanceToCamera);
    float2 p = position.xz;
    float3 grit = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, p * .53).rgb - .5;
    float2 rotated = mul(float2x2(.8,-.6,.6,.8), p);
    float scatter = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, rotated * .085).b - .5;
    float patch = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, p * .0093).b - .5;
    float end = RoadEndDistance(state.yz, float2(st.x, _RoadDistances.x - st.x));
    if (st.w > 0 && _RoadDistances.z > 0)
    {
        float soil = saturate(st.w * 1.65 + scatter * 1.6 + grit.b * .85 + 1 - smoothstep(.75, 1.8, end));
        half3 earth = half3(.155,.117,.080) * (1 + scatter * 1.8 + grit.b * 1.65);
        half3 verge = _DirtVergeColor.rgb * max(.4, 1 + scatter + grit.b * 2.4 + .3 * (1 - smoothstep(.75, 1.8, end)));
        surface.albedo = lerp(earth, verge, soil * .93 * _DirtVergeColor.a);
        surface.smoothness = .095;
        normalWS = normalize(normalWS + float3(grit.r,0,grit.g) * .9 * detail);
        return 1;
    }
    if (_RoadAsphalt < .5) return 1;
    surface.albedo *= max(.5, 1 + patch * .48 + (scatter * .48 + grit.b * .76) * detail);
    surface.smoothness = saturate(surface.smoothness + patch * .18 + scatter * .11);
    if (_RoadDistances.z <= 0 || st.z < .99)
    {
        // 交差点と遠景には車線に沿った距離がない。遠景では割れ目を省き、退色と路盤の色を残す。
        if (_RoadDistances.z <= 0 && state.x > 0 && (_RoadPaintEnabled < .5 || st.z > .99))
            paintLeft = RoadDecay(p, state.x, 1, 10000, 0, _RoadPaintEnabled * detail, grit, scatter, patch, surface, normalWS, depression);
        return .67h;
    }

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
    paintLeft = RoadDecay(p, state.x, d, end, _RoadDistances.z - across, detail,
        grit, scatter, patch, surface, normalWS, depression);
    // 路肩に雪が残り、舗装の摩耗と同じ位置に轍が見える。交差点と遠景では均一な残り方に戻す。
    return lerp(.67h, 1, dust * detail) * (1 - .95h * wear);
}

// Stone setts. The courses of the map run along its U: across the road, except for one course lengthwise along each edge.
// Junctions and distant plates have no position along the road and take the world axes instead. Returns the normal; joint is 1 between the stones.
half3 StonePaving(RoadVaryings input, half3 geomNormalWS, float distanceToCamera, out half3 albedo, out half joint)
{
    static const float CourseFrom = .779, CourseWidth = .19;      // A course of the map (m).
    static const float Depth = .026;
    bool along = _RoadDistances.z > 0 && input.paint.z > .99;
    float2 st = along ? input.paint.xy : input.positionWS.xz;
    float2 stX = ddx(st), stY = ddy(st);
    float3 worldX = ddx(input.positionWS), worldY = ddy(input.positionWS);
    float3 s = float3(1, 0, 0), t = float3(0, 0, 1);
    if (along)
    {
        float turn = stX.x * stY.y - stX.y * stY.x < 0 ? -1 : 1;
        s = SafeNormalize((worldX * stY.y - worldY * stX.y) * turn);
        t = SafeNormalize((worldY * stX.x - worldX * stY.x) * turn);
    }

    float2 q = st.yx, dx = stX.yx, dy = stY.yx;
    float3 u = t, v = s;
    float edge = along ? _RoadDistances.z - abs(st.y) : 1;
    if (edge < CourseWidth)
    {
        float side = st.y < 0 ? 1 : -1;
        q = float2(st.x, CourseFrom + edge);
        dx = float2(stX.x, stX.y * side);
        dy = float2(stY.x, stY.y * side);
        u = s;
        v = t * side;
    }
    float2 scale = _BaseMap_ST.xy;
    dx *= scale.x;
    dy *= scale.x;
    UNITY_BRANCH if (distanceToCamera < ReliefNear)
    {
        float3 eye = GetWorldSpaceNormalizeViewDir(input.positionWS);
        float3 view = float3(dot(eye, u), dot(eye, v), dot(eye, geomNormalWS));
        float depth = Depth * (1 - smoothstep(ReliefNear * .6, ReliefNear, distanceToCamera));
        RELIEF_PARALLAX(q, view, depth, SAMPLE_TEXTURE2D_GRAD(_StoneRelief, sampler_BaseMap, q * scale, dx, dy).b)
    }
    float3 relief = SAMPLE_TEXTURE2D_GRAD(_StoneRelief, sampler_BaseMap, q * scale, dx, dy).rgb;
    float patch = SAMPLE_TEXTURE2D(_RoadGrain, sampler_RoadGrain, input.positionWS.xz * .0093).b - .5;
    albedo = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, q * scale, dx, dy).rgb * _BaseColor.rgb * (1 + patch * .55);
    joint = 1 - smoothstep(.16, .5, relief.b);
    // The joint between the edge course and the courses across.
    float seam = 1 - smoothstep(.004, .016, abs(edge - CourseWidth));
    joint = max(joint, seam * saturate(1 - distanceToCamera / ReliefFar));
    albedo *= 1 - .34 * joint;
    float3 n = ReliefNormal(relief.rg);
    return normalize(u * n.x + v * n.y + geomNormalWS * n.z);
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
    half retention = 1, paintLeft = 1, depression = 0;
    UNITY_BRANCH if (_RoadStone > .5)
    {
        normalWS = StonePaving(input, geomNormalWS, distanceToCamera, surface.albedo, depression);
        surface.smoothness *= 1 - .6h * depression;
    }
    if (_RoadAsphalt > .5 || input.paint.w > 0)
        retention = RoadWear(input.positionWS, input.paint, input.state, distanceToCamera, surface, normalWS, paintLeft, depression);
    // 交差点の UV3.w の負値は入口から続く土の量。中間だけを小石の粒度で崩し、両端は接続先と一致させる。
    float soil = saturate(-1 - input.paint.w);
    float2 planX = ddx(input.positionWS.xz), planY = ddy(input.positionWS.xz);
    UNITY_BRANCH if (input.paint.w < 0 && (soil > 0 || input.paint.z < .999))
    {
        float2 p = input.positionWS.xz;
        float grain;
        float2 bumps = RoadSoilGrain(TEXTURE2D_ARGS(_RoadGrain, sampler_RoadGrain), p, grain).rg;
        float dust = PathDirtFbm(p * 1.13) - .5;
        float macro = PathDirtFbm(p * _JunctionNoiseScale);
        float shoulder = 1 - smoothstep(.20, .98, input.paint.z + grain * .74 + dust * .83);
        float bank = saturate(.13 + .24 * macro + .37 * shoulder - dust * .66);
        float relief = ReliefFade(distanceToCamera), coarse = grain * (1 - .8 * relief);
        float3 earth = RoadSoilColor(_JunctionSoil.rgb, _JunctionBank.rgb, bank, max(.19, .98 + dust * .56 + coarse * 1.42), coarse, shoulder);
        // The unpaved road ends without wheel tracks, in loose stone.
        UNITY_BRANCH if (relief > 0)
        {
            float3 tone;
            float2 slope;
            DirtRelief(sampler_RoadGrain, input.positionWS, geomNormalWS, 0, planX, planY, tone, slope);
            earth *= lerp(1, tone, relief);
            bumps = lerp(bumps, slope, relief);
        }
        float scatter = PathDirtGradNoise(p * 2.6) + grain * .7;
        soil = smoothstep(.06, .94, soil + soil * (1 - soil) * scatter * 1.6);
        // 広がった路肩は草を塗らず、舗装の端から土がのぞくようにする。
        float rim = smoothstep(.04, .68, 1 - input.paint.z + scatter * .42 + grain * .3);
        float onDirt = smoothstep(0, .45, soil);
        float3 verge = _DirtShoulderColor.rgb * max(.42, .96 + dust + grain * 1.75);
        float3 shoulderColor = lerp(earth, verge, _DirtShoulderColor.a * .65);
        surface.albedo = lerp(surface.albedo, shoulderColor, rim * (1 - onDirt));
        soil = lerp(soil, 1, rim * onDirt * .85);
        surface.albedo = lerp(surface.albedo, earth, soil);
        surface.smoothness = lerp(surface.smoothness, .05, soil);
        normalWS = normalize(lerp(normalWS, normalize(geomNormalWS + float3(bumps.x, 0, bumps.y) * 1.105), soil));
        retention = lerp(retention, lerp(.75h, 1, shoulder), soil);
        paintLeft *= 1 - soil;
    }
    float paint = 0;
    if (input.paint.z > .99 && _RoadStone < .5)
    {
        if (_RoadPaintEnabled > .5)
            paint = max(RoadLines(input.paint.xy), RoadMask(input.paint.xy) * (1 - smoothstep(400, 540, distanceToCamera)));
        else
            paint = RoadFarLines(input.paint);
        paint *= paintLeft;
    }
    surface.albedo = lerp(surface.albedo, half3(.78,.78,.72), paint);
    surface.smoothness = lerp(surface.smoothness, .28, paint);
    normalWS = normalize(lerp(normalWS, geomNormalWS, paint * 0.4h));
    // 舗装の外側の土は隣接する草地と一緒に白くなる。
    half threshold = input.paint.w > 0 && _RoadDistances.z > 0 ? 0 : RoadSnowThreshold;
    half snow = SnowCoverage(input.positionWS, geomNormalWS.y, retention, threshold);
    if ((_RoadAsphalt > .5 || _RoadStone > .5) && _RoadDistances.w > .5 && input.paint.z > .99)
        ApplyRoadRain(TEXTURE2D_ARGS(_RoadGrain, sampler_RoadGrain), input.positionWS.xz, distanceToCamera,
            geomNormalWS, (1 - paint * .65h) * (1 - snow), depression, surface, normalWS);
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
