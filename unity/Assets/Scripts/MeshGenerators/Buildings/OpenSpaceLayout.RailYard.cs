using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.OverlayNG;
using UnityEngine;

/// <summary>
/// The ground of a railway depot around its tracks (<see cref="RailYardLayout"/>): the track bed, and what stands on the land the tracks
/// leave free. That land is mostly the two corners beside the throat, where the tracks draw together. The office takes the first place
/// from the road that a driveway reaches, with a gate, asphalt, and cars beside it; stacked rails and wheels take the largest place left;
/// a site with more land than its tracks need gets a larger parking lot and lawn, as other works do.
/// Parts missing from the model folder are skipped.
/// </summary>
public static partial class OpenSpaceLayout
{
    internal static readonly string[] RailYardParts = { "gate", "site_ballast", "site_asphalt", "site_gravel", "site_marking", "site_stop",
        "site_floodlight", "site_grass" };
    internal static readonly string[] RailYardSeries = { "site_office", "site_car", "site_clutter", "site_tree", "site_shrub" };

    const double RailBed = 2.5;             // Half width of the bed under one track (m), as the bed of a path's single track.
    const float RailBedTop = .2f;           // Height of the bed (m), as a surface track's bed lies over the terrain.
    const double RailYardClear = 3.1;       // From a track center to anything beside the track, clear of the overhead posts (m).
    const double RailYardLightLine = 2.95;  // From the outermost track center to the floodlights (m).
    const double RailYardLightStep = 30.0;  // Between floodlights, which alternate between the yard's sides (m).
    const double RailYardStackMost = 30.0;  // Longest side of the ground stacked with materials (m).
    const float RailYardStacks = .85f;      // Share of that ground's cells that hold a stack.
    const float RailYardCarParked = .75f;
    const double RailYardDrive = 6.0;       // Width of the driveway beside the office (m).
    const double RailYardOfficeGap = .8;    // Between the office's side wall and the driveway (m).
    const double RailYardCourt = 5.5;       // Depth of a forecourt before the office (m).
    const double RailYardSetback = 8.0;     // Farthest the office stands back from the fence (m).

    /// <summary>site starts with the road-facing edge. leadOpening is the radius of the fence opening the lead track leaves through.</summary>
    internal static Plan RailYard(Vector2[] site, RailYardLayout yard, float leadOpening, float visualVariant2, IReadOnlyDictionary<string, Vector2> sizes)
    {
        var plan = new Plan { Polygon = site, Lights = new List<(RoadLightBatch.Kind, Vector2, float)>() };
        if (site == null || site.Length < 3) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2) * 1000000f);
        plan.TrackGate = (LeadOpening(site, yard), leadOpening);
        var y = OpenYard(plan, seed, sizes, roads: false);
        if (y == null) return plan;
        y.CarsFollowUse = true;

        var lines = new List<Geometry>();
        foreach (Vector2[] axis in yard.LocalAxes())
        {
            var line = new Coordinate[axis.Length];
            for (int i = 0; i < line.Length; i++) line[i] = y.F.Local(axis[i]);
            lines.Add(Nts.CreateLineString(line));
        }
        Geometry tracks = Nts.BuildGeometry(lines);
        // Closing fills the slivers between tracks that run together.
        if (y.Has("site_ballast"))
            Emit(plan, y.F, And(tracks.Buffer(RailBed + 1.6).Buffer(-1.6), y.Site), "site_ballast", RailBedTop, "site_ballast");

        Geometry keep = tracks.Buffer(RailYardClear);
        Geometry Ring(Vector2[] rect) => Poly(Array.ConvertAll(rect, p => y.F.Local(p)));
        if (yard.Shed is RailYardLayout.ShedPlan shed) keep = Union(keep, Ring(yard.LocalRect(shed.Start - .5f, shed.Low - 1f, shed.End + 1f, shed.High + 1f)));
        y.Field = Minus(y.Field, keep);
        y.Prepare();

        RailYardLights(y, yard);
        RailYardOffice(y, yard, seed);
        RailYardMaterials(y, yard, seed);
        Lawn(y, seed, 3);
        return plan;
    }

    static Geometry Poly(Coordinate[] corners)
    {
        var ring = new Coordinate[corners.Length + 1];
        Array.Copy(corners, ring, corners.Length);
        ring[corners.Length] = corners[0].Copy();
        return Nts.CreatePolygon(ring);
    }

    /// <summary>First site-boundary crossing of the lead extending from the terminal along the track direction.</summary>
    static Vector2 LeadOpening(Vector2[] site, RailYardLayout yard)
    {
        Vector2 terminal = (yard.LeadEnds[0].end + yard.LeadEnds[1].end) * .5f, node = yard.ToLocal(terminal);
        float nearest = float.MaxValue;
        for (int i = 0; i < site.Length; i++)
        {
            Vector2 a = site[i], edge = site[(i + 1) % site.Length] - a;
            float denominator = Cross(yard.U, edge);
            if (Mathf.Abs(denominator) < .00001f) continue;
            float t = Cross(a - node, edge) / denominator, u = Cross(a - node, yard.U) / denominator;
            if (t >= -.01f && u >= 0f && u <= 1f) nearest = Mathf.Min(nearest, Mathf.Max(0f, t));
        }
        return nearest < float.MaxValue ? node + yard.U * nearest : node;
    }

    /// <summary>Floodlights along both sides of the parallel tracks, by turns, facing the yard. They stand between the tracks and the fence.</summary>
    static void RailYardLights(FacilityYard y, RailYardLayout yard)
    {
        if (!y.Has("site_floodlight") || yard.Rows.Count == 0) return;
        RailYardLayout.TrackRow low = yard.Rows[0], high = yard.Rows[yard.Rows.Count - 1];
        float from = Mathf.Min(low.StraightStart, high.StraightStart), to = Mathf.Max(low.StraightEnd, high.StraightEnd);
        int side = 0;
        for (float u = from + (float)RailYardLightStep * .65f; u < to; u += (float)RailYardLightStep, side++)
        {
            RailYardLayout.TrackRow row = side % 2 == 0 ? low : high;
            int outward = side % 2 == 0 ? -1 : 1;
            if (u < row.StraightStart || u > row.StraightEnd || (row.InShed && u < yard.Shed.Value.End + 2f)) continue;
            Coordinate at = y.F.Local(yard.ToLocal(new Vector2(u, row.V + outward * (float)RailYardLightLine)));
            Geometry foot = Rect(at.X - .4, at.Y - .4, at.X + .4, at.Y + .4);
            if (!y.Site.Covers(foot)) continue;
            Vector2 facing = yard.V * -outward;
            y.Add("site_floodlight", at.X, at.Y, Vector2.Dot(facing, y.F.U), Vector2.Dot(facing, y.F.V), false);
            y.Take(foot);
        }
    }

    /// <summary>
    /// The largest office (site_office1 first) that finds room by the road, as near the terminal as it goes: with a driveway beside it,
    /// or behind a forecourt where the land is narrow. Then the gate, the asphalt, and the cars.
    /// </summary>
    static void RailYardOffice(FacilityYard y, RailYardLayout yard, uint seed)
    {
        Coordinate terminal = y.F.Local(yard.ToLocal(yard.LeadEnds[0].end));
        for (int n = 1; y.Sizes.TryGetValue("site_office" + n, out var office); n++)
            foreach (bool court in new[] { false, true })
                for (double t = y.Env.MinY; t < y.Env.MinY + RailYardSetback; t += 1)
                {
                    double depth = office.y + (court ? RailYardCourt : 0), width = court ? Math.Max(office.x, RailYardDrive) : office.x + RailYardOfficeGap + RailYardDrive;
                    double nearest = double.MaxValue, near = 0, away = 0;
                    foreach (var (lo, hi) in y.Stretches(y.Env.MinY, t - y.Env.MinY + depth))
                    {
                        if (hi - lo < width) continue;
                        bool left = terminal.X < (lo + hi) * .5;
                        double end = left ? lo : hi, distance = Math.Abs(end - terminal.X);
                        if (distance < nearest) { nearest = distance; near = end; away = left ? 1 : -1; }
                    }
                    if (nearest == double.MaxValue) continue;
                    double officeS = near + away * office.x * .5, officeT = t + depth - office.y * .5;
                    double gateS = court ? officeS : near + away * (office.x + RailYardOfficeGap + RailYardDrive * .5);
                    if (!y.Put("site_office" + n, officeS, officeT, 0, -1)) continue;
                    RailYardForecourt(y, seed, officeS - office.x * .5, officeS + office.x * .5, officeT - office.y * .5, officeT + office.y * .5, gateS, away, court);
                    return;
                }
    }

    /// <summary>
    /// The gate at gateS and the asphalt around the office (s0..s1, t0..t1). Cars stand in a parking lot beyond the driveway where one fits,
    /// otherwise nose-in at the end of the driveway beside the office.
    /// </summary>
    static void RailYardForecourt(FacilityYard y, uint seed, double s0, double s1, double t0, double t1, double gateS, double away, bool court)
    {
        double front = y.F.FrontAt(gateS), half = RailYardDrive * .5, lot = gateS + away * (court ? Math.Max((s1 - s0) * .5, half) : half);
        y.Plan.Gate = y.F.World(gateS, front + FacilityFenceInset);
        y.Add("gate", gateS, front + FacilityFenceInset, 0, -1, true);

        bool parked = false;
        foreach (double depth in new[] { 2 * LotStallDepth + LotAisle, LotStallDepth + LotAisle })
            for (int stalls = 12; !parked && stalls >= 3; stalls--)
            {
                double end = lot + away * stalls * LotStallWidth;
                parked = Parking(y, seed, Math.Min(lot, end), y.Env.MinY, Math.Max(lot, end), y.Env.MinY + depth, 1);
            }
        if (!parked && !court && t1 - y.Env.MinY > LotStallDepth)
            for (int i = 0; i < 2; i++)
            {
                double s = gateS + (i - .5) * LotStallWidth;
                foreach (double line in i == 0 ? new[] { s - LotStallWidth * .5, s + LotStallWidth * .5 } : new[] { s + LotStallWidth * .5 })
                    Emit(y.Plan, y.F, Strip(line, t1 - LotStallDepth, 0, 1, LotStallDepth, .1), "site_marking", .022f);
                y.Add("site_stop", s, t1 - .7, 0, -1, false);
                y.Car(LotPick(y, "site_car", seed, 60002 + i * 4), s, t1 - LotStallDepth * .5 - .25, 0, 1, RailYardCarParked, Rand(seed, 60000 + i * 4));
            }

        Geometry apron = Rect(Math.Min(gateS - half, s0), -.5, Math.Max(gateS + half, s1), t1 + .5);
        Geometry inside = Union(y.Site.Buffer(-.4, Mitre()), And(y.Site, Rect(gateS - half, -1, gateS + half, y.Env.MinY + 1)));
        Emit(y.Plan, y.F, And(And(apron, inside), y.Field.Buffer(.8, Mitre())), "site_asphalt", .012f);
        y.Take(apron);
    }

    /// <summary>Rails, sleepers, and wheels stacked over the largest open ground left, on gravel.</summary>
    static void RailYardMaterials(FacilityYard y, RailYardLayout yard, uint seed)
    {
        if (!y.Has("site_gravel")) return;
        Polygon open = Largest(And(y.Open().Buffer(-1.2, Mitre()).Buffer(1.2, Mitre()), y.Field));
        if (open == null || open.Area < 25) return;
        double half = RailYardStackMost * .5;
        // On a wide site, by the terminal rather than out in the open.
        Geometry room = open.Buffer(-half);
        Coordinate terminal = y.F.Local(yard.ToLocal(yard.LeadEnds[0].end));
        Coordinate middle = room.IsEmpty ? open.InteriorPoint.Coordinate : NetTopologySuite.Operation.Distance.DistanceOp.NearestPoints(room, Nts.CreatePoint(terminal))[0];
        Polygon ground = Largest(And(open, Rect(middle.X - half, middle.Y - half, middle.X + half, middle.Y + half)));
        if (ground == null) return;
        Emit(y.Plan, y.F, ground, "site_gravel", .012f);
        y.Scatter(ground, 4.5, seed, 5, y.Series("site_clutter", RailYardStacks));
        y.Take(ground);
    }
}
