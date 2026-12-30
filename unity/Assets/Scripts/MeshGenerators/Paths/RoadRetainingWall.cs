using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using UnityEngine;

/// <summary>路肩の外側の切土・盛土を覆う擁壁。地形や道路の当たり判定には手を加えない。</summary>
internal static class RoadRetainingWall
{
    const float Step = 1f;
    const float MaxGap = 4f;
    const float PanelLength = 12f;
    const float MaxChordError = .01f;
    const int ProbeMetres = 4;
    const float MinThickness = .5f;
    const float CrestWidth = .45f;
    const float Embed = .3f;

    readonly struct Section
    {
        public readonly Vector3 edge, outward;
        public readonly int sign;
        public readonly float width;
        public readonly Vector2 heights;

        public Section(Vector3 edge, Vector3 outward, int sign, float width, float edgeHeight)
        {
            this.edge = edge;
            this.outward = outward;
            this.sign = sign;
            this.width = width;
            heights = sign == 0 ? default : new Vector2(
                edgeHeight, Utils.GetGroundHeight(edge + outward * width));
        }

        public Section(Section sample, Section a, Section b, float t)
        {
            edge = sample.edge;
            outward = sample.outward;
            sign = a.sign;
            width = Mathf.Lerp(a.width, b.width, t);
            // 路肩からの高低差を補間し、縦断勾配の変わる所でも壁の断面を保つ。
            heights = Vector2.Lerp(a.heights, b.heights, t) +
                Vector2.one * (edge.y - Mathf.Lerp(a.edge.y, b.edge.y, t));
        }
    }

    static Section Sample(SplineComputer spline, double percent, float offset)
    {
        var sample = spline.Evaluate(percent);
        Vector3 center = sample.position;
        if (center.y - Utils.GetGroundHeight(center) > TunnelSectionUtil.GROUND_SNAP_EPSILON) return default;
        Vector3 outward = Vector3.Cross(Vector3.up, sample.forward).normalized * Mathf.Sign(offset);
        Vector3 edge = center + outward * Mathf.Abs(offset);

        // 切土も盛土も道路の外縁から始め、斜面の手前の平地も壁の幅に含める。
        float edgeHeight = Utils.GetGroundHeight(edge);
        float previous = edgeHeight;
        int sign = 0;
        float width = 0f;
        for (int i = 1; i <= ProbeMetres; i++)
        {
            float height = Utils.GetGroundHeight(edge + outward * i);
            // 境界の隣の1mは勾配に応じて部分的に覆い、閾値の前後で幅が1mずつ跳ぶのを防ぐ。
            float slope = (height - previous) / RetainingWallBuilder.MinSlope;
            if (sign != 0 && slope * sign < 1f)
            {
                width += Mathf.Clamp01(slope * sign);
                break;
            }
            if (Mathf.Abs(slope) >= 1f)
            {
                sign = Math.Sign(slope);
                width = i;
            }
            previous = height;
        }
        return new Section(edge, outward, sign, width, edgeHeight);
    }

    // 出入口や坑口で区切った範囲内で、勾配が一時的に緩む所だけをつなぐ。
    // 曲がった道路では両端の直線距離ではなく、路肩に沿った長さで判定する。
    static void FillShortGaps(Section[] sections)
    {
        int start = -1;
        for (int end = 0; end < sections.Length; end++)
        {
            Section b = sections[end];
            if (b.outward == Vector3.zero) { start = -1; continue; } // 高架は補間しない。
            if (b.sign == 0) continue;
            int previous = start;
            start = end;
            if (previous < 0 || end == previous + 1 || sections[previous].sign != b.sign) continue;

            float length = 0f;
            for (int i = previous + 1; i <= end && length <= MaxGap; i++)
                length += Vector3.Distance(sections[i - 1].edge, sections[i].edge);
            if (length <= 0f || length > MaxGap) continue;
            float distance = 0f;
            for (int i = previous + 1; i < end; i++)
            {
                distance += Vector3.Distance(sections[i - 1].edge, sections[i].edge);
                sections[i] = new Section(sections[i], sections[previous], b, distance / length);
            }
        }
    }

    // 地形の凹凸では分割しない。路肩の曲がりや縦断の変化で弦が道路から離れるときだけ区間を短くする。
    static bool FitsRoad(Section[] sections, int start, int end)
    {
        Vector3 origin = sections[start].edge;
        Vector3 chord = sections[end].edge - origin;
        if (chord.sqrMagnitude > PanelLength * PanelLength) return false;
        for (int i = start + 1; i < end; i++)
        {
            Vector3 delta = sections[i].edge - origin;
            if ((delta - Vector3.Project(delta, chord)).sqrMagnitude > MaxChordError * MaxChordError)
                return false;
        }
        return true;
    }

    // 継ぎ目の断面だけを作る。道路の縦断勾配を保つため、天端と裾の高さは路肩からの高低差で平均する。
    static Vector3[] Profile(Section[] sections, int first, int last, int index)
    {
        Section section = sections[index];
        float width = 0f;
        Vector2 heights = default;
        int radius = Mathf.RoundToInt(PanelLength * .5f / Step);
        int from = Math.Max(first, index - radius), to = Math.Min(last, index + radius);
        for (int i = from; i <= to; i++)
        {
            width += sections[i].width;
            heights += sections[i].heights - Vector2.one * sections[i].edge.y;
        }
        width /= to - from + 1;
        heights = heights / (to - from + 1) + Vector2.one * section.edge.y;
        Vector3 downhill = -section.sign * section.outward;
        float crest = Mathf.Min(CrestWidth, width * .35f);
        Vector3 outer = section.edge + section.outward * width;
        Vector3 high = section.sign > 0 ? outer : section.edge;
        Vector3 low = section.sign > 0 ? section.edge : outer;
        high.y = section.sign > 0 ? heights.y : heights.x;
        low.y = section.sign > 0 ? heights.x : heights.y;

        // 背面の底から天端・斜面・裾の順に一周する。切土と盛土では高い側が逆になる。
        float baseY = Mathf.Min(high.y, low.y) - Embed;
        return new[] { new Vector3(high.x, baseY, high.z), high, high + downhill * crest,
            low, new Vector3(low.x, baseY, low.z) };
    }

    // 緩斜面をまたぐときに裾の地形が天端まで押し上げないよう、必要な高さを上下別々に求める。
    // 断面の途中が張り出す場合だけ両方を持ち上げ、区間内では直線を保つ。
    static Vector2 PanelLift(Vector3[] a, Vector3[] b)
    {
        float Required(Vector3 p) => Utils.GetGroundHeight(p) - p.y + MinThickness;
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a[1], b[1]) / Step));
        Vector2 minimum = Vector2.one * (MinThickness + .1f);
        Vector2 lift = minimum;
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            Vector3 top = Vector3.Lerp(a[2], b[2], t), foot = Vector3.Lerp(a[3], b[3], t);
            Vector2 ends = Vector2.Max(minimum, new Vector2(Required(top), Required(foot)));
            int count = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(top, foot) / .5f));
            float extra = 0f;
            for (int j = 1; j < count; j++)
            {
                float u = (float)j / count;
                extra = Mathf.Max(extra, Required(Vector3.Lerp(top, foot, u)) - Mathf.Lerp(ends.x, ends.y, u));
            }
            lift = Vector2.Max(lift, ends + Vector2.one * extra);
        }
        return lift;
    }

    internal static void Attach(GameObject part, SplineComputer spline, float halfWidth,
        List<Vector2> left, List<Vector2> right, double from, double to)
    {
        if (left.Count == 0 && right.Count == 0) return;
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        Matrix4x4 local = part.transform.worldToLocalMatrix;
        var finish = PathDrawContext.CurrentDrawLod == DrawLod.Close
            ? new RetainingWallFinish(vertices, uv, triangles, local) : null;

        void Triangle(int a, int b, int c, bool flip)
        {
            triangles.Add(a);
            triangles.Add(flip ? c : b);
            triangles.Add(flip ? b : c);
        }

        // 道路側から見える切り口も背面まで塞ぐ。出入口を越えて隣の擁壁とはつながない。
        void EndFace(Vector3[] ring, bool flip)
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

        void Strip(Section[] sections, int first, int last, bool leftSide, bool startCap, bool endCap)
        {
            var joints = new List<(Vector3[] ring, float roadY)>();
            void Joint(int index) => joints.Add((Profile(sections, first, last, index), sections[index].edge.y));
            Joint(first);
            int span = Mathf.RoundToInt(PanelLength / Step);
            for (int i = first; i < last;)
            {
                // 端に短い切れ端が残らないよう、残りの長さを等分する。
                int remaining = last - i;
                int panels = Mathf.CeilToInt((float)remaining / span);
                int end = i + Mathf.CeilToInt((float)remaining / panels);
                while (end > i + 1 && !FitsRoad(sections, i, end)) end--;
                Joint(end);
                i = end;
            }

            // 両隣が必要とする高さの大きい方で継ぎ目を共有し、角で壁が割れるのを防ぐ。
            var lifts = new Vector2[joints.Count];
            for (int i = 1; i < joints.Count; i++)
            {
                Vector2 lift = PanelLift(joints[i-1].ring, joints[i].ring);
                lifts[i-1] = Vector2.Max(lifts[i-1], lift);
                lifts[i] = lift;
            }
            bool cut = sections[first].sign > 0;
            float crestHeight = float.NegativeInfinity;
            for (int i = 0; i < joints.Count; i++)
            {
                var (ring, roadY) = joints[i];
                ring[3].y += lifts[i].y;
                ring[1].y = ring[2].y = Mathf.Max(ring[1].y + lifts[i].x, ring[3].y);
                crestHeight = Mathf.Max(crestHeight, ring[1].y - roadY);
            }
            // 盛土の天端は道路に接するため、斜面の張り出しで上下しないよう、道路からの高さをそろえる。
            if (!cut)
                foreach (var (ring, roadY) in joints)
                    ring[1].y = ring[2].y = roadY + crestHeight;

            bool flip = leftSide != cut;
            if (finish == null) EndFace(joints[0].ring, flip);
            float along = 0f;
            for (int i = 1; i < joints.Count; i++)
            {
                Vector3[] a = joints[i-1].ring, b = joints[i].ring;
                float next = along + Vector3.Distance(a[1], b[1]);
                if (finish != null)
                {
                    finish.Panel(a, b, i == 1, i == joints.Count - 1, flip, along, next,
                        bevelStart: startCap, bevelEnd: endCap);
                    along = next;
                    continue;
                }
                // 目地は続け、法線は区間ごとに分けて折れ目を残す。
                for (int j = 0; j < a.Length; j++)
                {
                    int k = (j + 1) % a.Length;
                    int v = vertices.Count;
                    vertices.Add(local.MultiplyPoint3x4(a[j]));
                    vertices.Add(local.MultiplyPoint3x4(a[k]));
                    vertices.Add(local.MultiplyPoint3x4(b[j]));
                    vertices.Add(local.MultiplyPoint3x4(b[k]));
                    uv.Add(new Vector2(along, 0f));
                    uv.Add(new Vector2(along, Vector3.Distance(a[j], a[k])));
                    uv.Add(new Vector2(next, 0f));
                    uv.Add(new Vector2(next, Vector3.Distance(b[j], b[k])));
                    Triangle(v, v + 2, v + 1, flip);
                    Triangle(v + 1, v + 2, v + 3, flip);
                }
                along = next;
            }
            if (finish == null) EndFace(joints[^1].ring, !flip);
        }

        void Side(float offset, List<Vector2> ranges)
        {
            foreach (var range in ranges)
            {
                double a = Math.Max(from, range.x), b = Math.Min(to, range.y);
                if (a >= b) continue;
                int count = Mathf.Max(2, Mathf.CeilToInt(spline.CalculateLength(a, b) / Step));
                var sections = new Section[count + 1];
                for (int i = 0; i <= count; i++)
                    sections[i] = Sample(spline, a + (b - a) * i / count, offset);
                FillShortGaps(sections);
                // 描画用に分割しただけの境界は切り口を引っ込めず、隣の区間に突き合わせる。
                void AddStrip(int begin, int end) => Strip(sections, begin, end, offset < 0f,
                    begin > 0 || a <= range.x, end < count || b >= range.y);
                int first = 0;
                for (int i = 1; i <= count; i++)
                {
                    Section p = sections[i - 1], q = sections[i];
                    // 外縁が折り返す急カーブでは、内側を横切る三角形を作らない。
                    Vector3 delta = q.edge - p.edge;
                    if (p.sign == q.sign && Vector3.Dot(delta, delta + (q.outward - p.outward) *
                        Mathf.Max(p.width, q.width)) > 0f) continue;
                    if (p.sign != 0 && i - first >= 3) AddStrip(first, i - 1);
                    first = i;
                }
                if (sections[count].sign != 0 && count - first >= 2) AddStrip(first, count);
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
        if (finish != null) finish.Apply(mesh);
        else mesh.RecalculateNormals();
        var wall = new GameObject(mesh.name);
        wall.transform.SetParent(part.transform, false);
        wall.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        wall.AddComponent<MeshFilter>().sharedMesh = mesh;
        wall.AddComponent<MeshRenderer>().sharedMaterial = material;
    }
}
