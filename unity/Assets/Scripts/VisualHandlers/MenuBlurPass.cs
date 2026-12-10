using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Uniform out-of-focus disk blur pass for the 3D scene while the system menu (save_load) is open.
/// Runs before URP post-processing (Resources/Shaders/MenuBlur.shader), matching DioramaBlurPass.
/// </summary>
public sealed class MenuBlurPass : ScriptableRenderPass
{
    private const int DownsamplePass = 0;
    private const int GatherPass = 1;

    private static readonly int ParamsId = Shader.PropertyToID("_MenuBlurParams");
    private static readonly int HalfTexelId = Shader.PropertyToID("_MenuBlurHalfTexel");

    private readonly Material material;
    private float maxRadiusRatio;

    private class PassData
    {
        public Material material;
        public Vector4 parameters;
        public Vector4 halfTexel;
        public TextureHandle source;
        public TextureHandle downsampled;
        public TextureHandle destination;
    }

    public MenuBlurPass()
    {
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        requiresIntermediateTexture = true;
        Shader shader = Resources.Load<Shader>("Shaders/MenuBlur");
        if (shader != null) material = CoreUtils.CreateEngineMaterial(shader);
    }

    /// <param name="maxRadiusRatio">Blur radius as a fraction of screen height.</param>
    public void Setup(float maxRadiusRatio)
    {
        this.maxRadiusRatio = maxRadiusRatio;
    }

    public void Dispose()
    {
        CoreUtils.Destroy(material);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (material == null) return;
        UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();

        TextureHandle source = resourceData.cameraColor;
        TextureDesc desc = renderGraph.GetTextureDesc(source);
        desc.name = "_MenuBlurColor";
        desc.msaaSamples = MSAASamples.None;
        desc.useMipMap = false;
        desc.clearBuffer = false;
        desc.filterMode = FilterMode.Bilinear;
        TextureHandle destination = renderGraph.CreateTexture(desc);

        TextureDesc halfDesc = desc;
        halfDesc.sizeMode = TextureSizeMode.Explicit;
        halfDesc.width = Mathf.Max(1, desc.width / 2);
        halfDesc.height = Mathf.Max(1, desc.height / 2);
        halfDesc.wrapMode = TextureWrapMode.Clamp;
        halfDesc.name = "_MenuBlurDownsampled";
        TextureHandle downsampled = renderGraph.CreateTexture(halfDesc);

        using (var builder = renderGraph.AddUnsafePass<PassData>("Menu Blur", out var passData))
        {
            passData.material = material;
            passData.parameters = new Vector4(maxRadiusRatio * desc.height * 0.5f, 0f, 0f, 0f);
            passData.halfTexel = new Vector4(1f / halfDesc.width, 1f / halfDesc.height, 0f, 0f);
            passData.source = source;
            passData.downsampled = downsampled;
            passData.destination = destination;

            builder.UseTexture(source, AccessFlags.Read);
            builder.UseTexture(downsampled, AccessFlags.ReadWrite);
            builder.UseTexture(destination, AccessFlags.Write);

            builder.SetRenderFunc(static (PassData data, UnsafeGraphContext context) =>
            {
                CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                RTHandle sourceHandle = data.source;
                RTHandle downsampledHandle = data.downsampled;
                RTHandle destinationHandle = data.destination;

                data.material.SetVector(ParamsId, data.parameters);
                data.material.SetVector(HalfTexelId, data.halfTexel);

                Blitter.BlitCameraTexture(cmd, sourceHandle, downsampledHandle, data.material, DownsamplePass);
                Blitter.BlitCameraTexture(cmd, downsampledHandle, destinationHandle, data.material, GatherPass);
            });
        }

        resourceData.cameraColor = destination;
    }
}
