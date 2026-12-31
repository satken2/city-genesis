using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 着工で整地した敷地の擁壁。区画の縁の帯のうち、縁の地面と平らな地盤の高さの差が MinSlope より急な区間に立てる。
/// 面は縁に沿って PanelLength ごとに区切った平らな面。地形の格子は帯と同じくらいの細かさで、帯の中の地形は鋸歯になるので、面は地形をなぞらない。
/// 切土・盛土ともに高い側の縁に細い天端を取り、低い側の裾までの残りの幅を斜面に使う。
/// 建物の外構と同じ後回しの仕事として作り、遠景では描かない。
/// </summary>
public static class RetainingWallBuilder
{
    internal const float MinSlope = 0.5f;   // 建物と道路の擁壁を立てる勾配(高さの差÷水平距離)の下限
    const float PanelLength = 4f;  // 面1枚の、縁に沿う長さの上限(m)
    const int PanelSamples = 4;    // 面1枚あたり、縁の地面の高さを読む点と、地形を測る断面の数
    const int EdgeWindow = 2;      // 縁の高さを決めるのに見る、前後の点の数
    const float RowSpacing = 0.5f; // 断面の上で地形を測る点の間隔の上限(m)
    const float Lift = 0.05f;      // 面を地形より手前へ出す量(m)
    const float CrestWidth = .30f;
    const float Sink = 1f;         // 裾と背面を地面の下へ伸ばす深さ(m)。縁の外の地形は縁の読みより低い所がある

    static Material material;
    static RetainingWallBuilder() => AssetPackStore.CityChanging += () => material = null;
    internal static Material WallMaterial => material != null ? material : material = AssetPackStore.LoadNamedMaterial("RETAINING_WALL");

    /// <summary>整地する敷地の建物なら、擁壁を作る仕事を jobs へ足す。</summary>
    public static void Capture(BuildingSummary data, List<BuildingExteriorRenderer.Build> jobs)
    {
        Vector2[] parcel = BuildingMeshUtils.ResolveParcelContext(data, out ParcelSummary summary, out Vector3 center);
        if (parcel == null || parcel.Length < 3 || !SiteGrading.Grades(data, summary)) return;
        float strip = SiteGrading.StripWidth(summary);
        if (strip <= 0f) return;
        // 外構の生成時には建物本体の描画LODが解除されている。
        bool close = BuildingMeshUtils.CurrentDrawLod == DrawLod.Close;
        jobs.Add((meshes, materials, temporary) =>
            Append(parcel, SiteGrading.Banked(summary, parcel, center), strip, center, meshes, materials, temporary, close));
    }

    /// <summary>
    /// parcel は建物の中心を原点とする反時計回りの区画の形、banked はその辺ごとに帯を取るかどうか、strip は帯の幅。
    /// 頂点の高さは平らな地盤(建物の中心の地面)を 0 とする。
    /// </summary>
    static void Append(Vector2[] parcel, bool[] banked, float strip, Vector3 center,
        List<CombineInstance> meshes, List<Material> materials, List<Mesh> temporary, bool close)
    {
        if (WallMaterial == null || !Utils.TryGetTerrainGrid(center, out _, out Vector2 grid)) return;
        int count = parcel.Length;
        float Ground(Vector2 point) => Utils.GetGroundHeight(new Vector3(center.x + point.x, 1000f, center.z + point.y)) - center.y;
        Vector2 Inward(Vector2 from, Vector2 to) => new Vector2(from.y - to.y, to.x - from.x).normalized;

        // 頂点から帯を横切る向き。両隣の辺を内側へ d ずらした線は parcel[i] + across[i] * d で交わる(帯を取らない辺はずらさない)。
        var across = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            int previous = (i + count - 1) % count;
            Vector2 n1 = Inward(parcel[previous], parcel[i]), n2 = Inward(parcel[i], parcel[(i + 1) % count]);
            float d1 = banked[previous] ? 1f : 0f, d2 = banked[i] ? 1f : 0f;
            float cos = Vector2.Dot(n1, n2), det = 1f - cos * cos;
            across[i] = det > 1e-4f ? (n1 * (d1 - cos * d2) + n2 * (d2 - cos * d1)) / det : n2 * d2;
        }

        // 縁をひと回り点で刻む。どの辺も頂点から始まり、PanelSamples 点ごとが面の継ぎ目になる。
        var origin = new List<Vector2>();
        var normal = new List<Vector2>();
        var height = new List<float>();
        var first = new int[count];
        for (int i = 0; i < count; i++)
        {
            first[i] = origin.Count;
            int next = (i + 1) % count;
            int samples = Mathf.Max(1, Mathf.CeilToInt((parcel[next] - parcel[i]).magnitude / PanelLength)) * PanelSamples;
            for (int k = 0; k < samples; k++)
            {
                float t = (float)k / samples;
                origin.Add(Vector2.Lerp(parcel[i], parcel[next], t));
                normal.Add(Vector2.Lerp(across[i], across[next], t));
                height.Add(Ground(origin[origin.Count - 1]));
            }
        }
        int total = origin.Count;

        // 縁の地面の高さ。地形の格子が帯にまたがる所は読みが地盤の高さへ寄るので、前後 EdgeWindow 点のうち、地盤から同じ側へいちばん離れた高さを採る。
        var edge = new float[total];
        for (int i = 0; i < total; i++)
        {
            edge[i] = height[i];
            for (int k = -EdgeWindow; k <= EdgeWindow; k++)
            {
                float h = height[(i + k + total) % total];
                if (h * height[i] > 0f && Mathf.Abs(h) > Mathf.Abs(edge[i])) edge[i] = h;
            }
        }

        // 擁壁を立てる区間(最初の点の番号)と、その縁が地盤より高い(+1)か低い(-1)か。
        // 区間の中で高低が入れ替わる側の端は、高さの差を 0 として面をすぼめる。
        var starts = new List<int>();
        var side = new float[total];
        float Step(int j, float s) => Mathf.Max(s * edge[j], 0f);
        for (int i = 0; i < count; i++)
        {
            int next = (i + 1) % count;
            // 帯の内側の線が両端の角で潰れる辺には立てない。
            Vector2 innerLine = parcel[next] + across[next] * strip - parcel[i] - across[i] * strip;
            if (!banked[i] || Vector2.Dot(innerLine, parcel[next] - parcel[i]) <= 0f) continue;
            int end = i + 1 < count ? first[i + 1] : total;
            for (int a = first[i]; a < end; a += PanelSamples)
            {
                int b = (a + PanelSamples) % total;
                float s = Mathf.Sign(edge[a] + edge[b]);
                if ((Step(a, s) + Step(b, s)) * 0.5f < MinSlope * strip) continue;
                starts.Add(a);
                side[a] = s;
            }
        }
        if (starts.Count == 0) return;

        // 区間 a の断面(縁に沿う位置 t)の上の、縁から区画の内側へ水平距離 c の点。
        Vector2 Across(int a, float t, float c)
        {
            int b = (a + PanelSamples) % total;
            return Vector2.Lerp(origin[a], origin[b], t) + Vector2.Lerp(normal[a], normal[b], t) * c;
        }

        // 切土では区画の内側に裾を置く。地形の格子による凹凸を拾わないよう、裾の位置は区画でそろえる。
        // reach は裾を帯より先の地盤の上へ伸ばす距離で、帯の端の格子が地盤へはみ出して作る急な面が続く所まで(格子1つの対角まで)。
        float reach = 0f;
        foreach (int a in starts)
        {
            if (side[a] < 0f) continue;
            for (int k = 0; k < PanelSamples; k++)
            {
                float t = (k + 0.5f) / PanelSamples, previous = Ground(Across(a, t, strip));
                for (float r = RowSpacing; r <= grid.magnitude; r += RowSpacing)
                {
                    float current = Ground(Across(a, t, strip + r));
                    if (previous - current < MinSlope * RowSpacing) break;
                    reach = Mathf.Max(reach, r);
                    previous = current;
                }
            }
        }
        float run = strip + reach;

        // 裾を伸ばした結果、面が MinSlope より緩くなる区間は立てない。
        starts.RemoveAll(a =>
        {
            float s = side[a];
            bool steep = (Step(a, s) + Step((a + PanelSamples) % total, s)) * 0.5f >= MinSlope * (s > 0f ? run : strip);
            if (!steep) side[a] = 0f;
            return !steep;
        });

        float Toe(float s) => (s > 0f ? run : strip) + Lift;
        float Cap(float s) => Mathf.Min(CrestWidth, Toe(s) * .5f);
        float High(int j, float s) => (s > 0f ? Step(j, s) : 0f) + Lift;
        float Low(int j, float s) => s > 0f ? 0f : -Step(j, s);

        // 格子の山が斜面から出る所だけ、斜面から鉛直な裾に切り替わる高さを上げる。
        // 裾の水平位置は動かさず、隣り合う面の継ぎ目には両方を覆う高さを使う。
        var toeLift = new float[total];
        foreach (int a in starts)
        {
            int b = (a + PanelSamples) % total;
            float s = side[a], toe = Toe(s), cap = Cap(s), lift = 0f;
            int rows = Mathf.CeilToInt((toe - cap) / RowSpacing);
            for (int k = 0; k < PanelSamples; k++)
            {
                float t = (k + .5f) / PanelSamples;
                float high = Mathf.Lerp(High(a, s), High(b, s), t);
                float low = Mathf.Lerp(Low(a, s), Low(b, s), t);
                for (int r = 1; r <= rows; r++)
                {
                    float f = (float)r / rows, c = Mathf.Lerp(cap, toe, f);
                    float ground = Ground(Across(a, t, s > 0f ? c : strip - c));
                    lift = Mathf.Max(lift, (ground + Lift - Mathf.Lerp(high, low, f)) / f);
                }
            }
            toeLift[a] = Mathf.Max(toeLift[a], lift);
            toeLift[b] = Mathf.Max(toeLift[b], lift);
        }

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var faces = new List<int>();
        var finish = close ? new RetainingWallFinish(vertices, uvs, faces, Matrix4x4.identity) : null;
        // 凸な面を1枚足す。facing の側が表。UV は uAxis・vAxis へのワールド座標の射影(1m=1)。
        void Face(Vector3 facing, Vector3 uAxis, Vector3 vAxis, params Vector3[] ring)
        {
            Vector3 area = Vector3.zero;
            for (int i = 0; i < ring.Length; i++) area += Vector3.Cross(ring[i], ring[(i + 1) % ring.Length]);
            if (area.sqrMagnitude < 1e-10f) return;
            bool flip = Vector3.Dot(area, facing) < 0f;
            Vector3 faceNormal = (flip ? -area : area).normalized;
            int start = vertices.Count;
            foreach (Vector3 point in ring)
            {
                vertices.Add(point);
                normals.Add(faceNormal);
                uvs.Add(new Vector2(Vector3.Dot(point + center, uAxis), Vector3.Dot(point + center, vAxis)));
            }
            for (int i = 1; i + 1 < ring.Length; i++)
            {
                faces.Add(start); faces.Add(start + (flip ? i + 1 : i)); faces.Add(start + (flip ? i : i + 1));
            }
        }

        // 折れ点の両側を同じ長さだけ詰める。直線上の継ぎ目やすぐ隣の短い辺には切り込まない。
        float CornerTrim(int j)
        {
            int prev = (j - PanelSamples + total) % total;
            if (side[prev] != side[j]) return 0f;
            Vector2 incoming = origin[j] - origin[prev], outgoing = origin[(j + PanelSamples) % total] - origin[j];
            if (Vector2.Dot(incoming.normalized, outgoing.normalized) > .999f) return 0f;
            return Mathf.Min(.06f, .1f * Mathf.Min(incoming.magnitude, outgoing.magnitude));
        }

        foreach (int a in starts)
        {
            int b = (a + PanelSamples) % total;
            float s = side[a];
            Vector3[] Section(int j)
            {
                Vector3 At(float c, float y)
                {
                    float x = s > 0f ? c : strip - c;
                    return new Vector3(origin[j].x + normal[j].x * x, y, origin[j].y + normal[j].y * x);
                }
                float high = High(j, s), low = Low(j, s);
                // 地形が大きく乱れていても、壁の上半分には斜面を残す。
                float footY = low + Mathf.Min(toeLift[j], (high - low) * .5f);
                Vector3 back = At(0f, high), foot = At(Toe(s), footY);
                return new[] { back, At(Cap(s), high), foot, new Vector3(foot.x, low - Sink, foot.z), new Vector3(back.x, low - Sink, back.z) };
            }
            Vector3[] p = Section(a), q = Section(b);
            Vector2 heading = (origin[b] - origin[a]).normalized;
            Vector3 along = new Vector3(heading.x, 0f, heading.y), toLow = new Vector3(-heading.y, 0f, heading.x) * s;
            bool start = side[(a - PanelSamples + total) % total] != s, end = side[b] != s;
            if (close)
            {
                float trim = CornerTrim(a);
                if (trim > 0f)
                {
                    Vector2 dir = (origin[a] - origin[(a - PanelSamples + total) % total]).normalized;
                    Vector3 incoming = new Vector3(dir.x, 0f, dir.y);
                    finish.Panel(p, p, false, false, s > 0f, 0, 0, along, center,
                        startTrim: -incoming * trim, endTrim: along * trim);
                }
                finish.Panel(p, q, start, end, s > 0f, 0, 0, along, center,
                    startTrim: along * trim, endTrim: -along * CornerTrim(b));
                continue;
            }
            // 面と裾・背面は V を高さに取り、ブロックの段が水平に並ぶ。
            Face(Vector3.up, along, toLow, p[0], q[0], q[1], p[1]);
            Face(Vector3.up + toLow, along, Vector3.up, p[1], q[1], q[2], p[2]);
            Face(toLow, along, Vector3.up, p[2], q[2], q[3], p[3]);
            Face(-toLow, along, Vector3.up, p[4], q[4], q[0], p[0]);
            // 隣に同じ向きの擁壁が続かない端は断面でふさぐ。
            if (start) Face(-along, toLow, Vector3.up, p);
            if (end) Face(along, toLow, Vector3.up, q);
        }
        if (faces.Count == 0) return;

        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(faces, 0);
        RetainingWallFinish.Apply(mesh, finish, close ? null : normals);
        mesh.RecalculateBounds();
        meshes.Add(new CombineInstance { mesh = mesh, subMeshIndex = 0, transform = Matrix4x4.identity });
        materials.Add(material);
        temporary.Add(mesh);
    }
}

// 接写用の天端と小口。UV2 に角を落とす前の位置への差分を残し、軽量では面取りの帯を
// 幅ゼロに戻す。画質変更時に地形を再計測せず、影と深度も同じ輪郭にする。
internal sealed class RetainingWallFinish
{
    const float Chamfer = .022f;
    readonly List<Vector3> vertices;
    readonly List<Vector2> uv;
    readonly List<int> faces;
    readonly Matrix4x4 local;
    readonly List<Vector4> corners = new();

    internal RetainingWallFinish(List<Vector3> vertices, List<Vector2> uv, List<int> faces, Matrix4x4 local)
    {
        this.vertices = vertices;
        this.uv = uv;
        this.faces = faces;
        this.local = local;
    }

    internal static void Apply(Mesh mesh, RetainingWallFinish finish, List<Vector3> normals = null)
    {
        // 軽量画質では通常表示でもシェーダーが UV2 を頂点に加える。
        // 面取りのない壁でも位置の差分を明示し、模様用の UV が移動量として使われるのを防ぐ。
        if (finish == null) mesh.SetUVs(2, new Vector4[mesh.vertexCount]);
        else mesh.SetUVs(2, finish.corners);
        if (normals == null) mesh.RecalculateNormals();
        else mesh.SetNormals(normals);
    }

    readonly struct Point
    {
        public readonly Vector3 sharp, cut;
        public Point(Vector3 sharp, Vector3 cut) { this.sharp = sharp; this.cut = cut; }
    }

    // 断面は背面上端、天端の前縁、斜面の裾、前後の底の順。道路の断面は背面の底から始まる。
    internal void Panel(Vector3[] a, Vector3[] b, bool start, bool end, bool flip, float from, float to,
        Vector3 along = default, Vector3 center = default, bool bevelStart = true, bool bevelEnd = true,
        Vector3 startTrim = default, Vector3 endTrim = default)
    {
        bool road = along == Vector3.zero;
        int offset = road ? 1 : 0;
        float length = Vector3.Distance(a[offset], b[offset]);
        float trim = Mathf.Min(Chamfer, length * .1f);
        float fraction = trim / Mathf.Max(.001f, length);

        void Vertex(Point p, Vector2 tex, bool plain)
        {
            vertices.Add(local.MultiplyPoint3x4(p.cut));
            uv.Add(tex);
            Vector3 delta = local.MultiplyVector(p.sharp - p.cut);
            corners.Add(new Vector4(delta.x, delta.y, delta.z, plain ? -1f : 0f));
        }

        void Triangle(int i, int j, int k, bool reverse)
        {
            faces.Add(i);
            faces.Add(reverse ? k : j);
            faces.Add(reverse ? j : k);
        }

        Point[] Profile(Vector3[] ring, Vector3[] other, bool cap, bool bevel, bool reverse, Vector3 cornerTrim)
        {
            Vector3 At(int i) => ring[(i + offset) % 5];
            Vector3 back = At(0), lip = At(1), foot = At(2);
            Vector3 axis = (lip - back).normalized;
            // 短い天端や高さがゼロにすぼまる端では、面取り同士が交差しない幅に収める。
            float width = Vector3.Distance(back, lip);
            float size = Mathf.Min(Chamfer, width * .18f);
            float inset = cap && bevel ? Mathf.Min(trim, width * .18f) : 0f;
            Point Corner(int i, Vector3 shift)
            {
                Vector3 v = At(i);
                if (inset > 0f) shift += (other[(i + offset) % 5] - v) * fraction;
                return new Point(v, v + shift + cornerTrim);
            }
            var edge = new[]
            {
                Corner(0, Vector3.down * size), Corner(0, axis * size),
                Corner(1, -axis * size), Corner(1, Vector3.ClampMagnitude((foot - lip) * .2f, size * 2)),
                Corner(2, default), Corner(3, default), Corner(4, default)
            };
            if (!cap) return edge;

            Vector2 CapUV(Point p) => new Vector2(Vector3.Dot(p.sharp - back, axis), p.sharp.y + center.y);
            Point[] face = edge;
            if (inset > 0f)
            {
                // 外周を一周する斜めの帯で壁面と小口をつなぐ。開口の内側へは伸ばさない。
                face = new Point[edge.Length];
                for (int i = 0; i < face.Length; i++)
                {
                    Vector3 v = edge[i].sharp;
                    Vector3 side = i < 2 || i == 6 ? axis : -axis;
                    face[i] = new Point(v, v + inset * (side + (i < 4 ? Vector3.down : Vector3.zero)));
                }
                for (int i = 0; i < face.Length; i++)
                {
                    int j = (i + 1) % face.Length, n = vertices.Count;
                    Vertex(edge[i], CapUV(edge[i]), true);
                    Vertex(edge[j], CapUV(edge[j]), true);
                    Vertex(face[i], CapUV(face[i]), true);
                    Vertex(face[j], CapUV(face[j]), true);
                    Triangle(n, n + 1, n + 2, reverse);
                    if (i != 0 && i != 2) Triangle(n + 2, n + 1, n + 3, reverse);
                }
                // 天端両側の面取りは小口で一点に集まる。
                face = new[] { face[0], face[2], face[4], face[5], face[6] };
            }
            int first = vertices.Count;
            foreach (Point p in face) Vertex(p, CapUV(p), true);
            for (int i = 1; i + 1 < face.Length; i++) Triangle(first, first + i, first + i + 1, reverse);
            return edge;
        }

        Point[] left = Profile(a, b, start, bevelStart, flip, startTrim);
        Point[] right = Profile(b, a, end, bevelEnd, !flip, endTrim);
        for (int j = 0; j < left.Length; j++)
        {
            int k = (j + 1) % left.Length, n = vertices.Count;
            void Side(Point[] edge, float u)
            {
                Vector2 UV(Point p)
                {
                    if (road) return new Vector2(u, Vector3.Distance(edge[j].sharp, p.sharp));
                    Vector3 world = p.sharp + center;
                    return new Vector2(Vector3.Dot(world, along), j == 1 ? Vector3.Dot(world,
                        Vector3.Cross(along, Vector3.up) * (flip ? 1f : -1f)) : world.y);
                }
                // 折れ点の面取りは同じ断面を両隣へずらした帯で、元のUVでは幅がゼロになる。
                bool plain = j <= 2 || a == b;
                Vertex(edge[j], UV(edge[j]), plain);
                Vertex(edge[k], UV(edge[k]), plain);
            }
            Side(left, from);
            Side(right, to);
            Triangle(n, n + 2, n + 1, flip);
            Triangle(n + 1, n + 2, n + 3, flip);
        }
    }
}
