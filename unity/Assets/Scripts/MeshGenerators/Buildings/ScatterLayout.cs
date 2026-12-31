using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pure data determining scatter-part (scatter1, 2, … / scatter-single1, 2, …) positions. Randomly place in site space outside the footprint
/// and the entry corridor, avoiding bounding-box overlaps. Ground models have no body, so their parts may also stand over the footprint.
/// Parts beside a building choose among four orientations aligned to its front edge (vertex 0→1); machines working open ground
/// (<see cref="OPEN_GROUND_FILL_RATIO"/>) face any direction and stand far apart.
/// Every kind is drawn with equal probability; single kinds leave the draw once placed, so each appears at most once per building.
/// Per-building seeds ensure stable regeneration.
/// All positions use local XZ relative to center_point. Specification: city-genesis/docs/ja/geometries/F_建物メッシュの生成.md.
/// </summary>
public static class ScatterLayout
{
    /// <summary>敷地面積から建物の底面積を除いた概算の空き面積に対する上限の目安。</summary>
    public const float FILL_RATIO = 0.25f;

    /// <summary>Fill fraction for machines working open ground (earthworks): a few machines per site, not a parked row.</summary>
    public const float OPEN_GROUND_FILL_RATIO = 0.05f;

    /// <summary>Clearance between parts and site perimeter, footprint, or other parts (m).</summary>
    public const float CLEARANCE = 0.5f;

    private const int MAX_ITEMS = 16;      // Maximum placements per building (limits vertices on large sites).
    private const int MAX_ATTEMPTS = 256;  // Maximum placement attempts.

    public struct Kind
    {
        /// <summary>Placement bounding box of the standard model.</summary>
        public Bounds Bounds;
        /// <summary>At most one per building (scatter-single{n}).</summary>
        public bool Single;
    }

    public struct Item
    {
        /// <summary>Part number (kinds index).</summary>
        public int Kind;
        /// <summary>Placement position for part origin.</summary>
        public Vector2 Position;
        public Quaternion Rotation;
        public float Scale;
        /// <summary>Four bounding-box corners (CCW), used for terrain contact.</summary>
        public Vector2[] Corners;
    }

    /// <summary>
    /// Determine placements. site=parcel, footprint=building base (its front edge orients the parts), overFootprint=the footprint has no body
    /// and does not block placement, keepClear=area to leave open such as the entry corridor, obstacles=other things standing on the site
    /// (all CCW; keepClear and obstacles may be null), seed=per-building random seed, fillRatio=target fraction of the estimated vacant area,
    /// anyDirection=face any direction instead of the four aligned to the front edge. Return empty when no vacant space or parts exist.
    /// </summary>
    public static List<Item> Plan(Vector2[] site, Vector2[] footprint, bool overFootprint, Vector2[] keepClear, IReadOnlyList<Kind> kinds, int seed,
        IReadOnlyList<Vector2[]> obstacles = null, float fillRatio = FILL_RATIO, bool anyDirection = false)
    {
        var items = new List<Item>();
        if (site == null || site.Length < 3 || footprint == null || footprint.Length < 3 || kinds == null || kinds.Count == 0)
        {
            return items;
        }

        // 小物の中心と半径だけで候補を検査し、接地用の四隅は採用時だけ求める。
        var circles = new List<(Vector2 center, float radius)>();
        Vector2 min = site[0], max = min;
        foreach (var p in site)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        float budget = (Area(site) - (overFootprint ? 0f : Area(footprint))) * fillRatio;
        Vector2 front = footprint[1] - footprint[0];
        Quaternion facing = front.sqrMagnitude > 1e-6f
            ? Quaternion.LookRotation(new Vector3(front.x, 0f, front.y), Vector3.up) : Quaternion.identity;
        var random = new System.Random(seed);
        var available = new List<int>(kinds.Count);
        for (int i = 0; i < kinds.Count; i++) available.Add(i);

        for (int attempt = 0; attempt < MAX_ATTEMPTS && budget > 0 && items.Count < MAX_ITEMS && available.Count > 0; attempt++)
        {
            int pick = random.Next(available.Count);
            int kind = available[pick];
            Bounds bounds = kinds[kind].Bounds;
            var center = new Vector2(min.x + (float)random.NextDouble() * (max.x - min.x),
                                     min.y + (float)random.NextDouble() * (max.y - min.y));
            float radius = new Vector2(bounds.extents.x, bounds.extents.z).magnitude;
            float margin = radius + CLEARANCE;
            if (!Fits(site, center, margin, true) || (!overFootprint && !Fits(footprint, center, margin, false))
                || !Fits(keepClear, center, margin, false)) continue;

            bool blocked = false;
            if (obstacles != null)
                foreach (var ring in obstacles)
                    if (!Fits(ring, center, margin, false)) { blocked = true; break; }
            if (blocked) continue;
            foreach (var other in circles)
            {
                float gap = margin + other.radius;
                if ((center - other.center).sqrMagnitude < gap * gap) { blocked = true; break; }
            }
            if (blocked) continue;

            Quaternion rotation = facing * Quaternion.Euler(0f, anyDirection ? (float)(random.NextDouble() * 360.0) : 90f * random.Next(4), 0f);
            // 原点と外接円の中心がずれているモデルは、採用後に原点の位置を逆算する。
            Vector3 offset = rotation * bounds.center;
            Vector2 at = center - new Vector2(offset.x, offset.z);
            circles.Add((center, radius));
            items.Add(new Item { Kind = kind, Position = at, Rotation = rotation, Scale = 1f, Corners = PortLayout.RotatedRect(at, rotation, bounds) });
            budget -= bounds.size.x * bounds.size.z;
            if (kinds[kind].Single) available.RemoveAt(pick);
        }
        return items;
    }

    // 外接円が輪郭をまたがなければ、中心の内外だけで小物全体の収まりが決まる。
    private static bool Fits(Vector2[] ring, Vector2 center, float margin, bool inside)
    {
        if (ring == null || ring.Length < 3) return !inside;
        if (PolygonUtils.Contains(ring, center) != inside) return false;
        Vector2 a = ring[ring.Length - 1];
        foreach (var b in ring)
        {
            if (PolylineUtils.DistanceToSegmentSq(center, a, b) < margin * margin) return false;
            a = b;
        }
        return true;
    }

    private static float Area(Vector2[] ring) => ring == null ? 0f : Mathf.Abs(PolygonUtils.SignedArea(ring));
}
