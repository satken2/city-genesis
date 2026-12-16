using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using UnityEngine;

/// <summary>
/// Placement plans for the water sources: the waterside intake and the well field. Both read as the water's way from its
/// source to the main that leaves the site, joined by ground pipes (site_pipe) laid the way a works' roads are: a trunk with
/// a branch to each row of units, a valve (site_valve) where pipes meet.
/// Where a unit's port is (an outlet's offset and height) is how the part is authored; those dimensions are the constants
/// below. Parts missing from the model folder are skipped.
/// </summary>
public static partial class OpenSpaceLayout
{
    public static bool IsWaterSourceModel(int modelType) => modelType == Constants.MODEL_WATER_INTAKE || modelType == Constants.MODEL_WELL_FIELD;

    /// <summary>The shore a waterside site lies on, in the plan's coordinates.</summary>
    public sealed class Shore
    {
        public Vector2 A, B;      // Ends of the water's edge across the site. The water is on the left of A→B.
        public Vector2[][] Land;  // Outlines of the site's land.
    }

    const int IntakeTrainsMost = 12;         // Most intake towers of one site.
    const double IntakeTrainGap = 6.0;       // Between neighboring pump stations along the shore (m).
    const double IntakeBank = 1.0;           // From the water's edge to the pump station (m).
    const double IntakeReach = 8.0;          // How far out from the water's edge a tower stands where the site reaches that far (m).
    const double IntakeBridgeLeast = 2.0, IntakeBridgeMost = 18.0;  // Shortest and longest bridge from a tower to its pump station (m).
    const double IntakeSearch = 14.0;        // How far inland of the water's edge a pump station is looked for a place (m).
    const float TowerDeckLift = 2.6f;        // site_tower: height of its deck above the water, where the bridge lands on the rear face (m).
    const float PumpDeckLift = .5f;          // site_pump of an intake: height of its slab, where the bridge lands on the front edge (m).
    const double IntakeHeaderGap = 2.5;      // From the rear of the pump stations to the pipe that joins their outlets (m).
    const double IntakeMainEnd = 2.0;        // From the site's inland edge to where the main goes underground (m).

    /// <summary>
    /// Waterside intake, laid out from the water's edge instead of the road. The shore's line across the site is the frontage
    /// (s along it, t inland). An intake train stands across it: a tower in the water, a footbridge from its deck to the pump
    /// station on the bank, whose pumps face the water. Trains repeat along the shore, as many as the water's edge holds; each
    /// finds the bank at its own place, so they follow a shore that bends. The stations' outlets (rear edge, center) join one
    /// pipe behind them, and a main runs inland from it to the far side of the site, where it goes underground (site_riser).
    /// The tower keeps inside the site: where the site holds little water it stands at the water's edge. A site with no room
    /// for a pump station gets the tower alone. Without a shore (an exhibit on dry land) the water is taken to lie behind the
    /// site, opposite the road-facing edge. The site keeps its terrain, and heights are read at the water's surface.
    /// </summary>
    static void WaterIntake(Plan p, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights, Shore shore)
    {
        p.Bare = true;
        p.Waterside = true;
        if (sizes == null || !sizes.TryGetValue("site_tower", out var tower)) return;
        Vector2 a, b;
        if (shore != null) { a = shore.A; b = shore.B; }
        else
        {
            Vector2 front = (p.Polygon[1] - p.Polygon[0]).normalized, inward = new Vector2(-front.y, front.x), mid = (p.Polygon[0] + p.Polygon[1]) * .5f;
            float depth = 0f;
            foreach (Vector2 point in p.Polygon) depth = Mathf.Max(depth, Vector2.Dot(point - mid, inward));
            a = mid + inward * depth - front;
            b = mid + inward * depth + front;
        }
        Vector2 u = (a - b).normalized;
        if (u.sqrMagnitude < .5f) return;
        var f = new Frame { O = (a + b) * .5f, U = u, V = new Vector2(-u.y, u.x) };
        Geometry site = LocalSite(p, f);
        if (site == null || site.Area < 12) return;
        Geometry land = site;
        if (shore != null)
        {
            var outlines = new List<Geometry>();
            foreach (Vector2[] ring in shore.Land)
            {
                var coords = new double[ring.Length * 2];
                for (int i = 0; i < ring.Length; i++) { Coordinate c = f.Local(ring[i]); coords[2 * i] = c.X; coords[2 * i + 1] = c.Y; }
                outlines.Add(Poly(coords).Buffer(0));
            }
            land = outlines.Count > 0 ? And(site, NetTopologySuite.Operation.Union.UnaryUnionOp.Union(outlines)) : Nts.CreatePolygon();
        }
        var y = new FacilityYard { Plan = p, F = f, Sizes = sizes, Heights = heights, Site = site, Env = site.EnvelopeInternal, Field = site.Buffer(-.3) };
        y.Prepare();
        IPreparedGeometry bank = PreparedGeometryFactory.Prepare(land.Buffer(-.3));
        bool station = sizes.TryGetValue("site_pump", out var pump);
        double half = Vector2.Distance(a, b) * .5, width = station ? pump.x : tower.x;
        int count = Math.Max(1, Math.Min(IntakeTrainsMost, (int)Math.Floor((2 * half + IntakeTrainGap) / (width + IntakeTrainGap))));
        var outlets = new List<(double s, double t)>();
        bool any = false;
        for (int i = 0; i < count; i++)
        {
            double s = -half + (i + .5) * (2 * half / count);
            // The site and its land along this train's line: the water's edge is where the land begins.
            if (!Longest(site, s, out double siteFrom, out _)) continue;
            double edge = Longest(land, s, out double landFrom, out _) ? landFrom : siteFrom;
            double rear = Math.Max(edge - IntakeReach, siteFrom + .5 + tower.y), towerT = rear - tower.y * .5;
            if (!y.Fits("site_tower", s, towerT, 0, -1)) continue;
            if (station)
                for (double t = Math.Max(edge + IntakeBank, rear + IntakeBridgeLeast); t <= edge + IntakeSearch && t - rear <= IntakeBridgeMost; t += .5)
                {
                    if (!bank.Covers(Rect(s - pump.x * .5, t, s + pump.x * .5, t + pump.y)) || !y.Put("site_pump", s, t + pump.y * .5, 0, -1)) continue;
                    y.Put("site_tower", s, towerT, 0, -1);
                    Link(y, "site_bridge", s, rear - .2, TowerDeckLift, s, t + .2, PumpDeckLift, (s, towerT), (s, t + pump.y * .5));
                    outlets.Add((s, t + pump.y));
                    any = true;
                    break;
                }
        }
        if (!any)
        {
            // No room for a pump station: the tower alone, at the water's edge on the shore's middle line or wherever the site holds it.
            bool on = Longest(site, 0, out double from, out _);
            double edge = on && Longest(land, 0, out double landFrom, out _) ? landFrom : from;
            Coordinate inside = site.InteriorPoint.Coordinate;
            if (!on || !y.Put("site_tower", 0, Math.Max(edge - IntakeReach, from + .5 + tower.y) - tower.y * .5, 0, -1))
                y.Add("site_tower", inside.X, inside.Y, 0, -1, true);
            return;
        }
        double headerT = double.MinValue, mainS = outlets[0].s;
        foreach (var outlet in outlets)
        {
            headerT = Math.Max(headerT, outlet.t + IntakeHeaderGap);
            if (Math.Abs(outlet.s) < Math.Abs(mainS)) mainS = outlet.s;
        }
        foreach (var outlet in outlets)
        {
            Run(y, "site_pipe", outlet.s, outlet.t, outlet.s, headerT);
            if (outlets.Count > 1) y.Add("site_valve", outlet.s, headerT, 1, 0, false);
        }
        if (outlets.Count > 1) Run(y, "site_pipe", outlets[0].s, headerT, outlets[outlets.Count - 1].s, headerT);
        // The main leaves the header where the middle train meets it, so the junction needs no tee of its own.
        double end = Longest(site, mainS, out _, out double siteTo) ? siteTo - IntakeMainEnd : headerT;
        if (end > headerT + 1) Run(y, "site_pipe", mainS, headerT, mainS, end);
        double riserT = Math.Max(end, headerT) + (sizes.TryGetValue("site_riser", out var riser) ? riser.y * .5 : 0);
        if (site.Covers(Nts.CreatePoint(new Coordinate(mainS, riserT)))) y.Add("site_riser", mainS, riserT, 0, 1, false);
    }

    /// <summary>
    /// The longest stretch of a region along the line at s (from..to in t). False where the line misses the region.
    /// </summary>
    static bool Longest(Geometry region, double s, out double from, out double to)
    {
        from = to = 0;
        var e = region.EnvelopeInternal;
        if (region.IsEmpty || s < e.MinX || s > e.MaxX) return false;
        Geometry cut = region.Intersection(Nts.CreateLineString(new[] { new Coordinate(s, e.MinY - 1), new Coordinate(s, e.MaxY + 1) }));
        double best = 0;
        for (int i = 0; i < cut.NumGeometries; i++)
        {
            var piece = cut.GetGeometryN(i).EnvelopeInternal;
            if (piece.IsNull || piece.Height <= best) continue;
            best = piece.Height; from = piece.MinY; to = piece.MaxY;
        }
        return best > 0;
    }

    const int WellsMost = 16;                // Wells a field is laid out for: a larger field spreads them wider apart.
    const double WellGap = 4.0;              // Least clear run between neighboring wells (m).
    const double WellTrunk = 2.4;            // Strip beside the spine road (or the site's side) kept for the trunk pipe (m).
    const double WellUnitGap = 2.0;          // Between the pump house, the tank, and the control panel (m).
    const double WellPortY = 1.2;            // site_well: its outlet, from the origin toward the front, where the row's header passes (m).
    const double TankNozzle = .3;            // site_tank of a well field: how far inside its extent the inlet nozzle's flange is, on the model's -X (m).

    static void WellField(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights)
    {
        // A site too narrow for the pump house and the tank beside the spine road goes without service roads.
        foreach (bool roads in new[] { true, false })
        {
            var y = OpenYard(p, seed, sizes, false, double.NaN, roads);
            if (y == null) return;
            y.Heights = heights;
            if (Wells(y, seed) || !y.Roads) { y.Close(); return; }
            p.Props.Clear(); p.Surfaces.Clear(); p.Spans.Clear();
        }
    }

    /// <summary>
    /// Well field. Behind the gate stand the pump house, the tank, and the control panel in a row on one center line, the pump
    /// house piped to the tank's inlet; the main leaves underground from the tank's far side (part of site_tank). A panel
    /// with no room at the row's end stands behind the pump house. Wells stand
    /// in rows behind them, spread evenly over the rest of the site: the field is laid out for WellsMost wells, so a larger
    /// site sets them wider apart rather than adding more. A header pipe passes each row at the wells' outlets, and the trunk
    /// pipe beside the spine road (the site's side where it has no roads) collects the headers and turns in to the pump house.
    /// Lawn covers the ground between the wells. False where the pump house, the tank, or every well found no room.
    /// </summary>
    static bool Wells(FacilityYard y, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_well", out var well)) return false;
        double start = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX, trunkS = start + WellTrunk * .5, front = WorksFront(y);
        bool piped = y.Has("site_pipe");
        if (piped)
        {
            start += WellTrunk;
            y.Field = Minus(y.Field, Rect(y.Env.MinX - 1, y.Env.MinY - 1, start, y.Env.MaxY + 1));
            y.Prepare();
        }
        // The front row shares one center line, so the pipes between its units run straight.
        string[] row = { "site_pump", "site_tank", "site_panel" };
        double depth = 0, cursor = start;
        foreach (string part in row) if (y.Sizes.TryGetValue(part, out var size)) depth = Math.Max(depth, size.y);
        double rowT = front + depth * .5, houseEnd = double.NaN;
        bool house = false, tank = false;
        int right = UnitRight(y);
        foreach (string part in row)
        {
            if (!y.Sizes.TryGetValue(part, out var size)) continue;
            // The tank turns its inlet (model -X) to the pump house.
            int face = part == "site_tank" && right < 0 ? 1 : -1;
            if (!y.Put(part, cursor + size.x * .5, rowT, 0, face))
            {
                if (part == "site_panel" && house) y.Put(part, start + size.x * .5, front + depth + size.y * .5 + .2, 0, 1);
                continue;
            }
            if (part == "site_pump")
            {
                house = true;
                houseEnd = cursor + size.x;
                if (piped) Run(y, "site_pipe", trunkS, rowT, cursor, rowT);
            }
            if (part == "site_tank")
            {
                tank = true;
                if (piped && house) Run(y, "site_pipe", houseEnd, rowT, cursor + TankNozzle, rowT);
            }
            cursor += size.x + WellUnitGap;
        }
        double t = front + (depth > 0 ? depth + WellGap : 0), room = (y.Env.MaxX - start) * (y.Env.MaxY - t);
        double pitch = Math.Max(Math.Max(well.x, well.y) + WellGap, Math.Sqrt(Math.Max(room, 0) / WellsMost));
        var headers = new List<double>();
        var placed = new List<Coordinate>();
        for (; y.Row(t, "site_well", 0, pitch, placed) > 0; t += pitch)
        {
            double headerT = t + well.y * .5 - WellPortY, far = double.MinValue;
            foreach (var c in placed) far = Math.Max(far, c.X);
            placed.Clear();
            headers.Add(headerT);
            if (!piped) continue;
            Run(y, "site_pipe", trunkS, headerT, far, headerT);
            y.Add("site_valve", trunkS, headerT, 1, 0, false);
        }
        if (headers.Count > 0 && piped)
        {
            Run(y, "site_pipe", trunkS, house ? rowT : headers[0], trunkS, headers[headers.Count - 1]);
            if (house) y.Add("site_valve", trunkS, rowT, 0, 1, false);
            y.SpineTo(headers[headers.Count - 1] + 2);
        }
        Lawn(y, seed, 3);
        return house && tank && headers.Count > 0;
    }
}
