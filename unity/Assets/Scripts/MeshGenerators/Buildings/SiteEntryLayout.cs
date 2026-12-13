using UnityEngine;

/// <summary>
/// Pure data for a site's entry: where the approach from the building front reaches the fence line just inside the parcel perimeter.
/// The approach runs along the outward normal from the midpoint of the building's front edge (vertex 0→1), where the entrance part sits,
/// so fence openings, gates, trails, and the vacant area kept clear of scatter parts all follow one line.
/// The gate is the first fence-line crossing when stepping back inward from where the approach meets the parcel perimeter,
/// so buildings whose front touches the perimeter (fence line running inside the footprint) still get their opening.
/// All positions use local XZ relative to center_point. Specification: city-genesis/docs/ja/geometries/F_建物メッシュの生成.md.
/// </summary>
public static class SiteEntryLayout
{
    /// <summary>Opening width (m) when the building has no gate part, wide enough for one car.</summary>
    public const float OPENING_WIDTH = 3f;

    private static readonly StageMarker resolveMarker = new StageMarker("Building.SiteEntry");

    /// <summary>Distance (m) the ray starts behind the front edge, so the exit from the occupied outline is found even when the edge lies on it.</summary>
    private const float RAY_BACKOFF = 0.05f;

    public struct Entry
    {
        /// <summary>Opening center on the fence line.</summary>
        public Vector2 Gate;
        /// <summary>Fence-line edge (CCW) carrying the opening. Gates face along it like fence walls.</summary>
        public Vector2 EdgeStart, EdgeEnd;
        /// <summary>Where the approach leaves the occupied outline (the entrance's front face when the body is set back for it).</summary>
        public Vector2 Front;
        /// <summary>Opening width (m).</summary>
        public float Width;

        /// <summary>Corridor from the building front to the opening, kept clear of scatter parts (CCW).</summary>
        public Vector2[] Corridor()
        {
            Vector2 along = (Gate - Front).normalized;
            Vector2 side = new Vector2(along.y, -along.x) * (Width * 0.5f);
            return new[] { Front + side, Gate + side, Gate - side, Front - side };
        }
    }

    /// <summary>
    /// Resolve the entry. site=parcel, fence=fence line, front=body outline whose edge 0→1 is the front,
    /// occupied=outline including entrance/stair setbacks (all CCW). Return false when no outline or the approach misses the parcel perimeter or the fence line.
    /// </summary>
    public static bool TryResolve(Vector2[] site, Vector2[] fence, Vector2[] front, Vector2[] occupied, float width, out Entry entry)
    {
        using var scope = resolveMarker.Auto();
        entry = default;
        if (site == null || site.Length < 3 || fence == null || fence.Length < 3 || front == null || front.Length < 3)
        {
            return false;
        }

        Vector2 edge = front[1] - front[0];
        if (edge.sqrMagnitude < 1e-6f)
        {
            return false;
        }
        Vector2 direction = new Vector2(edge.y, -edge.x).normalized;
        Vector2 origin = (front[0] + front[1]) * 0.5f - direction * RAY_BACKOFF;

        float exit = FirstHit(occupied ?? front, origin, direction, 0f, out _);
        if (float.IsInfinity(exit))
        {
            exit = RAY_BACKOFF;
        }
        float reach = FirstHit(site, origin, direction, exit, out int siteEdge);
        if (float.IsInfinity(reach))
        {
            return false;
        }
        Vector2 perimeter = origin + direction * reach;
        // 柵を設けない敷地では接道側の境界自体を終点にする。境界上から逆向きに引き直すと丸め誤差で反対側を拾い得る。
        int fenceEdge = siteEdge;
        float back = site == fence ? 0f : FirstHit(fence, perimeter, -direction, 0f, out fenceEdge);
        if (float.IsInfinity(back))
        {
            return false;
        }

        entry = new Entry
        {
            Gate = perimeter - direction * back,
            EdgeStart = fence[fenceEdge],
            EdgeEnd = fence[(fenceEdge + 1) % fence.Length],
            Front = origin + direction * exit,
            Width = width,
        };
        return true;
    }

    /// <summary>Nearest ray distance at or beyond minDistance where the ray crosses ring, and that edge's index. Infinity if none.</summary>
    internal static float FirstHit(Vector2[] ring, Vector2 origin, Vector2 direction, float minDistance, out int edgeIndex)
    {
        float nearest = float.PositiveInfinity;
        edgeIndex = -1;
        for (int i = 0; i < ring.Length; i++)
        {
            if (PolylineUtils.IntersectRaySegment(origin, direction, ring[i], ring[(i + 1) % ring.Length], out float distance, out _)
                && distance >= minDistance && distance < nearest)
            {
                nearest = distance;
                edgeIndex = i;
            }
        }
        return nearest;
    }
}
