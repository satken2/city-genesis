using GeneratedModels;
using UnityEngine;

/// <summary>
/// The kinds of building animation and the single place that attaches them to a generated building.
/// Animations ride on buildings drawn in detail (Normal and Close) and are regenerated with them; Far buildings carry none.
/// </summary>
public static class BuildingAnimations
{
    private delegate void AttachKind(GameObject building, BuildingMeshResult result, BuildingSummary record);

    private static readonly AttachKind[] Kinds =
    {
        (building, result, record) => ConstructionCraneAnimator.Attach(building, result.CraneTops, record.agent_id),
        (building, result, record) => BuildingMotion.Attach(building, result.Motion, record),
        (building, result, record) => SiteCrowd.Attach(building, result.Motion, record),
    };

    /// <summary>
    /// Attach the animations of a building generated with animate. Call before VisualModeObject initializes,
    /// so separated parts take hover and color modes with the building.
    /// </summary>
    public static void Attach(GameObject building, BuildingMeshResult result, BuildingSummary record)
    {
        if (result == null || record == null) return;
        foreach (AttachKind attach in Kinds) attach(building, result, record);
    }

    // 駅舎はパスの両端に別々に置く。人の位置と向きが両端で同期しないようにする。
    public static void AttachStation(GameObject house, BuildingMotionParts parts, int pathId, bool atEnd)
    {
        if (parts.Crowds.Count == 0) return;
        SiteCrowd.AttachStation(house, parts, unchecked(pathId * 2 + (atEnd ? 1 : 0)), atEnd);
    }
}
