using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Buffer;
using UnityEngine;

/// <summary>
/// Placement plan for farms (grain fields, vegetable fields, ranches). All follow one rule, and the parts in the selected model
/// folder decide what a farm has:
/// - Houses (site_house1, 2, …: greenhouses, cattle barns, authored largest first) stand in rows from the street inward, gables to
///   the street. Each slot takes the largest house that fits, so a small or irregular site still gets the smaller ones.
/// - The ground the houses stand on is the working yard (site_yard), with a strip before the first row where machines
///   (site_machine1…) and clutter (site_clutter1…) stand.
/// - The crop (site_crop) covers all the ground left, cut to the site's shape. The part is a sample block: its top material
///   covers the crop, its height is the crop's height, and its width (X) is the row pitch. site_crop_side is the material of
///   the crop's edge. At close-up the ears part (site_ears) stands along the rows and around the crop's edge.
/// - Animals (site_animal1…) graze in herds and bales (site_bale1…) lie over the open ground, off a standing crop.
/// - With a gate part the site is fenced, with the gate at the middle of the road-facing edge and a shelter (site_shed) beside it.
/// The site keeps its terrain: nothing is paved, and the pasture is the terrain itself.
/// Built in local coordinates relative to the road-facing edge (s along the edge, t inward), mirrored left/right by the seed.
/// </summary>
public static partial class OpenSpaceLayout
{
    const double FarmYardDepth = 9.0;    // Working strip between the street and the first row of houses (m).
    const double FarmAisle = 3.0;        // Between rows of houses (m).
    const double FarmHouseGap = .25;     // Gap between houses in a row, as a share of the house's width.
    const double FarmCropMargin = .4;    // Bare strip between the site edge and the crop (m).
    const double FarmFlushCrop = .15;    // A crop lower than this (stubble) lies flush on the ground without an edge (m).
    const double FarmEarRun = 24000;     // Most total length of ear rows at close-up (m). A larger crop stands only every n-th row.
    const double FarmHerdPitch = 30;     // One herd per square of this side of open ground (m).
    const double FarmHerdReach = 6;      // Animals of a herd graze within this far of its middle (m).
    const double FarmBalePitch = 14;     // One draw of a bale per square of this side (m).

    /// <summary>
    /// Whether a model type's exterior folders are different sites rather than looks of one (a farm's standing crop, cut crop,
    /// greenhouses, pasture), so a site takes the parts of its own folder alone.
    /// </summary>
    public static bool OwnFolderParts(int modelType) => modelType == Constants.MODEL_FARM;

    static void Farm(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights)
    {
        p.Bare = true;
        var y = OpenYard(p, seed, sizes, roads: false);
        if (y == null) return;
        var mitre = new BufferParameters { JoinStyle = JoinStyle.Mitre };
        Envelope whole = y.Site.EnvelopeInternal;

        if (y.Has("gate"))
        {
            p.Gate = y.F.World(0, FacilityFenceInset);
            y.Add("gate", 0, FacilityFenceInset, 0, -1, true);
            // The way in from the gate stays clear.
            y.Take(Rect(-FacilityGateWidth * .5, whole.MinY - 1, FacilityGateWidth * .5, y.Env.MinY + FarmYardDepth));
            y.ListRow(y.Env.MinY + 1, 2, new[] { ("site_shed", Face.Street) });
        }

        // Houses, and the yard they stand on.
        var houses = ParkSeries(sizes, "site_house");
        var machines = y.Series("site_machine", .45f);
        var clutter = y.Series("site_clutter", .35f);
        double yardEnd = 0;
        if (houses.Count > 0)
        {
            double first = y.Env.MinY + (machines.Count + clutter.Count > 0 ? FarmYardDepth : 0), t = first, reach = 0;
            while (t < y.Env.MaxY)
            {
                double depth = FarmRow(y, houses, t);
                if (depth > 0) reach = t + depth;
                t += depth > 0 ? depth + FarmAisle : 2;
            }
            yardEnd = reach > 0 ? reach + FarmAisle : first;
            if (yardEnd > whole.MinY)
            {
                Geometry yard = And(y.Site, Rect(whole.MinX - 1, whole.MinY - 1, whole.MaxX + 1, yardEnd));
                Emit(p, y.F, yard, "site_yard", .012f);
                var front = new List<(string part, float share)>(machines);
                front.AddRange(clutter);
                y.Scatter(And(y.Field, Rect(whole.MinX - 1, whole.MinY - 1, whole.MaxX + 1, first)), 8, seed, 1, front);
            }
        }
        Geometry yardArea = yardEnd > whole.MinY ? Rect(whole.MinX - 1, whole.MinY - 1, whole.MaxX + 1, yardEnd) : null;

        // The crop over the ground left.
        Geometry standing = null;
        if (y.Has("site_crop"))
        {
            Geometry crop = Minus(y.Site.Buffer(-FarmCropMargin, mitre), Minus(y.Field, y.Open()));
            if (yardArea != null) crop = Minus(crop, yardArea);
            float height = heights != null && heights.TryGetValue("site_crop", out float h) ? h : 0f;
            bool raised = height >= FarmFlushCrop;
            // Rows run the longer way of the site.
            bool inward = y.Env.Height >= y.Env.Width;
            int before = p.Surfaces.Count;
            Emit(p, y.F, crop, "site_crop", raised ? height : .02f, raised && y.Has("site_crop_side") ? "site_crop_side" : null);
            for (int i = before; i < p.Surfaces.Count; i++)
            {
                p.Surfaces[i].Rows = inward ? y.F.Dir(0, 1) : y.F.Dir(1, 0);
                p.Surfaces[i].RowOrigin = y.F.O;
            }
            if (y.Has("site_ears")) FarmEars(p, y.F, crop, inward, sizes["site_crop"].x);
            if (raised) standing = crop;
        }

        // Herds and bales over the open ground.
        if (!y.Has("site_animal1") && !y.Has("site_bale1")) return;
        Geometry loose = y.Open();
        if (yardArea != null) loose = Minus(loose, yardArea);
        if (standing != null) loose = Minus(loose, standing);
        int looseFrom = p.Props.Count;
        FarmHerds(y, loose, seed);
        y.Scatter(loose, FarmBalePitch, seed, 4, y.Series("site_bale", .5f));
        // A large pasture holds thousands of animals; a click passes through them to the site's own surface.
        for (int i = looseFrom; i < p.Props.Count; i++) p.Props[i].NoCollider = true;
    }

    /// <summary>
    /// One row of houses across the site at depth t, left to right: each slot takes the first (largest) house that fits there.
    /// Returns the depth of the deepest house placed (0 when none fit).
    /// </summary>
    static double FarmRow(FacilityYard y, List<string> houses, double t)
    {
        double depth = 0;
        for (double s = y.Env.MinX; s < y.Env.MaxX;)
        {
            double step = 1;
            foreach (string house in houses)
            {
                Vector2 size = y.Sizes[house];
                if (!y.Put(house, s + size.x * .5, t + size.y * .5, 0, -1)) continue;
                step = size.x * (1 + FarmHouseGap);
                depth = Math.Max(depth, size.y);
                break;
            }
            s += step;
        }
        return depth;
    }

    /// <summary>
    /// Rows the ears stand along at close-up: the crop's rows (centered in each pitch from the frame's origin, as the top's UVs
    /// place them) and the crop's edge, which hides the edge's flat side.
    /// </summary>
    static void FarmEars(Plan p, Frame f, Geometry crop, bool inward, double pitch)
    {
        Geometry inner = crop.Buffer(-.05);
        if (inner.IsEmpty || pitch < .1) return;
        Envelope e = inner.EnvelopeInternal;
        int stride = Math.Max(1, (int)Math.Ceiling(inner.Area / pitch / FarmEarRun));
        double lo = inward ? e.MinX : e.MinY, hi = inward ? e.MaxX : e.MaxY;
        var lines = new List<LineString>();
        for (long k = (long)Math.Floor(lo / pitch); (k + .5) * pitch < hi; k++)
        {
            double c = (k + .5) * pitch;
            if (c <= lo || ((k % stride) + stride) % stride != 0) continue;
            lines.Add(Nts.CreateLineString(inward
                ? new[] { new Coordinate(c, e.MinY - 1), new Coordinate(c, e.MaxY + 1) }
                : new[] { new Coordinate(e.MinX - 1, c), new Coordinate(e.MaxX + 1, c) }));
        }
        void Run(Coordinate[] line)
        {
            for (int i = 0; i + 1 < line.Length; i++)
                p.Ears.Add((f.World(line[i].X, line[i].Y), f.World(line[i + 1].X, line[i + 1].Y)));
        }
        void Collect(Geometry g)
        {
            if (g is LineString line) { if (line.Length > .5) Run(line.Coordinates); }
            else if (g is GeometryCollection group)
                for (int i = 0; i < group.NumGeometries; i++) Collect(group.GetGeometryN(i));
        }
        if (lines.Count > 0) Collect(And(inner, Nts.CreateMultiLineString(lines.ToArray())));
        foreach (var poly in Polygons(inner))
        {
            Run(poly.ExteriorRing.Coordinates);
            for (int i = 0; i < poly.NumInteriorRings; i++) Run(poly.GetInteriorRingN(i).Coordinates);
        }
    }

    /// <summary>
    /// Herds over a region: one per FarmHerdPitch square, of two to five animals turned any way within FarmHerdReach of the
    /// herd's middle. The middle and each animal are drawn again a few times where they miss the region or touch something
    /// placed, so a small or narrow pasture still gets its herd.
    /// </summary>
    static void FarmHerds(FacilityYard y, Geometry region, uint seed)
    {
        var animals = ParkSeries(y.Sizes, "site_animal");
        if (animals.Count == 0 || region == null || region.IsEmpty) return;
        var inside = NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(region);
        Envelope e = region.EnvelopeInternal;
        const int tries = 4;
        int cell = 3 * 100003;
        for (double t = e.MinY; t < e.MaxY; t += FarmHerdPitch)
            for (double s = e.MinX; s < e.MaxX; s += FarmHerdPitch, cell += 128)
            {
                double hs = 0, ht = 0;
                bool found = false;
                for (int k = 0; k < tries && !found; k++)
                {
                    hs = s + Rand(seed, cell + 2 * k) * FarmHerdPitch;
                    ht = t + Rand(seed, cell + 2 * k + 1) * FarmHerdPitch;
                    found = inside.Covers(Nts.CreatePoint(new Coordinate(hs, ht)));
                }
                if (!found) continue;
                int count = 2 + (int)(Rand(seed, cell + 8) * 4);
                for (int i = 0; i < count; i++)
                    for (int k = 0; k < tries; k++)
                    {
                        int draw = cell + 9 + (i * tries + k) * 4;
                        string animal = animals[Math.Min(animals.Count - 1, (int)(Rand(seed, draw) * animals.Count))];
                        double angle = Rand(seed, draw + 1) * Math.PI * 2, reach = Math.Sqrt(Rand(seed, draw + 2)) * FarmHerdReach;
                        double ps = hs + Math.Cos(angle) * reach, pt = ht + Math.Sin(angle) * reach;
                        double facing = Rand(seed, draw + 3) * Math.PI * 2, fs = Math.Cos(facing), ft = Math.Sin(facing);
                        Vector2 size = y.Sizes[animal];
                        if (inside.Covers(ParkBox(ps, pt, fs, ft, size.x, size.y)) && y.Put(animal, ps, pt, fs, ft, false)) break;
                    }
            }
    }
}
