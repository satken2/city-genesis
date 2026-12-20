using System.Collections.Generic;
using UnityEngine;

/// <summary>高層ビルの仕上げ前の階。床・柱・防護ネットの位置は通常と遠景で同じ階高から求める。</summary>
internal static class TowerConstructionMesh
{
    private static Material safety;
    internal static bool IsSafetyMaterial(Material material) => material != null && material == safety;

    internal static void Append(Vector2[] body, ConstructionSiteStage stage, float floorHeight, bool far,
        BuildingMeshParts parts, List<InstancedPartRenderer.Instance> lights)
    {
        var concrete = parts.TrianglesFor(BuildingMeshBuilder.GetCommonConcreteMaterial());
        var triangles = BuildingMeshBuilder.TriangulateOrFan(body);
        float thickness = Mathf.Min(.32f, floorHeight * .12f);
        float bottom = stage.FinishedFloors * floorHeight;
        float top = stage.TopFloor * floorHeight;
        // 下層の外壁には天面がない。最初の床で閉じ、地上だけは土の面から少し浮かせる。
        for (int floor = stage.FinishedFloors; floor <= stage.TopFloor; floor++)
        {
            float y = floor == 0 ? .04f : floor * floorHeight;
            InteriorFloorBuilder.AppendSlab(body, triangles, y, thickness, parts.vertices, parts.uvs, concrete, concrete);
        }

        // 各階を貫く一本の角柱にして、床に隠れる継ぎ目は作らない。
        ConstructingBuildingMeshBuilder.PlaceFrameGrid(body, 6.5f, 1.05f, far, (p, axis) =>
        {
            float half = Mathf.Min(.36f, PolygonUtils.DistanceToBoundary(body, p) * .7f);
            if (half < .04f) return;
            Vector2 u = axis * half, v = new Vector2(-u.y, u.x);
            for (int side = 0; side < 4; side++)
            {
                Panel(parts, concrete, p - u - v, p + u - v, bottom, top - thickness, half * 2, top - bottom);
                (u, v) = (v, -u);
            }
        });

        if (lights != null) AddLights(body, stage, floorHeight, lights);
        if (safety == null)
        {
            var shader = Resources.Load<Shader>("Shaders/TowerSafety");
            if (shader == null) return;
            safety = new Material(shader) { name = "TowerSafety" };
        }
        var guard = parts.TrianglesFor(safety);
        var net = BuildingMeshUtils.OffsetPolygonOutward(body, .14f);
        int netFloors = Mathf.Min(stage.FrameLevels, LocalConstants.CONSTRUCTION_TOWER_NET_FLOORS);
        int firstNet = stage.TopFloor - netFloors;
        for (int i = 0; i < body.Length; i++)
        {
            Vector2 a = body[i], b = body[(i + 1) % body.Length];
            float width = Vector2.Distance(a, b);
            if (width < .001f) continue;
            int spans = Mathf.Max(1, Mathf.RoundToInt(width / 2.4f));
            // 防護ネットは床の小口の少し外。手すりはネットのない階と最上部の作業床だけに付ける。
            Panel(parts, guard, net[i], net[(i + 1) % net.Length], firstNet * floorHeight, top, spans, -netFloors);
            if (far) continue;
            for (int floor = stage.FinishedFloors; floor <= stage.TopFloor; floor++)
            {
                if (floor >= firstNet && floor < stage.TopFloor) continue;
                float y = floor * floorHeight;
                Panel(parts, guard, a, b, y, y + 1.12f, spans, 1f);
            }
        }
    }

    private static void Panel(BuildingMeshParts parts, List<int> indices, Vector2 a, Vector2 b, float lower, float upper,
        float repeatX, float repeatY)
    {
        int start = parts.vertices.Count;
        parts.vertices.Add(new Vector3(a.x, lower, a.y));
        parts.vertices.Add(new Vector3(a.x, upper, a.y));
        parts.vertices.Add(new Vector3(b.x, upper, b.y));
        parts.vertices.Add(new Vector3(b.x, lower, b.y));
        parts.uvs.Add(Vector2.zero);
        parts.uvs.Add(new Vector2(0, repeatY));
        parts.uvs.Add(new Vector2(repeatX, repeatY));
        parts.uvs.Add(new Vector2(repeatX, 0));
        indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
        indices.Add(start); indices.Add(start + 2); indices.Add(start + 3);
    }

    // 外周から少し奥の同じ位置に仮設灯をつるす。見上げても俯瞰でも光点が床に埋まらない高さにする。
    private static void AddLights(Vector2[] body, ConstructionSiteStage stage,
        float floorHeight, List<InstancedPartRenderer.Instance> lights)
    {
        foreach (var (p, _) in ConstructingBuildingMeshBuilder.LightPositions(body, 13f, 12, 1.65f, 3.5f))
        {
            for (int floor = stage.FinishedFloors; floor < stage.TopFloor; floor++)
            {
                Vector3 foot = new Vector3(p.x, floor * floorHeight, p.y);
                lights.Add(new InstancedPartRenderer.Instance
                {
                    lamp = RoadLightBatch.Kind.DeckLight,
                    local = RoadLightBatch.LampPose(RoadLightBatch.Kind.DeckLight, foot, floorHeight * .65f),
                });
            }
        }
    }
}
