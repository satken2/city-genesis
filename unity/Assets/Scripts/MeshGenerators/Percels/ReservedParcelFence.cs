using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Fence around a vacant parcel on which private construction is not allowed, with a sign at its center facing the front street.
/// Only lays out the parts; ParcelManager decides which parcels have them, and <see cref="InstancedPartRenderer"/> draws them.
/// </summary>
public static class ReservedParcelFence
{
    private const string FencePart = "Models/Buildings/a1060/0/fence-w1";   // The chain-link fence that works and utility sites share.
    private const string SignPart = "Models/Props/reserved_land_sign";
    private const float MinRun = .1f;          // Shorter fence-line edges are left open (m).

    /// <summary>
    /// Lay out the parts relative to origin, the parcel's center. site is the parcel polygon (CCW, world XZ) and road the front
    /// street's polygon. The sign is omitted without a front street to face (road is null) and where a concave parcel's center
    /// lies outside it. Parts standing in water are omitted too.
    /// </summary>
    public static List<InstancedPartRenderer.Instance> Place(float[][] site, float[][] road, Vector3 origin)
    {
        var parts = new List<InstancedPartRenderer.Instance>();
        var fence = InstancedPartRenderer.GetModel(FencePart, road: true)?.render;
        Vector2[] line = BuildingMeshUtils.OffsetPolygonOutward(
            System.Array.ConvertAll(site, p => new Vector2(p[0], p[1])), -ModularBodyBuilder.FENCE_INSET);
        if (fence == null || line == null) return parts;
        float width = fence.bounds.size.x;
        Matrix4x4 toLocal = Matrix4x4.Translate(-origin);

        for (int i = 0; i < line.Length; i++)
        {
            Vector2 start = line[i], edge = line[(i + 1) % line.Length] - start;
            if (edge.magnitude < MinRun) continue;
            int count = Mathf.Max(1, Mathf.RoundToInt(edge.magnitude / width));
            Vector3 outward = new Vector3(edge.y, 0f, -edge.x).normalized;
            bool dry = TryGround(start, out Vector3 from);
            for (int k = 1; k <= count; k++)
            {
                bool nextDry = TryGround(start + edge * ((float)k / count), out Vector3 to);
                // Shear each panel between the ground at its two ends, so the posts stay upright and neighbors meet on slopes.
                if (dry && nextDry)
                    parts.Add(new InstancedPartRenderer.Instance { path = FencePart, local = toLocal * new Matrix4x4(
                        (from - to) / width, Vector3.up, outward, new Vector4((from.x + to.x) * .5f, (from.y + to.y) * .5f, (from.z + to.z) * .5f, 1f)) });
                (from, dry) = (to, nextDry);
            }
        }

        var center = new Vector2(origin.x, origin.z);
        if (road is { Length: >= 3 } && PolygonUtils.Contains(site, center.x, center.y) && TryGround(center, out Vector3 foot))
            parts.Add(new InstancedPartRenderer.Instance { path = SignPart,
                local = toLocal * Matrix4x4.TRS(foot, Quaternion.LookRotation(TowardRoad(center, road), Vector3.up), Vector3.one) });
        return parts;
    }

    /// <summary>Horizontal direction from a point to the nearest edge of the front street.</summary>
    private static Vector3 TowardRoad(Vector2 from, float[][] road)
    {
        Vector2 toward = default;
        float nearest = float.MaxValue;
        for (int i = 0; i < road.Length; i++)
        {
            float[] a = road[i], b = road[(i + 1) % road.Length];
            Vector2 offset = PolylineUtils.ClosestPointOnSegment(from, new Vector2(a[0], a[1]), new Vector2(b[0], b[1])) - from;
            if (offset.sqrMagnitude >= nearest) continue;
            nearest = offset.sqrMagnitude;
            toward = offset;
        }
        return new Vector3(toward.x, 0f, toward.y).normalized;
    }

    /// <summary>Ground under a point of the plan. False over water.</summary>
    private static bool TryGround(Vector2 at, out Vector3 ground)
    {
        float y = Utils.GetGroundHeight(new Vector3(at.x, 1000f, at.y));
        ground = new Vector3(at.x, y, at.y);
        return !Utils.IsOnWater(at.x, at.y, y, out _);
    }
}
