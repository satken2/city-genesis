using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>滑走路用地の横断は水平。横位置に関係なく同じ縦断の高さを使い、材質ごとにまとめて描く。</summary>
internal sealed class RunwayGround
{
    readonly List<Vector3> vertices = new();
    readonly List<Vector2> uv = new();
    readonly List<Material> materials = new();
    readonly List<List<int>> indices = new();
    readonly List<Vector3> profile;
    readonly float[] distance;
    readonly Vector3 forward, right;
    readonly RunwayLayout site;
    readonly float paintLift;
    readonly int asphalt, yellow, metal, red, black, white;
    readonly List<IList<Vector2>> taxiways;

    internal static Mesh Build(PathSummary path, List<Vector3> points, bool far, out Material[] materials,
        bool body = true, RunwayLights lights = null)
    {
        materials = null;
        if (points == null || points.Count < 2 || path.width <= 0) return null;
        Vector3 delta = Vector3.ProjectOnPlane(points[^1] - points[0], Vector3.up);
        if (delta.sqrMagnitude < .01f) return null;
        var field = new RunwayGround(path, points, delta, far, body, lights);
        var mesh = new Mesh { name = "RunwayGround", indexFormat = field.vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(field.vertices);
        mesh.SetUVs(0, field.uv);
        mesh.subMeshCount = field.materials.Count;
        for (int i = 0; i < mesh.subMeshCount; i++) mesh.SetTriangles(field.indices[i], i, false);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        materials = BuildingManager.GetSharedDepthOffsetMaterials(field.materials.ToArray());
        return mesh;
    }

    int Slot(Material material)
    {
        int i = materials.IndexOf(material);
        if (i >= 0) return i;
        materials.Add(material);
        indices.Add(new List<int>());
        return materials.Count - 1;
    }

    RunwayGround(PathSummary path, List<Vector3> points, Vector3 delta, bool far, bool body, RunwayLights lights)
    {
        profile = points;
        forward = delta.normalized;
        right = Vector3.Cross(Vector3.up, forward);
        distance = new float[points.Count];
        for (int i = 1; i < points.Count; i++)
            distance[i] = Vector3.Dot(points[i] - points[0], forward);
        site = new RunwayLayout(path.path_variant, path.width, delta.magnitude);
        paintLift = far ? .26f : RoadPartHeights.LINE_ABOVE_SPLINE + .012f;
        Material concrete = RoadPath.ResolveBodyMaterial(path.path_variant, path.appearance, path.path_type);
        asphalt = Slot(RoadPath.GetOrCreateRoadMaterialByName("PATH_ASPHALT") ?? concrete);
        metal = Slot(RoadPath.GetOrCreateRoadMaterialByName("PATH_RAIL_METAL") ?? concrete);
        yellow = Slot(RoadPath.MarkingColor("RunwayYellow", new Color(1f, .72f, .05f)) ?? concrete);

        // 未舗装部は都市の地表をそのまま見せ、草の有無も地表種別に従う。
        if (body)
        {
            float half = Constants.RUNWAY_BODY_WIDTH_M * .5f;
            float edge = RunwayPath.PavedWidth * .5f;
            int shoulder = Slot(concrete);
            Band(site.Runway - half, site.Runway - edge, shoulder);
            Band(site.Runway - edge, site.Runway + edge, asphalt);
            Band(site.Runway + edge, site.Runway + half, shoulder);
        }
        if (path.status == Constants.STATUS_CONSTRUCTING) return;

        var gates = RunwayAccess.Gates(path);
        taxiways = new List<IList<Vector2>>(site.Taxiways(gates));
        black = Slot(RoadPath.MarkingColor("RunwayBlack", new Color(.055f, .06f, .07f)) ?? concrete);
        white = Slot(RoadPath.MarkingColor("RunwayWhite", Color.white) ?? concrete);
        red = Slot(RoadPath.MarkingColor("RunwayRed", new Color(.87f, .055f, .055f)) ?? concrete);
        foreach (var axis in taxiways)
        {
            Taxiway(axis);
            if (lights != null) TaxiwayLights(axis, lights);
        }
        HoldingPositions(far);
        if (!far && site.Half > Constants.RUNWAY_BODY_WIDTH_M * .5f) Perimeter(gates);
    }

    Vector3 At(Vector2 pt, float lift)
    {
        int k = System.Array.BinarySearch(distance, pt.x);
        k = Mathf.Clamp(k < 0 ? ~k : k, 1, distance.Length - 1);
        float t = Mathf.InverseLerp(distance[k - 1], distance[k], pt.x);
        Vector3 p = profile[0] + forward * pt.x + right * pt.y;
        p.y = Mathf.Lerp(profile[k - 1].y, profile[k].y, t) + lift;
        return p;
    }

    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int slot, bool both = false)
    {
        void Add(Vector3 v)
        {
            vertices.Add(v);
            uv.Add(new Vector2(v.x, v.z));
        }
        var tri = indices[slot];
        void Face(Vector3 first, Vector3 second, Vector3 third, Vector3 fourth)
        {
            int i = vertices.Count;
            Add(first); Add(second); Add(third); Add(fourth);
            tri.Add(i); tri.Add(i+1); tri.Add(i+2);
            tri.Add(i); tri.Add(i+2); tri.Add(i+3);
        }
        Face(a, b, c, d);
        // 柵や支柱の表裏で頂点を共有すると、法線の再計算で逆向きの面が打ち消し合う。
        if (both) Face(a, d, c, b);
    }

    void Band(float left, float rightEdge, int slot)
    {
        if (rightEdge <= left) return;
        float mid = (left + rightEdge) * .5f;
        Strip(new[] { new Vector2(0, mid), new Vector2(site.Length, mid) },
            rightEdge - left, RoadPartHeights.BODY_ABOVE_SPLINE, slot);
    }

    void Taxiway(IList<Vector2> axis)
    {
        Strip(axis, Constants.RUNWAY_TAXIWAY_WIDTH_M, RoadPartHeights.BODY_ABOVE_SPLINE + .009f, asphalt);
        // 末端の進入線は縞を横切らず、番号の手前で滑走路の中心へ向ける。
        if (axis == site.Spine)
        {
            var line = new List<Vector2>();
            float radius = Mathf.Min(12, site.Turn * .5f);
            for (int i = 0; i <= 8; i++)
            {
                float angle = i * Mathf.PI / 16f;
                line.Add(axis[0] + new Vector2(1 - Mathf.Sin(angle), 1 - Mathf.Cos(angle)) * radius);
            }
            for (int i = 1; i < axis.Count - 1; i++) line.Add(axis[i]);
            for (int i = 8; i >= 0; i--) line.Add(site.Mirror(line[i]));
            Strip(line, .65f, paintLift, yellow);
        }
        else Strip(axis, .65f, paintLift, yellow);
        foreach (int side in new[] { -1, 1 })
        {
            float edge = side * (Constants.RUNWAY_TAXIWAY_WIDTH_M * .5f - .9f);
            Strip(axis, .38f, paintLift, yellow, edge - .4f);
            Strip(axis, .38f, paintLift, yellow, edge + .4f);
        }
    }

    // 折れ線の弧長で灯間を揃え、曲線部は舗装と同じ横断を補間する。合流先を横切る青い縁灯は置かない。
    void TaxiwayLights(IList<Vector2> axis, RunwayLights lights)
    {
        const float spacing = 15f;
        float next = spacing * .5f;
        Vector2 Edge(int i) => RunwayLayout.EdgeOffset(axis, i, Constants.RUNWAY_TAXIWAY_WIDTH_M);
        for (int i = 1; i < axis.Count; i++)
        {
            float length = Vector2.Distance(axis[i - 1], axis[i]);
            for (; next < length; next += spacing)
            {
                float t = next / length;
                Vector2 p = Vector2.Lerp(axis[i - 1], axis[i], t);
                if (Mathf.Abs(p.y - site.Runway) < Constants.RUNWAY_BODY_WIDTH_M * .5f) continue;
                lights.Add(RoadLightBatch.Kind.TaxiwayCenter, Matrix4x4.Translate(At(p, paintLift + .04f)));
                Vector2 offset = Vector2.Lerp(Edge(i - 1), Edge(i), t);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 edge = p + side * offset;
                    if (!OnPavement(edge, axis))
                        lights.Add(RoadLightBatch.Kind.TaxiwayEdge, Matrix4x4.Translate(At(edge, .4f)));
                }
            }
            next -= length;
        }
    }

    // 合流先の舗装は横切らない。標識板も同じ判定で走行面から外す。
    bool OnPavement(Vector2 p, IList<Vector2> except = null)
    {
        if (Mathf.Abs(p.y - site.Runway) < Constants.RUNWAY_BODY_WIDTH_M * .5f) return true;
        float half = Constants.RUNWAY_TAXIWAY_WIDTH_M * .5f;
        foreach (var axis in taxiways)
        {
            if (axis == except) continue;
            for (int i = 1; i < axis.Count; i++)
            {
                Vector2 d = axis[i] - axis[i - 1], v = p - axis[i - 1];
                float t = Mathf.Clamp01(Vector2.Dot(v, d) / Mathf.Max(.0001f, d.sqrMagnitude));
                if ((v - t * d).sqrMagnitude < half * half) return true;
            }
        }
        return false;
    }

    // 各折点で左右の辺を共有し、弧の外側に三角形の隙間ができないようにする。
    void Strip(IList<Vector2> axis, float width, float lift, int slot, float lateral = 0)
    {
        Vector2 Offset(int i) => RunwayLayout.EdgeOffset(axis, i, 2f);
        Vector2 prev = Offset(0), last = axis[0] + prev * lateral;
        for (int i = 1; i < axis.Count; i++)
        {
            Vector2 start = last, o = prev, next = Offset(i), end = axis[i] + next * lateral;
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / (lateral == 0 ? 10f : 2f)));
            for (int j = 1; j <= n; j++)
            {
                Vector2 p = Vector2.Lerp(start, end, j / (float)n);
                Vector2 w = Vector2.Lerp(o, next, j / (float)n);
                // 二重線を同じ位置で切る。舗装の外側を調べて、合流先と共有する外縁は残す。
                float outside = Mathf.Sign(lateral) * (Constants.RUNWAY_TAXIWAY_WIDTH_M * .5f + .1f) - lateral;
                if (lateral == 0 || !OnPavement((last + p + (prev + w) * outside) * .5f, axis))
                {
                    Vector2 a = prev * (width * .5f), b = w * (width * .5f);
                    Quad(At(last - a, lift), At(p - b, lift), At(p + b, lift), At(last + a, lift), slot);
                }
                last = p;
                prev = w;
            }
        }
    }

    // 両端の直角接続、斜めの出口、単独滑走路の取付路を同じ横断位置で拾う。
    void HoldingPositions(bool far)
    {
        var holds = new List<(Vector2 point, Vector2 away)>();
        foreach (var axis in taxiways)
        {
            for (int i = 1; i < axis.Count; i++)
            {
                Vector2 a = axis[i - 1], b = axis[i];
                if (Mathf.Abs(a.y - site.Runway) > Mathf.Abs(b.y - site.Runway)) (a, b) = (b, a);
                if (Mathf.Abs(a.y - site.Runway) >= 54 || Mathf.Abs(b.y - site.Runway) < 54) continue;
                float y = site.Runway + Mathf.Sign(b.y - site.Runway) * 54;
                holds.Add((Vector2.Lerp(a, b, Mathf.InverseLerp(a.y, b.y, y)), (b - a).normalized));
            }
        }
        holds.Sort((a,b) => a.point.x.CompareTo(b.point.x));
        for (int i = 0; i < holds.Count; i++)
        {
            var (p, away) = holds[i];
            Vector2 across = new(away.y, -away.x);
            string first = RunwayLettering.Number(forward * Mathf.Sign(away.y));
            string last = RunwayLettering.Number(-forward * Mathf.Sign(away.y));
            string runway = first + "-" + last;
            HoldPaint(p, across, away, runway);
            if (far) continue;

            string code = "A" + (i + 1);
            Sign(p - across * 20, across, runway, red, white, code);
            // 滑走路からは出口の手前に誘導路名と曲がる向きを見せる。
            float direction = Mathf.Abs(away.x) > .1f ? Mathf.Sign(away.x) : Mathf.Sign(p.x - site.Length * .5f);
            float entry = p.x - away.x * 54 / Mathf.Abs(away.y);
            Vector2 exit = new(entry - direction * 60, site.Runway + Mathf.Sign(away.y) * 38);
            Sign(exit, new Vector2(0, direction), away.y * direction > 0 ? code + ">" : "<" + code, yellow, black);
        }
    }

    void HoldPaint(Vector2 p, Vector2 across, Vector2 away, string runway)
    {
        Vector3 Point(float x, float y, float height) => At(p + across * x - away * y, paintLift + height);
        void Bar(float x, float y, float w, float h, int slot, float depth)
        {
            Quad(Point(x, y, depth), Point(x, y+h, depth), Point(x+w, y+h, depth), Point(x+w, y, depth), slot);
        }

        // 滑走路へ向かう側が実線、離脱側が破線。中央線の上で読めるよう黒い地を敷く。
        Bar(-13, -2.1f, 26, 4.2f, black, .006f);
        for (int row = 0; row < 2; row++)
        {
            Bar(-12.8f, -1.6f + row * .9f, 25.6f, .42f, yellow, .012f);
            for (int j = -6; j <= 6; j++)
                Bar(j * 2 - .6f, .28f + row * .9f, 1.2f, .42f, yellow, .012f);
        }
        foreach (int side in new[] { -1, 1 })
        {
            float left = side * 7 - 5;
            Bar(left, -9, 10, 5.5f, red, .006f);
            RunwayLettering.Write(runway, (x, y) => Point(left + .45f + x * 9.1f, -8.55f + y * 4.6f, .012f),
                (a, b, c, d) => Quad(a, b, c, d, white));
            for (int j = 0; j < 4; j++)
                Bar(side * 1.05f - .16f, -6 - j * 5, .32f, 3, yellow, 0);
        }
    }

    void Perimeter(List<RunwayLayout.Gate> gates)
    {
        // エプロンに面する区間は両敷地の内部。末端は中心の進入灯列を空ける。
        float half = site.Half - .5f;
        foreach (int side in new[] { 1, -1 })
        {
            float cursor = 0f;
            foreach (var gate in gates)
            {
                if (gate.Side != side) continue;
                if (gate.From > cursor) Fence(new Vector2(cursor, side*half), new Vector2(gate.From, side*half));
                cursor = Mathf.Max(cursor, gate.To);
            }
            if (cursor < site.Length) Fence(new Vector2(cursor, side*half), new Vector2(site.Length, side*half));
            foreach (float s in new[] { 0f, site.Length })
                Fence(new Vector2(s, side*half), new Vector2(s, site.Runway + side*4));
        }
        // 残距離は進行先の末端から数えた千フィート単位。逆向きは反対側に並べる。
        const float thousandFeet = 304.8f;
        foreach (int direction in new[] { 1, -1 })
        {
            for (int i = 1; i * thousandFeet < site.Length - 40; i++)
            {
                float s = direction > 0 ? site.Length - i * thousandFeet : i * thousandFeet;
                Sign(new Vector2(s, site.Runway - direction * 39), new Vector2(0, direction), i.ToString(), black, white);
            }
        }
    }

    void Fence(Vector2 a, Vector2 b)
    {
        int n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a,b) / 6f));
        Vector3 u = Vector3.up;
        Vector3 axis = (At(b,0) - At(a,0)).normalized;
        Vector3 p = At(a, .1f);
        for (int i = 1; i <= n; i++)
        {
            Vector3 q = At(Vector2.Lerp(a,b,i/(float)n), .1f);
            Vector3 post = axis * .065f;
            Quad(p-post, p+post, p+post+u*2.3f, p-post+u*2.3f, metal, true);
            Quad(p+u*.38f,q+u*.38f,q+u*.46f,p+u*.46f,metal,true);
            Quad(p+u*2,q+u*2,q+u*2.1f,p+u*2.1f,metal,true);
            Quad(p+u*.38f,p+u*.47f,q+u*2.1f,q+u*2,metal,true);
            p = q;
        }
    }

    void Sign(Vector2 at, Vector2 across, string label, int background, int ink, string location = null)
    {
        float w = Mathf.Max(2f, label.Length * .95f + .65f);
        float tab = location == null ? 0f : location.Length * .95f + .65f;
        float half = (w + tab) * .5f;
        if (at.x < half || at.x > site.Length - half || Mathf.Abs(at.y) + half > site.Half ||
            OnPavement(at) || OnPavement(at - across * half) || OnPavement(at + across * half)) return;
        Vector3 origin = At(at, .1f);
        Vector3 horizontal = forward * across.x + right * across.y;
        Vector3 normal = Vector3.Cross(Vector3.up, horizontal);
        Vector3 Point(float x, float y, float depth) => origin + horizontal*x + Vector3.up*y + normal*depth;
        void Panel(float left, float bottom, float width, float height, float depth, int slot, bool both = false)
        {
            Quad(Point(left, bottom, depth), Point(left, bottom+height, depth),
                Point(left+width, bottom+height, depth), Point(left+width, bottom, depth), slot, both);
        }
        void Text(string text, float left, float width, int color) =>
            RunwayLettering.Write(text, (x, y) => Point(left + .21f + x*(width - .42f), .59f + y*1.35f, .035f),
                (a, b, c, d) => Quad(a, b, c, d, color));

        Panel(-half*.7f, 0, .13f, .48f, 0, metal, true);
        Panel(half*.7f - .13f, 0, .13f, .48f, 0, metal, true);
        Quad(Point(-half,.45f,0), Point(half,.45f,0), Point(half,2.08f,0), Point(-half,2.08f,0), metal);
        Panel(-half + tab, .45f, w, 1.63f, .01f, background);
        Text(label, -half + tab, w, ink);
        if (location == null) return;
        Panel(-half, .45f, tab, 1.63f, .01f, yellow);
        Panel(-half + .09f, .54f, tab - .18f, 1.45f, .02f, black);
        Text(location, -half, tab, yellow);
    }
}
