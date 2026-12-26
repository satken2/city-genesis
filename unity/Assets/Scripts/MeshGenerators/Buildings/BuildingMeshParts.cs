using System.Collections.Generic;
using UnityEngine;

/// <summary>棟や設備を描く頂点をまとめ、同じ材質を使う面を一つのサブメッシュにする。</summary>
internal sealed class BuildingMeshParts
{
    public readonly List<Vector3> vertices = new List<Vector3>();
    public readonly List<Vector2> uvs = new List<Vector2>();
    public List<Vector2> uv2;
    public readonly List<Material> materials = new List<Material>();
    public readonly List<List<int>> triangles = new List<List<int>>();

    public List<int> TrianglesFor(Material material)
    {
        int index = materials.IndexOf(material);
        if (index >= 0) return triangles[index];
        materials.Add(material);
        triangles.Add(new List<int>());
        return triangles[triangles.Count - 1];
    }

    public Mesh ToMesh()
    {
        var mesh = new Mesh
        {
            indexFormat = vertices.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16,
        };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        if (uv2 != null)
        {
            while (uv2.Count < vertices.Count) uv2.Add(Vector2.zero);
            mesh.SetUVs(1, uv2);
        }
        mesh.subMeshCount = triangles.Count;
        for (int i = 0; i < triangles.Count; i++)
        {
            mesh.SetTriangles(triangles[i], i);
        }
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
