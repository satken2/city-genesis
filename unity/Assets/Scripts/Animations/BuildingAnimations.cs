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
}
