using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using GeneratedModels;
using UnityEngine;
using static IntersectionPolygonUtil;

/// <summary>地表の街路の外縁から、外向きに最初に当たる敷地の辺までをつなぐ接写用の面。</summary>
internal static class RoadEdgeMesh
{
    internal const float MaxGap = 2f;
    const float Step = .5f;
    const float MaxGroundDifference = .45f;

    readonly struct Section
    {
        internal readonly int edge;
        internal readonly Vector3 road, lot;
        internal Section(int edge, Vector3 road, Vector3 lot)
        {
            this.edge = edge;
            this.road = road;
            this.lot = lot;
        }
    }

    internal static Mesh Build(SplineComputer spline, float halfWidth, float surface, double from, double to,
        List<Vector2> left, List<Vector2> right, List<ParcelSummary> parcels, Matrix4x4 toLocal, List<PropGeometry.Region> coverage)
    {
        var edges = new List<(Vector2 a, Vector2 b)>();
        foreach (var parcel in parcels)
        {
            var points = parcel.GetPolygonArray();
            if (points == null || points.Length < 3) continue;
            Vector2 prev = new(points[^1][0], points[^1][1]);
            foreach (var point in points)
            {
                Vector2 next = new(point[0], point[1]);
                if (prev != next) edges.Add((prev, next));
                prev = next;
            }
        }
        if (edges.Count == 0) return null;

        Section Sample(double percent, int side)
        {
            var sample = spline.Evaluate(percent);
            Vector3 outward = Vector3.Cross(Vector3.up, sample.forward).normalized * side;
            Vector3 origin = sample.position + outward * halfWidth;
            Vector2 start = XZ(origin), direction = XZ(outward);
            int hit = -1;
            float gap = MaxGap;
            for (int i = 0; i < edges.Count; i++)
            {
                var (a, b) = edges[i];
                if (!PolylineUtils.IntersectRaySegment(start, direction, a, b, out float d, out _) || d > gap) continue;
                // 区画外周は反時計回り。出口が先に当たるときは道路と敷地が既に重なっている。
                Vector2 line = b - a;
                hit = line.x * direction.y > line.y * direction.x ? i : -1;
                gap = d;
            }
            if (hit < 0) return default;

            Vector3 lot = origin + outward * gap;
            float ground = Utils.GetGroundHeight(lot);
            float roadY = origin.y + RoadPartHeights.BODY_ABOVE_SPLINE;
            if (Mathf.Abs(roadY - ground) > MaxGroundDifference ||
                Mathf.Abs(roadY - Utils.GetGroundHeight(origin)) > MaxGroundDifference ||
                Utils.IsOnWater(lot.x, lot.z, ground, out _)) return default;

            // 曲線で路面タイルの弦とスプラインにわずかな差があるので、内端を路面の下に差し込む。
            Vector3 road = origin - outward * .03f;
            road.y += surface - .02f;
            lot.y = ground + .015f;
            return new Section(hit + 1, road, lot);
        }

        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        var inner = new List<Vector2>();
        var outer = new List<Vector2>();
        float length = spline.CalculateLength();

        void FinishStrip()
        {
            if (inner.Count == 0) return;
            outer.Reverse();
            inner.AddRange(outer);
            var region = new PropGeometry.Region { bounds = PropGeometry.Bounds(inner) };
            region.rings.Add(inner.ToArray());
            coverage.Add(region);
            inner.Clear();
            outer.Clear();
        }

        void Add(Section section)
        {
            inner.Add(XZ(section.road));
            outer.Add(XZ(section.lot));
            vertices.Add(toLocal.MultiplyPoint3x4(section.road));
            vertices.Add(toLocal.MultiplyPoint3x4(section.lot));
            uv.Add(XZ(section.road));
            uv.Add(XZ(section.lot));
        }

        void Join(int side, double a, Section first, double b, Section last, int depth)
        {
            // 敷地の端や距離の上限に差し掛かった部分だけ刻む。凹みや別の敷地をまたいで三角形を張らない。
            if (first.edge != last.edge)
            {
                if (depth < 8)
                {
                    double mid = (a + b) * .5;
                    var split = Sample(mid, side);
                    Join(side, a, first, mid, split, depth + 1);
                    Join(side, mid, split, b, last, depth + 1);
                    return;
                }
                if (first.edge == 0 || last.edge == 0 || (first.lot - last.lot).sqrMagnitude > .01f * .01f)
                {
                    FinishStrip();
                    return;
                }
            }
            if (first.edge == 0) return;
            if (inner.Count == 0) Add(first);
            Add(last);
            int i = vertices.Count - 4;
            int x = side < 0 ? i + 1 : i + 2, y = side < 0 ? i + 2 : i + 1;
            triangles.Add(i); triangles.Add(x); triangles.Add(y);
            triangles.Add(y); triangles.Add(x); triangles.Add(i + 3);
        }

        void Side(int side, List<Vector2> ranges)
        {
            foreach (var range in ranges)
            {
                double start = Math.Max(from, range.x), end = Math.Min(to, range.y);
                if (end <= start) continue;
                int count = Mathf.Max(1, Mathf.CeilToInt((float)(end - start) * length / Step));
                double a = start;
                Section first = Sample(a, side);
                for (int i = 1; i <= count; i++)
                {
                    double b = start + (end - start) * i / count;
                    Section last = Sample(b, side);
                    Join(side, a, first, b, last, 0);
                    first = last;
                    a = b;
                }
                FinishStrip();
            }
        }

        Side(-1, left);
        Side(1, right);
        if (triangles.Count == 0) return null;
        var mesh = new Mesh { name = "RoadEdgeSurface", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uv);
        // 未舗装路のシェーダーが路肩の外縁を削るため、補完面は全面を不透明にする。
        var colors = new Color32[vertices.Count];
        Array.Fill(colors, new Color32(255, 255, 255, 255));
        mesh.colors32 = colors;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        return mesh;
    }
}
