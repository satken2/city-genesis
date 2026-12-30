using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.Universal;

/// <summary>半透明の水面や計画まで含めて街の彩度を落とし、敷設の案内または道路・建物の指標色を重ねる。</summary>
internal sealed class PathConnectionPass : ScriptableRenderPass
{
    private readonly Material material;
    internal Material Surface { get; }
    private readonly Dictionary<Color32, Material> buildingMaterials = new();
    private static readonly ShaderTagId surfaceTag = new ShaderTagId("PathHeatMap");
    private static readonly ShaderTagId[] previewTags = {
        new("UniversalForward"), new("UniversalForwardOnly"), new("SRPDefaultUnlit")
    };
    private static readonly int previewSource = Shader.PropertyToID("_PreviewSource");
    private static readonly ShaderTagId fadeDepthTag = new ShaderTagId("BuildingHeatDepth");
    private static readonly ShaderTagId fadeColorTag = new ShaderTagId("BuildingHeatFade");
    private readonly PathConnectionView view;
    private readonly OverlayMeshRenderer background, controls;
    internal Camera Camera { private get; set; }
    internal OverlayMeshRenderer Earthwork { private get; set; }
    private bool drawing;

    private sealed class PassData
    {
        public TextureHandle source;
        public RendererListHandle surfaces, previews;
        public PathConnectionPass pass;
    }

    private sealed class FadeData
    {
        public RendererListHandle depth, color;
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

    // 遠景の結合は同じ材質の棟をまとめる。個別のプロパティブロックを持たせず、表示色ごとに共有する。
    internal Material BuildingMaterial(Color32 color)
    {
        if (Surface == null) return null;
        if (buildingMaterials.TryGetValue(color, out var shared)) return shared;
        shared = CoreUtils.CreateEngineMaterial(Surface.shader);
        shared.SetColor("_BaseColor", color);
        shared.SetFloat("_Building", 1f);
        buildingMaterials.Add(color, shared);
        return shared;
    }

    public void Dispose()
    {
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        RenderPipelineManager.endCameraRendering -= EndCamera;
        if (drawing) SetManualDraw(false);
        CoreUtils.Destroy(material);
        CoreUtils.Destroy(Surface);
        foreach (var shared in buildingMaterials.Values) CoreUtils.Destroy(shared);
        buildingMaterials.Clear();
    }

    private void BeginCamera(ScriptableRenderContext context, Camera target)
    {
        if (material == null || CameraCaptureUtil.IsCapturing) return;
        if (view == null)
        {
            var modes = VisualModeHandler.Instance;
            if (Surface == null || modes == null || !(modes.HeatMapActive || modes.DrawFadedBuildings)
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
        if (Earthwork != null) Earthwork.SetManualDraw(manual);
        background.SetManualDraw(manual);
        controls.SetManualDraw(manual);
        foreach (var warning in OverlayMeshRenderer.PlacementWarnings) warning.SetManualDraw(manual);
    }

    public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
    {
        var modes = VisualModeHandler.Instance;
        if (view != null || modes.HeatMapActive) RecordColors(graph, frameData);
        if (view == null && modes.DrawFadedBuildings) RecordFadedBuildings(graph, frameData);
    }

    // 指標色を元の深度で描き終えてから、透過対象の建物の中で一番手前の面だけを重ねる。
    private static void RecordFadedBuildings(RenderGraph graph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        var culling = frameData.Get<UniversalRenderingData>().cullResults;
        var camera = frameData.Get<UniversalCameraData>().camera;
        RendererListHandle Buildings(ShaderTagId tag) => graph.CreateRendererList(new RendererListDesc(tag, culling, camera)
        {
            renderQueueRange = RenderQueueRange.transparent,
            sortingCriteria = SortingCriteria.CommonOpaque
        });
        using var builder = graph.AddRasterRenderPass<FadeData>("Faded buildings", out var data);
        data.depth = Buildings(fadeDepthTag);
        data.color = Buildings(fadeColorTag);
        builder.UseRendererList(data.depth);
        builder.UseRendererList(data.color);
        builder.SetRenderAttachment(resources.cameraColor, 0, AccessFlags.ReadWrite);
        builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
        builder.SetRenderFunc(static (FadeData d, RasterGraphContext ctx) =>
        {
            ctx.cmd.DrawRendererList(d.depth);
            ctx.cmd.DrawRendererList(d.color);
        });
    }

    private void RecordColors(RenderGraph graph, ContextContainer frameData)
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
            var culling = frameData.Get<UniversalRenderingData>().cullResults;
            var camera = frameData.Get<UniversalCameraData>().camera;
            // プレビューが画面外でも、街の減彩と案内の描画は必要。
            builder.AllowPassCulling(false);
            data.previews = graph.CreateRendererList(new RendererListDesc(previewTags, culling, camera)
            {
                renderQueueRange = RenderQueueRange.opaque,
                renderingLayerMask = PreviewLook.PreviewLayer,
                sortingCriteria = SortingCriteria.CommonOpaque,
                overrideMaterial = material,
                overrideMaterialPassIndex = 2
            });
            builder.UseRendererList(data.previews);
            if (view == null)
            {
                // 地形や高架など、不透明な物体で隠れた面には色を重ねない。
                var list = new RendererListDesc(surfaceTag, culling, camera)
                {
                    renderQueueRange = RenderQueueRange.opaque,
                    sortingCriteria = SortingCriteria.CommonOpaque
                };
                data.surfaces = graph.CreateRendererList(list);
                builder.UseRendererList(data.surfaces);
            }
            builder.UseTexture(source, AccessFlags.Read);
            builder.SetRenderAttachment(destination, 0);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
            builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
            {
                Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1, 1, 0, 0), d.pass.material, 0);
                if (d.pass.view == null) ctx.cmd.DrawRendererList(d.surfaces);
                else DrawOverlay(ctx.cmd, d.pass.Earthwork);
                d.pass.material.SetTexture(previewSource, d.source);
                ctx.cmd.DrawRendererList(d.previews);
                if (d.pass.view != null) d.pass.DrawGuides(ctx.cmd);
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
