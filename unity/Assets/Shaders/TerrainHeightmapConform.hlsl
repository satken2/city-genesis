// 地形高さマップによるGPU地形追従の共通ヘッダー。
// DepthOffsetSimpleLit.shader 等の頂点シェーダー前にインクルードして使用する。
//
// 原理:
//   HeightmapTextureManager が生成した _TerrainHeightmap (RFloat または RHalf) から
//   ワールドXZ座標に対応する地形高さをサンプリングし、頂点のY座標に加算する。
//   これによりCPU側で Terrain.SampleHeight を呼び出さずに
//   建物や道路が地形に追従するようになる。
//
// 使い方:
//   1. シェーダーのプロパティに _TerrainHeightmap, _TerrainHeightmapSize,
//      _MapOriginXZ, _TerrainHeightScale, _TerrainHeightOffset, _GpuTerrainConform を追加。
//   2. 頂点シェーダーの出力位置に対して ApplyGpuTerrainConform を呼ぶ。
//   3. HeightmapTextureManager が Shader.SetGlobalXxx でこれらのプロパティを更新する。

#ifndef TERRAIN_HEIGHTMAP_CONFORM_INCLUDED
#define TERRAIN_HEIGHTMAP_CONFORM_INCLUDED

// HeightmapTextureManager から Shader.SetGlobalXxx で設定されるグローバルプロパティ
TEXTURE2D(_TerrainHeightmap);

// 地形高さマップのパラメータ (Shader.SetGlobalVector 経由で設定)
// x: マップのワールドサイズ幅, y: マップのワールドサイズ奥行き
// z: テクスチャ解像度幅, w: テクスチャ解像度奥行き
float4 _TerrainHeightmapSize;

// 地形高さマップの原点 (Shader.SetGlobalVector 経由で設定)
// x: 原点のワールドX座標, y: 原点のワールドZ座標
float4 _MapOriginXZ;

// 高さマップのエンコードパラメータ
float _TerrainHeightScale;
float _TerrainHeightOffset;

// GPU地形追従が有効かどうか (1.0 = 有効, 0.0 = 無効)
float _GpuTerrainConform;

/// <summary>
/// ワールド座標から地形高さマップをサンプリングしてterrainHeightを返す。
/// _GpuTerrainConform が 0 の場合は 0 を返す（CPU追従にフォールバック）。
/// </summary>
float SampleTerrainHeight(float3 worldPos)
{
    if (_GpuTerrainConform < 0.5)
        return 0.0;

    // ワールドXZ → テクセル格子座標。
    // テクセル(i,j)は「ワールド格子点 原点+(i,j)×テクセルサイズ」の標高を保持する。
    // RFloat テクスチャを WebGPU の float32-filterable 非対応環境でも読めるよう、
    // 4 テクセルを Load して手動バイリニア補間する。
    int2 maxIdx = int2(_TerrainHeightmapSize.zw) - 1;
    float2 grid = (worldPos.xz - _MapOriginXZ.xy) / _TerrainHeightmapSize.xy * _TerrainHeightmapSize.zw;
    float2 clamped = clamp(grid, float2(0.0, 0.0), float2(maxIdx));
    int2 p0 = (int2)floor(clamped);
    int2 p1 = min(p0 + 1, maxIdx);
    float2 f = clamped - float2(p0);

    float h00 = LOAD_TEXTURE2D(_TerrainHeightmap, int2(p0.x, p0.y)).r;
    float h10 = LOAD_TEXTURE2D(_TerrainHeightmap, int2(p1.x, p0.y)).r;
    float h01 = LOAD_TEXTURE2D(_TerrainHeightmap, int2(p0.x, p1.y)).r;
    float h11 = LOAD_TEXTURE2D(_TerrainHeightmap, int2(p1.x, p1.y)).r;
    float encodedHeight = lerp(lerp(h00, h10, f.x), lerp(h01, h11, f.x), f.y);

    // デコード: worldHeight = encoded * scale + offset
    return encodedHeight * _TerrainHeightScale + _TerrainHeightOffset;
}

/// <summary>
/// 頂点のワールド座標に地形高さを適用する。
/// オブジェクトのY座標が相対高さ（relY）として設定されている場合、
/// vertex出力の positionWS.y に地形高さを加算するだけでよい。
/// この関数は頂点シェーダーの出力に対して呼ぶ。
/// </summary>
float3 ApplyGpuTerrainConform(float3 positionWS)
{
    float terrainHeight = SampleTerrainHeight(positionWS);
    positionWS.y += terrainHeight;
    return positionWS;
}

#endif // TERRAIN_HEIGHTMAP_CONFORM_INCLUDED