using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plan of a railway depot: its tracks, the maintenance shed over some of them, the berths trains are stabled at, and the overhead
/// portals, walkways, and washing machine between them. Planar geometry independent of terrain, loading order, and rendering LOD.
///
/// Planned in UV coordinates about the site's centroid: U runs along the tracks toward the terminal, V to their left.
/// The straight line through the terminal is the trunk; sidings on each side merge into that side's diagonal ladder track, and both
/// ladders merge into the trunk at the terminal. The row farthest from the trunk on a side continues as that side's ladder (its spine).
/// Tracks pair up around walkways: gaps between rows alternate between a walkway and the overhead posts.
/// </summary>
public sealed class RailYardLayout
{
    /// <summary>Center spacing of neighboring rows (m). Same as path tracks (width=5.0).</summary>
    public const float TRACK_SPACING = 5f;
    /// <summary>From a row's center to the side of its strip, where posts and shed walls stand (m).</summary>
    public const float HALF_SPACING = TRACK_SPACING * .5f;
    /// <summary>Lateral margin from the site boundary to the outermost track center (m), including room for posts, shed walls, and floodlights.</summary>
    private const float SIDE_MARGIN = 3.5f;
    /// <summary>End margin from the site boundary to the dead end of a track (m).</summary>
    private const float END_MARGIN = 2f;
    /// <summary>Most parallel tracks. Bounds the vertex count of huge sites.</summary>
    private const int MAX_TRACKS = 10;
    /// <summary>Crossover run for the second lead to merge (m). At 3.5m center spacing, minimum curve radius is about 17m.</summary>
    private const float SECOND_LEAD_RUN = 16f;
    /// <summary>Run per 1m lateral ladder-track movement. Adjacent merges are spaced 10m apart.</summary>
    private const float LADDER_RUN_PER_LATERAL = 2f;
    /// <summary>Run from siding bend start to ladder-track intersection.</summary>
    private const float ENTRY_APPROACH = 6f;
    /// <summary>Run from ladder-track intersection to tangent-aligned merge point.</summary>
    private const float ENTRY_OVERLAP = 4f;
    /// <summary>Margin treating tracks exactly on site boundaries as inside (m).</summary>
    private const float BOUNDARY_TOLERANCE = .01f;
    /// <summary>Minimum straight-zone length (m). Omit rows shorter than this.</summary>
    private const float MIN_STRAIGHT_LENGTH = 6f;
    private const int CURVE_SAMPLES = 24;

    /// <summary>Length of one shed bay (yard_shed*) along the tracks (m).</summary>
    public const float SHED_BAY = 6f;
    /// <summary>Share of the rows the shed covers, and of their common straight section it is long.</summary>
    private const float SHED_ROWS = .4f, SHED_RUN = .6f;
    private const int SHED_BAYS_LEAST = 4, SHED_BAYS_MOST = 20;
    /// <summary>From a buffer stop inside the shed back to the shed's rear wall (m).</summary>
    private const float SHED_REAR = 1.2f;
    /// <summary>From the outer rows of the shed to the outside of its side walls (m).</summary>
    private const float SHED_SIDE = HALF_SPACING + .4f;

    /// <summary>Least distance between two track centers for stabled trains to pass (m).</summary>
    private const float TRAIN_CLEARANCE = 3.3f;
    /// <summary>From a buffer stop to the train stabled at it (m).</summary>
    private const float BERTH_STOP = 1.5f;
    /// <summary>How far trains in the shed stick out of its doors at most (m).</summary>
    private const float SHED_OVERHANG = 12f;
    private const float MIN_BERTH = 10f;

    /// <summary>Length of the washing machine (yard_washer) along its track, and its half width (m).</summary>
    public const float WASHER_LENGTH = 8f, WASHER_HALF_WIDTH = 2.4f;
    /// <summary>Least berth left on the washing machine's track (m).</summary>
    private const float WASHER_BERTH = 40f;

    /// <summary>Overhead portal spacing (m), as wire_spacing of the electrified tracks.</summary>
    private const float PORTAL_SPACING = 30f;
    private const float WALK_END = 1.5f;

    /// <summary>Rectangle angle tolerance (sin). Same as backend RECTANGLE_ANGLE_TOLERANCE (1°).</summary>
    private static readonly float RECTANGLE_ANGLE_TOLERANCE = Mathf.Sin(1f * Mathf.Deg2Rad);

    /// <summary>One track (row).</summary>
    public struct TrackRow
    {
        public float V;             // Row lateral offset.
        public float StraightStart; // Straight section start (dead-end side).
        public float StraightEnd;   // Straight section end (= curve start).
        public Vector2 Target;      // Merge point on the shared diagonal ladder track.
        public Vector2 Direction;   // Tangent of the target ladder track.
        public bool IsSpine;        // Outermost row defining the ladder-track origin.
        public int Side;            // Trunk=0, sides=-1/+1.
        public Vector2 MergePoint;  // Position where this side's ladder joins the trunk.
        public bool InShed;
    }

    /// <summary>A bent section of track (cubic Bezier). With JoinDirection, it runs into the track through JoinPoint and is cut at that track's edge.</summary>
    public struct Curve
    {
        public Vector2 P0, P1, P2, P3, JoinPoint;
        public Vector2? JoinDirection;
        public bool Crossing; // Crosses another track on its way.
    }

    /// <summary>Where trains are stabled on one track: from the buffer stop to the last point clear of the neighboring tracks.</summary>
    public struct Berth
    {
        public Vector2 Stop, Exit;
        public bool Shed; // One train stands at Exit, its nose out of the shed door.
    }

    /// <summary>Overhead portal across the tracks at U: a beam from Low to High and posts under it.</summary>
    public struct Portal
    {
        public float U, Low, High;
        public List<float> Posts;
    }

    public struct Walk { public float V, Start, End; }

    /// <summary>The shed over consecutive rows, from its rear wall at Start for Bays bays.</summary>
    public struct ShedPlan
    {
        public int FirstRow, Rows, Bays;
        public float Start, Low, High; // Low/High: center lines of its outer rows' outer sides.
        public float End => Start + Bays * SHED_BAY;
    }

    public Vector2 Origin { get; private set; }
    public Vector2 U { get; private set; }
    public Vector2 V { get; private set; }
    public List<TrackRow> Rows { get; private set; }
    public readonly List<Curve> Curves = new List<Curve>();
    /// <summary>Lead track ends at the terminal, with the side (-1/+1) each turns toward when it links to a nearby path.</summary>
    public readonly List<(Vector2 end, int side)> LeadEnds = new List<(Vector2, int)>();
    public readonly List<Berth> Berths = new List<Berth>();
    public readonly List<Portal> Portals = new List<Portal>();
    public readonly List<Walk> Walks = new List<Walk>();
    public ShedPlan? Shed { get; private set; }
    /// <summary>Center of the washing machine on its track. Null where it does not fit.</summary>
    public Vector2? Washer { get; private set; }

    // Center lines of the rows with their bends, the ladders, and the leads, in UV with U ascending.
    private readonly List<Vector2[]> axes = new List<Vector2[]>();

    public Vector2 ToLocal(Vector2 uv) => Origin + U * uv.x + V * uv.y;
    public Vector2 ToUV(Vector2 local) => new Vector2(Vector2.Dot(local - Origin, U), Vector2.Dot(local - Origin, V));

    /// <summary>Center lines of all tracks in the site's local coordinates.</summary>
    public IEnumerable<Vector2[]> LocalAxes()
    {
        foreach (Vector2[] axis in axes) yield return System.Array.ConvertAll(axis, ToLocal);
    }

    public Vector2[] LocalRect(float u0, float v0, float u1, float v1) => new[]
    {
        ToLocal(new Vector2(u0, v0)), ToLocal(new Vector2(u1, v0)), ToLocal(new Vector2(u1, v1)), ToLocal(new Vector2(u0, v1)),
    };

    /// <summary>
    /// footprint starts with the road-facing edge. terminal is the terminal node, and initialTerminal where the backend first places it,
    /// which fixes the track direction so that moving the terminal does not turn the whole yard. leadHalfSpacing is half the track
    /// spacing of a double-track lead (0 for single track). washer leaves room for a washing machine. Rows is empty where no track fits.
    /// </summary>
    public static RailYardLayout Create(Vector2[] footprint, Vector2 terminal, Vector2 initialTerminal, float leadHalfSpacing, float seed, bool washer)
    {
        var yard = new RailYardLayout();
        Vector2 centroid = Vector2.zero;
        foreach (Vector2 p in footprint) centroid += p;
        centroid /= footprint.Length;
        Vector2 u = initialTerminal - centroid;
        if (u.sqrMagnitude < 1e-4f)
        {
            // Degenerate terminal-at-centroid case: use front-edge (vertex 0→1) normal.
            Vector2 front = (footprint[1] - footprint[0]).normalized;
            u = new Vector2(-front.y, front.x);
        }
        u.Normalize();
        if (Vector2.Dot(terminal - centroid, u) < 0f) u = -u;
        yard.Origin = centroid;
        yard.U = u;
        yard.V = new Vector2(-u.y, u.x);

        Vector2[] uv = System.Array.ConvertAll(footprint, yard.ToUV);
        float vMin = float.MaxValue, vMax = float.MinValue;
        foreach (Vector2 p in uv) { vMin = Mathf.Min(vMin, p.y); vMax = Mathf.Max(vMax, p.y); }
        Vector2 node = yard.ToUV(terminal);
        // Double-track leads converge internal tracks to one terminal-side track position (single track uses the terminal itself).
        Vector2 trunkNode = node - new Vector2(0f, leadHalfSpacing);
        int trackCount = Mathf.Clamp(Mathf.FloorToInt((vMax - vMin - SIDE_MARGIN * 2f) / TRACK_SPACING) + 1, 1, MAX_TRACKS);
        yard.Rows = PlanRows(uv, trunkNode, trackCount);
        if (yard.Rows.Count == 0) return yard;

        yard.PlanCurves(uv, node, trunkNode, leadHalfSpacing);
        yard.PlanAxes();
        // The shed stands away from the road, leaving the road side of the throat to the office. Without a road side it stands where more tracks are.
        float roadside = yard.ToUV((footprint[0] + footprint[1]) * .5f).y - (vMin + vMax) * .5f;
        int left = yard.Rows.FindAll(row => row.Side > 0).Count, right = yard.Rows.FindAll(row => row.Side < 0).Count;
        int shedSide = Mathf.Abs(roadside) > (vMax - vMin) * .25f ? (roadside > 0f ? -1 : 1) : left != right ? (left > right ? 1 : -1) : seed < .5f ? 1 : -1;
        if (!yard.PlanShed(uv, shedSide)) yard.PlanShed(uv, -shedSide);
        yard.PlanBerths(uv, washer);
        yard.PlanPortals(uv, node.x);
        yard.PlanWalks();
        return yard;
    }

    /// <summary>
    /// Reserve the straight line through the connection first, then add sidings to left/right ladder tracks.
    /// Omit only rows outside boundaries, avoiding rejection of the whole facility when terminals move.
    /// </summary>
    internal static List<TrackRow> PlanRows(Vector2[] uv, Vector2 node, int count)
    {
        var rows = new List<TrackRow>();
        if (!TryGetRowStart(uv, node.y, node.x, out float mainStart)) return rows;
        if (node.x - mainStart < .5f) return rows;
        rows.Add(new TrackRow { V = node.y, StraightStart = mainStart, StraightEnd = node.x, Target = node, Direction = Vector2.right, Side = 0 });
        float minV = float.MaxValue, maxV = float.MinValue;
        foreach (Vector2 point in uv) { minV = Mathf.Min(minV, point.y); maxV = Mathf.Max(maxV, point.y); }
        for (int rank = 1; rank < MAX_TRACKS && rows.Count < count; rank++)
        {
            foreach (int side in new[] { -1, 1 })
            {
                if (rows.Count >= count) break;
                float v = node.y + side * rank * TRACK_SPACING;
                if (v < minV + SIDE_MARGIN || v > maxV - SIDE_MARGIN) continue;
                // Start both sides' branches at the terminal; accept only tracks fitting the site.
                Vector2 merge = node;
                Vector2 spineEnd = SpineEnd(merge, side);
                float distance = rank * TRACK_SPACING - ENTRY_OVERLAP / LADDER_RUN_PER_LATERAL;
                Vector2 target = spineEnd + new Vector2(-(distance - 2f) * LADDER_RUN_PER_LATERAL, side * (distance - 2f));
                Vector2 direction = new Vector2(LADDER_RUN_PER_LATERAL, -side).normalized;
                float end = target.x - ENTRY_OVERLAP - ENTRY_APPROACH;
                if (!TryGetRowStart(uv, v, end, out float start) || end - start < MIN_STRAIGHT_LENGTH) continue;
                Vector2 p0 = new Vector2(end, v);
                bool fits = true;
                for (int k = 0; k <= 64; k++)
                {
                    float t = k / 64f;
                    if (!PolygonUtils.Contains(uv, PolylineUtils.CubicBezierPoint(p0, p0 + Vector2.right * ((target.x - end) * .4f), target - direction * ENTRY_OVERLAP, target, t), BOUNDARY_TOLERANCE)
                        || !PolygonUtils.Contains(uv, Vector2.Lerp(target, spineEnd, t), BOUNDARY_TOLERANCE)
                        || !PolygonUtils.Contains(uv, PolylineUtils.CubicBezierPoint(spineEnd, spineEnd + direction * 3f, merge - Vector2.right * 3f, merge, t), BOUNDARY_TOLERANCE))
                    { fits = false; break; }
                }
                if (fits) rows.Add(new TrackRow { V = v, StraightStart = start, StraightEnd = end, Target = target, Direction = direction, Side = side, MergePoint = merge });
            }
        }
        foreach (int side in new[] { -1, 1 })
        {
            int outer = -1;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Side == side && (outer < 0 || rows[i].Target.x < rows[outer].Target.x)) outer = i;
            if (outer >= 0) { TrackRow row = rows[outer]; row.IsSpine = true; rows[outer] = row; }
        }
        rows.Sort((a, b) => a.V.CompareTo(b.V));
        return rows;
    }

    /// <summary>Where a side's ladder ends and bends into the trunk.</summary>
    private static Vector2 SpineEnd(Vector2 merge, int side) => merge + new Vector2(-8f, side * 2f);

    /// <summary>Choose the in-site interval containing the row endpoint. Avoid crossing another interval in concave parcels.</summary>
    private static bool TryGetRowStart(Vector2[] polygon, float v, float end, out float start)
    {
        start = 0f;
        // Boundary horizontal edges escape half-open intersection tests; also try tiny offsets on both sides.
        foreach (float offset in new[] { 0f, -.001f, .001f })
        {
            float sampleV = v + offset;
            var hits = new List<float>();
            for (int i = 0; i < polygon.Length; i++)
            {
                Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Length];
                if ((a.y <= sampleV && b.y > sampleV) || (b.y <= sampleV && a.y > sampleV))
                    hits.Add(Mathf.Lerp(a.x, b.x, (sampleV - a.y) / (b.y - a.y)));
            }
            hits.Sort();
            for (int i = 0; i + 1 < hits.Count; i += 2)
                if (end >= hits[i] && end <= hits[i + 1] + .01f)
                {
                    start = hits[i] + END_MARGIN;
                    return true;
                }
        }
        return false;
    }

    private void PlanCurves(Vector2[] uv, Vector2 node, Vector2 trunkNode, float leadHalfSpacing)
    {
        foreach (TrackRow row in Rows)
        {
            if (row.Side == 0) continue;
            var p0 = new Vector2(row.StraightEnd, row.V);
            var curve = new Curve { P0 = p0, P1 = p0 + Vector2.right * ((row.Target.x - p0.x) * .4f), P2 = row.Target - row.Direction * ENTRY_OVERLAP, P3 = row.Target };
            if (!row.IsSpine) { curve.JoinPoint = row.Target; curve.JoinDirection = row.Direction; }
            Curves.Add(curve);
            if (!row.IsSpine) continue;
            Vector2 end = SpineEnd(row.MergePoint, row.Side), delta = end - row.Target;
            Curves.Add(new Curve { P0 = row.Target, P1 = row.Target + delta / 3f, P2 = row.Target + delta * (2f / 3f), P3 = end,
                JoinPoint = row.MergePoint, JoinDirection = Vector2.right });
            Curves.Add(new Curve { P0 = end, P1 = end + row.Direction * 3f, P2 = row.MergePoint - Vector2.right * 3f, P3 = row.MergePoint,
                JoinPoint = row.MergePoint, JoinDirection = Vector2.right });
        }
        LeadEnds.Add((trunkNode, -1));
        if (leadHalfSpacing > 0f && TryPlanSecondLead(uv, Rows, node, trunkNode, out Vector2 second, out Vector2 merge))
        {
            Vector2 handle = Vector2.right * (SECOND_LEAD_RUN * .4f);
            Curves.Add(new Curve { P0 = second, P1 = second - handle, P2 = merge + handle, P3 = merge, JoinPoint = merge, JoinDirection = Vector2.right, Crossing = Rows.Exists(row => row.Side > 0) });
            LeadEnds.Add((second, 1));
        }
        else LeadEnds.Add((trunkNode, 1));
    }

    /// <summary>
    /// Plan the second double-track lead. Bend directly from the terminal's other track position,
    /// merging into the trunk's straight section via a SECOND_LEAD_RUN crossover. False if the merge lies outside that straight section
    /// or the track cannot fit the site (only the trunk enters the terminal).
    /// </summary>
    internal static bool TryPlanSecondLead(Vector2[] uv, List<TrackRow> rows, Vector2 node, Vector2 trunkNode, out Vector2 end, out Vector2 merge)
    {
        end = node + (node - trunkNode);
        merge = new Vector2(end.x - SECOND_LEAD_RUN, trunkNode.y);
        int trunk = rows.FindIndex(row => row.Side == 0);
        if (trunk < 0 || merge.x < rows[trunk].StraightStart) return false;
        Vector2 handle = Vector2.right * (SECOND_LEAD_RUN * .4f);
        for (int k = 0; k <= 64; k++)
        {
            float t = k / 64f;
            if (!PolygonUtils.Contains(uv, PolylineUtils.CubicBezierPoint(end, end - handle, merge + handle, merge, t), BOUNDARY_TOLERANCE))
                return false;
        }
        return true;
    }

    private void PlanAxes()
    {
        foreach (TrackRow row in Rows)
            axes.Add(new[] { new Vector2(row.StraightStart, row.V), new Vector2(row.StraightEnd, row.V) });
        foreach (Curve curve in Curves)
        {
            var points = new Vector2[CURVE_SAMPLES + 1];
            for (int i = 0; i <= CURVE_SAMPLES; i++)
                points[i] = PolylineUtils.CubicBezierPoint(curve.P0, curve.P1, curve.P2, curve.P3, i / (float)CURVE_SAMPLES);
            if (points[0].x > points[CURVE_SAMPLES].x) System.Array.Reverse(points);
            axes.Add(points);
        }
    }

    /// <summary>Lateral positions of the tracks at u. The rows come first, in order, and are NaN where they are not straight.</summary>
    private List<float> TracksAt(float u)
    {
        var tracks = new List<float>();
        for (int a = 0; a < axes.Count; a++)
        {
            Vector2[] axis = axes[a];
            float v = float.NaN;
            for (int i = 0; i + 1 < axis.Length && float.IsNaN(v); i++)
                if (u >= axis[i].x && u <= axis[i + 1].x)
                    v = Mathf.Lerp(axis[i].y, axis[i + 1].y, (u - axis[i].x) / Mathf.Max(axis[i + 1].x - axis[i].x, 1e-5f));
            if (a < Rows.Count || !float.IsNaN(v)) tracks.Add(v);
        }
        return tracks;
    }

    /// <summary>
    /// Cover the outermost rows on one side, leaving the trunk outside. The rows of the shed get a common dead end, so its rear wall is straight.
    /// False where no shed of the least size fits.
    /// </summary>
    private bool PlanShed(Vector2[] uv, int side)
    {
        if (Rows.Count < 3) return false;
        for (int count = Mathf.Max(1, Mathf.RoundToInt(Rows.Count * SHED_ROWS)); count > 0; count--)
        {
            int first = side < 0 ? 0 : Rows.Count - count;
            float start = float.MinValue, end = float.MaxValue;
            bool usable = true;
            for (int i = first; i < first + count; i++)
            {
                usable &= Rows[i].Side != 0 && (i == first || Rows[i].V - Rows[i - 1].V < TRACK_SPACING + .01f);
                start = Mathf.Max(start, Rows[i].StraightStart);
                end = Mathf.Min(end, Rows[i].StraightEnd);
            }
            if (!usable) continue;
            float low = Rows[first].V, high = Rows[first + count - 1].V;
            // A slanted site edge cuts the shed's rear corners off, so it moves in until it fits.
            for (; end - start >= (SHED_BAYS_LEAST + 1) * SHED_BAY; start += 1f)
            {
                int bays = Mathf.Clamp(Mathf.FloorToInt((end - start) * SHED_RUN / SHED_BAY), SHED_BAYS_LEAST, SHED_BAYS_MOST);
                float rear = start - SHED_REAR;
                bool fits = true;
                foreach (float u in new[] { rear, rear + bays * SHED_BAY })
                    foreach (float v in new[] { low - SHED_SIDE, high + SHED_SIDE })
                        fits &= PolygonUtils.Contains(uv, new Vector2(u, v), 0f);
                if (!fits) continue;
                for (int i = first; i < first + count; i++)
                {
                    TrackRow row = Rows[i];
                    row.StraightStart = start;
                    row.InShed = true;
                    Rows[i] = row;
                    axes[i][0].x = start;
                }
                Shed = new ShedPlan { FirstRow = first, Rows = count, Bays = bays, Start = rear, Low = low - HALF_SPACING, High = high + HALF_SPACING };
                return true;
            }
        }
        return false;
    }

    private void PlanBerths(Vector2[] uv, bool washer)
    {
        var exits = new float[Rows.Count];
        for (int i = 0; i < Rows.Count; i++)
        {
            float exit = Rows[i].StraightEnd - 1f;
            while (exit > Rows[i].StraightStart && !Clear(i, exit, TRAIN_CLEARANCE)) exit -= 1f;
            exits[i] = exit;
        }

        // The washing machine stands at the throat end of the track beside the shed (without a shed, of the longest one).
        int washing = !washer ? -1 : Shed is ShedPlan s ? (s.FirstRow == 0 ? s.Rows : s.FirstRow - 1) : LongestBerth(exits);
        if (washing >= 0 && washing < Rows.Count)
        {
            float center = exits[washing] - WASHER_LENGTH * .5f;
            float least = Rows[washing].StraightStart + BERTH_STOP + WASHER_BERTH + WASHER_LENGTH * .5f + 2f;
            bool Fits(float at)
            {
                foreach (float side in new[] { -WASHER_HALF_WIDTH, WASHER_HALF_WIDTH })
                    if (!PolygonUtils.Contains(uv, new Vector2(at + WASHER_LENGTH * .5f, Rows[washing].V + side), 0f)) return false;
                return Clear(washing, at + WASHER_LENGTH * .5f, WASHER_HALF_WIDTH + TRAIN_CLEARANCE * .5f);
            }
            while (center >= least && !Fits(center)) center -= 1f;
            if (center >= least)
            {
                Washer = new Vector2(center, Rows[washing].V);
                exits[washing] = center - WASHER_LENGTH * .5f - 2f;
            }
        }

        for (int i = 0; i < Rows.Count; i++)
        {
            TrackRow row = Rows[i];
            float stop = row.StraightStart + BERTH_STOP, exit = row.InShed ? Mathf.Min(exits[i], Shed.Value.End + SHED_OVERHANG) : exits[i];
            if (exit - stop >= MIN_BERTH) Berths.Add(new Berth { Stop = new Vector2(stop, row.V), Exit = new Vector2(exit, row.V), Shed = row.InShed });
        }
    }

    private int LongestBerth(float[] exits)
    {
        int best = -1;
        for (int i = 0; i < exits.Length; i++)
            if (best < 0 || exits[i] - Rows[i].StraightStart > exits[best] - Rows[best].StraightStart) best = i;
        return best;
    }

    /// <summary>Whether every other track is at least distance away from row's center line at u.</summary>
    private bool Clear(int row, float u, float distance)
    {
        List<float> tracks = TracksAt(u);
        for (int i = 0; i < tracks.Count; i++)
            if (i != row && !float.IsNaN(tracks[i]) && Mathf.Abs(tracks[i] - Rows[row].V) < distance) return false;
        return true;
    }

    /// <summary>
    /// Portals at even spacing over the whole yard, posts outside the outermost tracks. Over parallel rows they also stand in every second gap.
    /// The tracks inside the shed hang their wires from its roof, so a portal beside it ends at its wall without a post.
    /// </summary>
    private void PlanPortals(Vector2[] uv, float terminal)
    {
        float from = float.MaxValue;
        foreach (TrackRow row in Rows) from = Mathf.Min(from, row.StraightStart);
        for (float u = from + 4f; u <= terminal - 4f; u += PORTAL_SPACING)
        {
            if (Washer is Vector2 washer && Mathf.Abs(washer.x - u) < WASHER_LENGTH * .5f + 1f) continue;
            bool atShed = Shed is ShedPlan s && u < s.End + 1f;
            List<float> tracks = TracksAt(u);
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < tracks.Count; i++)
            {
                if (float.IsNaN(tracks[i]) || (atShed && i < Rows.Count && Rows[i].InShed)) continue;
                low = Mathf.Min(low, tracks[i]);
                high = Mathf.Max(high, tracks[i]);
            }
            if (low > high) continue;
            var portal = new Portal { U = u, Low = low - HALF_SPACING, High = high + HALF_SPACING, Posts = new List<float>() };
            bool lowWall = atShed && Shed.Value.FirstRow == 0, highWall = atShed && !lowWall;
            if (!lowWall) portal.Posts.Add(portal.Low);
            if (!highWall) portal.Posts.Add(portal.High);
            if (portal.Posts.Exists(v => !PolygonUtils.Contains(uv, new Vector2(u, v), 0f))) continue;
            for (int gap = 2; gap < Rows.Count; gap += 2)
            {
                float a = tracks[gap - 1], b = tracks[gap];
                if (float.IsNaN(a) || float.IsNaN(b) || b - a > TRACK_SPACING + .01f || (atShed && (Rows[gap - 1].InShed || Rows[gap].InShed))) continue;
                float v = (a + b) * .5f;
                if (!tracks.Exists(track => Mathf.Abs(track - v) < HALF_SPACING - .1f)) portal.Posts.Add(v);
            }
            portal.Posts.Sort();
            Portals.Add(portal);
        }
    }

    private void PlanWalks()
    {
        for (int gap = 1; gap < Rows.Count; gap += 2)
        {
            TrackRow a = Rows[gap - 1], b = Rows[gap];
            if (b.V - a.V > TRACK_SPACING + .01f) continue;
            float v = (a.V + b.V) * .5f, start = Mathf.Max(a.StraightStart, b.StraightStart) + WALK_END, end = Mathf.Min(a.StraightEnd, b.StraightEnd) - WALK_END;
            if (a.InShed || b.InShed) start = Mathf.Max(start, Shed.Value.End + WALK_END);
            if (Washer is Vector2 washer && Mathf.Abs(washer.y - v) < TRACK_SPACING) end = Mathf.Min(end, washer.x - WASHER_LENGTH * .5f - WALK_END);
            if (end - start >= MIN_BERTH) Walks.Add(new Walk { V = v, Start = start, End = end });
        }
    }

    /// <summary>
    /// For rectangles, return short-edge midpoint (lower of the two edge indices; edge 0 for squares). Edge index is its start vertex index.
    /// Remove duplicate/intermediate edge vertices before corner classification. Same rules as backend initial terminal placement
    /// (crud_agents._rectangle_short_side_midpoint); do not change only one side.
    /// </summary>
    internal static bool TryGetRectangleShortSideMidpoint(Vector2[] ring, out Vector2 midpoint)
    {
        midpoint = default;
        if (ring == null) return false;
        var points = new List<Vector2>(ring.Length);
        foreach (Vector2 p in ring)
            if (points.Count == 0 || Vector2.Distance(points[points.Count - 1], p) > 1e-4f) points.Add(p);
        if (points.Count > 1 && Vector2.Distance(points[0], points[points.Count - 1]) <= 1e-4f) points.RemoveAt(points.Count - 1);
        if (points.Count < 4) return false;

        // Absolute sin and cos of direction change at vertex b.
        void Turn(Vector2 a, Vector2 b, Vector2 c, out float sine, out float cosine)
        {
            Vector2 d0 = b - a, d1 = c - b;
            float norm = d0.magnitude * d1.magnitude;
            sine = Mathf.Abs(d0.x * d1.y - d0.y * d1.x) / norm;
            cosine = Vector2.Dot(d0, d1) / norm;
        }
        var corners = new List<Vector2>(4);
        for (int i = 0; i < points.Count; i++)
        {
            Turn(points[(i + points.Count - 1) % points.Count], points[i], points[(i + 1) % points.Count], out float sine, out float cosine);
            if (cosine < 0f || sine >= RECTANGLE_ANGLE_TOLERANCE) corners.Add(points[i]);
        }
        if (corners.Count != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            Turn(corners[(i + 3) % 4], corners[i], corners[(i + 1) % 4], out _, out float cosine);
            if (Mathf.Abs(cosine) >= RECTANGLE_ANGLE_TOLERANCE) return false;
        }
        float Length(int i) => Vector2.Distance(corners[i], corners[(i + 1) % 4]);
        int side = Length(1) + Length(3) < Length(0) + Length(2) ? 1 : 0;
        midpoint = (corners[side] + corners[side + 1]) * 0.5f;
        return true;
    }
}
