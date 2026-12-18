using System.Collections.Generic;
using UnityEngine;

/// <summary>交差点の設備を材質ごとにまとめる。共有モデルの頂点は読み出したまま保持し、配置先だけが結合後のメッシュを所有する。</summary>
internal sealed class IntersectionEquipmentMesh
{
    /// <summary>原点をモデルのルートに揃えた部品。材質はサブメッシュごとに保持する。</summary>
    internal sealed class Part
    {
        public Vector3[] Vertices;
        public Vector3[] Normals;
        public Vector2[] Uv;
        public int[][] Triangles;
        public Material[] Materials;
    }

    private readonly List<Vector3> vertices = new();
    private readonly List<Vector3> normals = new();
    private readonly List<Vector2> uv = new();
    private readonly Dictionary<Material, List<int>> triangles = new();
    private readonly List<Material> materials = new();

    public void Append(List<Part> parts, Matrix4x4 matrix)
    {
        // 信号機のアームのように長さだけを変える部品があるため、法線には逆転置行列を使う。
        Matrix4x4 normalMatrix = matrix.inverse.transpose;
        foreach (var part in parts)
        {
            int start = vertices.Count;
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                vertices.Add(matrix.MultiplyPoint3x4(part.Vertices[i]));
                normals.Add(part.Normals.Length == part.Vertices.Length ? normalMatrix.MultiplyVector(part.Normals[i]).normalized : Vector3.up);
                uv.Add(part.Uv.Length == part.Vertices.Length ? part.Uv[i] : Vector2.zero);
            }
            for (int sub = 0; sub < part.Triangles.Length; sub++)
            {
                Material material = part.Materials[sub];
                if (!triangles.TryGetValue(material, out var list))
                {
                    triangles[material] = list = new List<int>();
                    materials.Add(material);
                }
                foreach (int index in part.Triangles[sub]) list.Add(start + index);
            }
        }
    }

    public MeshRenderer Create(Transform parent, string name)
    {
        var mesh = new Mesh { name = name };
        if (vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        mesh.subMeshCount = materials.Count;
        for (int i = 0; i < materials.Count; i++) mesh.SetTriangles(triangles[materials[i]], i);
        mesh.RecalculateBounds();

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials.ToArray();
        go.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        return renderer;
    }

    public static bool Extract(string path, List<Part> parts)
    {
        GameObject prefab = ModelManager.Instance.GetModel(path);
        if (prefab == null) return false;
        Matrix4x4 rootInverse = prefab.transform.worldToLocalMatrix;
        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            var renderer = filter.GetComponent<MeshRenderer>();
            if (mesh == null || renderer == null) continue;
            if (!mesh.isReadable)
            {
                Debug.LogWarning($"[IntersectionEquipmentMesh] {path} のメッシュが Read/Write 無効のため読めません。");
                return false;
            }
            Matrix4x4 local = rootInverse * filter.transform.localToWorldMatrix;
            Matrix4x4 normalLocal = local.inverse.transpose;
            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            Vector2[] uv = mesh.uv;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = local.MultiplyPoint3x4(vertices[i]);
            for (int i = 0; i < normals.Length; i++) normals[i] = normalLocal.MultiplyVector(normals[i]).normalized;
            Material[] source = renderer.sharedMaterials;
            var submeshes = new List<int[]>();
            var materials = new List<Material>();
            for (int sub = 0; sub < mesh.subMeshCount && sub < source.Length; sub++)
            {
                if (source[sub] == null) continue;
                submeshes.Add(mesh.GetTriangles(sub));
                materials.Add(RoadPath.GetOrCreateRoadMaterial(source[sub]));
            }
            if (submeshes.Count == 0) continue;
            parts.Add(new Part { Vertices = vertices, Normals = normals, Uv = uv, Triangles = submeshes.ToArray(), Materials = materials.ToArray() });
        }
        return parts.Count > 0;
    }
}
