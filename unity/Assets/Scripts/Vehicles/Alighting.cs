using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>Where someone getting off a vehicle is put down: the nearest drawn platform or sidewalk, heights included. Motorways have no place for people.</summary>
public static class Alighting
{
    private const float BandMargin = .3f, ShoulderWidth = 1f;   // As the road pedestrians walk.
    private const float PlatformDepth = .8f;                    // Kept from the edge where the train stands, where the platform is wide enough.

    public static bool TryFind(Vector3 from, float radius, out Vector3 feet)
    {
        bool found = PlatformDecks.TryNearest(from, radius, out var deck, out feet);
        float nearest = found ? Vector3.Distance(from, feet) : radius;
        if (found) feet = Inward(deck, feet);
        var paths = Object.FindAnyObjectByType<PathManager>();
        if (paths == null) return found;
        foreach (var path in paths.GetPathsNearCircle(from, radius))
        {
            if (path.status != Constants.STATUS_ACTIVE || (path.path_type != Constants.PATH_STREET && path.path_type != Constants.PATH_WALKWAY)
                || !paths.TryGetUntrimmedPolylineShared(path.path_id, out IReadOnlyList<Vector3> points)) continue;
            RoadPath.GetPathMasterParams(path, out float width, out float sidewalk, out _, out _, out _, out _, out _, out _, out _, out _, out _);
            PedestrianManager.ResolveBand(path.path_type, path.path_variant, width, sidewalk, BandMargin, ShoulderWidth,
                out float inner, out float outer, out float surface, out bool centered);
            float lateral = centered ? 0f : (inner + outer) * .5f;
            for (int i = 1; i < points.Count; i++)
            {
                Vector3 center = PolylineUtils.ClosestPointOnSegmentXZ(from, points[i - 1], points[i]);
                if (Vector3.Distance(from, center) - lateral >= nearest) continue;
                Vector3 right = Vector3.Cross(Vector3.up, points[i] - points[i - 1]).normalized;
                Vector3 place = center + right * (Vector3.Dot(from - center, right) < 0f ? -lateral : lateral) + Vector3.up * surface;
                float distance = Vector3.Distance(from, place);
                if (distance >= nearest || PathTunnelParts.IsTunnel(path, center)) continue;
                nearest = distance;
                feet = place;
                found = true;
            }
        }
        return found;
    }

    private static Vector3 Inward(PlatformDecks.Deck deck, Vector3 edge)
    {
        Vector3 middle = deck.middle[0];
        float nearest = float.PositiveInfinity;
        for (int i = 1; i < deck.middle.Length; i++)
        {
            Vector3 point = PolylineUtils.ClosestPointOnSegmentXZ(edge, deck.middle[i - 1], deck.middle[i]);
            float distance = Utils.XZDistanceSquared(point, edge);
            if (distance >= nearest) continue;
            nearest = distance;
            middle = point;
        }
        return Vector3.MoveTowards(edge, middle, PlatformDepth);
    }
}
