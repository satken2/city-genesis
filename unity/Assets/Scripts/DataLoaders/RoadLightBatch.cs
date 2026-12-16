using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 街灯は灯具の下の光だまりと光点、車は左右の光点だけをまとめて描く。
/// 位置と寸法は配置行列に収め、灯りごとに Light や Renderer を作らない。
/// </summary>
internal sealed class RoadLightBatch : System.IDisposable
{
    private readonly bool street;
    private Mesh mesh;
    private Material material;
    public RoadLightBatch(bool street) => this.street = street;

    public void Draw(Camera camera, List<Matrix4x4> poses)
    {
        if (poses.Count == 0 || camera == null || NightLights.Level <= 0f || UndergroundView.IsActive || InteriorMode.IsIsolatedStage) return;
        if (mesh == null)
        {
            var shader = Resources.Load<Shader>("Shaders/RoadLights");
            if (shader == null) return;
            material = new Material(shader) { enableInstancing = true };
            mesh = CreateMesh(street);
        }
        // RenderTexture を使う撮影でも通常のシーンと同じ灯りを描く。描画先はカメラのレイヤーで絞る。
        var parameters = new RenderParams(material)
        {
            shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off
        };
        const int limit = 511;
        for (int i = 0; i < poses.Count; i += limit)
            Graphics.RenderMeshInstanced(parameters, mesh, 0, poses, Mathf.Min(limit, poses.Count - i), i);
    }

    private static Mesh CreateMesh(bool street)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector3>();
        var triangles = new List<int>();
        void Glow(Vector3 center)
        {
            int i = vertices.Count;
            for (int j = 0; j < 4; j++)
            {
                vertices.Add(center);
                uv.Add(new Vector3(j < 2 ? -1 : 1, j == 0 || j == 3 ? -1 : 1, street ? 1 : 2));
            }
            triangles.AddRange(new[] { i, i+1, i+2, i, i+2, i+3 });
        }
        if (street)
        {
            // 深度から路面を復元する範囲。内側の面を描き、運転席が範囲内に入っても光を残す。
            for (int i = 0; i < 8; i++)
            {
                vertices.Add(new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -.34f : .34f, (i & 4) == 0 ? -1 : 1));
                uv.Add(Vector3.zero);
            }
            triangles.AddRange(new[] {
                0,3,2, 0,1,3, 4,7,5, 4,6,7, 0,6,4, 0,2,6,
                1,7,3, 1,5,7, 0,5,1, 0,4,5, 2,7,6, 2,3,7 });
            Glow(Vector3.up);
        }
        else
        {
            Glow(Vector3.left);
            Glow(Vector3.right);
        }
        var result = new Mesh { name = street ? "Street lights" : "Headlights" };
        result.SetVertices(vertices);
        result.SetUVs(0, uv);
        result.SetTriangles(triangles, 0);
        result.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        result.UploadMeshData(true);
        return result;
    }

    public void Dispose()
    {
        if (mesh != null) Object.Destroy(mesh);
        if (material != null) Object.Destroy(material);
    }
}
