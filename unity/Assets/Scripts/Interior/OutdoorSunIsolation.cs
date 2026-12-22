using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Keeps outdoor sunlight off renderers on <see cref="InteriorMode.InteriorLightLayer"/> while the view is inside a room or a vehicle.
/// Rooms and rides never overlap, so one saved state is enough.
/// </summary>
internal static class OutdoorSunIsolation
{
    private static Light isolatedSun;
    private static UniversalAdditionalLightData isolatedSunData;
    private static RenderingLayerMask savedLightLayers;
    private static bool savedCustomShadowLayers;
    private static RenderingLayerMask savedShadowLayers;

    public static void Begin()
    {
        End();
        Light sun = RenderSettings.sun;
        if (sun == null) return;
        var data = sun.GetUniversalAdditionalLightData();
        if (data == null) return;

        isolatedSun = sun;
        isolatedSunData = data;
        savedLightLayers = data.renderingLayers;
        savedCustomShadowLayers = data.customShadowLayers;
        savedShadowLayers = data.shadowRenderingLayers;

        uint sunMask = (uint)savedLightLayers & ~InteriorMode.InteriorLightLayer;
        if (sunMask == 0u) sunMask = 1u;
        data.renderingLayers = sunMask;
        if (savedCustomShadowLayers)
        {
            uint shadowMask = (uint)savedShadowLayers & ~InteriorMode.InteriorLightLayer;
            if (shadowMask == 0u) shadowMask = 1u;
            data.shadowRenderingLayers = shadowMask;
        }
    }

    public static void End()
    {
        if (isolatedSun != null && isolatedSunData != null)
        {
            isolatedSunData.renderingLayers = savedLightLayers;
            isolatedSunData.customShadowLayers = savedCustomShadowLayers;
            isolatedSunData.shadowRenderingLayers = savedShadowLayers;
        }
        isolatedSun = null;
        isolatedSunData = null;
    }
}
