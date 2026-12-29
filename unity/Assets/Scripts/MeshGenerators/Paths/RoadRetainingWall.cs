using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using UnityEngine;

/// <summary>路肩の外側の切土・盛土を覆う擁壁。地形や道路の当たり判定には手を加えない。</summary>
internal static class RoadRetainingWall
{
    const float Step = 1f;
    const int ProbeMetres = 4;
    const float MinThickness = .5f;
    const float CrestWidth = .45f;
    const float Embed = .3f;

    readonly struct Section
    {
        public readonly Vector3 edge, outward;
        public readonly int sign;
        public readonly Vector2 limits, heights;

        public Section(Vector3 edge, Vector3 outward, int sign, Vector2 limits)
        {
            this.edge = edge;
            this.outward = outward;
            this.sign = sign;
            this.limits = limits;
            heights = sign == 0 ? default : new Vector2(
                Utils.GetGroundHeight(edge + outward * limits.x),
                Utils.GetGroundHeight(edge + outward * limits.y));
        }
    }

    static Section Sample(SplineComputer spline, double percent, float offset)
    {
        var sample = spline.Evaluate(percent);
        Vector3 center = sample.position;
        if (center.y - Utils.GetGroundHeight(center) > TunnelSectionUtil.GROUND_SNAP_EPSILON) return default;
        Vector3 outward = Vector3.Cross(Vector3.up, sample.forward).normalized * Mathf.Sign(offset);
        Vector3 edge = center + outward * Mathf.Abs(offset);

        // 路肩の平坦な部分を除き、外側で最初に出会う急斜面の始点と終点を取る。
        float previous = Utils.GetGroundHeight(edge);
        float previousSlope = 0f;
        int sign = 0;
        Vector2 limits = default;
        for (int i = 1; i <= ProbeMetres; i++)
        {
            float height = Utils.GetGroundHeight(edge + outward * i);
            // 境界の隣の1mは勾配に応じて部分的に覆い、閾値の前後で幅が1mずつ跳ぶのを防ぐ。
            float slope = (height - previous) / RetainingWallBuilder.MinSlope;
            if (sign != 0 && slope * sign < 1f)
            {
                limits.y += Mathf.Clamp01(slope * sign);
                break;
            }
            if (Mathf.Abs(slope) >= 1f)
            {
                if (sign == 0)
                {
                    sign = Math.Sign(slope);
                    limits.x = i - 1 - Mathf.Clamp01(previousSlope * sign);
                }
                limits.y = i;
            }
            previous = height;
            previousSlope = slope;
        }
        return new Section(edge, outward, sign, limits);
    }

    // 高い側から背面・天端・斜めの壁面・裾の順に一周する。切土と盛土は同じ断面を反転して使う。
    static void Profile(Section section, Vector2 limits, Vector2 heights, Vector3[] ring)
    {
        Vector3 downhill = -section.sign * section.outward;
        float width = limits.y - limits.x;
        float crest = Mathf.Min(CrestWidth, width * .35f);
        Vector3 high = section.edge + section.outward * (section.sign > 0 ? limits.y : limits.x);
        Vector3 low = high + downhill * width;
        high.y = section.sign > 0 ? heights.y : heights.x;
        low.y = section.sign > 0 ? heights.x : heights.y;

        // 天端と裾を直線で結ぶ。小さな起伏は厚みで吸収し、斜面が大きく膨らむ所だけ断面全体を持ち上げる。
        float lift = MinThickness + .1f;
        int steps = Mathf.CeilToInt((width - crest) / .5f);
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            float d = Mathf.Lerp(crest, width, t);
            float face = Mathf.Lerp(high.y, low.y, t);
            lift = Mathf.Max(lift, Utils.GetGroundHeight(high + downhill * d) - face + MinThickness);
        }
        float baseY = Mathf.Min(high.y, low.y) - Embed;
        ring[0] = new Vector3(high.x, baseY, high.z);
        ring[1] = high + Vector3.up * lift;
        ring[2] = ring[1] + downhill * crest;
        ring[3] = low + Vector3.up * lift;
        ring[4] = new Vector3(low.x, baseY, low.z);
    }

    internal static void Attach(GameObject part, SplineComputer spline, float halfWidth,
        List<Vector2> left, List<Vector2> right, double from, double to)
    {
        if (left.Count == 0 && right.Count == 0) return;
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        Matrix4x4 local = part.transform.worldToLocalMatrix;

        var ring = new Vector3[5];
        void Triangle(int a, int b, int c, bool flip)
        {
            triangles.Add(a);
            triangles.Add(flip ? c : b);
            triangles.Add(flip ? b : c);
        }

        // 道路側から見える切り口も背面まで塞ぐ。出入口を越えて隣の擁壁とはつながない。
        void EndFace(bool flip)
        {
            int start = vertices.Count;
            Vector3 axis = (ring[2] - ring[1]).normalized;
            foreach (Vector3 point in ring)
            {
                vertices.Add(local.MultiplyPoint3x4(point));
                uv.Add(new Vector2(Vector3.Dot(point - ring[0], axis), point.y));
            }
            for (int i = 1; i < ring.Length - 1; i++) Triangle(start, start + i, start + i + 1, flip);
        }

        void Strip(Section[] sections, int first, int last, bool leftSide)
        {
            bool flip = leftSide != (sections[first].sign > 0);
            float along = 0f;
            for (int i = first; i <= last; i++)
            {
                Section section = sections[i];
                // 幅と高さを同じ重みでならし、地形の格子ごとに天端や裾が折れ曲がるのを抑える。
                Vector2 limits = default, heights = default;
                float total = 0f;
                for (int k = Math.Max(first, i - 2); k <= Math.Min(last, i + 2); k++)
                {
                    float weight = 3 - Math.Abs(k - i);
                    limits += sections[k].limits * weight;
                    heights += sections[k].heights * weight;
                    total += weight;
                }
                if (i > first) along += Vector3.Distance(sections[i - 1].edge, section.edge);

                Profile(section, limits / total, heights / total, ring);
                if (i == first) EndFace(flip);

                // 天端と斜面の角は法線を分け、道路に沿う方向だけ隣の断面と頂点を共有する。
                for (int j = 0; j < ring.Length; j++)
                {
                    Vector3 p = ring[j], q = ring[(j + 1) % ring.Length];
                    int next = vertices.Count;
                    vertices.Add(local.MultiplyPoint3x4(p));
                    vertices.Add(local.MultiplyPoint3x4(q));
                    uv.Add(new Vector2(along, 0f));
                    uv.Add(new Vector2(along, Vector3.Distance(p, q)));
                    if (i == first) continue;
                    int prev = next - 2 * ring.Length;
                    Triangle(prev, next, prev + 1, flip);
                    Triangle(prev + 1, next, next + 1, flip);
                }
            }
            EndFace(!flip);
        }

        void Side(float offset, List<Vector2> ranges)
        {
            foreach (var range in ranges)
            {
                double a = Math.Max(from, range.x), b = Math.Min(to, range.y);
                if (a >= b) continue;
                int count = Mathf.Max(2, Mathf.CeilToInt(spline.CalculateLength(a, b) / Step));
                var sections = new Section[count + 1];
                int first = 0;
                for (int i = 0; i <= count; i++)
                {
                    var q = sections[i] = Sample(spline, a + (b - a) * i / count, offset);
                    if (i == 0) continue;
                    var p = sections[i - 1];
                    // 外縁が折り返す急カーブでは、内側を横切る三角形を作らない。
                    Vector3 delta = q.edge - p.edge;
                    if (p.sign == q.sign && Vector3.Dot(delta, delta + (q.outward - p.outward) *
                        Mathf.Max(p.limits.y, q.limits.y)) > 0f) continue;
                    if (p.sign != 0 && i - first >= 3) Strip(sections, first, i - 1, offset < 0f);
                    first = i;
                }
                if (sections[count].sign != 0 && count - first >= 2) Strip(sections, first, count, offset < 0f);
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
