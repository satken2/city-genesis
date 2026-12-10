using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// The shared flagpole flying the city flag (common/city-flagpole) that marks a finished public facility, one per building.
/// One rule for every model type: from the front edge (footprint vertex 0→1), EDGE_INSET in from vertex 0, the pole steps out toward the road
/// and stands BOUNDARY_INSET short of the parcel edge. Where the footprint fills the parcel (prebuilt models, placement-plan sites),
/// that point lies inside the footprint. The flag flies along the front edge toward vertex 1, so the pole is on the left seen from the road.
/// Buildings whose model already flies the city flag (city hall, civic square) get none.
/// Drawn by <see cref="InstancedPartRenderer"/> like scatter parts, so only shown buildings at Normal/Close carry it.
/// </summary>
public static class CityFlagpole
{
    private const string PART_NAME = "city-flagpole";
    private const float EDGE_INSET = 1f;        // Distance from the front edge's vertex 0 to the pole (m).
    private const float BOUNDARY_INSET = 0.6f;  // Distance from the parcel edge to the pole (m), inside the fence line.
    private const float RAY_BACKOFF = 0.05f;    // The ray starts this far inside, so a front edge lying on the parcel edge is still crossed.

    /// <summary>Add the flagpole to a shown building's instanced parts (sink) when the building is a finished public facility.</summary>
    public static void Place(BuildingSummary data, BuildingMeshResult result, List<InstancedPartRenderer.Instance> sink)
    {
        if (!data.public_facility || !IsFinished(data.status) || FliesOwnFlag(result.Materials)) return;
        Vector2[] footprint = BuildingMeshUtils.GetFootprint(data);
        if (footprint == null || footprint.Length < 3) return;
        Vector2 edge = footprint[1] - footprint[0];
        float length = edge.magnitude;
        if (length < 1e-3f) return;
        Vector2 along = edge / length;
        Vector2 outward = new Vector2(along.y, -along.x);
        Vector2 foot = footprint[0] + along * Mathf.Min(EDGE_INSET, length * 0.5f);
        Vector2[] site = BuildingMeshUtils.ResolveParcelContext(data, out _, out Vector3 center) ?? footprint;
        float reach = SiteEntryLayout.FirstHit(site, foot - outward * RAY_BACKOFF, outward, 0f, out _) - RAY_BACKOFF;
        if (float.IsInfinity(reach)) reach = 0f;
        Vector2 pole = foot + outward * (reach - BOUNDARY_INSET);
        float ground = Utils.GetGroundHeight(new Vector3(pole.x + center.x, 1000f, pole.y + center.z)) - center.y;
        sink.Add(new InstancedPartRenderer.Instance
        {
            path = $"{BuildingMeshUtils.CommonFolder}/{PART_NAME}",
            local = Matrix4x4.TRS(new Vector3(pole.x, ground, pole.y), Quaternion.LookRotation(new Vector3(outward.x, 0f, outward.y)), Vector3.one),
        });
    }

    /// <summary>Statuses drawn as the finished building (not a plan, construction or demolition site, or ruins).</summary>
    private static bool IsFinished(int status) => status == Constants.STATUS_ACTIVE || status == Constants.STATUS_PAUSED
        || status == Constants.STATUS_SCHEDULED_DEMOLITION;

    private static bool FliesOwnFlag(Material[] materials)
    {
        if (materials == null) return false;
        foreach (Material material in materials)
            if (material != null && material.name == CityInsignia.FLAG_MATERIAL) return true;
        return false;
    }
}
