#ifndef CITY_GENESIS_RENDERER_FADE_INCLUDED
#define CITY_GENESIS_RENDERER_FADE_INCLUDED

// 描画物を網点で現し、消す(BuildingPresentation がレンダラーごとの値 unity_RendererUserValue で段階を渡す)。
// 網点は URP の LOD クロスフェードと同じ画像を使う。0 は通常の描画、0x200 が段階付き、0x100 が消えていく側、下位8ビットが段階。
// 同じ段階の現れる側と消えていく側は網点の画素をちょうど分け合うので、入れ替えの途中に穴も重なりもできない。
// Core.hlsl の後に読み込む。
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

void RendererFadeClip(float4 positionCS)
{
    uint value = unity_RendererUserValue;
    if (value == 0) return;
    half dither = SAMPLE_TEXTURE2D(_DitheringTexture, sampler_PointRepeat, positionCS.xy * _DitheringTextureInvSize).a;
    uint texel = (uint)(dither * 255.0 + 0.5);
    uint level = value & 0xFF;
    bool shown = (value & 0x100) != 0 ? texel >= level : texel < level;
    clip(shown ? 1 : -1);
}

#endif
