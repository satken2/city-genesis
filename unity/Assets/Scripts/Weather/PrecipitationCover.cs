using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The heights of whatever is uppermost around the camera, drawn straight down into a depth texture. Rain and snow are not drawn below them
/// (PrecipitationCover.hlsl), which keeps platforms under a roof, halls, and everything under the ground dry without knowing what they are.
/// Only needed where a camera can go below something, and only drawn again as it moves and as its surroundings load.
/// </summary>
internal sealed class PrecipitationCover : IDisposable
{
    private const int Size = 512;
    private const float Reach = 64f;                     // Beyond the particles ahead of the camera.
    private const float Above = 150f, Below = 50f;       // A roof higher than this above the camera is not seen.
    private const float Step = 8f, Interval = 1f;
    private static readonly int Map = Shader.PropertyToID("_PrecipitationCover");
    private static readonly int Area = Shader.PropertyToID("_PrecipitationCoverArea"), Heights = Shader.PropertyToID("_PrecipitationCoverHeights");

    private Camera camera;
    private RenderTexture depth;
    private Vector3 drawn;
    private float nextDraw;

    /// <summary>Call every frame after the camera has moved.</summary>
    public void Refresh(Camera view, bool needed)
    {
        // Enabled for the one frame it draws in, ahead of the camera it serves.
        if (camera != null) camera.enabled = false;
        if (!needed || view == null)
        {
            if (nextDraw > 0f) Shader.SetGlobalVector(Heights, Vector4.zero);
            nextDraw = 0f;
            return;
        }
        Vector3 eye = view.transform.position;
        if (Time.unscaledTime < nextDraw && (eye - drawn).sqrMagnitude < Step * Step) return;
        if (camera == null) Create();
        nextDraw = Time.unscaledTime + Interval;
        drawn = eye;
        camera.cullingMask = view.cullingMask;
        camera.depth = view.depth - 1f;
        camera.transform.SetPositionAndRotation(eye + Vector3.up * Above, Quaternion.Euler(90f, 0f, 0f));
        camera.enabled = true;
        Shader.SetGlobalTexture(Map, depth);
        Shader.SetGlobalVector(Area, new Vector4(eye.x - Reach, eye.z - Reach, Size / (2f * Reach), Size));
        Shader.SetGlobalVector(Heights, new Vector4(eye.y + Above - camera.nearClipPlane, camera.farClipPlane - camera.nearClipPlane, 0f, 0f));
    }

    private void Create()
    {
        // The pipeline draws only depth into a target of this format.
        depth = new RenderTexture(Size, Size, 32, RenderTextureFormat.Depth) { name = "PrecipitationCover", filterMode = FilterMode.Point };
        camera = new GameObject("PrecipitationCover").AddComponent<Camera>();
        camera.orthographic = true;
        camera.orthographicSize = Reach;
        camera.aspect = 1f;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = Above + Below;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.allowHDR = camera.allowMSAA = camera.useOcclusionCulling = false;
        camera.targetTexture = depth;
        var data = camera.GetUniversalAdditionalCameraData();
        data.renderShadows = data.renderPostProcessing = false;
        data.requiresColorOption = data.requiresDepthOption = CameraOverrideOption.Off;
        data.volumeLayerMask = 0;
    }

    public void Dispose()
    {
        Shader.SetGlobalVector(Heights, Vector4.zero);
        if (camera != null) UnityEngine.Object.Destroy(camera.gameObject);
        if (depth == null) return;
        depth.Release();
        UnityEngine.Object.Destroy(depth);
    }
}
