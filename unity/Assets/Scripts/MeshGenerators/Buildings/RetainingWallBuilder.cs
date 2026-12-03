using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 着工で整地した敷地の擁壁。区画の縁の帯のうち、勾配が MinSlope より急な地面を擁壁の材質の面で覆う。
/// 面は地形の格子の三角形そのものなので、帯がどんな形にすり付いていても地形と食い違わない。緩い帯は地面のまま残す。
/// 建物の外構と同じ後回しの仕事として作り、遠景では描かない。接写では三角形を帯の形で切り、
/// それ以外では帯に重心が入る三角形を切らずに使う(縁が格子の目のぶんぎざぎざになる)。
/// </summary>
public static class RetainingWallBuilder
{
    const float MinSlope = 0.5f;   // 擁壁にする面の勾配(高さ÷水平距離)の下限
    const float Reach = 2f;        // 帯の幅に足して、縁から面を探す奥行き(m)。帯の内側の端にかかる格子のぶん
    const float Lift = 0.03f;      // 地面パネルより手前へ出す量(m)
    const float ProbeSpacing = 2f; // 縁に沿って段差を探す間隔(m)
    const float MinStep = 0.4f;    // 縁と帯の内側の高さの差がこれ未満の敷地は、擁壁になる面が無いとみなす(m)

    static Material material;

    /// <summary>整地する敷地の建物なら、擁壁を作る仕事を jobs へ足す。</summary>
    public static void Capture(BuildingSummary data, List<BuildingExteriorRenderer.Build> jobs)
    {
        Vector2[] parcel = BuildingMeshUtils.ResolveParcelContext(data, out ParcelSummary summary, out Vector3 center);
        if (parcel == null || parcel.Length < 3 || !SiteGrading.Grades(data, summary)) return;
        float strip = SiteGrading.StripWidth(summary);
        // 後回しの仕事は Normal の描画LODで動くので、接写かどうかはここで決める。
        bool exact = BuildingMeshUtils.CurrentDrawLod == DrawLod.Close;
        jobs.Add((meshes, materials, temporary) => Append(parcel, strip, center, exact, meshes, materials, temporary));
    }

    static void Append(Vector2[] parcel, float strip, Vector3 center, bool exact,
        List<CombineInstance> meshes, List<Material> materials, List<Mesh> temporary)
    {
        if (material == null) material = AssetPackStore.LoadNamedMaterial("RETAINING_WALL");
        if (material == null) return;

        // 縁に沿う帯を、辺ごとの四角形で覆う(角では重なる)。
        float signedArea = PolygonUtils.SignedArea(parcel);
        float depth = (strip + Reach) * Mathf.Sign(signedArea);
        var points = new List<Vector2>(parcel.Length * 4);
        var triangles = new List<int>(parcel.Length * 6);
        float Ground(Vector2 point) => Utils.GetGroundHeight(new Vector3(center.x + point.x, 1000f, center.z + point.y));
        bool stepped = false;
        for (int i = 0; i < parcel.Length; i++)
        {
            Vector2 a = parcel[i], b = parcel[(i + 1) % parcel.Length], edge = b - a;
            if (edge.sqrMagnitude < 1e-6f) continue;
            Vector2 inward = new Vector2(-edge.y, edge.x).normalized * depth;
            // 平らな土地に建つ建物が大半なので、縁と帯の内側の高さを比べ、段差のある敷地だけ面を作る。
            int probes = Mathf.Max(1, Mathf.CeilToInt(edge.magnitude / ProbeSpacing));
            for (int k = 0; k <= probes && !stepped; k++)
            {
                Vector2 probe = Vector2.Lerp(a, b, (float)k / probes);
                stepped = Mathf.Abs(Ground(probe) - Ground(probe + inward)) >= MinStep;
            }
            int start = points.Count;
            points.Add(a); points.Add(b); points.Add(b + inward); points.Add(a + inward);
            bool counterclockwise = signedArea > 0f;
            triangles.Add(start); triangles.Add(start + (counterclockwise ? 1 : 2)); triangles.Add(start + (counterclockwise ? 2 : 1));
            triangles.Add(start); triangles.Add(start + (counterclockwise ? 2 : 3)); triangles.Add(start + (counterclockwise ? 3 : 2));
        }
        if (!stepped) return;
        List<Vector3> ground = exact ? ClippedTriangles(points, triangles, center) : WholeTriangles(points, center);
        if (ground == null) return;

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var faces = new List<int>();
        for (int t = 0; t < ground.Count; t += 3)
        {
            Vector3 a = ground[t], b = ground[t + 1], c = ground[t + 2];
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.y < 0f) normal = -normal;
            float flat = new Vector2(normal.x, normal.z).magnitude;
            if (normal.sqrMagnitude < 1e-10f || flat < MinSlope * normal.y) continue;
            normal.Normalize();
            // U は面に沿う水平方向、V は高さ。ブロックの段が水平に並ぶ。
            Vector3 along = new Vector3(-normal.z, 0f, normal.x).normalized;
            Vector3 lift = normal * Lift;
            int start = vertices.Count;
            foreach (Vector3 point in new[] { a, b, c })
            {
                vertices.Add(point + lift);
                normals.Add(normal);
                uvs.Add(new Vector2(Vector3.Dot(point + center, along), point.y + center.y));
            }
            bool upward = Vector3.Dot(Vector3.Cross(b - a, c - a), normal) > 0f;
            faces.Add(start); faces.Add(start + (upward ? 1 : 2)); faces.Add(start + (upward ? 2 : 1));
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

    /// <summary>帯(quads・triangles)で切った地形の三角形。頂点は center 基準で、3つずつが1枚。地形が無ければ null。</summary>
    static List<Vector3> ClippedTriangles(List<Vector2> quads, List<int> triangles, Vector3 center)
    {
        Mesh surface = BuildingMeshBuilder.GenerateTerrainSurfaceMesh(quads, triangles, center, 0f, false);
        if (surface == null) return null;
        Vector3[] vertices = surface.vertices;
        var result = new List<Vector3>();
        foreach (int index in surface.triangles) result.Add(vertices[index]);
        Object.Destroy(surface);
        return result;
    }

    /// <summary>
    /// 重心が辺ごとの四角形(quads の4点ずつ。a, b, b+内向き, a+内向き)に入る地形の三角形を、切らずに集める。
    /// 角で四角形が重なる所の三角形は1枚だけ取る。頂点は center 基準で、3つずつが1枚。地形が無ければ null。
    /// </summary>
    static List<Vector3> WholeTriangles(List<Vector2> quads, Vector3 center)
    {
        if (!Utils.TryGetTerrainGrid(center, out Vector2 origin, out Vector2 spacing)) return null;
        Vector2 centerXZ = new Vector2(center.x, center.z);
        var result = new List<Vector3>();
        var taken = new HashSet<Vector3Int>();
        var corners = new Vector2[3];
        for (int q = 0; q < quads.Count; q += 4)
        {
            Vector2 a = quads[q], along = quads[q + 1] - a, across = quads[q + 3] - a;
            Vector2 min = Vector2.Min(Vector2.Min(quads[q], quads[q + 1]), Vector2.Min(quads[q + 2], quads[q + 3])) + centerXZ;
            Vector2 max = Vector2.Max(Vector2.Max(quads[q], quads[q + 1]), Vector2.Max(quads[q + 2], quads[q + 3])) + centerXZ;
            int x0 = Mathf.FloorToInt((min.x - origin.x) / spacing.x), x1 = Mathf.CeilToInt((max.x - origin.x) / spacing.x);
            int z0 = Mathf.FloorToInt((min.y - origin.y) / spacing.y), z1 = Mathf.CeilToInt((max.y - origin.y) / spacing.y);
            for (int z = z0; z < z1; z++)
            {
                for (int x = x0; x < x1; x++)
                {
                    // 地形の格子の目を、GenerateTerrainSurfaceMesh と同じ対角線で2枚に分ける。
                    Vector2 lo = origin + new Vector2(x * spacing.x, z * spacing.y);
                    Vector2 hi = lo + spacing;
                    for (int half = 0; half < 2; half++)
                    {
                        corners[0] = lo;
                        corners[1] = half == 0 ? new Vector2(hi.x, lo.y) : hi;
                        corners[2] = half == 0 ? hi : new Vector2(lo.x, hi.y);
                        Vector2 offset = (corners[0] + corners[1] + corners[2]) / 3f - centerXZ - a;
                        float u = Vector2.Dot(offset, along), v = Vector2.Dot(offset, across);
                        if (u < 0f || u > along.sqrMagnitude || v < 0f || v > across.sqrMagnitude) continue;
                        if (!taken.Add(new Vector3Int(x, z, half))) continue;
                        foreach (Vector2 corner in corners)
                        {
                            float height = Utils.GetGroundHeight(new Vector3(corner.x, 0f, corner.y));
                            result.Add(new Vector3(corner.x - center.x, height - center.y, corner.y - center.z));
                        }
                    }
                }
            }
        }
        return result;
    }
}
