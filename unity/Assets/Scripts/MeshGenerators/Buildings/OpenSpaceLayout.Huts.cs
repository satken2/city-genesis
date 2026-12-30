using System.Collections.Generic;
using UnityEngine;

/// <summary>Full-parcel housing. All placement uses the normal models' dimensions and the road-facing edge.</summary>
public static partial class OpenSpaceLayout
{
    const float DepthChoice = 1.5f; // Homes this much shallower than the deepest one that fits still count as filling the depth (m).

    static void Huts(Plan plan, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        plan.Bare = true;
        var homes = ParkSeries(sizes, "site_hut");
        if (homes.Count == 0) return;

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
        float Frontage(Vector2 a, Vector2 b, Vector2 front, float gap, List<string> parts)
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
                float setback = gap > 0 ? gap + .2f + .55f * Draw() : .18f;
                UnityEngine.Rect Footprint(Vector2 size)
                {
                    Vector2 center = a + along * (start + size.x * .5f) - front * (setback + size.y * .5f);
                    Vector2 extent = Mathf.Abs(along.x) > .5f ? size : new Vector2(size.y, size.x);
                    return new UnityEngine.Rect(center - extent * .5f, extent);
                }
                // Fill the depth behind the frontage: among the homes that fit, take one of the deepest, drawn at random and unlike its neighbour.
                float deepest = 0;
                foreach (string part in parts)
                    if (sizes[part].y > deepest && start + sizes[part].x <= length && FitsSite(Footprint(sizes[part]))) deepest = sizes[part].y;
                string chosen = null;
                for (int k = 0; k < parts.Count && deepest > 0; k++)
                {
                    string part = parts[(first + k) % parts.Count];
                    Vector2 size = sizes[part];
                    if (size.y < deepest - DepthChoice || start + size.x > length || !FitsSite(Footprint(size))) continue;
                    if (chosen == null || chosen == previous) chosen = part;
                }
                float advance = 1f;
                if (chosen != null)
                {
                    Vector2 size = sizes[chosen];
                    UnityEngine.Rect rect = Footprint(size);
                    occupied.Add(rect);
                    previous = chosen;
                    lastDoor = start + size.x * .5f;
                    plan.Props.Add(new Prop { Part = chosen, Position = World(rect.center), Forward = axis * front.x + inward * front.y, Unit = true, Fitted = true });
                    advance = size.x + .2f + .6f * Draw();
                }
                start += advance;
            }
            return lastDoor;
        }

        // Lines both sides of lane i with parts and returns how far along the lane their entrances need it (0 without any).
        // They also line the ground past a blind alley's end, as far as the alley could run on.
        float Line(int i, List<string> parts)
        {
            var (a, b) = lanes[i];
            Vector2 along = (b - a).normalized;
            Vector2 facing = new Vector2(-along.y, along.x);
            Vector2 reach = b;
            while (Vector2.Distance(b, reach) < MaxAxis && FitsSite(HutStrip(b, reach + along, halfLane))) reach += along;
            occupied[i] = HutStrip(a, reach, halfLane);
            float lastDoor = Mathf.Max(Frontage(a, reach, facing, halfLane, parts), Frontage(a, reach, -facing, halfLane, parts));
            return lastDoor > 0 ? Mathf.Min(lastDoor + halfLane, Vector2.Distance(a, reach)) : 0;
        }

        for (int i = 0; i < lanes.Count; i++)
        {
            var (a, b) = lanes[i];
            Vector2 along = (b - a).normalized;
            float routed = Vector2.Distance(a, b), served = Line(i, homes);
            Vector2 end = b;
            if (served >= routed) end = a + along * served;
            else if (served > 0)
            {
                // A blind alley ends at the last entrance. Keep its full length when it serves another lane farther on.
                Vector2 stop = a + along * served;
                var tail = HutStrip(stop, b + along * halfLane, halfLane);
                bool through = false;
                for (int j = 0; j < lanes.Count; j++)
                    if (j != i && tail.Overlaps(occupied[j])) { through = true; break; }
                if (!through) end = stop;
            }
            lanes[i] = (a, end);
            occupied[i] = HutStrip(a, served >= routed ? end : b, halfLane);
        }
        if (plan.Props.Count == 0)
        {
            occupied.Clear();
            lanes.Clear();
        }
        for (int i = 0; i < lanes.Count; i++) occupied[i] = HutStrip(lanes[i].a, lanes[i].b, halfLane);
        Frontage(site[0], site[1], Vector2.down, 0f, homes);
        if (plan.Props.Count == 0)
        {
            string smallest = homes[0];
            foreach (var part in homes)
                if (sizes[part].sqrMagnitude < sizes[smallest].sqrMagnitude) smallest = part;
            var frame = new Frame { O = origin, U = axis, V = inward };
            SingleUnit(plan, frame, LocalSite(plan, frame), smallest, sizes);
            return;
        }

        // Storage sheds stand only where no home fits, so they come after every home is placed.
        var sheds = ParkSeries(sizes, "site_storage");
        if (sheds.Count > 0 && plan.Props.Count > 0)
        {
            for (int i = 0; i < lanes.Count; i++)
            {
                var (a, b) = lanes[i];
                float served = Line(i, sheds);
                if (served > Vector2.Distance(a, b)) b = a + (b - a).normalized * served;
                lanes[i] = (a, b);
                occupied[i] = HutStrip(a, b, halfLane);
            }
            Frontage(site[0], site[1], Vector2.down, 0f, sheds);
        }
        foreach (var (a, b) in lanes) plan.Lanes.Add((World(a), World(b)));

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
