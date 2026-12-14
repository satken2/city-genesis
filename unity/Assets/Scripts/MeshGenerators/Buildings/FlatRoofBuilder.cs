// Assets/Scripts/MeshGenerators/Buildings/FlatRoofBuilder.cs
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Flat-roof mesh generator.
/// Place a horizontal polygon matching the footprint at the building top.
/// </summary>
public static class FlatRoofBuilder
{
    internal const float RimWidth = .36f;
    const float FinishThickness = .1f;
    const int HighRiseFloors = 20;
    const float TrackWidth = 1.45f;
    const float TrackRise = .16f;
    const float BeamDepth = .36f;

    internal readonly struct PropPlacement
    {
        internal readonly GameObject Part;
        internal readonly Material[] Materials;
        internal readonly float Height, Clearance;

        internal PropPlacement(GameObject part, float height, float clearance = RimWidth)
        {
            Part = part;
            Materials = BuildingMeshUtils.GetModuleMaterials(part);
            Height = height;
            Clearance = clearance;
        }
    }

    /// <summary>
    /// Generate a flat roof panel.
    /// Even when no material is available, return the mesh without destroying it,
    /// allowing the final combining stage to assign the default material.
    /// </summary>
    public static BuildingMeshResult GenerateRoof(Vector2[] footprint, float height, string prefix, int resolvedSuffix, Material[] fallbackMaterials)
    {
        var placement = default(PropPlacement);
        return GenerateRoof(footprint, height, prefix, resolvedSuffix, fallbackMaterials, 0, ref placement);
    }

    internal static BuildingMeshResult GenerateRoof(Vector2[] footprint, float height, string prefix, int resolvedSuffix,
        Material[] fallbackMaterials, int floors, ref PropPlacement placement)
    {
        Mesh roofMesh = BuildingMeshBuilder.GenerateHorizontalPolygonMesh(footprint, height);
        if (roofMesh == null)
        {
            return null;
        }

        var module = BuildingMeshUtils.GetPartNoPosition(prefix, "ceil", resolvedSuffix);
        var ceiling = BuildingMeshUtils.GetModuleMaterials(module);
        Material roofMaterial = BuildingMeshUtils.SelectRoofMaterial(ceiling, fallbackMaterials);
        if (ceiling is { Length: > 0 } && ceiling[0] != null && (roofMaterial.mainTexture != null || ceiling.Length > 1))
        {
            // 正面の辺にシートの長辺を揃える。UV はメートル単位で、繰り返し幅は材質に持たせる。
            var along = (footprint[1] - footprint[0]).normalized;
            var across = new Vector2(-along.y, along.x);
            var vertices = roofMesh.vertices;
            var uv = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                var p = new Vector2(vertices[i].x, vertices[i].z) - footprint[0];
                uv[i] = new Vector2(Vector2.Dot(p, along), Vector2.Dot(p, across));
            }
            roofMesh.uv = uv;
            if (ceiling is { Length: 2 } && ceiling[1] != null)
            {
                bool track = ceiling[1].name == "MAT_ROOF_TRACK";
                bool added = track ? AddFrame(roofMesh, footprint, height, module, floors, ref placement)
                                   : AddBorder(roofMesh, footprint, height, 0, 0);
                if (added && !track)
                    placement = new PropPlacement(placement.Part, height + FinishThickness);
                if (added)
                    return new BuildingMeshResult(roofMesh, ceiling);
            }
        }
        return new BuildingMeshResult(roofMesh, roofMaterial != null ? new[] { roofMaterial } : null);
    }

    static bool AddFrame(Mesh mesh, Vector2[] outline, float height, GameObject module, int floors, ref PropPlacement placement)
    {
        // 点検足場を持つ専用の塔屋は階数によらず架台と一組。ほかの外観は高層時だけ共用設備に差し替える。
        bool dedicated = placement.Materials != null &&
            System.Array.Exists(placement.Materials, m => m != null && m.name == "MAT_ROOF_GRATING");
        if (!dedicated && floors < HighRiseFloors) return false;
        var part = dedicated ? placement.Part : BuildingMeshUtils.GetCommonPart("roofprop");
        var source = module.GetComponentInChildren<MeshFilter>()?.sharedMesh;
        if (part == null || source == null || source.subMeshCount < 2) return false;

        // ceil の防水面とレールの面の中心間隔で、梁の高さと冠の内側への後退量を指定する。
        var delta = source.GetSubMesh(1).bounds.center - source.GetSubMesh(0).bounds.center;
        float lift = delta.y;
        float inset = new Vector2(delta.x, delta.z).magnitude;
        if (lift <= BeamDepth || !AddBorder(mesh, outline, height, lift, inset)) return false;

        // 外周を安全に内側へ寄せられない底面では元の塔屋と接地高さを維持する。
        placement = new PropPlacement(part, height + lift, inset + TrackWidth);
        return true;
    }

    static bool AddBorder(Mesh mesh, Vector2[] outline, float height, float lift, float inset)
    {
        bool track = lift > 0;
        var outer = track ? BuildingMeshUtils.OffsetPolygonOutward(outline, -inset) : outline;
        var inner = BuildingMeshUtils.OffsetPolygonOutward(outline, track ? -inset - TrackWidth : -RimWidth);
        if (track && !OpenSpaceLayout.ContainsPolygon(outline, outer)) return false;
        if (!OpenSpaceLayout.ContainsPolygon(outer, inner)) return false;
        for (int i = 0; i < outline.Length; i++)
        {
            int j = (i + 1) % outline.Length;
            if (Vector2.Dot(inner[j] - inner[i], outline[j] - outline[i]) <= 0f) return false;
        }

        int capacity = mesh.vertexCount + (track ? 80 : 12) * outline.Length;
        var vertices = new List<Vector3>(capacity);
        mesh.GetVertices(vertices);
        var uv = track ? new List<Vector2>(capacity) : null;
        if (track) mesh.GetUVs(0, uv);
        else
        {
            // 縁を立ち上げる屋根では、同じ高さで終わる壁・角の上面が防水層にちらつかないようにする。
            for (int i = 0; i < vertices.Count; i++) vertices[i] += Vector3.up * FinishThickness;
        }
        var triangles = new List<int>((track ? 120 : 18) * outline.Length);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            triangles.Add(i); triangles.Add(i+1); triangles.Add(i+2);
            triangles.Add(i); triangles.Add(i+2); triangles.Add(i+3);
        }

        Vector3 At(Vector2 p) => new Vector3(p.x, height, p.y);
        var deck = Vector3.up * lift;
        var rise = Vector3.up * (track ? TrackRise : .32f);
        var beam = Vector3.up * (track ? BeamDepth : 0);

        // 支柱の両端は屋上と桁に隠れる。レール画像の縦材を四面に使う。
        void Post(Vector3 center, Vector3 along)
        {
            var x = along * .15f;
            var z = Vector3.Cross(x, Vector3.up);
            var post = deck - beam;
            for (int s = 0; s < 4; s++)
            {
                var a = center - x - z;
                var b = center + x - z;
                Quad(a, a + post, b + post, b);
                uv.Add(new Vector2(.354f, .39f)); uv.Add(new Vector2(.354f, .59f));
                uv.Add(new Vector2(.381f, .59f)); uv.Add(new Vector2(.381f, .39f));
                (x, z) = (z, -x);
            }
        }
        for (int i = 0; i < outline.Length; i++)
        {
            int j = (i + 1) % outline.Length;
            var a = At(outer[i]) + deck; var b = At(outer[j]) + deck;
            var c = At(inner[i]) + deck; var d = At(inner[j]) + deck;
            if (track)
            {
                // 周囲の桁を支える柱だけを立てる。端の柱は隣の辺と共用する。
                var along = (b - a).normalized;
                int spans = Mathf.CeilToInt((b - a).magnitude / 13f);
                var axisA = Vector3.Lerp(a, c, .2f);
                var axisB = Vector3.Lerp(b, d, .2f);
                for (int k = 0; k < spans; k++)
                    Post(Vector3.Lerp(axisA, axisB, (float)k / spans) - deck, along);
                // 桁と内側の小口には画像の鋼材部分を割り当てる。上面は辺に投影して斜めの留めでも軌間を保つ。
                var u = along / 3.1f;
                float end = Vector3.Dot(b - a, u);
                float left = Vector3.Dot(c - a, u), right = Vector3.Dot(d - a, u);
                uv.Add(new Vector2(0, .61f)); uv.Add(new Vector2(0, .75f));
                uv.Add(new Vector2(end, .75f)); uv.Add(new Vector2(end, .61f));
                uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(left, 0));
                uv.Add(new Vector2(right, 0)); uv.Add(new Vector2(end, 1));
                uv.Add(new Vector2(left, .32f)); uv.Add(new Vector2(left, .24f));
                uv.Add(new Vector2(right, .24f)); uv.Add(new Vector2(right, .32f));
            }
            Quad(a - beam, a + rise, b + rise, b - beam);
            Quad(a + rise, c + rise, d + rise, b + rise);
            Quad(c + rise, c, d, d + rise);
        }

        if (track)
        {
            // 床板は張らない。梁が交差する部分や機器の取付面と重ならないよう、鋼材の上面にわずかな段差を付ける。
            void Girder(Vector2 start, Vector2 end, float drop)
            {
                var a = At(start) + deck - Vector3.up * drop;
                var b = At(end) + deck - Vector3.up * drop;
                var axis = (b - a).normalized;
                var half = Vector3.Cross(axis, Vector3.up) * .14f;
                float u = (b - a).magnitude / 3.1f;
                void Face(Vector3 p, Vector3 q, float v0, float v1)
                {
                    Quad(a + p, a + q, b + q, b + p);
                    uv.Add(new Vector2(0,v0)); uv.Add(new Vector2(0,v1));
                    uv.Add(new Vector2(u,v1)); uv.Add(new Vector2(u,v0));
                }
                Face(-half - beam, -half, .65f, .73f);
                Face(-half, half, .695f, .744f);
                Face(half, half - beam, .73f, .65f);
            }

            var along = (outline[1] - outline[0]).normalized;
            var across = new Vector2(-along.y, along.x);
            AddGirders(inner, along, across, .012f, Girder);
            AddGirders(inner, across, along, .024f, Girder);
        }
        mesh.SetVertices(vertices);
        if (track) mesh.SetUVs(0, uv);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(triangles, 1);
        mesh.RecalculateNormals();
        return true;
    }

    // 走査線と周囲の桁の交点を順に対にする。凹形でもくぼみを横断する梁を作らない。
    static void AddGirders(Vector2[] ring, Vector2 axis, Vector2 normal, float drop, System.Action<Vector2,Vector2,float> add)
    {
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        foreach (var p in ring)
        {
            float n = Vector2.Dot(p, normal);
            min = Mathf.Min(min, n);
            max = Mathf.Max(max, n);
        }
        int spans = 2 * Mathf.CeilToInt((max - min) / 8.5f);
        var intersections = new List<float>(ring.Length);
        for (int k = 1; k < spans; k++)
        {
            intersections.Clear();
            float n = Mathf.Lerp(min, max, (float)k / spans);
            for (int i = 0; i < ring.Length; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Length];
                float m0 = Vector2.Dot(a, normal), m1 = Vector2.Dot(b, normal);
                if ((m0 > n) == (m1 > n)) continue;
                var p = Vector2.Lerp(a, b, (n - m0) / (m1 - m0));
                intersections.Add(Vector2.Dot(p, axis));
            }
            intersections.Sort();
            for (int i = 1; i < intersections.Count; i += 2)
            {
                if (intersections[i] - intersections[i - 1] < .3f) continue;
                add(n * normal + (intersections[i - 1] - .15f) * axis, n * normal + (intersections[i] + .15f) * axis, drop);
            }
        }
    }
}
