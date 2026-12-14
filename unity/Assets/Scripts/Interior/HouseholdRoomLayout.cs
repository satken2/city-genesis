using GeneratedModels;
using UnityEngine;

/// <summary>同じ住まいで変化しない寸法・配置・意匠。抽選に時刻や調達実績を混ぜない。</summary>
internal static class HouseholdRoomLayout
{
    internal const float WindowHeight = 1.48f;

    // 固定した用途番号を使い、別の小物の追加や生成の省略で抽選順がずれないようにする。
    internal enum Detail : uint
    {
        Size = 1, Layout = 2, Mirror = 3, Wallpaper = 4, Floor = 5, Fabric = 6,
        Curtain = 7, Clothing = 8, Pot = 9, Wood = 10
    }

    internal static int Pick(int householdId, Detail detail, int count, int slot = 0)
    {
        unchecked
        {
            uint x = (uint)householdId ^ ((uint)detail * 0x9e3779b9u) ^ ((uint)slot * 0x85ebca77u);
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
            return (int)(x % (uint)count);
        }
    }

    // 部屋を置く正面の角、殻の窓の向き、家具の左右を同じ抽選で決める。
    // どの配置でもこの側の窓寄りにはソファか食卓が入るので、角部屋の側面の窓をふさがない。
    internal static int Side(int householdId) => Pick(householdId, Detail.Mirror, 2) == 0 ? -1 : 1;

    internal static int FloorIndex(int id, int buildingType, int floors) =>
        buildingType == Constants.BUILDING_APARTMENT && floors > 1 ? id % floors : 0;

    private static readonly Vector3[] Sizes = {
        new Vector3(4f, 2.5f, 3.6f), new Vector3(5.5f, 2.5f, 4.5f), new Vector3(7f, 2.5f, 5.5f)
    };

    // 玄関や外階段の張り出しを除いた、外壁が立つ本体の輪郭を返す。
    internal static Vector2[] BodyOutline(BuildingSummary building) =>
        ModularBuildingMeshBuilder.ResolveBodyOutline(building, BuildingMeshUtils.GetFootprint(building));

    // 同じ建物でも契約面積は毎期変動する。建物の間口・奥行きと貸出上限を基準に一室を選ぶ。
    internal static Vector3 Size(int id, BuildingSummary building, MasterDataStore.AgentMasterItem master, Vector2[] outline = null)
    {
        if (master?.slum == true || master?.model_type == Constants.MODEL_HUTS) return Sizes[0];
        var points = outline ?? BodyOutline(building);
        Vector2 edge = points[1] - points[0];
        Vector2 inward = new Vector2(-edge.y, edge.x).normalized;
        float depth = 0f;
        foreach (var p in points) depth = Mathf.Max(depth, Vector2.Dot(p - points[0], inward));
        int roll = Pick(id, Detail.Size, 10, building.agent_id);
        bool spacious = building.bd_type == Constants.BUILDING_HOUSE || master?.max_space > 100f;
        int index = Mathf.Clamp((roll + (spacious ? 3 : 0)) / 4, 0, 2);
        while (index > 0 && (Sizes[index].x > edge.magnitude || Sizes[index].z > depth)) index--;
        return Sizes[index];
    }

    internal static string Shell(Vector3 size) =>
        size == Sizes[0] ? "shell_s" : size == Sizes[1] ? "shell_m" : "shell_l";

    // 室内中央は歩行と退出のため空け、左右の壁に沿って窓側・入口側の二か所ずつを使う。
    internal static Pose AlongWall(int id, Vector3 size, string item)
    {
        int layout = Pick(id, Detail.Layout, 3);
        int side = Side(id);
        bool front = layout != 1;
        float inset;
        switch (item)
        {
            case "sofa": inset = .45f; break;
            case "console": side *= -1; inset = .29f; break;
            case "table": front = !front; if (layout == 2) side *= -1; inset = .39f; break;
            case "rack": front = !front; if (layout != 2) side *= -1; inset = .32f; break;
            default: throw new System.ArgumentException(item);
        }
        var position = new Vector3(side * (size.x * .5f - inset), 0f, (front ? 1 : -1) * size.z * .225f);
        return new Pose(position, Quaternion.Euler(0, -90 * side, 0));
    }
}
