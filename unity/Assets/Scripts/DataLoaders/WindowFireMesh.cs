using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 点灯用の窓面から一棟分の炎をまとめる。各窓の二枚の炎はシェーダーで半周期ずらし、
/// 片方が燃え尽きる間も窓の根元にもう片方を残す。煙と火の粉もこの頂点から吹き出す。
/// </summary>
internal sealed class WindowFireMesh
{
    private readonly Dictionary<Vector3Int, (Vector3 center, Vector3 normal, float width, float height)> openings = new();
    private readonly List<Vector3> points = new();
    private readonly List<Vector3> normals = new();
    private readonly List<Vector4> uv = new();
    private readonly List<int> triangles = new();

    internal void AddFace(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Vector3 along,
        float left, float right, float bottom, float top, float floorHeight, float paneWidth, float side)
    {
        float width = right - left, height = top - bottom;
        if (width < .05f || height < .05f) return;
        // 窓枠が描かれる面はシェーダーと同じ格子の中央を使う。枠のない幅広のガラスにも間を空けず炎を並べる。
        float dx = paneWidth > 0 ? paneWidth : width / Mathf.Ceil(width / 2.4f);
        float dy = floorHeight > 0 ? floorHeight : height;
        float startX = paneWidth > 0 ? Mathf.Floor((left + side) / dx) * dx - side : left;
        float startY = floorHeight > 0 ? Mathf.Floor(bottom / dy) * dy : bottom;
        Vector3 horizontal = along / along.sqrMagnitude;
        Vector3 vertical = Vector3.up - new Vector3(normal.x, 0, normal.z) * (normal.y / along.sqrMagnitude);
        float originX = Vector3.Dot(a, along);
        for (float y = startY + dy * .5f; y <= top; y += dy)
        for (float x = startX + dx * .5f; x <= right; x += dx)
        {
            Vector3 center = a + horizontal * (x - originX) + vertical * (y - a.y);
            if (!Inside(a, b, center) || !Inside(b, c, center) || !Inside(c, a, center)) continue;
            // 対角線上の重複と、厚みのある窓ガラスの表裏をまとめる。表裏があるときは棟の外を向く面を優先する。
            var key = Vector3Int.RoundToInt(center * 4f);
            if (openings.TryGetValue(key, out var other) && Vector3.Dot(other.normal, other.center) >= Vector3.Dot(normal, center)) continue;
            float h = Mathf.Clamp(dy * (floorHeight > 0 ? .68f : 1f), .6f, 3.2f);
            openings[key] = (center, normal, Mathf.Clamp(dx * 1.45f, .75f, 2.7f), h);
        }

        bool Inside(Vector3 p, Vector3 q, Vector3 point) =>
            Vector3.Dot(Vector3.Cross(q - p, point - p), normal) >= -.001f;
    }

    private void AddTongue(Vector3 source, Vector3 normal, float width, float height)
    {
        int first = points.Count;
        for (int i = 0; i < 4; i++)
        {
            points.Add(source);
            normals.Add(normal);
            uv.Add(new Vector4(i & 1, i >> 1, width, height));
        }
        triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 1);
        triangles.Add(first + 1); triangles.Add(first + 2); triangles.Add(first + 3);
    }

    internal Mesh Build()
    {
        if (openings.Count == 0) return null;
        foreach (var pane in openings.Values)
        {
            Vector3 source = pane.center - Vector3.up * (pane.height * .28f) + pane.normal * .12f;
            AddTongue(source, pane.normal, pane.width, pane.height);
            AddTongue(source, pane.normal, pane.width, -pane.height);
        }
        var mesh = new Mesh { name = "WindowFlames", indexFormat = points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(triangles, 0);
        // 頂点は火元に集め、カメラを向く炎の広がりは描画時に加える。
        Bounds bounds = mesh.bounds;
        bounds.Expand(12f);
        mesh.bounds = bounds;
        return mesh;
    }
}
