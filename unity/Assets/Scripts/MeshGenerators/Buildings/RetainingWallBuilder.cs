using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 着工で整地した敷地の擁壁。区画の縁の帯のうち、縁の地面と平らな地盤の高さの差が MinSlope より急な区間に立てる。
/// 面は縁に沿って PanelLength ごとに区切った平らな面。地形の格子は帯と同じくらいの細かさで、帯の中の地形は鋸歯になるので、面は地形をなぞらない。
/// 縁が地盤より高い区間は、縁から地形の急な面が終わる所まで斜めに張り、地形が面から出るぶんだけ面を地盤の側へ寄せる(寄せたぶんは縁の側の天端になる)。
/// 縁が地盤より低い区間は、地盤を縁まで延ばす天端と、縁に立つ鉛直な面にする。緩い区間は地面のまま残す。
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
        jobs.Add((meshes, materials, temporary) =>
            Append(parcel, SiteGrading.Banked(summary, parcel, center), strip, center, meshes, materials, temporary));
    }

    /// <summary>
    /// parcel は建物の中心を原点とする反時計回りの区画の形、banked はその辺ごとに帯を取るかどうか、strip は帯の幅。
    /// 頂点の高さは平らな地盤(建物の中心の地面)を 0 とする。
    /// </summary>
    static void Append(Vector2[] parcel, bool[] banked, float strip, Vector3 center,
        List<CombineInstance> meshes, List<Material> materials, List<Mesh> temporary)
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

        // 縁が地盤より高い区間の面は、帯の斜面の手前に斜めに張る。地形を断面ごとに測るのはこの区間だけで、
        // 測った値は区画でいちばん大きいものにそろえ、面の上端と裾を縁に平行な線にする。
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

        // shift は面を地盤の側へ寄せる幅。縁と裾を結ぶ線から地形が地盤の側へ出る水平距離に Lift を足す。
        float shift = Lift;
        int rows = Mathf.CeilToInt(run / RowSpacing);
        foreach (int a in starts)
        {
            if (side[a] < 0f) continue;
            int b = (a + PanelSamples) % total;
            for (int k = 0; k < PanelSamples; k++)
            {
                float t = (k + 0.5f) / PanelSamples, step = Mathf.Lerp(Step(a, 1f), Step(b, 1f), t);
                if (step < 1e-3f) continue;
                for (int r = 0; r <= rows; r++)
                {
                    float c = run * r / rows, above = Mathf.Clamp(Ground(Across(a, t, c)), 0f, step);
                    shift = Mathf.Max(shift, c - run * (1f - above / step) + Lift);
                }
            }
        }

        // 高い側の線から面の上端まで(天端の幅)と、裾までの水平距離。
        // 縁が地盤より低い区間は、地盤を縁まで延ばす天端と、縁のすぐ外に立つ鉛直な面にする。帯の地形は天端の下に入るので測らずに済み、
        // 隣の区画の擁壁とは縁の線で背中合わせになる。
        float Top(float s) => s > 0f ? shift : strip + Lift;
        float Foot(float s) => s > 0f ? run + shift : strip + Lift;

        // 裾を伸ばした結果、面が MinSlope より緩くなる区間は立てない。
        starts.RemoveAll(a =>
        {
            float s = side[a];
            bool steep = (Step(a, s) + Step((a + PanelSamples) % total, s)) * 0.5f >= MinSlope * (Foot(s) - Top(s));
            if (!steep) side[a] = 0f;
            return !steep;
        });

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var faces = new List<int>();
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

        foreach (int a in starts)
        {
            int b = (a + PanelSamples) % total;
            float s = side[a];
            // 継ぎ目 j の断面。順に、高い側の線の上・面の上端・面の下端・裾の下・背面の下。
            Vector3[] Section(int j)
            {
                Vector3 At(float c, float y)
                {
                    float x = s > 0f ? c : strip - c;
                    return new Vector3(origin[j].x + normal[j].x * x, y, origin[j].y + normal[j].y * x);
                }
                float high = s > 0f ? Step(j, s) : 0f, low = high - Step(j, s);
                Vector3 back = At(0f, high), foot = At(Foot(s), low);
                return new[] { back, At(Top(s), high), foot, new Vector3(foot.x, low - Sink, foot.z), new Vector3(back.x, low - Sink, back.z) };
            }
            Vector3[] p = Section(a), q = Section(b);
            Vector2 heading = (origin[b] - origin[a]).normalized;
            Vector3 along = new Vector3(heading.x, 0f, heading.y), toLow = new Vector3(-heading.y, 0f, heading.x) * s;
            // 面と裾・背面は V を高さに取り、ブロックの段が水平に並ぶ。
            Face(Vector3.up, along, toLow, p[0], q[0], q[1], p[1]);
            Face(Vector3.up + toLow, along, Vector3.up, p[1], q[1], q[2], p[2]);
            Face(toLow, along, Vector3.up, p[2], q[2], q[3], p[3]);
            Face(-toLow, along, Vector3.up, p[4], q[4], q[0], p[0]);
            // 隣に同じ向きの擁壁が続かない端は断面でふさぐ。
            if (side[(a - PanelSamples + total) % total] != s) Face(-along, toLow, Vector3.up, p);
            if (side[b] != s) Face(along, toLow, Vector3.up, q);
        }
        if (faces.Count == 0) return;

        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(faces, 0);
        mesh.RecalculateBounds();
        meshes.Add(new CombineInstance { mesh = mesh, subMeshIndex = 0, transform = Matrix4x4.identity });
        materials.Add(material);
        temporary.Add(mesh);
    }
}
