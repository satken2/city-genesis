using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using UnityEngine;

/// <summary>路肩の外側の切土・盛土を覆う擁壁。地形や道路の当たり判定には手を加えない。</summary>
internal static class RoadRetainingWall
{
    const float PanelLength = 2f;
    const int ProbeMetres = 4;
    const float Lift = .05f;
    const float Sink = .5f;

    readonly struct Section
    {
        public readonly int sign;
        public readonly Vector3 back, top, foot, bottom;

        public Section(Vector3 high, Vector3 low, int sign)
        {
            this.sign = sign;
            back = high;
            foot = low - Vector3.up * Sink;
            bottom = new Vector3(high.x, foot.y, high.z);
            top = new Vector3(low.x, high.y, low.z);
        }
    }

    static Section Sample(SplineComputer spline, double percent, float offset)
    {
        var sample = spline.Evaluate(percent);
        Vector3 center = sample.position;
        if (center.y - Utils.GetGroundHeight(center) > TunnelSectionUtil.GROUND_SNAP_EPSILON) return default;
        Vector3 outward = Vector3.Cross(Vector3.up, sample.forward).normalized * Mathf.Sign(offset);
        Vector3 edge = center + outward * Mathf.Abs(offset);
        float road = center.y + RoadPartHeights.BODY_ABOVE_SPLINE;
        // 路肩の平坦な部分を勾配に含めず、外へ1mずつ測って最初の急斜面が続く所までを覆う。
        // 坑口では路肩の地形も立ち上がるため、切土の裾は路面まで下ろす。
        float shoulder = Mathf.Min(road, Utils.GetGroundHeight(edge));
        float previous = shoulder;
        int sign = 0, run = 0;
        for (int i = 1; i <= ProbeMetres; i++)
        {
            float height = Utils.GetGroundHeight(edge + outward * i);
            float rise = height - previous;
            int slope = Mathf.Abs(rise) >= RetainingWallBuilder.MinSlope ? Math.Sign(rise) : 0;
            if (sign != 0 && slope != sign) break;
            if (slope != 0) { sign = slope; run = i; }
            previous = height;
        }
        if (sign == 0 || (previous - shoulder) * sign < RetainingWallBuilder.MinSlope) return default;
        Vector3 outer = edge + outward * run;
        edge.y = shoulder;
        outer.y = previous;
        if (sign > 0)
        {
            outer.y += Lift;
            return new Section(outer, edge + outward * .1f, sign);
        }
        edge.y = Mathf.Max(road - .02f, shoulder + Lift);
        return new Section(edge, outer, sign);
    }

    internal static void Attach(GameObject part, SplineComputer spline, float halfWidth,
        List<Vector2> left, List<Vector2> right, double from, double to)
    {
        if (left.Count == 0 && right.Count == 0) return;
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        Matrix4x4 local = part.transform.worldToLocalMatrix;

        // 表裏と天端で頂点を分け、ブロックの段は建物の擁壁と同じく高さに合わせる。
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing, Vector3 u, Vector3 v)
        {
            int start = vertices.Count;
            if (Vector3.Dot(Vector3.Cross(b - a, d - a), facing) < 0f) (b, d) = (d, b);
            void Add(Vector3 point)
            {
                vertices.Add(local.MultiplyPoint3x4(point));
                uv.Add(new Vector2(Vector3.Dot(point, u), Vector3.Dot(point, v)));
            }
            Add(a); Add(b); Add(c); Add(d);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }

        void Side(float offset, List<Vector2> ranges)
        {
            foreach (var range in ranges)
            {
                double a = Math.Max(from, range.x), b = Math.Min(to, range.y);
                if (a >= b) continue;
                int count = Mathf.CeilToInt(spline.CalculateLength(a, b) / PanelLength);
                Section p = Sample(spline, a, offset);
                bool open = false;
                Vector3 along = default, toLow = default;
                for (int i = 1; i <= count + 1; i++)
                {
                    Section q = i > count ? default : Sample(spline, a + (b - a) * i / count, offset);
                    Vector3 delta = q.top - p.top;
                    delta.y = 0f;
                    // 急カーブで外縁が折り返す箇所や、切土と盛土の境目をまたいで面を張らない。
                    if (p.sign == 0 || p.sign != q.sign || Vector3.Dot(delta, q.back - p.back) <= 0f)
                    {
                        if (open) Face(p.back, p.top, p.foot, p.bottom, along, toLow, Vector3.up);
                        open = false;
                    }
                    else
                    {
                        along = delta.normalized;
                        toLow = (p.top - p.back).normalized;
                        if (!open) Face(p.back, p.top, p.foot, p.bottom, -along, toLow, Vector3.up);
                        Face(p.back, q.back, q.top, p.top, Vector3.up, along, toLow);
                        Face(p.top, q.top, q.foot, p.foot, toLow, along, Vector3.up);
                        Face(p.bottom, q.bottom, q.back, p.back, -toLow, along, Vector3.up);
                        open = true;
                    }
                    p = q;
                }
            }
        }

        Side(-halfWidth, left);
        Side(halfWidth, right);
        if (triangles.Count == 0) return;
        var material = RetainingWallBuilder.WallMaterial;
        if (material == null) return;
        var mesh = new Mesh { name = "RoadRetainingWall", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uv);
        mesh.RecalculateNormals();
        var wall = new GameObject(mesh.name);
        wall.transform.SetParent(part.transform, false);
        wall.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        wall.AddComponent<MeshFilter>().sharedMesh = mesh;
        wall.AddComponent<MeshRenderer>().sharedMaterial = material;
    }
}
