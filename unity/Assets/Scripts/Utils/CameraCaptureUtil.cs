using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Capture the camera view as an encoded image for save-data and asset manager previews.
/// Render the camera directly to a texture, rather than capturing the screen, so overlay UI (Canvas / OnGUI) is excluded.
/// </summary>
public static class CameraCaptureUtil
{
    /// <summary>
    /// Return a width x height PNG, retaining the camera's vertical field of view even if the aspect ratio differs from the screen.
    /// Render at twice the dimensions and downsample to avoid detail aliasing from a single reduction.
    /// </summary>
    public static byte[] CapturePng(Camera camera, int width, int height)
    {
        return Capture(camera, width, height, texture => texture.EncodeToPNG());
    }

    /// <summary>Return a width x height JPEG using the same supersampled capture pipeline as <see cref="CapturePng"/>.</summary>
    public static byte[] CaptureJpg(Camera camera, int width, int height, int quality = 90)
    {
        return Capture(camera, width, height, texture => texture.EncodeToJPG(quality));
    }

    /// <summary>True while Capture is rendering offscreen so presentation-only screen blurs can be skipped.</summary>
    public static bool IsCapturing { get; private set; }

    private static byte[] Capture(Camera camera, int width, int height, Func<Texture2D, byte[]> encode)
    {
        Texture2D texture = CaptureTexture(camera, width, height);
        try
        {
            return encode(texture);
        }
        finally
        {
            UnityEngine.Object.Destroy(texture);
        }
    }

    /// <summary>Return the same supersampled capture as an RGB24 texture whose row 0 is the bottom edge. The caller destroys it.</summary>
    public static Texture2D CaptureTexture(Camera camera, int width, int height)
    {
        RenderTexture large = RenderTexture.GetTemporary(width * 2, height * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture small = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture previousActive = RenderTexture.active;
        var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
        bool previousCapturing = IsCapturing;
        IsCapturing = true;
        bool done = false;
        try
        {
            var request = new RenderPipeline.StandardRequest { destination = large };
            if (RenderPipeline.SupportsRenderRequest(camera, request))
            {
                RenderPipeline.SubmitRenderRequest(camera, request);
            }
            else
            {
                RenderTexture previousTarget = camera.targetTexture;
                camera.targetTexture = large;
                camera.Render();
                camera.targetTexture = previousTarget;
            }
            Graphics.Blit(large, small);
            RenderTexture.active = small;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply(false);
            done = true;
            return texture;
        }
        finally
        {
            IsCapturing = previousCapturing;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(large);
            RenderTexture.ReleaseTemporary(small);
            if (!done) UnityEngine.Object.Destroy(texture);
        }
    }
}
