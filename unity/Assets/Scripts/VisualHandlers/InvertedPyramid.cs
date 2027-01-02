using System.Collections.Generic;
using UnityEngine;

/// <summary>Mesh of an inverted square pyramid pointing at a place, with its tip at the origin.</summary>
public static class InvertedPyramid
{
    /// <summary>Faces have separate vertices for flat shading. The caller owns the mesh.</summary>
    public static Mesh Create(string name, float height, float halfWidth)
    {
        var tip = Vector3.zero;
        var corners = new[]
        {
            new Vector3(-halfWidth, height, -halfWidth),
            new Vector3(halfWidth, height, -halfWidth),
            new Vector3(halfWidth, height, halfWidth),
            new Vector3(-halfWidth, height, halfWidth),
        };
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = Vector3.Cross(b - a, c - a).normalized;
            foreach (var v in new[] { a, b, c })
            {
                triangles.Add(vertices.Count);
                vertices.Add(v);
                normals.Add(normal);
            }
        }
        for (int i = 0; i < 4; i++) AddTriangle(corners[i], corners[(i + 1) % 4], tip);
        AddTriangle(corners[0], corners[3], corners[2]);
        AddTriangle(corners[0], corners[2], corners[1]);

        var result = new Mesh { name = name };
        result.SetVertices(vertices);
        result.SetNormals(normals);
        result.SetTriangles(triangles, 0);
        result.RecalculateBounds();
        return result;
    }
}
