using System.Collections.Generic;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Polygonize;
using NetTopologySuite.Simplify;
using NetTopologySuite.Triangulate.Polygon;
using UnityEngine;
using static SignFacePainter;

/// <summary>
/// 空港名の白い画から切り文字を作る。輪郭から三角形までの処理は読み戻した画素だけで行い、
/// 同名の看板には同じ形を使う。点灯用の画素番号だけは棟ごとに異なる。
/// </summary>
internal sealed class AirportLetters
{
    private readonly List<Vector3> vertices = new();
    private readonly List<int> front = new(), sides = new();
    private const float Depth = .225f;
    internal Vector2 Size { get; private set; }
    private const int Threshold = 168; // sRGBで保存した白と紺の中間。細い画の間の隙間を保つ。
    private int frontCount;

    // 白と紺の差が最も大きい赤成分で境界を補間する。升目の辺を共有する2セルは同じ番号でつなぐ。
    private static IEnumerable<LineString> Contours(Color32[] pixels, GeometryFactory factory)
    {
        var edges = new Dictionary<int, (int next, Coordinate point)>();
        var keys = new int[4];
        var values = new int[4];
        var dx = new[] { 0, 1, 1, 0 };
        var dy = new[] { 0, 0, 1, 1 };
        for (int y = 0; y < PlateHeight - 1; y++)
        for (int x = IconEnd; x < PlateWidth - 1; x++)
        {
            int p = y * PlateWidth + x;
            values[0] = pixels[p].r;
            values[1] = pixels[p+1].r;
            values[2] = pixels[p+PlateWidth+1].r;
            values[3] = pixels[p+PlateWidth].r;
            bool white = values[0] >= Threshold;
            if ((values[1] >= Threshold) == white && (values[2] >= Threshold) == white
                && (values[3] >= Threshold) == white) continue;
            keys[0] = 2*p;
            keys[1] = 2*(p+1)+1;
            keys[2] = 2*(p+PlateWidth);
            keys[3] = 2*p+1;
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                if (values[i] < Threshold || values[j] >= Threshold) continue;
                // 対角の2画素だけが白いときは別の画として扱い、1点で交差する輪郭を作らない。
                int end = (i + 3) % 4;
                while (values[end] >= Threshold) end = (end + 3) % 4;
                double t = (values[i] - (Threshold - .5)) / (values[i] - values[j]);
                edges.Add(keys[i], (keys[end], new Coordinate(
                    x + .5 + dx[i] + (dx[j]-dx[i])*t, y + .5 + dy[i] + (dy[j]-dy[i])*t)));
            }
        }
        var points = new List<Coordinate>();
        foreach (int start in new List<int>(edges.Keys))
        {
            if (!edges.ContainsKey(start)) continue;
            points.Clear();
            int key = start;
            do
            {
                var step = edges[key];
                edges.Remove(key);
                points.Add(step.point);
                key = step.next;
            } while (key != start);
            points.Add(points[0]);
            var ring = factory.CreateLineString(points.ToArray());
            var simple = (LineString)DouglasPeuckerSimplifier.Simplify(ring, .42);
            yield return simple.NumPoints >= 4 && simple.IsRing ? simple : ring;
        }
    }

    public static AirportLetters Build(Color32[] pixels)
    {
        var factory = new GeometryFactory();
        // 入れ子の外周・穴・穴の中の画を交互に塗る。輪郭が破綻した場合は文字列全体を平面のまま残す。
        var polygons = new Polygonizer(true);
        foreach (var line in Contours(pixels, factory)) polygons.Add(line);
        var parts = polygons.GetPolygons();
        if (polygons.GetInvalidRingLines().Count != 0 || polygons.GetDangles().Count != 0) return null;
        var result = new AirportLetters();
        var rings = new List<(LineString ring, bool hole)>();
        foreach (Polygon polygon in parts)
        {
            if (!polygon.IsValid) return null;
            Geometry triangles = PolygonTriangulator.Triangulate(polygon);
            if (System.Math.Abs(polygon.Area - triangles.Area) > .01) return null;
            for (int i = 0; i < triangles.NumGeometries; i++)
            {
                var t = triangles.GetGeometryN(i).Coordinates;
                int v = result.vertices.Count;
                result.vertices.Add(Position(t[0], -Depth));
                result.vertices.Add(Position(t[1], -Depth));
                result.vertices.Add(Position(t[2], -Depth));
                bool flip = Orientation.IsCCW(t);
                result.front.Add(v);
                result.front.Add(v + (flip ? 2 : 1));
                result.front.Add(v + (flip ? 1 : 2));
            }
            rings.Add((polygon.ExteriorRing, false));
            for (int i = 0; i < polygon.NumInteriorRings; i++) rings.Add((polygon.GetInteriorRingN(i), true));
        }
        result.frontCount = result.vertices.Count;
        if (result.frontCount == 0) return null;
        // 屋根の奥から見える背面も側板と同じ金属で閉じる。
        for (int i = 0; i < result.frontCount; i++)
        {
            var p = result.vertices[i];
            result.vertices.Add(new Vector3(p.x, p.y, 0));
            result.sides.Add(result.frontCount + result.front[result.frontCount - i - 1]);
        }
        // ピクトグラムと元画像の余白を含めず、実際の画の中心を屋根への取付基準にする。
        var bounds = new Bounds(result.vertices[0], Vector3.zero);
        for (int i = 1; i < result.frontCount; i++) bounds.Encapsulate(result.vertices[i]);
        foreach (var (ring, hole) in rings) result.AddSides(ring.Coordinates, hole, bounds.size.y * .011f);
        for (int i = result.frontCount*2; i < result.vertices.Count; i++) bounds.Encapsulate(result.vertices[i]);
        var center = new Vector3(bounds.center.x, bounds.center.y, 0);
        for (int i = 0; i < result.vertices.Count; i++) result.vertices[i] -= center;
        result.Size = bounds.size;
        return result.vertices.Count > 60000 ? null : result;
    }

    private static Vector3 Position(Coordinate p, float z) => new((float)p.X, (float)p.Y, z);

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int v = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        sides.Add(v); sides.Add(v+1); sides.Add(v+2);
        sides.Add(v); sides.Add(v+2); sides.Add(v+3);
    }

    private void AddSides(Coordinate[] ring, bool hole, float rim)
    {
        // 空を背にしても画を判別できるよう、非発光の側板で発光面を細く縁取る。
        if (Orientation.IsCCW(ring) == hole) System.Array.Reverse(ring);
        int n = ring.Length - 1;
        Vector3 Edge(int i)
        {
            var p = Position(ring[i], -Depth + .025f);
            var before = (p - Position(ring[(i+n-1)%n], p.z)).normalized;
            var after = (Position(ring[i+1], p.z) - p).normalized;
            var outside = Vector3.Cross(before + after, Vector3.forward);
            return p + outside * (rim / Mathf.Max(.5f, 1f + Vector3.Dot(before, after)));
        }
        Vector3 a = Edge(0);
        for (int i = 0; i < n; i++)
        {
            Vector3 b = Edge((i+1)%n);
            Quad(Position(ring[i], -Depth), Position(ring[i+1], -Depth), b, a);
            Quad(a, b, Position(ring[i+1], 0), Position(ring[i], 0));
            a = b;
        }
    }

    // 同名の文字の輪郭は共有し、屋根ごとに長さと傾きが違う支持材は非発光の側板とまとめて描く。
    public Mesh CreateMesh(int powerSlot, Vector2 size, Vector3[] feet)
    {
        float scale = size.y / Size.y;
        var points = new List<Vector3>(vertices.Count + (feet.Length+2)*24);
        foreach (var p in vertices) points.Add(new Vector3(p.x*scale, p.y*scale, p.z));
        var metal = new List<int>(sides);
        void Beam(Vector3 start, Vector3 end, float width)
        {
            var normal = (end-start).normalized;
            var u = Vector3.Cross(normal, Vector3.forward).normalized * (width*.5f);
            var v = Vector3.Cross(normal, u);
            for (int i = 0; i < 4; i++)
            {
                int first = points.Count;
                points.Add(start+u-v); points.Add(start+u+v);
                points.Add(end+u+v); points.Add(end+u-v);
                metal.Add(first); metal.Add(first+1); metal.Add(first+2);
                metal.Add(first); metal.Add(first+2); metal.Add(first+3);
                (u,v) = (v,-u);
            }
        }
        float half = size.x * .49f;
        float low = -size.y * .5f + .02f;
        Beam(new(-half,low,.045f), new(half,low,.045f), .09f);
        Beam(new(-half,.04f,.018f), new(half,.04f,.018f), .036f);
        foreach (var foot in feet)
        {
            var basePoint = new Vector3(foot.x, low, .08f);
            Beam(foot, basePoint, .095f);
            Beam(basePoint, new Vector3(foot.x,.05f,.06f), .055f);
        }
        var mesh = new Mesh { name = "Airport letters", subMeshCount = 2 };
        mesh.SetVertices(points);
        mesh.SetTriangles(front, 0);
        mesh.SetTriangles(metal, 1);
        mesh.RecalculateNormals();
        var lights = new Vector4[points.Count];
        System.Array.Fill(lights, new Vector4(0, 0, -2.4f, powerSlot), 0, frontCount);
        mesh.SetUVs(4, lights);
        mesh.UploadMeshData(true);
        return mesh;
    }
}
