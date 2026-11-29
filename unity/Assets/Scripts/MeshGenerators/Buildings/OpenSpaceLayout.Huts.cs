using System.Collections.Generic;
using UnityEngine;

/// <summary>Full-parcel housing. All placement uses the normal models' dimensions and the road-facing edge.</summary>
public static partial class OpenSpaceLayout
{
    static void Huts(Plan plan, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        plan.Bare = true;
        var parts = ParkSeries(sizes, "site_hut");
        if (parts.Count == 0) return;

        Vector2 origin = (plan.Polygon[0] + plan.Polygon[1]) * .5f;
        Vector2 axis = (plan.Polygon[1] - plan.Polygon[0]).normalized;
        Vector2 inward = new Vector2(-axis.y, axis.x);
        Vector2 World(Vector2 v) => origin + axis * v.x + inward * v.y;
        var site = new Vector2[plan.Polygon.Length];
        for (int i = 0; i < site.Length; i++)
        {
            Vector2 offset = plan.Polygon[i] - origin;
            site[i] = new Vector2(Vector2.Dot(offset, axis), Vector2.Dot(offset, inward));
        }
        var grid = MakeGrid(site);
        float halfLane = sizes.TryGetValue("lane", out var lane) ? lane.y * .5f : .6f;
        var lanes = HutPaths(site, grid, halfLane, seed);
        var occupied = new List<UnityEngine.Rect>();
        foreach (var (a, b) in lanes) occupied.Add(HutStrip(a, b, halfLane));

        int roll = 0;
        float Draw() => Rand(seed, ++roll);
        bool FitsSite(UnityEngine.Rect r)
        {
            foreach (var other in occupied) if (r.Overlaps(other)) return false;
            return ContainsPolygon(site, HutCorners(r));
        }

        // Every frontage is straight in this frame. The same fit check works on the public road and both sides of a lane.
        float Frontage(Vector2 a, Vector2 b, Vector2 front, float gap)
        {
            float length = Vector2.Distance(a, b);
            if (length < 1f) return 0;
            float lastDoor = 0;
            Vector2 along = (b - a) / length;
            float start = Mathf.Min(.1f + .8f * Draw(), length * .025f);
            string previous = null;
            for (int attempt = 0; attempt < MaxAxis && start < length && plan.Props.Count < 160; attempt++)
            {
                int first = Mathf.Min(parts.Count - 1, (int)(Draw() * parts.Count));
                if (parts[first] == previous) first = (first + 1) % parts.Count;
                float setback = gap > 0 ? gap + .2f + .55f * Draw() : .18f;
                float advance = CellSize;
                for (int k = 0; k < parts.Count; k++)
                {
                    string part = parts[(first + k) % parts.Count];
                    Vector2 size = sizes[part];
                    if (size.x <= 0 || size.y <= 0 || start + size.x > length) continue;
                    Vector2 center = a + along * (start + size.x * .5f) - front * (setback + size.y * .5f);
                    Vector2 extent = Mathf.Abs(along.x) > .5f ? size : new Vector2(size.y, size.x);
                    var rect = new UnityEngine.Rect(center - extent * .5f, extent);
                    if (!FitsSite(rect)) continue;
                    occupied.Add(rect);
                    previous = part;
                    lastDoor = start + size.x * .5f;
                    plan.Props.Add(new Prop { Part = part, Position = World(center), Forward = axis * front.x + inward * front.y, Unit = true, Fitted = true });
                    advance = size.x + .65f + Draw();
                    break;
                }
                start += advance;
            }
            return lastDoor;
        }

        for (int i = 0; i < lanes.Count; i++)
        {
            var (a, b) = lanes[i];
            Vector2 along = (b - a).normalized;
            Vector2 facing = new Vector2(-along.y, along.x);
            float lastDoor = Mathf.Max(Frontage(a, b, facing, halfLane), Frontage(a, b, -facing, halfLane));
            Vector2 end = b;
            if (lastDoor > 0 && lastDoor + halfLane < Vector2.Distance(a, b))
            {
                // A blind alley ends at the last entrance. Keep its full length when it serves another lane farther on.
                Vector2 stop = a + along * (lastDoor + halfLane);
                var tail = HutStrip(stop, b + along * halfLane, halfLane);
                bool through = false;
                for (int j = 0; j < lanes.Count; j++)
                    if (j != i && tail.Overlaps(occupied[j])) { through = true; break; }
                if (!through) end = stop;
            }
            lanes[i] = (a, end);
        }
        if (plan.Props.Count == 0)
        {
            occupied.Clear();
            lanes.Clear();
        }
        for (int i = 0; i < lanes.Count; i++)
        {
            var (a, b) = lanes[i];
            occupied[i] = HutStrip(a, b, halfLane);
            plan.Lanes.Add((World(a), World(b)));
        }
        Frontage(site[0], site[1], Vector2.down, 0f);

        // One inexpensive, instanced clump per accepted sample, with a parcel-wide budget even on very large sites.
        if (!sizes.TryGetValue("site_shrub1", out var weeds)) return;
        int tries = Mathf.Min(160, grid.Inside.Length);
        for (int i = 0; i < tries; i++)
        {
            Vector2 at = grid.Point(Draw() * grid.Width, Draw() * grid.Height);
            float scale = .8f + Draw() * .5f;
            float diameter = weeds.magnitude * scale;
            var rect = new UnityEngine.Rect(at - Vector2.one * (diameter * .5f), Vector2.one * diameter);
            if (!FitsSite(rect)) continue;
            float angle = Draw() * Mathf.PI * 2;
            occupied.Add(rect);
            plan.Props.Add(new Prop { Part = "site_shrub1", Position = World(at), Forward = axis * Mathf.Cos(angle) + inward * Mathf.Sin(angle),
                Scale = Vector3.one * scale, Fitted = true, NoCollider = true });
        }
    }

    static Vector2[] HutCorners(UnityEngine.Rect r) => new[] { r.min, new Vector2(r.xMax, r.yMin), r.max, new Vector2(r.xMin, r.yMax) };

    static UnityEngine.Rect HutStrip(Vector2 a, Vector2 b, float radius)
    {
        Vector2 side = Mathf.Abs(b.y - a.y) > Mathf.Abs(b.x - a.x) ? new Vector2(radius, 0) : new Vector2(0, radius);
        return UnityEngine.Rect.MinMaxRect(Mathf.Min(a.x, b.x) - side.x, Mathf.Min(a.y, b.y) - side.y,
            Mathf.Max(a.x, b.x) + side.x, Mathf.Max(a.y, b.y) + side.y);
    }

    // Route once from the street on the shared coarse grid. Nearby destination cells share the entire approach through a narrow neck.
    static List<(Vector2 a, Vector2 b)> HutPaths(Vector2[] site, Grid g, float halfLane, uint seed)
    {
        var paths = new List<(Vector2, Vector2)>();
        if (g.Entry < 0 || halfLane * 2 > CellSize) return paths;
        int bands = Mathf.Max(1, Mathf.RoundToInt(g.Width * CellSize / 22f));
        int rows = Mathf.Max(1, Mathf.RoundToInt(g.Height * CellSize / 22f));
        float frontage = site[1].x - site[0].x;
        bool singleSided = g.Width * CellSize < 16;
        float side = Rand(seed, 0) < .5f ? 0f : 1f;
        float entryX = singleSided ? Mathf.Lerp(site[0].x + halfLane, site[1].x - halfLane, side) : 0f;
        if (frontage < 2 * halfLane) return paths;
        Vector2 street = default, turn = default;
        int entry = -1;
        float best = float.PositiveInfinity;
        for (int i = 0; i < g.Inside.Length; i++)
        {
            if (!g.Inside[i]) continue;
            Vector2 at = g.Center(i);
            float distance = (at - new Vector2(entryX, 0)).sqrMagnitude;
            if (distance >= best || at.y <= 0) continue;
            float x = Mathf.Clamp(at.x, site[0].x + halfLane, site[1].x - halfLane);
            var mouth = new Vector2(x, 0);
            var bend = new Vector2(x, at.y);
            if (!ContainsPolygon(site, HutCorners(HutStrip(mouth, bend, halfLane)))) continue;
            if (bend != at && !ContainsPolygon(site, HutCorners(HutStrip(bend, at, halfLane)))) continue;
            entry = i;
            best = distance;
            street = mouth;
            turn = bend;
        }
        if (entry < 0) return paths;
        int[] parent = Flood(g, g.Inside, entry);
        var goals = new int[bands * rows];
        var scores = new float[goals.Length];
        for (int i = 0; i < goals.Length; i++) { goals[i] = -1; scores[i] = float.PositiveInfinity; }
        for (int i = 0; i < parent.Length; i++)
        {
            if (parent[i] < 0) continue;
            int x = i % g.Width, y = i / g.Width, band = x * bands / g.Width, row = y * rows / g.Height;
            int group = row * bands + band;
            float goalX = (band + (singleSided ? side : .5f)) * g.Width / bands;
            float goalY = (row + 1f) * g.Height / rows - .5f;
            float score = (new Vector2(x + .5f - goalX, y + .5f - goalY)).sqrMagnitude;
            if (score < scores[group]) { scores[group] = score; goals[group] = i; }
        }

        // Coalesce straight runs so a whole row of homes can face one lane even when it passes a junction.
        var vertical = new bool[parent.Length];
        var horizontal = new bool[parent.Length];
        var reached = new bool[parent.Length];
        reached[entry] = true;
        foreach (int goal in goals)
            for (int i = goal; i >= 0 && !reached[i]; i = parent[i])
            {
                reached[i] = true;
                int p = parent[i];
                if (i % g.Width == p % g.Width) vertical[Mathf.Min(i, p)] = true;
                else horizontal[Mathf.Min(i, p)] = true;
            }
        bool straightEntry = g.Center(entry) == turn;
        for (int i = 0; i < parent.Length; i++)
        {
            if (vertical[i])
            {
                int end = i;
                while (vertical[end]) { vertical[end] = false; end += g.Width; }
                paths.Add((i == entry && straightEntry ? street : g.Center(i), g.Center(end)));
            }
            if (horizontal[i])
            {
                int end = i;
                while (horizontal[end]) { horizontal[end] = false; end++; }
                paths.Add((g.Center(i), g.Center(end)));
            }
        }
        if (!paths.Exists(p => p.Item1 == street)) paths.Add((street, turn));
        if (!straightEntry) paths.Add((turn, g.Center(entry)));
        return paths;
    }
}
