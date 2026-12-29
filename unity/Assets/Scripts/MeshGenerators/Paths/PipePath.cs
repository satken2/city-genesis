using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>導水管と石油パイプライン。経由点の前後で同じ断面を共有し、曲管も一続きにする。</summary>
public sealed class PipePath : IPathMeshGenerator
{
    readonly struct Profile
    {
        public readonly float Radius, Height;
        public readonly Material Coating;
        public readonly bool Oil;

        public Profile(int variant, int type, float width)
        {
            // 導水管の占有幅は共通。異径管の継ぎ目でも中心軸をそろえる。
            Oil = type == Constants.PATH_PIPELINE;
            bool small = variant == 1202;
            Radius = width * (small ? .18f : .33f);
            Height = Oil ? 1.32f : .92f;
            Coating = Oil ? RoadPath.MarkingColor("PipeSteel", new Color(.31f, .36f, .39f))
                : small ? RoadPath.MarkingColor("PipeLightBlue", new Color(.19f, .29f, .33f))
                : RoadPath.MarkingColor("PipeBlue", new Color(.15f, .23f, .29f));
        }
    }

    public PathMeshResult Generate(PathSummary path, List<Vector3> points, SidewalkSetback startSidewalkSetback = default, SidewalkSetback endSidewalkSetback = default)
    {
        if (points == null || points.Count < 2) return null;
        var root = new GameObject("Pipe");
        // 曲管の丸めで距離が変わるため、遠景との境界で管を切らない。
        PathDrawContext.SuppressDetailRange = true;
        var line = points.Count == 2 && PathManager.LiesOnTerrain(path)
            ? PathManager.SubdividePointsWithTerrain(points)
            : PathManager.CalculateSectionCenterline(path, points);
        GenerateInto(root, path, line);
        return new PathMeshResult(PathMeshFactory.BuildStripMesh(line, path.width), true, root);
    }

    internal static void GenerateInto(GameObject root, PathSummary path, List<Vector3> points)
    {
        var profile = new Profile(path.path_variant, path.path_type, path.width);
        DrawLod lod = DrawLodEvaluator.LimitDetail(PathDrawContext.CurrentDrawLod);
        bool close = lod == DrawLod.Close;
        int sides = close ? 24 : 12;
        var axis = Centerline(points, profile, close ? 10 : 6);
        if (axis.Count < 2) return;
        int stride = RoadPath.SPLINE_MESH_VERTEX_BUDGET / sides - 10;
        for (int i = 0; i < axis.Count - 1; i += stride)
        {
            var mesh = Tube(axis, profile.Radius, sides, i, Mathf.Min(axis.Count - 1, i + stride));
            var go = new GameObject("PipeBody");
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = profile.Coating;
            go.AddComponent<IntersectionMeshOwner>().OwnedMesh = mesh;
        }
        if (lod == DrawLod.Far) return;
        Fittings(root, profile, axis, close);
        WaterPipeTerminal.Generate(root, path, points, profile.Height, profile.Radius, profile.Coating);
    }

    internal static Mesh BuildFar(int variant, int type, float width, List<Vector3> points, out Material[] materials)
    {
        var profile = new Profile(variant, type, width);
        materials = BuildingManager.GetSharedDepthOffsetMaterials(new[] { profile.Coating });
        var axis = Centerline(points, profile, 2);
        return axis.Count < 2 ? null : Tube(axis, profile.Radius, 6, 0, axis.Count - 1);
    }

    static List<Vector3> Centerline(List<Vector3> points, Profile profile, int steps)
    {
        // 地形追従の細分点が曲げ半径を狭めないよう、直線上の点をまとめてから丸める。
        var line = new List<Vector3>();
        foreach (var point in points)
        {
            var p = point + Vector3.up * profile.Height;
            // 海上の相対高さゼロは水面基準。標準敷設の原油管だけを海底に載せ、明示した高架は保つ。
            if (profile.Oil)
            {
                float ground = Utils.GetGroundHeight(point);
                if (Utils.IsOnWater(point.x, point.z, ground, out float water)
                    && point.y <= water + RoadPartHeights.ROAD_SPLINE_OFFSET + .001f)
                    p.y = Mathf.Min(point.y, ground) + profile.Radius;
            }
            int n = line.Count;
            if (n > 0 && (p - line[n - 1]).sqrMagnitude < .0001f) continue;
            if (n >= 2 && Vector3.Dot((line[n - 1] - line[n - 2]).normalized, (p - line[n - 1]).normalized) > .99999f)
                line.RemoveAt(n - 1);
            line.Add(p);
        }
        var rounded = PolylineUtils.RoundCorners(line, profile.Radius * 3.5f, steps);
        // 短い区間を両側から半分ずつ丸めると、接点が重なる。
        int count = 0;
        for (int i = 0; i < rounded.Count; i++)
            if (count == 0 || (rounded[i] - rounded[count - 1]).sqrMagnitude > .000001f)
                rounded[count++] = rounded[i];
        rounded.RemoveRange(count, rounded.Count - count);
        return rounded;
    }

    static Mesh Tube(List<Vector3> axis, float radius, int sides, int first, int last)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        void Ring(int index, float angle)
        {
            Vector3 forward = PolylineUtils.SmoothedDirection(axis, index);
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            if (right.sqrMagnitude < .001f) right = Vector3.right;
            Vector3 up = Vector3.Cross(forward, right);
            int start = vertices.Count;
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2 / sides;
                Vector3 radial = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                Vector3 normal = radial * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
                vertices.Add(axis[index] + normal * radius);
                normals.Add(normal);
                if (start == 0) continue;
                int a0 = start + i, a1 = start + (i + 1) % sides;
                triangles.Add(a0 - sides); triangles.Add(a1 - sides); triangles.Add(a1);
                triangles.Add(a0 - sides); triangles.Add(a1); triangles.Add(a0);
            }
        }

        // 別パス同士が任意の角度で同じノードに入っても、丸い端部で外周を閉じる。
        int rings = sides >= 12 ? 3 : 1;
        if (first == 0)
            for (int j = rings; j > 0; j--) Ring(first, -j * Mathf.PI / (2 * (rings + 1)));
        for (int i = first; i <= last; i++) Ring(i, 0);
        if (last == axis.Count - 1)
            for (int j = 1; j <= rings; j++) Ring(last, j * Mathf.PI / (2 * (rings + 1)));
        for (int i = 1; i < sides - 1; i++)
        {
            if (first == 0) { triangles.Add(0); triangles.Add(i + 1); triangles.Add(i); }
            if (last == axis.Count - 1)
            {
                int end = vertices.Count - sides;
                triangles.Add(end); triangles.Add(end + i); triangles.Add(end + i + 1);
            }
        }
        var mesh = new Mesh { name = "PipeBody" };
        if (vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        return mesh;
    }

    static void Fittings(GameObject root, Profile profile, List<Vector3> axis, bool close)
    {
        Material steel = RoadPath.MarkingColor("PipeClamp", new Color(.22f, .26f, .29f));
        Material trim = profile.Oil ? RoadPath.MarkingColor("PipeSafety", new Color(1f, .49f, .06f))
            : RoadPath.MarkingColor("PipeFlange", new Color(.63f, .72f, .77f));
        Material concrete = RoadPath.GetOrCreateRoadMaterialByName("COMMON_CONCRETE") ?? trim;
        var parts = new PathStructureMesh(root, "PipeFittings", new[] { steel, trim, concrete });
        float r = profile.Radius;
        int sides = close ? 24 : 12;
        float total = 0;
        for (int i = 1; i < axis.Count; i++) total += Vector3.Distance(axis[i - 1], axis[i]);
        int spans = Mathf.Max(1, Mathf.CeilToInt(total / 12f));
        float step = total / spans;
        float walked = 0;
        int segment = 1;
        // 管の継ぎ目と支持台を半周期ずらし、地形のサンプル密度によらず等間隔に置く。
        for (int i = 0; i <= spans * 2; i++)
        {
            float d = i * step * .5f;
            bool joint = i % 2 == 0;
            if (i == 0 || i == spans * 2)
            {
                // 直角につないだ別の管のフランジと、曲がりの内側で重ならない位置まで離す。
                if (total < 5 * r) continue;
                d = i == 0 ? 1.6f * r : total - 1.6f * r;
            }
            Vector3 delta = axis[segment] - axis[segment - 1];
            while (segment < axis.Count - 1 && walked + delta.magnitude < d)
            {
                walked += delta.magnitude;
                segment++;
                delta = axis[segment] - axis[segment - 1];
            }
            Vector3 direction = delta.normalized;
            Vector3 center = axis[segment - 1] + direction * (d - walked);
            Vector3 along = direction * r;
            if (joint)
            {
                parts.Bar(center - along * .29f, center + along * .29f, r * 1.07f, 0, sides);
                for (int sign = -1; sign <= 1; sign += 2)
                    parts.Bar(center + sign * along * .04f, center + sign * along * .19f, r * 1.21f, 1, sides);
                if (!close) continue;
                Quaternion frame = Quaternion.LookRotation(direction);
                for (int j = 0; j < 8; j++)
                {
                    float a = (j + .5f) * Mathf.PI / 4;
                    Vector3 bolt = center + frame * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * (r * 1.13f);
                    parts.Bar(bolt - along * .24f, bolt + along * .24f, r * .055f);
                }
            }
            else
            {
                float ground = Utils.GetGroundHeight(center);
                if (Utils.IsOnWater(center.x, center.z, ground, out _)) continue;
                float bottom = ground - .12f;
                float top = center.y - r * .82f;
                if (bottom >= top) continue;
                var horizontal = new Vector3(direction.x, 0, direction.z);
                if (horizontal.sqrMagnitude < .0001f) continue;
                var yaw = Quaternion.LookRotation(horizontal);
                parts.Box(new Vector3(center.x, (top + bottom) * .5f, center.z),
                    new Vector3(r * 2.6f, top - bottom, r * 1.18f), yaw, 2);
                parts.Box(center - Vector3.up * (r * .82f), new Vector3(r * 2.4f, r * .2f, r), yaw);
                parts.Bar(center - along * .18f, center + along * .18f, r * 1.055f, 0, sides);
            }
        }
        parts.Finish();
    }
}
