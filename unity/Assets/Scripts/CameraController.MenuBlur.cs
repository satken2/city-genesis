using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public partial class CameraController
{
    private const float MenuBlurRadius = 0.018f; // Blur radius as a fraction of screen height.

    private MenuBlurPass menuBlurPass;
    private bool menuBlurSubscribed;

    private bool IsMenuBlurActive => TrafficClock.MenuPaused;

    /// <summary>Switch out-of-focus blur immediately with TrafficClock.MenuPaused. Call once per frame.</summary>
    private void UpdateMenuBlur()
    {
        bool active = IsMenuBlurActive;
        if (active != menuBlurSubscribed) SetMenuBlurSubscribed(active);
    }

    private void SetMenuBlurSubscribed(bool subscribed)
    {
        menuBlurSubscribed = subscribed;
        if (subscribed)
        {
            menuBlurPass ??= new MenuBlurPass();
            RenderPipelineManager.beginCameraRendering += EnqueueMenuBlurPass;
        }
        else
        {
            RenderPipelineManager.beginCameraRendering -= EnqueueMenuBlurPass;
        }
    }

    // Inject only into this main camera and skip offscreen thumbnail captures so saved thumbnails stay sharp.
    private void EnqueueMenuBlurPass(ScriptableRenderContext context, Camera renderingCamera)
    {
        if (renderingCamera != cam || CameraCaptureUtil.IsCapturing || !IsMenuBlurActive) return;
        menuBlurPass.Setup(MenuBlurRadius);
        renderingCamera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(menuBlurPass);
    }

    private void DisposeMenuBlur()
    {
        if (menuBlurSubscribed)
        {
            RenderPipelineManager.beginCameraRendering -= EnqueueMenuBlurPass;
            menuBlurSubscribed = false;
        }
        menuBlurPass?.Dispose();
        menuBlurPass = null;
    }
}
