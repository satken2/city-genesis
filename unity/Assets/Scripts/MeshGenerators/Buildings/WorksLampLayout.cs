using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Places the work lights of plants and ports (<see cref="WorksLights"/>). Pure geometry, without models or terrain of its own.
/// A unit's lamps are read from the shape of its model: around its foot, along the outer edges of the decks people walk on, and under
/// the edges of its roofs. The caller passes the standard model for every render LOD, so lamps keep their places when the LOD changes,
/// and a replaced model needs no lamp data of its own. Only floodlights high above the ground are marked in the model (<see cref="Part.Masts"/>).
/// </summary>
internal static class WorksLampLayout
{
    internal enum Place : byte { Foot, Deck, Eave }

    /// <summary>One light in the building's axes. Range is the distance its light reaches (m). 0 shows the lamp alone, lighting nothing around it.</summary>
    internal readonly struct Light
    {
        public readonly RoadLightBatch.Kind Kind;
        public readonly Vector3 Position;
        public readonly float Range;
        public Light(RoadLightBatch.Kind kind, Vector3 position, float range) { Kind = kind; Position = position; Range = range; }
    }

    /// <summary>A standard model as far as its lights go.</summary>
    internal sealed class Part
    {
        public Bounds Bounds;
        public List<Lamp> Lamps;
        public List<Vector3> Masts;  // Floodlights marked in the model by children named mast_*.
    }

    internal readonly struct Lamp
    {
        public readonly Vector3 Position;
        public readonly Place Place;
        public Lamp(Vector3 position, Place place) { Position = position; Place = place; }
    }

    private const float FootHeight = 4.5f;      // Height of the lamps around a unit's foot; lower units have none (m).
    private const float FootStep = 14f;         // Spacing of those lamps (m).
    private const float FootPerimeter = 8f;     // Thinner units (poles) have no lamps around their foot (m).
    private const float FootReach = .8f;        // A lamp needs a wall or leg this near the outline around the unit (m).
    private const float WallArm = .4f;          // From the wall to the lamp (m).
    private const float DeckLeast = 2.2f;       // Lowest deck (m).
    private const float DeckStep = 5.5f;        // Spacing of lamps along a deck (m).
    private const float DeckRail = 1.2f;        // Height of a deck's lamps, on its handrail (m).
    private const float DeckArea = 1.5f, DeckWidth = .38f;  // Smaller or narrower level faces are equipment tops and beams (m², m).
    private const float EaveLeast = 3.5f;       // Lowest roof with lamps (m).
    private const float EaveStep = 10f;         // Spacing of lamps along a roof (m).
    private const float EaveArea = 30f;         // Smallest roof with lamps, which leaves out containers, trucks and machines (m²).
    private const float EaveDrop = .35f;        // Below the roof's edge (m).
    private const float Headroom = 2.5f;        // A level face with nothing this far above it is a roof, not a deck (m).
    private const float WallLeast = 1.5f;       // So is one whose edges stand on walls at least this tall: the top of a solid body (m).
    private const float FootRange = 12f, DeckRange = 9f;  // Reach of the lamps (m).
    private const float Spread = .9f;           // A lamp this share of its reach from a lit one only sparkles.
    internal const float HeightRange = 1.9f;    // Reach of a lamp on a pole or mast, as a multiple of its height.
    private const float RunLeast = 3f;          // Racks, conveyors and ducts at least this high carry lamps (m).
    private const float RunBody = .8f;          // Thinner runs (wires, single pipes) carry none (m).
    private const float RunStep = 9f;           // Spacing of lamps along them (m).
    private const float MastStepAlong = 62f, MastStepDeep = 46f;  // Spacing of a port's masts along the quay and inland (m).
    private const float MastSearch = 18f;       // How far a mast moves to clear cargo and roads (m).
    private const float MastClear = 1.2f;       // Kept clear around a mast (m).
    private const float MastYard = 130f;        // Side of a yard that gets masts of full height; smaller yards get shorter ones (m).
    private const float MastShortest = .55f;    // Shortest mast, as a share of the full height.

    /// <summary>
    /// Lights overlap on the screen and each one reads the depth buffer where it reaches, so of the lamps of a whole site only those well
    /// apart light their surroundings, the farthest-reaching first. The others keep their glow, which costs next to nothing.
    /// </summary>
    internal static void Thin(List<Light> lights)
    {
        lights.Sort((a, b) => b.Range.CompareTo(a.Range));
        int lit = 0;
        for (int i = 0; i < lights.Count; i++)
        {
            Light light = lights[i];
            float apart = Spread * light.Range;
            bool free = true;
            for (int k = 0; k < lit && free; k++) free = (lights[k].Position - light.Position).sqrMagnitude >= apart * apart;
            if (!free) { lights[i] = new Light(light.Kind, light.Position, 0f); continue; }
            lights[i] = lights[lit];
            lights[lit++] = light;
        }
    }

    /// <summary>Lights of one unit. raised leaves out the lamps around its foot, for a unit stacked on another.</summary>
    internal static void AddUnit(Part part, Vector3 position, Quaternion rotation, Vector3 scale, bool raised, List<Light> lights)
    {
        if (part == null) return;
        Vector3 At(Vector3 local) => position + rotation * Vector3.Scale(local, scale);
        for (int i = 0; i < part.Lamps.Count; i++)
        {
            Lamp lamp = part.Lamps[i];
            if (raised && lamp.Place == Place.Foot) continue;
            // Old sodium lamps and newer white ones stand side by side: mostly white at the foot, mostly amber on the structure.
            bool odd = (uint)i * 2654435761u >> 29 < 3u;
            bool white = lamp.Place == Place.Foot ? !odd : odd;
            lights.Add(new Light(white ? RoadLightBatch.Kind.WorksWhite : RoadLightBatch.Kind.WorksAmber, At(lamp.Position),
                lamp.Place == Place.Foot ? FootRange : DeckRange));
        }
        foreach (Vector3 mast in part.Masts) AddPole(RoadLightBatch.Kind.WorksMast, At(new Vector3(mast.x, 0f, mast.z)), mast.y * scale.y, lights);
    }

    /// <summary>A lamp on a pole or mast, height above its foot.</summary>
    internal static void AddPole(RoadLightBatch.Kind kind, Vector3 foot, float height, List<Light> lights) =>
        lights.Add(new Light(kind, foot + Vector3.up * height, height * HeightRange));

    /// <summary>
    /// Lights of a plant: its units, its yard lights (site_light), and the racks, conveyors and ducts between the units.
    /// parts returns null for a part missing from the model folder. ground is the height units stand at.
    /// </summary>
    internal static void AddPlan(OpenSpaceLayout.Plan plan, System.Func<Vector2, float> ground, System.Func<string, Part> parts, List<Light> lights)
    {
        foreach (OpenSpaceLayout.Prop prop in plan.Props)
        {
            bool pole = prop.Part == "site_light";
            if (!prop.Unit && !pole) continue;
            Part part = parts(prop.Part);
            if (part == null) continue;
            var position = new Vector3(prop.Position.x, ground(prop.Ground ?? prop.Position) + prop.Lift, prop.Position.y);
            if (pole) AddPole(RoadLightBatch.Kind.WorksWhite, position, part.Bounds.max.y * .95f, lights);
            else AddUnit(part, position, Quaternion.LookRotation(new Vector3(prop.Forward.x, 0f, prop.Forward.y)), prop.Scale, prop.Lift > 0f, lights);
        }
        foreach (OpenSpaceLayout.Span span in plan.Spans)
        {
            Part part = parts(span.Part);
            if (part == null || part.Bounds.size.y < RunBody || Mathf.Max(span.LiftA, span.LiftB) + part.Bounds.max.y < RunLeast) continue;
            float length = Vector2.Distance(span.A, span.B), a = ground(span.GroundA ?? span.A) + span.LiftA, b = ground(span.GroundB ?? span.B) + span.LiftB;
            int count = Mathf.Max(1, Mathf.RoundToInt(length / RunStep));
            for (int i = 0; i < count; i++)
            {
                float t = (i + .5f) / count;
                Vector2 at = Vector2.Lerp(span.A, span.B, t);
                float y = (span.Follow ? ground(at) + span.LiftA : Mathf.Lerp(a, b, t)) + part.Bounds.max.y + .3f;
                lights.Add(new Light(RoadLightBatch.Kind.WorksAmber, new Vector3(at.x, y, at.y), DeckRange));
            }
        }
    }

    /// <summary>Lights along the walls of a building assembled from facade parts, which has no model of its own to read.</summary>
    internal static void AddHall(Vector2[] outline, float height, List<Light> lights)
    {
        if (outline == null || outline.Length < 3) return;
        float outward = Mathf.Sign(PolygonUtils.SignedArea(outline)) * WallArm;
        float level = Mathf.Min(FootHeight, height * .8f);
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], run = outline[(i + 1) % outline.Length] - a;
            float edge = run.magnitude;
            if (edge < FootStep * .5f) continue;
            Vector2 arm = new Vector2(run.y, -run.x) * (outward / edge);
            int count = Mathf.Max(1, Mathf.RoundToInt(edge / FootStep));
            for (int k = 0; k < count; k++)
            {
                Vector2 at = a + run * ((k + .5f) / count) + arm;
                lights.Add(new Light(RoadLightBatch.Kind.WorksWhite, new Vector3(at.x, level, at.y), FootRange));
            }
        }
    }

    /// <summary>
    /// Feet of a port's high masts: even rows over the yard behind the cranes, each mast moved to the nearest spot clear of cargo, roads
    /// and the facility module. scale is their height as a share of the model's. craneDepth is how far inland the cranes reach.
    /// </summary>
    internal static List<Vector2> Masts(Vector2[] yard, IReadOnlyList<PortLayout.Waterline> waterlines, PortLayout.Plan plan, float craneDepth, out float scale)
    {
        var feet = new List<Vector2>();
        scale = 1f;
        if (yard == null || yard.Length < 3 || waterlines == null || waterlines.Count == 0) return feet;
        PortLayout.Waterline main = waterlines[0];
        foreach (PortLayout.Waterline line in waterlines)
            if ((line.Q - line.P).sqrMagnitude > (main.Q - main.P).sqrMagnitude) main = line;
        Vector2 u = (main.Q - main.P).normalized, v = -main.Normal.normalized;
        float left = float.MaxValue, right = float.MinValue, back = float.MinValue;
        foreach (Vector2 corner in yard)
        {
            left = Mathf.Min(left, Vector2.Dot(corner - main.P, u));
            right = Mathf.Max(right, Vector2.Dot(corner - main.P, u));
            back = Mathf.Max(back, Vector2.Dot(corner - main.P, v));
        }
        scale = Mathf.Clamp(Mathf.Sqrt(Mathf.Abs(PolygonUtils.SignedArea(yard))) / MastYard, MastShortest, 1f);
        float front = craneDepth + PortLayout.APRON_LANE, stepU = MastStepAlong * scale, stepV = MastStepDeep * scale;

        bool Clear(Vector2 at)
        {
            if (!PolygonUtils.Contains(yard, at) || PolygonUtils.DistanceToBoundary(yard, at) < MastClear) return false;
            foreach (PortLayout.Waterline line in waterlines)
                if (Vector2.Dot(at - line.P, -line.Normal.normalized) < front) return false;
            if (plan.Module != null && PolygonUtils.Contains(plan.Module.Corners, at, MastClear)) return false;
            foreach (OpenSpaceLayout.Surface road in plan.Roads)
                if (PolygonUtils.Contains(road.Polygon, at, MastClear)
                    && (road.Holes == null || !System.Array.Exists(road.Holes, hole => PolygonUtils.Contains(hole, at) && PolygonUtils.DistanceToBoundary(hole, at) > MastClear))) return false;
            foreach (PortLayout.Stack stack in plan.Stacks)
            {
                Vector2 offset = at - stack.Center;
                float along = Mathf.Abs(Vector2.Dot(offset, stack.Along)), across = Mathf.Abs(stack.Along.x * offset.y - stack.Along.y * offset.x);
                if (along < plan.Cargo.Length * .5f + MastClear && across < plan.Cargo.Width * .5f + MastClear) return false;
            }
            return true;
        }

        int columns = Mathf.Max(1, Mathf.RoundToInt((right - left) / stepU)), rows = Mathf.Max(1, Mathf.RoundToInt((back - front) / stepV));
        for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                Vector2 center = main.P + u * (left + (right - left) * (column + .5f) / columns) + v * (front + (back - front) * (row + .5f) / rows);
                bool found = false;
                for (float reach = 0f; reach <= MastSearch && !found; reach += 1.5f)
                    for (int turn = 0; turn < (reach > 0f ? 12 : 1) && !found; turn++)
                    {
                        float angle = turn * Mathf.PI / 6f;
                        Vector2 at = center + (u * Mathf.Cos(angle) + v * Mathf.Sin(angle)) * reach;
                        if (!Clear(at)) continue;
                        feet.Add(at);
                        found = true;
                    }
            }
        return feet;
    }

    /// <summary>Lamps of a model in its own axes.</summary>
    internal static List<Lamp> Create(Vector3[] vertices, int[] triangles)
    {
        var lamps = new List<Lamp>();
        AddFoot(vertices, triangles, lamps);
        AddDecks(vertices, triangles, lamps);
        return lamps;
    }

    /// <summary>Even steps around the convex outline of the section at lamp height, where a wall or leg stands on that outline.</summary>
    private static void AddFoot(Vector3[] vertices, int[] triangles, List<Lamp> lamps)
    {
        var section = new List<(Vector2 a, Vector2 b)>();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector2 first = default, second = default;
            int crossings = 0;
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = vertices[triangles[i + k]], q = vertices[triangles[i + (k + 1) % 3]];
                if (p.y < FootHeight == q.y < FootHeight) continue;
                float t = (FootHeight - p.y) / (q.y - p.y);
                second = new Vector2(p.x + (q.x - p.x) * t, p.z + (q.z - p.z) * t);
                if (crossings++ == 0) first = second;
            }
            // Stockpiles slope too gently to carry a lamp.
            Vector3 normal = Vector3.Cross(vertices[triangles[i + 1]] - vertices[triangles[i]], vertices[triangles[i + 2]] - vertices[triangles[i]]);
            if (crossings == 2 && Mathf.Abs(normal.y) < .5f * normal.magnitude) section.Add((first, second));
        }
        if (section.Count == 0) return;
        List<Vector2> outline = Hull(section);
        if (outline.Count < 3) return;
        float length = 0f;
        for (int i = 0; i < outline.Count; i++) length += Vector2.Distance(outline[i], outline[(i + 1) % outline.Count]);
        if (length < FootPerimeter) return;

        float step = length / Mathf.Max(1, Mathf.RoundToInt(length / FootStep)), next = step * .5f, walked = 0f;
        for (int i = 0; i < outline.Count; i++)
        {
            Vector2 a = outline[i], run = outline[(i + 1) % outline.Count] - a;
            float edge = run.magnitude;
            for (; next < walked + edge; next += step)
            {
                Vector2 at = a + run * ((next - walked) / edge), nearest = at;
                float best = FootReach * FootReach;
                foreach (var (p, q) in section)
                {
                    Vector2 side = q - p;
                    Vector2 point = p + side * Mathf.Clamp01(Vector2.Dot(at - p, side) / Mathf.Max(1e-6f, side.sqrMagnitude));
                    float distance = (point - at).sqrMagnitude;
                    if (distance < best) { best = distance; nearest = point; }
                }
                if (best >= FootReach * FootReach) continue;
                // The outline runs counterclockwise, so its outside is on the right.
                Vector2 lamp = nearest + new Vector2(run.y, -run.x) * (WallArm / edge);
                lamps.Add(new Lamp(new Vector3(lamp.x, FootHeight, lamp.y), Place.Foot));
            }
            walked += edge;
        }
    }

    /// <summary>Connected level faces, one deck or roof each.</summary>
    private static void AddDecks(Vector3[] vertices, int[] triangles, List<Lamp> lamps)
    {
        var ids = new Dictionary<(int, int, int), int>();
        var faces = new List<(int a, int b, int c)>();
        var points = new List<Vector3>();
        var groups = new List<int>();
        int Weld(Vector3 p)
        {
            var key = (Mathf.RoundToInt(p.x * 100f), Mathf.RoundToInt(p.y * 100f), Mathf.RoundToInt(p.z * 100f));
            if (ids.TryGetValue(key, out int id)) return id;
            ids.Add(key, id = points.Count);
            points.Add(p);
            groups.Add(id);
            return id;
        }
        // Level upper edges of walls, by their welded ends.
        var wallTops = new HashSet<(int, int)>();
        void WallTop(Vector3 a, Vector3 b, Vector3 below)
        {
            if (Mathf.Abs(a.y - b.y) > .05f || a.y - below.y < WallLeast) return;
            int i = Weld(a), k = Weld(b);
            wallTops.Add(i < k ? (i, k) : (k, i));
        }
        int Root(int i)
        {
            while (groups[i] != i) i = groups[i] = groups[groups[i]];
            return i;
        }
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (Mathf.Abs(normal.y) < .3f * normal.magnitude) { WallTop(a, b, c); WallTop(b, c, a); WallTop(c, a, b); }
            if (normal.y < .985f * normal.magnitude || normal.y < 1e-5f) continue;
            if (a.y < DeckLeast || b.y < DeckLeast || c.y < DeckLeast) continue;
            var face = (a: Weld(a), b: Weld(b), c: Weld(c));
            faces.Add(face);
            groups[Root(face.b)] = Root(face.a);
            groups[Root(face.c)] = Root(face.a);
        }

        var decks = new SortedDictionary<int, List<(int a, int b, int c)>>();
        foreach (var face in faces)
        {
            int root = Root(face.a);
            if (!decks.TryGetValue(root, out var deck)) decks.Add(root, deck = new List<(int, int, int)>());
            deck.Add(face);
        }
        int placed = lamps.Count;
        var edges = new Dictionary<(int, int), int>();
        var candidates = new List<(float angle, Vector3 at)>();
        foreach (var deck in decks.Values)
        {
            // An edge of one face only is the deck's outline. The value is the face's third corner, or -1 for an edge inside the deck.
            edges.Clear();
            float area = 0f;
            Vector3 low = points[deck[0].a], high = low;
            void Edge(int a, int b, int c)
            {
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.ContainsKey(key) ? -1 : c;
            }
            foreach (var (a, b, c) in deck)
            {
                area += Vector3.Cross(points[b] - points[a], points[c] - points[a]).magnitude * .5f;
                Edge(a, b, c); Edge(b, c, a); Edge(c, a, b);
                foreach (int i in new[] { a, b, c }) { low = Vector3.Min(low, points[i]); high = Vector3.Max(high, points[i]); }
            }
            float outline = 0f, walls = 0f;
            foreach (var (edge, corner) in edges)
            {
                if (corner < 0) continue;
                float length = Vector3.Distance(points[edge.Item1], points[edge.Item2]);
                outline += length;
                if (wallTops.Contains(edge)) walls += length;
            }
            if (area < DeckArea || 2f * area < DeckWidth * outline) continue;

            bool roof = true;
            if (walls < outline * .5f) foreach (Vector3 p in vertices)
                if (p.y > high.y + Headroom && p.x > low.x - 1f && p.x < high.x + 1f && p.z > low.z - 1f && p.z < high.z + 1f) { roof = false; break; }
            if (roof && (area < EaveArea || high.y < EaveLeast)) continue;
            float step = roof ? EaveStep : DeckStep;
            Vector3 center = (low + high) * .5f;
            candidates.Clear();
            foreach (var (edge, corner) in edges)
            {
                if (corner < 0) continue;
                Vector3 a = points[edge.Item1], b = points[edge.Item2], run = b - a;
                var outward = new Vector3(run.z, 0f, -run.x).normalized;
                if (Vector3.Dot(outward, points[corner] - a) > 0f) outward = -outward;
                // The inner edge of a ring runs along the structure it goes around.
                if (Vector3.Dot(outward, (a + b) * .5f - center) <= 0f) continue;
                int count = Mathf.Max(1, Mathf.RoundToInt(run.magnitude / step));
                for (int i = 0; i < count; i++)
                {
                    Vector3 at = a + run * ((i + .5f) / count);
                    at += roof ? outward * WallArm + Vector3.down * EaveDrop : Vector3.up * DeckRail;
                    candidates.Add((Mathf.Atan2(at.z - center.z, at.x - center.x), at));
                }
            }
            candidates.Sort((a, b) => a.angle.CompareTo(b.angle));
            float clear = step * .62f;
            foreach (var (_, at) in candidates)
            {
                bool free = true;
                for (int i = placed; i < lamps.Count && free; i++) free = (lamps[i].Position - at).sqrMagnitude >= clear * clear;
                if (free) lamps.Add(new Lamp(at, roof ? Place.Eave : Place.Deck));
            }
        }
    }

    /// <summary>Convex hull of the section's points, counterclockwise.</summary>
    private static List<Vector2> Hull(List<(Vector2 a, Vector2 b)> section)
    {
        var points = new List<Vector2>();
        foreach (var (a, b) in section) { points.Add(a); points.Add(b); }
        points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        var hull = new List<Vector2>();
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            foreach (Vector2 p in points)
            {
                while (hull.Count >= start + 2)
                {
                    Vector2 a = hull[hull.Count - 2], b = hull[hull.Count - 1];
                    if ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) > 1e-4f) break;
                    hull.RemoveAt(hull.Count - 1);
                }
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
            points.Reverse();
        }
        return hull;
    }
}
