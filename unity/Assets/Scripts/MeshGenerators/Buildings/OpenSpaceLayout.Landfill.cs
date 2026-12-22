using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using UnityEngine;

/// <summary>
/// Placement plan for a landfill. The site is one broad mound of garbage: the backend raises the terrain behind the forecourt
/// (LANDFILL_YARD_DEPTH in from the road-facing edge, LANDFILL_RIM_MARGIN in from the site edge) by what the landfill has taken in,
/// so the plan models no hill. It lays what covers the ground, whatever height the hill has reached:
/// - the garbage surface over the whole mound, its edge broken up over the soil around the foot;
/// - soil spread over the parts filled earlier, mostly down the slopes, away from where trucks tip now;
/// - tipping areas near the top (more on a larger mound), joined to the gate by winding haul roads;
/// - at each tipping area, fresh heaps along its edge with the machines working them, and loose garbage over the rest.
/// Everything on the mound leans with its slope.
/// </summary>
public static partial class OpenSpaceLayout
{
    const double LandfillTipArea = 12000;   // Mound area per tipping area (m²).
    const int LandfillTips = 6;             // Most tipping areas on one site.
    const double LandfillTipRadius = 9;     // Trampled ground where trucks turn and tip (m).
    const double LandfillRoad = 5;          // Haul road width (m).
    const double LandfillCoverPitch = 17;   // One draw of a soil patch per square of this side (m).
    const double LandfillLitterArea = 120000; // Garbage area up to which loose things keep their density (m²). A larger mound spreads the same number out.

    static void Landfill(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        double yard = Constants.LANDFILL_YARD_DEPTH, rim = Constants.LANDFILL_RIM_MARGIN;
        var y = OpenYard(p, seed, sizes, false, yard);
        if (y == null) return;
        y.RoadPart = "site_gravel";
        y.ListRow(y.Env.MinY, 2, new[] { ("site_office", Face.Street) });
        y.SpineTo(yard);
        Envelope whole = y.Site.EnvelopeInternal;
        var mound = Largest(And(y.Site.Buffer(-rim), Rect(whole.MinX, yard, whole.MaxX, whole.MaxY)));
        if (mound != null) LandfillMound(y, mound, seed);
        var loose = new List<(string part, float share)> { ("site_truck", .08f) };
        loose.AddRange(y.Series("site_clutter", .3f));
        y.Scatter(y.Field, 7, seed, 1, loose);
        y.Close();
    }

    static void LandfillMound(FacilityYard y, Polygon mound, uint seed)
    {
        Plan p = y.Plan;
        Geometry garbage = And(Ragged(mound.Buffer(-1.5), 2.5, seed, 11), mound);
        List<Coordinate> tips = TippingAreas(mound, seed);

        // Roads: each tipping area is reached from the nearest place a road already leads to, by a bowed run.
        var ways = new List<Geometry>();
        var reached = new List<Coordinate> { new Coordinate(y.Roads ? y.GateS : y.F.Half * -.5, Constants.LANDFILL_YARD_DEPTH - 1) };
        for (int i = 0; i < tips.Count; i++)
        {
            Coordinate from = reached[0];
            foreach (var other in reached) if (other.Distance(tips[i]) < from.Distance(tips[i])) from = other;
            ways.Add(HaulRoad(from, tips[i], reached.IndexOf(from) == 0, (Rand(seed, 210 + i) < .5f ? -1 : 1) * (.16 + .14 * Rand(seed, 220 + i))));
            ways.Add(Nts.CreatePoint(tips[i]).Buffer(LandfillTipRadius, Round()));
            reached.Add(tips[i]);
        }
        Geometry haul = And(Ragged(NetTopologySuite.Operation.Union.UnaryUnionOp.Union(ways), .45, seed, 12), y.Site.Buffer(-1));
        Geometry cover = And(SoilCover(mound, tips, seed), garbage);

        Emit(y, garbage, "site_garbage", .012f, .10f);
        Emit(y, Minus(cover, haul), "site_yard", .02f, .22f);
        Emit(y, haul, "site_gravel", .028f, .34f);

        int first = p.Props.Count;
        var open = PreparedGeometryFactory.Prepare(garbage);
        for (int i = 0; i < tips.Count; i++) TippingCrew(y, open, tips[i], i, seed);
        double thin = Math.Max(1, Math.Sqrt(garbage.Area / LandfillLitterArea));
        Geometry heaped = Minus(Minus(garbage, haul.Buffer(.5)), cover);
        y.Scatter(heaped, 8 * thin, seed, 2, y.Series("site_heap", .8f));
        y.Scatter(heaped, 5 * thin, seed, 3, y.Series("site_clutter", .75f));
        y.Scatter(Minus(cover, haul), 9 * thin, seed, 4, y.Series("site_clutter", .35f));
        for (int i = first; i < p.Props.Count; i++) p.Props[i].Lean = true;
    }

    /// <summary>Middles of the tipping areas: each next one takes the spot deepest inside the mound and farthest from the ones before.</summary>
    static List<Coordinate> TippingAreas(Polygon mound, uint seed)
    {
        const int samples = 22;
        var e = mound.EnvelopeInternal;
        var inside = PreparedGeometryFactory.Prepare(mound);
        var spots = new List<(Coordinate at, double depth)>();
        for (int i = 0; i < samples * samples; i++)
        {
            var at = new Coordinate(e.MinX + (i % samples + Rand(seed, 1000 + 2 * i)) / samples * e.Width, e.MinY + (i / samples + Rand(seed, 1001 + 2 * i)) / samples * e.Height);
            var point = Nts.CreatePoint(at);
            if (inside.Covers(point)) spots.Add((at, mound.ExteriorRing.Distance(point)));
        }
        int count = Math.Max(1, Math.Min(LandfillTips, (int)Math.Round(mound.Area / LandfillTipArea)));
        var tips = new List<Coordinate>();
        while (tips.Count < count)
        {
            Coordinate best = null;
            double score = LandfillTipRadius + 2;
            foreach (var (at, depth) in spots)
            {
                double value = depth;
                foreach (var other in tips) value = Math.Min(value, .5 * at.Distance(other));
                if (value > score) { score = value; best = at; }
            }
            if (best == null) break;
            tips.Add(best);
        }
        return tips;
    }

    /// <summary>A road between two points that bows to one side by bend of its length. From the gate it first runs straight in.</summary>
    static Geometry HaulRoad(Coordinate a, Coordinate b, bool fromGate, double bend)
    {
        double ds = b.X - a.X, dt = b.Y - a.Y, length = Math.Sqrt(ds * ds + dt * dt);
        var c0 = fromGate ? new Coordinate(a.X, a.Y + length * .45) : new Coordinate(a.X + ds * .35 - dt * bend, a.Y + dt * .35 + ds * bend);
        var c1 = new Coordinate(a.X + ds * .7 - dt * bend, a.Y + dt * .7 + ds * bend);
        const int steps = 20;
        var line = new Coordinate[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double k = i / (double)steps, m = 1 - k;
            line[i] = new Coordinate(m * m * m * a.X + 3 * m * m * k * c0.X + 3 * m * k * k * c1.X + k * k * k * b.X,
                m * m * m * a.Y + 3 * m * m * k * c0.Y + 3 * m * k * k * c1.Y + k * k * k * b.Y);
        }
        return Nts.CreateLineString(line).Buffer(LandfillRoad * .5, Round());
    }

    /// <summary>Patches of soil spread over older garbage: likelier and larger toward the foot of the mound, none by a tipping area.</summary>
    static Geometry SoilCover(Polygon mound, List<Coordinate> tips, uint seed)
    {
        var e = mound.EnvelopeInternal;
        double pitch = LandfillCoverPitch * Math.Max(1, Math.Sqrt(mound.Area / LandfillLitterArea)), deepest = 0;
        foreach (var tip in tips) deepest = Math.Max(deepest, mound.ExteriorRing.Distance(Nts.CreatePoint(tip)));
        var patches = new List<Geometry> { Nts.CreatePolygon() };
        int cell = 4 * 100003;
        for (double t = e.MinY; t < e.MaxY; t += pitch)
            for (double s = e.MinX; s < e.MaxX; s += pitch, cell += 4)
            {
                var at = new Coordinate(s + Rand(seed, cell) * pitch, t + Rand(seed, cell + 1) * pitch);
                var point = Nts.CreatePoint(at);
                if (!mound.Covers(point)) continue;
                double up = deepest > 0 ? Math.Min(1, mound.ExteriorRing.Distance(point) / deepest) : 0;
                if (Rand(seed, cell + 2) > .6 - .45 * up) continue;
                double radius = pitch * (.3 + .35 * Rand(seed, cell + 3)) * (1 - .3 * up);
                bool tipping = false;
                foreach (var tip in tips) tipping |= at.Distance(tip) < LandfillTipRadius + radius + 7;
                if (!tipping) patches.Add(Ragged(point.Buffer(radius, Round()), radius * .75, seed, 20 + patches.Count));
            }
        return NetTopologySuite.Operation.Union.UnaryUnionOp.Union(patches);
    }

    /// <summary>
    /// A tipping area at work: fresh heaps close along its edge, the compactor and the bulldozer driving at them, a truck backed up
    /// to a heap to tip, and an excavator beside it.
    /// </summary>
    static void TippingCrew(FacilityYard y, IPreparedGeometry open, Coordinate tip, int index, uint seed)
    {
        int stream = 500 + index * 40;
        double turn = Rand(seed, stream) * Math.PI * 2;
        void Around(string part, double angle, double radius, double facing)
        {
            double cs = Math.Cos(angle), sn = Math.Sin(angle);
            y.PutOn(open, part, tip.X + cs * radius, tip.Y + sn * radius, cs * facing, sn * facing);
        }
        Around("site_truck", turn + .26, 5.4, -1);
        Around("site_compactor", turn + 2.2, 4.8, 1);
        Around("site_loader", turn + 4.1, 5.2, 1);
        Around("site_excavator", turn + 5.3, 11.5, -1);
        var heaps = y.Series("site_heap", 1f);
        if (heaps.Count == 0) return;
        for (int i = 0; i < 12; i++)
        {
            string part = heaps[(int)(Rand(seed, stream + 2 + i * 3) * heaps.Count) % heaps.Count].part;
            double angle = turn + (i + .5 * Rand(seed, stream + 3 + i * 3)) * Math.PI / 6;
            Around(part, angle, LandfillTipRadius + 2 + 2.5 * Rand(seed, stream + 4 + i * 3), 1);
        }
    }

    /// <summary>A shape with its edge broken up: points along it shift up to reach (m) in or out, in long swings with short jags on them.</summary>
    static Geometry Ragged(Geometry shape, double reach, uint seed, int stream)
    {
        double Swing(double x, int part)
        {
            int i = (int)Math.Floor(x);
            double f = x - i;
            f = f * f * (3 - 2 * f);
            int key = (stream * 8 + part) * 100003 + i * 3;
            return (Rand(seed, key) * (1 - f) + Rand(seed, key + 3) * f) * 2 - 1;
        }
        var pieces = new List<Geometry> { Nts.CreatePolygon() };
        foreach (var polygon in Polygons(shape))
        {
            Coordinate[] ring = polygon.ExteriorRing.Coordinates;
            double length = polygon.ExteriorRing.Length, step = Math.Max(1.2, length / 700);
            int count = Math.Max(8, (int)(length / step));
            double side = Area(ring) > 0 ? 1 : -1, walked = 0;
            var shifted = new Coordinate[count + 1];
            int edge = 0;
            for (int i = 0; i < count; i++)
            {
                double along = length * i / count;
                while (edge < ring.Length - 2 && walked + ring[edge].Distance(ring[edge + 1]) < along) { walked += ring[edge].Distance(ring[edge + 1]); edge++; }
                Coordinate a = ring[edge], b = ring[edge + 1];
                double run = Math.Max(a.Distance(b), 1e-9), k = (along - walked) / run, ds = (b.X - a.X) / run, dt = (b.Y - a.Y) / run;
                // The swings fade out where the ring closes, so its two ends meet.
                double close = Math.Min(1, Math.Min(along, length - along) / (reach * 2 + 1));
                double shift = side * reach * close * (.7 * Swing(along / (reach * 2.6 + 1.5), 0) + .3 * Swing(along / 1.9, 1));
                shifted[i] = new Coordinate(a.X + (b.X - a.X) * k + dt * shift, a.Y + (b.Y - a.Y) * k - ds * shift);
            }
            shifted[count] = shifted[0].Copy();
            Geometry piece = Nts.CreatePolygon(shifted);
            pieces.Add(piece.IsValid ? piece : piece.Buffer(0));
        }
        return NetTopologySuite.Operation.Union.UnaryUnionOp.Union(pieces);
    }

    static void Emit(FacilityYard y, Geometry g, string material, float lift, float farLift)
    {
        if (!y.Has(material)) return;
        int first = y.Plan.Surfaces.Count;
        Emit(y.Plan, y.F, g, material, lift);
        for (int i = first; i < y.Plan.Surfaces.Count; i++) y.Plan.Surfaces[i].FarLift = farLift;
    }
}
