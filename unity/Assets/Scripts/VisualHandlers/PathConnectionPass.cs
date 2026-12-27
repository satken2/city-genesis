using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.Universal;

/// <summary>半透明の水面や計画まで含めて街の彩度を落とし、敷設の案内または指標別の路面色を重ねる。</summary>
internal sealed class PathConnectionPass : ScriptableRenderPass
{
    private readonly Material material;
    internal Material Surface { get; }
    private static readonly ShaderTagId surfaceTag = new ShaderTagId("PathHeatMap");
    private readonly PathConnectionView view;
    private readonly OverlayMeshRenderer background, controls;
    internal Camera Camera { private get; set; }
    private bool drawing;

    private sealed class PassData
    {
        public TextureHandle source;
        public RendererListHandle surfaces;
        public PathConnectionPass pass;
    }

    public PathConnectionPass() : this(null, null, null)
    {
        var shader = Resources.Load<Shader>("Shaders/PathHeatMap");
        if (shader != null && shader.isSupported) Surface = CoreUtils.CreateEngineMaterial(shader);
    }

    public PathConnectionPass(PathConnectionView view, OverlayMeshRenderer background, OverlayMeshRenderer controls)
    {
        this.view = view;
        this.background = background;
        this.controls = controls;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing - (view == null ? 2 : 1);
        requiresIntermediateTexture = true;
        var shader = Resources.Load<Shader>("Shaders/PathConnections");
        if (shader != null && shader.isSupported)
        {
            material = CoreUtils.CreateEngineMaterial(shader);
            if (view != null) material.SetColor("_NetworkColor", view.Color);
        }
        RenderPipelineManager.beginCameraRendering += BeginCamera;
        RenderPipelineManager.endCameraRendering += EndCamera;
    }

    public void Dispose()
    {
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        RenderPipelineManager.endCameraRendering -= EndCamera;
        if (drawing) SetManualDraw(false);
        CoreUtils.Destroy(material);
        CoreUtils.Destroy(Surface);
    }

    private void BeginCamera(ScriptableRenderContext context, Camera target)
    {
        if (material == null || CameraCaptureUtil.IsCapturing) return;
        if (view == null)
        {
            if (Surface == null || !VisualModePath.IsColorMode(VisualModeHandler.Instance.GetMode(InputObjectType.PATH))
                || target != UnityEngine.Camera.main) return;
        }
        else
        {
            if (target != Camera) return;
            SetManualDraw(true);
        }
        target.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(this);
    }

    private void EndCamera(ScriptableRenderContext context, Camera target)
    {
        if (drawing && target == Camera) SetManualDraw(false);
    }

    // 通常の半透明パスと重複して描かない。別のカメラやサムネイルの描画には影響させない。
    private void SetManualDraw(bool manual)
    {
        drawing = manual;
        background.SetManualDraw(manual);
        controls.SetManualDraw(manual);
        foreach (var warning in OverlayMeshRenderer.PlacementWarnings) warning.SetManualDraw(manual);
    }

    public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        var source = resources.cameraColor;
        var desc = graph.GetTextureDesc(source);
        desc.name = "_PathConnectionColor";
        desc.clearBuffer = false;
        var destination = graph.CreateTexture(desc);
        using (var builder = graph.AddRasterRenderPass<PassData>("Path connections", out var data))
        {
            data.source = source;
            data.pass = this;
            if (view == null)
            {
                // カメラのカリング結果と不透明描画の深度を使い、建物や高架に隠れた道を透かさない。
                var list = new RendererListDesc(surfaceTag, frameData.Get<UniversalRenderingData>().cullResults,
                    frameData.Get<UniversalCameraData>().camera)
                {
                    renderQueueRange = RenderQueueRange.opaque,
                    sortingCriteria = SortingCriteria.CommonOpaque
                };
                data.surfaces = graph.CreateRendererList(list);
                builder.UseRendererList(data.surfaces);
                builder.AllowPassCulling(false);
            }
            builder.UseTexture(source, AccessFlags.Read);
            builder.SetRenderAttachment(destination, 0);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
            builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
            {
                Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1, 1, 0, 0), d.pass.material, 0);
                if (d.pass.view == null) ctx.cmd.DrawRendererList(d.surfaces);
                else d.pass.DrawGuides(ctx.cmd);
            });
        }
        resources.cameraColor = destination;
    }

    private static void DrawOverlay(RasterCommandBuffer cmd, OverlayMeshRenderer overlay)
    {
        if (overlay != null && overlay.isActiveAndEnabled && overlay.OverlayMesh.vertexCount > 0)
            cmd.DrawMesh(overlay.OverlayMesh, Matrix4x4.identity, overlay.Material, 0, 0);
    }

    private void DrawGuides(RasterCommandBuffer cmd)
    {
        // 遠景の結合メッシュを上塗りすると隣の棟まで染まるため、個別の元メッシュを使う。
        var buildings = BuildingManager.Instance;
        if (buildings != null)
        {
            foreach (int id in view.FacilityIds)
            {
                var go = buildings.GetBuildingObject(id);
                if (go == null || !go.activeInHierarchy || !go.TryGetComponent<MeshRenderer>(out var renderer)
                    || !renderer.enabled || !GeometryUtility.TestPlanesAABB(view.Planes, renderer.bounds)
                    || !go.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh;
                var matrix = renderer.localToWorldMatrix;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    cmd.DrawMesh(mesh, matrix, material, sub, 1);
            }
        }
        foreach (var lines in view.Lines)
            if (lines != null && lines.OverlayMesh.vertexCount > 0 && GeometryUtility.TestPlanesAABB(view.Planes, lines.OverlayMesh.bounds))
                DrawOverlay(cmd, lines);
        DrawOverlay(cmd, background);
        foreach (var warning in OverlayMeshRenderer.PlacementWarnings) DrawOverlay(cmd, warning);
        DrawOverlay(cmd, controls);
    }
}
