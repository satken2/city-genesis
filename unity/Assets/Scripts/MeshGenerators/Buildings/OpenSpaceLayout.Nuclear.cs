using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Simplify;
using UnityEngine;

/// <summary>
/// Placement plan for a nuclear power plant. It cools its condensers with seawater passed straight through, so the power block is
/// laid out from the water's edge as the waterside plants are (OpenSpaceLayout.Water.cs), and what people and lines come in by
/// (gate, roads, switchyard, office) from the road and the land behind it.
/// Where a unit's port is (an outlet's offset and height) is how the part is authored; those dimensions are the constants
/// below, given in the model's own axes (x along its Unity +X, which is Blender -X; y toward its rear). Parts missing from the
/// model folder are skipped.
/// </summary>
public static partial class OpenSpaceLayout
{
    const int NuclearUnitsMost = 3;          // Most reactors of a nuclear power plant.
    const int NuclearStallsPerUnit = 24;     // Parking stalls per reactor.
    const double NuclearUnitGap = 4.0;       // Between neighboring units (m).
    const double UnitTransformerX = -25.5, UnitTransformerY = 18.4;  // site_reactor: the high-voltage terminals of its main transformers.
    const float UnitWireLift = 4.9f;         // Height of those terminals, where the wires leave (m).
    const double NuclearApron = 16.0;        // From the innermost bend of the water's edge before the units to the units: the intakes and the seawall stand on it (m).
    const double IntakeInland = 3.0;         // How far inland of the water's edge the center of an intake or the outfall stands; its front half reaches into the water (m).
    const double SeawallInland = 12.0;       // From the water's edge to the seawall, behind the intakes (m).
    const double SeawallStep = 16.0;         // Run of the seawall between its bends (m).
    const double ShoreStep = 2.0;            // Spacing the site is read at along the shore (m).
    const float LawnFarLift = .3f;           // Height of the lawn above the ground in the distant mesh (m).
    const double BreakwaterClear = 14.0;     // From an outer intake to the breakwater arm beside it (m).
    const double BreakwaterReach = 55.0, BreakwaterLeast = 26.0;  // How far out from the water's edge the harbor reaches, and the least water it is built in (m).
    const double BreakwaterMouth = 28.0;     // Width of the harbor's mouth (m).
    const double BreakwaterFront = 3.0, BreakwaterRear = 4.2, BreakwaterToe = 10.0;  // site_breakwater: from its line to the caisson's outer and harbor faces, and to the toe of its armor (m).

    /// <summary>
    /// From the sea inland: a breakwater around the intakes, one intake to a reactor in the water's edge before it, armor blocks along the
    /// rest of the edge, the seawall, the reactor units side by side with their turbine halls toward the sea, a cross road, and
    /// a band with a switchyard bay behind each unit's main transformers and the office, the parking lots and the water tanks
    /// between the bays. The warmed water leaves at the outfall, at the end of the shore outside the breakwater, so it is not
    /// drawn in again. A gate on the road-facing edge leads to the cross road; the fence takes in the land behind the seawall.
    /// At most NuclearUnitsMost units stand however large the site; lawn covers the ground left over.
    /// A shallow site gives up the band, then the cross road. Where the land has no room for the units even so, they stand on
    /// their deep foundations out over the water's edge, without the seawall.
    /// </summary>
    static void NuclearPlant(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights, Shore shore)
    {
        p.Bare = true;
        Waterfront w = OpenWaterfront(p, sizes, heights, shore);
        if (w == null || w.Land.IsEmpty) return;
        FacilityYard y = w.Y;
        y.CarsFollowUse = true;
        Emit(p, y.F, w.Land, "floor", .012f);
        if (!sizes.TryGetValue("site_reactor", out var unit)) return;
        sizes.TryGetValue("site_intake", out var intake);

        // The site read once along the shore: the water's edge, the land's inland side, and the site's extent, every ShoreStep.
        // Past the ends of the shore the land starts at the side of the site, which is no water's edge.
        double shoreLo = shore != null ? Math.Max(y.Env.MinX, -w.Half) + 1 : y.Env.MinX + 1, shoreHi = shore != null ? Math.Min(y.Env.MaxX, w.Half) - 1 : y.Env.MaxX - 1;
        int samples = Math.Max(1, (int)Math.Ceiling(y.Env.Width / ShoreStep));
        var profile = new (double edge, double inland, double sea)[samples + 1];
        for (int i = 0; i <= samples; i++)
        {
            double s = y.Env.MinX + y.Env.Width * i / samples;
            bool dry = Longest(w.Land, s, out double from, out double to), any = Longest(w.Site, s, out double sea, out double back);
            profile[i] = (dry && s >= shoreLo - 1e-6 && s <= shoreHi + 1e-6 ? from : double.NaN, dry ? to : any ? back : double.NaN, any ? sea : double.NaN);
        }
        int Sample(double s) => Math.Max(0, Math.Min(samples, (int)Math.Round((s - y.Env.MinX) / y.Env.Width * samples)));
        double Edge(double s) => profile[Sample(s)].edge;
        // How far inland the water's edge bends over a stretch of the shore. MinValue where there is none.
        double Bend(double s0, double s1)
        {
            double bend = double.MinValue;
            for (int i = Sample(s0); i <= Sample(s1); i++) if (profile[i].edge > bend) bend = profile[i].edge;
            return bend;
        }

        // The units: as many as the shore holds, at the depth the richest arrangement needs that still fits the site.
        double band = 2 * LotStallDepth + LotAisle, pitch = unit.x + NuclearUnitGap;
        Envelope shoreSide = w.Land.EnvelopeInternal.Width >= unit.x + 1 ? w.Land.EnvelopeInternal : y.Env;
        double middle = (shoreSide.MinX + shoreSide.MaxX) * .5;
        var units = new List<double>();
        double front = 0;
        bool road = false, banded = false, apron = false;
        bool Row(int count, double behind)
        {
            double spare = shoreSide.Width - (count * pitch - NuclearUnitGap) - 1;
            for (double shift = 0; shift <= Math.Max(0, spare * .5); shift += 4)
                foreach (int side in shift > 0 ? new[] { 1, -1 } : new[] { 1 })
                {
                    double first = middle + side * shift - (count - 1) * .5 * pitch, s0 = first - unit.x * .5, s1 = first + (count - 1) * pitch + unit.x * .5;
                    double want = Bend(s0 - SeawallStep, s1 + SeawallStep) + NuclearApron, limit = double.MaxValue;
                    for (int i = Sample(s0); i <= Sample(s1); i++) if (profile[i].inland < limit) limit = profile[i].inland;
                    double at = Math.Min(want, limit - 1 - behind - unit.y);
                    if (at < want - .01 && behind > 0) continue;
                    var row = new List<double>();
                    for (int i = 0; i < count && y.Fits("site_reactor", first + i * pitch, at + unit.y * .5, 0, -1); i++) row.Add(first + i * pitch);
                    if (row.Count < count) continue;
                    units = row;
                    front = at;
                    apron = at >= want - .01;
                    return true;
                }
            return false;
        }
        for (int count = Math.Max(1, Math.Min(NuclearUnitsMost, (int)Math.Floor((shoreSide.Width - 1 + NuclearUnitGap) / pitch))); count > 0 && units.Count == 0; count--)
        {
            road = banded = Row(count, FacilityRoad + 2 + band);
            if (!banded) road = Row(count, FacilityRoad + 1);
            if (!road) Row(count, 0);
        }
        foreach (double s in units) y.Put("site_reactor", s, front + unit.y * .5, 0, -1);
        double rear = front + unit.y, roadT = rear + 1, bandT = roadT + FacilityRoad + 1;

        // The shore: an intake before each unit, then the outfall where the shore runs on farther past them.
        double cape = 0;
        int outer = 1;
        var intakes = new List<double>();
        if (units.Count > 0)
        {
            outer = shoreHi - units[units.Count - 1] >= units[0] - shoreLo ? 1 : -1;
            foreach (double s in units)
            {
                double last = front - intake.y * .5 - .3;
                // Where the units stand out over the water, the intake keeps before them.
                for (double at = Math.Min(Bend(s - intake.x * .5, s + intake.x * .5) + IntakeInland, last); at > -1e4 && at <= last; at += 1)
                    if (y.Put("site_intake", s, at, 0, -1)) { intakes.Add(s); break; }
            }
        }
        double farArm = 0, nearArm = 0, reach = 0;
        if (intakes.Count > 0 && y.Has("site_breakwater"))
        {
            double a = intakes[0] - intake.x * .5 - BreakwaterClear, b = intakes[intakes.Count - 1] + intake.x * .5 + BreakwaterClear;
            farArm = outer > 0 ? b : a;
            nearArm = outer > 0 ? a : b;
            reach = BreakwaterReach;
            foreach (double s in new[] { a, (a + b) * .5, b })
                reach = Math.Min(reach, -profile[Sample(s)].sea - BreakwaterToe);
            if (!(reach >= BreakwaterLeast) || double.IsNaN(Edge(a)) || double.IsNaN(Edge(b))) reach = 0;
            else Breakwater(y, nearArm, Edge(nearArm), farArm, Edge(farArm), reach, outer);
            if (reach > 0) cape = farArm + outer * BreakwaterToe;
        }
        if (sizes.TryGetValue("site_outfall", out var mouth))
        {
            if (reach <= 0 && units.Count > 0) cape = (outer > 0 ? units[units.Count - 1] : units[0]) + outer * (intake.x * .5 + 2);
            for (double s = (outer > 0 ? shoreHi : shoreLo) - outer * mouth.x * .5; outer * (s - cape) >= mouth.x * .5; s -= outer * 2)
                if (y.Put("site_outfall", s, Bend(s - mouth.x * .5, s + mouth.x * .5) + IntakeInland, 0, -1)) break;
        }

        // The seawall follows the water's edge at its distance, and the land behind it is the plant's.
        Geometry inner = w.Land;
        if (apron && y.Has("site_seawall"))
        {
            var line = new List<Coordinate>();
            Geometry ground = w.Land.Buffer(.5);
            double lo = shoreLo, hi = shoreHi;
            int steps = Math.Max(1, (int)Math.Round((hi - lo) / SeawallStep));
            for (int i = 0; i <= steps; i++)
            {
                double s = lo + (hi - lo) * i / steps, bend = Bend(Math.Max(lo, s - SeawallStep * .5), Math.Min(hi, s + SeawallStep * .5));
                if (bend > double.MinValue) line.Add(new Coordinate(s, bend + SeawallInland));
            }
            // Laid against s, so that the wall's face is on the sea side.
            for (int i = line.Count - 1; i > 0; i--)
            {
                Coordinate a = line[i], b = line[i - 1];
                if (!ground.Covers(Nts.CreateLineString(new[] { a, b }))) continue;
                Link(y, "site_seawall", a.X, a.Y, 0, b.X, b.Y, 0, unit: true, follow: true);
                y.Take(Strip(a.X, a.Y, b.X - a.X, b.Y - a.Y, a.Distance(b), 5));
            }
            if (line.Count > 1)
            {
                double far = w.Land.EnvelopeInternal.MaxY + 1, left = y.Env.MinX - 1, right = y.Env.MaxX + 1;
                line.Add(new Coordinate(right, line[line.Count - 1].Y));
                line.Insert(0, new Coordinate(left, line[0].Y));
                line.Add(new Coordinate(right, far));
                line.Add(new Coordinate(left, far));
                line.Add(line[0].Copy());
                inner = And(w.Land, Nts.CreatePolygon(line.ToArray()).Buffer(0));
            }
        }
        else foreach (double s in units) inner = Union(inner, Rect(s - unit.x * .5, front, s + unit.x * .5, rear));
        if (Largest(inner) == null) return;

        // The gate and the roads, then the band behind the cross road.
        double gate = GateAndRoads(w, seed, Largest(inner), road ? roadT : double.NaN);
        if (banded)
        {
            foreach (double s in units)
            {
                var port = Port(y, s, front + unit.y * .5, 0, -1, UnitTransformerX, UnitTransformerY);
                SwitchBay(y, port.s, bandT, port.s, port.t, UnitWireLift, (s, front + unit.y * .5), 1);
            }
            // One of a part, as near the gate as it finds room along the band.
            void Stand(string part)
            {
                if (!sizes.TryGetValue(part, out var size)) return;
                for (int k = 0; k <= shoreSide.Width; k++)
                    foreach (int side in new[] { 1, -1 })
                        if (y.Put(part, gate + side * k, bandT + size.y * .5, 0, -1)) return;
            }
            Stand("site_office");
            Stand("site_tank");
            double lot = NuclearStallsPerUnit / 2 * LotStallWidth;
            for (int i = 0; i < units.Count; i++)
                for (int k = 0; k <= shoreSide.Width; k += 2)
                {
                    double right = gate + k, left = gate - k;
                    if (w.Bank.Covers(Rect(right - lot * .5, bandT, right + lot * .5, bandT + band)) && Parking(y, seed, right - lot * .5, bandT, right + lot * .5, bandT + band, i + 1)) break;
                    if (w.Bank.Covers(Rect(left - lot * .5, bandT, left + lot * .5, bandT + band)) && Parking(y, seed, left - lot * .5, bandT, left + lot * .5, bandT + band, i + 1)) break;
                }
        }
        if (road)
            for (double s = shoreSide.MinX + 6; s < shoreSide.MaxX; s += 26) y.Put("site_light", s, roadT + FacilityRoad + .55, 0, -1, false);

        // Armor blocks along the water's edge where nothing else stands in it.
        for (double s = shoreLo; sizes.TryGetValue("site_armor", out var armor) && s + armor.x < shoreHi; s += armor.x)
        {
            double a = Edge(s), b = Edge(s + armor.x), mid = s + armor.x * .5;
            if (double.IsNaN(a) || double.IsNaN(b) || Math.Abs(a - b) > armor.x) continue;
            if (reach > 0 && Math.Min(Math.Abs(mid - farArm), Math.Abs(mid - nearArm)) < BreakwaterToe) continue;
            if (y.Free(mid, (a + b) * .5, armor.x - 1, armor.y)) Link(y, "site_armor", s + armor.x, b, 0, s, a, 0, follow: true);
        }

        p.Fence = Outline(y.F, Largest(inner));
        y.Field = And(y.Field, And(inner, w.Land));
        y.Prepare();
        Lawn(y, seed, 3);
        // The lawn covers much of a large site, so the distant mesh draws it too.
        foreach (var surface in p.Surfaces) if (surface.Material == "site_grass") surface.FarLift = LawnFarLift;
    }

    /// <summary>
    /// The harbor that keeps waves and the outfall's warm water off the intakes. An arm runs out from the shore on either side of them. The far one,
    /// on the outfall's side (outer), goes out to reach and turns to shelter the front, leaving the mouth by the near one's head.
    /// Each run is laid with its armored face outward, which is on the left of its direction.
    /// </summary>
    static void Breakwater(FacilityYard y, double near, double nearEdge, double far, double farEdge, double reach, int outer)
    {
        if (double.IsNaN(nearEdge) || double.IsNaN(farEdge)) return;
        void Arm(double s0, double t0, double s1, double t1, bool outward)
        {
            if (outward) Link(y, "site_breakwater", s0, t0, 0, s1, t1, 0, unit: true, follow: true);
            else Link(y, "site_breakwater", s1, t1, 0, s0, t0, 0, unit: true, follow: true);
        }
        double head = near + outer * BreakwaterMouth, shortReach = reach * .7;
        Arm(far, farEdge + IntakeInland, far, -reach + BreakwaterRear, outer > 0);
        Arm(far + outer * BreakwaterFront, -reach, head, -reach, outer > 0);
        Arm(near, nearEdge + IntakeInland, near, -shortReach, outer < 0);
        y.Add("site_beacon", head, -reach, 0, -1, true);
        y.Add("site_beacon", near, -shortReach, 0, -1, true);
    }

    /// <summary>
    /// The gate on the road-facing edge and the roads of a waterside plant: the cross road at depth roadT over the land and,
    /// from the gate, a road straight along the depth to it. On an edge at the side of the site the gate stands where the cross road meets it.
    /// NaN lays no road, and the gate stands alone. Returns where along the shore the gate's road runs.
    /// </summary>
    static double GateAndRoads(Waterfront w, uint seed, Geometry inner, double roadT)
    {
        FacilityYard y = w.Y;
        Frame street = FacilityFrame(y.Plan, seed);
        Coordinate a = y.F.Local(street.World(-street.Half, 0)), b = y.F.Local(street.World(street.Half, 0)), origin = y.F.Local(street.O), inward = y.F.Local(street.O + street.V);
        double length = a.Distance(b), ns = inward.X - origin.X, nt = inward.Y - origin.Y, margin = FacilityRoad * .5 + 2, half = FacilityRoad * .5, center = roadT + half;
        bool roads = !double.IsNaN(roadT);
        Geometry land = inner.Buffer(.5);
        // Along the edge from its end, or outward from where the cross road meets an edge that runs along the depth.
        double from = margin;
        bool aside = Math.Abs(nt) < .5 && roads;
        if (aside) from = Math.Max(margin, Math.Min(length - margin, (center - a.Y) / (b.Y - a.Y) * length));
        for (double k = 0; k <= length; k += aside && k <= 0 ? 1 : 2)
            foreach (int side in aside && k > 0 ? new[] { 1, -1 } : new[] { 1 })
            {
                double d = from + side * k;
                if (d < margin - 1e-6 || d > length - margin + 1e-6) continue;
                double s = a.X + (b.X - a.X) * d / length, t = a.Y + (b.Y - a.Y) * d / length;
                // Where the road from the gate turns onto the depth of the cross road.
                double turn = aside ? s + Math.Sign(ns) * margin : s;
                if (!land.Covers(Nts.CreatePoint(new Coordinate(s + ns, t + nt)))) continue;
                Geometry road = null;
                // Clear ground inside the gate, which the lead crosses to the cross road.
                double inside = margin * .5 + half * Math.Max(Math.Abs(ns), Math.Abs(nt)) + 1;
                if (!y.Free(s + ns * inside, t + nt * inside, FacilityRoad, FacilityRoad)) continue;
                if (roads)
                {
                    Geometry lead = Rect(turn - half, Math.Min(t, center - half), turn + half, Math.Max(t, center + half));
                    if (aside) lead = Union(lead, Rect(Math.Min(s, turn) - half, t - half, Math.Max(s, turn) + half, t + half));
                    // The lead may not run through a unit or off the plant's ground.
                    double near = aside ? t : t + nt * inside, t0 = Math.Min(near, center) - half, t1 = Math.Max(near, center) + half;
                    if (!land.Covers(And(lead, w.Site)) || !y.Free(turn, (t0 + t1) * .5, FacilityRoad, t1 - t0)) continue;
                    var extent = inner.EnvelopeInternal;
                    road = Union(lead, Rect(extent.MinX, roadT, extent.MaxX, roadT + FacilityRoad)).Buffer(half, Round()).Buffer(-half, Round());
                    road = And(road, Union(inner.Buffer(-1), And(w.Site, Strip(s, t, ns, nt, margin, FacilityRoad))));
                }
                if (road != null)
                {
                    Emit(y.Plan, y.F, road, "site_asphalt", .014f);
                    y.Take(road);
                }
                double gs = s + ns * FacilityFenceInset, gt = t + nt * FacilityFenceInset;
                y.Plan.Gate = y.F.World(gs, gt);
                y.Add("gate", gs, gt, -ns, -nt, true);
                return turn;
            }
        return (a.X + b.X) * .5;
    }

    /// <summary>A polygon's outer ring in the plan's coordinates, counterclockwise and without its smallest bends, for a fence to follow.</summary>
    static Vector2[] Outline(Frame f, Polygon polygon)
    {
        Polygon simple = Largest(DouglasPeuckerSimplifier.Simplify(polygon, .4)) ?? polygon;
        Coordinate[] ring = simple.ExteriorRing.Coordinates;
        Vector2[] outline = ToWorld(f, ring);
        if (Area(ring) < 0) Array.Reverse(outline);
        return outline;
    }
}
