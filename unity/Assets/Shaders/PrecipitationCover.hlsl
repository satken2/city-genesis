#ifndef PRECIPITATION_COVER_INCLUDED
#define PRECIPITATION_COVER_INCLUDED

// Heights of whatever is uppermost around the camera, drawn straight down by PrecipitationCover.cs.
TEXTURE2D_FLOAT(_PrecipitationCover);
float4 _PrecipitationCoverArea;     // xy: world xz of its corner, z: texels per meter, w: texels on a side
float4 _PrecipitationCoverHeights;  // x: height of the near plane, y: meters down to the far plane, 0 while there is no map

// Nothing falls below a roof, a bridge, or the ground.
bool IsUnderCover(float3 positionWS)
{
    if (_PrecipitationCoverHeights.y <= 0) return false;
    float2 texel = (positionWS.xz - _PrecipitationCoverArea.xy) * _PrecipitationCoverArea.z;
    if (any(texel < 0) || any(texel >= _PrecipitationCoverArea.w)) return false;
    float depth = LOAD_TEXTURE2D(_PrecipitationCover, int2(texel)).r;
#if UNITY_REVERSED_Z
    depth = 1 - depth;
#endif
    return positionWS.y < _PrecipitationCoverHeights.x - depth * _PrecipitationCoverHeights.y;
}

#endif
