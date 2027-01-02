using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Operation.Buffer;
using UnityEngine;

/// <summary>
/// Parking lots laid around what stands on a site: the forecourt of a gas station, and the parcel of a building whose model folder
/// has the stall parts (<see cref="CreateLot"/>). The whole site is paved. A planted strip with a curb runs around its edge and opens
/// for driveways on the road-facing edge. Parking stalls go nose-in to the building front behind a raised walk, in double rows
/// across open ground, and along the free edges; a stall is two lines, a wheel stop, and now and then a parked car. A stall needs a
/// drive aisle behind it, which on a shallow lot may be a driveway and the road beyond it. In the planted strip stand the sign at
/// a front corner, yard lights, shrubs, and trees.
/// A lot whose model folder has a gate is a works yard: a fence runs around it and opens at one gate at an end of the frontage,
/// with a guardhouse beside it, a lane runs in from the gate, and stalls also line the road-facing edge behind the fence.
/// A lot whose model folder has lorries has loading bays before the building front, and stalls against the front beside them,
/// in place of the walk; these may stand in a driveway, which on a shallow lot is all the ground before the front.
/// A lot whose model folder also has the wheel guides of a dock (site_dock) has a loading bay at every place along the front but the door.
/// Built in local coordinates relative to the road-facing edge (s along the edge, t inward), mirrored left/right by the seed.
/// Parts missing from the model folder are skipped.
/// </summary>
public static partial class OpenSpaceLayout
{
    const double LotAisle = 6.0;          // Clear run for cars: behind a parked car, inside a driveway, between the road and what stands on the lot (m).
    const double LotDriveway = 9.0;       // Width of a driveway on the road-facing edge (m).
    const double LotPlanter = 4.0;        // Least planted strip left between two driveways (m); a narrower frontage opens as one driveway.
    const double LotWalk = 1.6;           // Depth of the raised walk along a building front (m).
    const double LotStallWidth = 2.6, LotStallDepth = 5.2;
    const double LotDoor = 2.4;           // Half the run of building front kept clear at the door (m). The door is at the center of the front.
    const double LotDoorReach = 8.0;      // How far either side of the door the things a shop keeps outside stand (m).
    const int LotRowStalls = 4;           // Fewest stalls side by side that make a parking row on open ground.
    const double LotSignDepth = 3.0;      // How far in from the road-facing edge the sign stands (m).
    const double LotWallGap = .6;         // Clear ground kept between a building's side and rear walls and the stalls (m).
    const double LotFrontSkew = .35;      // Most a building front may run off the road-facing edge's direction and still take stalls (m over its length).
    const float LotCarAtFront = .55f, LotCarAtEdge = .25f;  // Chance that a car stands in a stall at the building front, elsewhere.
    const double LotBayWidth = 4.2;       // Width of a loading bay (m).
    const double LotBaySpan = 14.0;       // Run of building front that one loading bay serves (m).
    const int LotBays = 4;                // Most loading bays before one building front.
    const double LotDockDoor = 4.2;       // Half the run of a front with docks that is kept clear of them at the door (m).
    const double LotBayGap = .4;          // Clear ground between the building front and a lorry's tail (m).
    const float LotLorryAtBay = .6f;      // Chance that a lorry stands in a loading bay.
    const float LotClutterAtWall = .4f;   // Chance that a thing stands at a place along the building front beside the loading bays.

    /// <summary>
    /// The parcel as a plan's site: its vertices starting with the edge the building's front (footprint vertex 0→1) looks onto.
    /// Falls back to the footprint without a parcel or when the front does not look onto the parcel's edge.
    /// </summary>
    public static Vector2[] LotFacingRoad(Vector2[] parcel, Vector2[] footprint)
    {
        if (parcel == null || parcel.Length < 3 || footprint == null || footprint.Length < 3) return footprint;
        Vector2 edge = footprint[1] - footprint[0], outward = new Vector2(edge.y, -edge.x).normalized, origin = (footprint[0] + footprint[1]) * .5f;
        int first = FacingEdge(parcel, origin, outward, out _);
        if (first < 0) return footprint;
        var lot = new Vector2[parcel.Length];
        for (int i = 0; i < lot.Length; i++) lot[i] = parcel[(first + i) % parcel.Length];
        return lot;
    }

    // 凹んだ区画の向こう岸を選ばないよう、出入口から外向きに最初に当たる境界を使う。
    static int FacingEdge(Vector2[] parcel, Vector2 origin, Vector2 outward, out float nearest)
    {
        int first = -1;
        nearest = float.MaxValue;
        for (int i = 0; i < parcel.Length; i++)
        {
            Vector2 a = parcel[i], side = parcel[(i + 1) % parcel.Length] - a;
            float cross = Cross(outward, side);
            if (Mathf.Abs(cross) < 1e-6f) continue;
            float along = Cross(a - origin, side) / cross, across = Cross(a - origin, outward) / cross;
            if (along < -.05f || across < 0f || across > 1f || along >= nearest) continue;
            nearest = along; first = i;
        }
        return first;
    }

    /// <summary>
    /// 建物の正面から接道辺の植え込みまでに、店先の歩道・駐車列・車路が並ぶ奥行きがあるか。
    /// 立て看板 site_sign を持つ店(<see cref="EntranceSite.Shopfront"/>)は、収まる敷地では敷地の全体を駐車場にし
    /// (<see cref="CreateLot"/>)、浅い敷地では店先へ通路を引く(<see cref="CreateEntranceLot"/>)。引数は CreateLot と同じ。
    /// </summary>
    public static bool FitsFrontParking(Vector2[] lot, Vector2[] footprint)
    {
        if (lot == null || lot.Length < 3 || footprint == null || footprint.Length < 3) return false;
        var plan = new Plan { Polygon = lot };
        Frame f = FacilityFrame(plan, 0);
        Geometry site = LocalSite(plan, f);
        if (site == null) return false;
        double front = Math.Min(f.Local(footprint[0]).Y, f.Local(footprint[1]).Y);
        return front - f.FrontMax - FacilityEdge(site) >= LotWalk + LotStallDepth + LotAisle;
    }

    /// <summary>
    /// Plan of the parking lot around a building. lot is the parcel starting with its road-facing edge (<see cref="LotFacingRoad"/>),
    /// footprint the building's base, whose edge 0→1 is its front. Parked cars come and go with the building's operation rate
    /// (<see cref="Prop.Use"/>). partSizes are the actual sizes (X width, Z depth) of the parts in the model folder.
    /// </summary>
    public static Plan CreateLot(Vector2[] lot, Vector2[] footprint, float visualVariant2, IReadOnlyDictionary<string, Vector2> partSizes)
    {
        var plan = new Plan { Polygon = lot };
        if (lot == null || lot.Length < 3 || footprint == null || footprint.Length < 3) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2) * 1000000f);
        Frame f = FacilityFrame(plan, seed);
        Geometry site = LocalSite(plan, f);
        if (site == null || site.Area < 12) return plan;
        double edge = FacilityEdge(site), halfFront = f.Half;
        bool fenced = partSizes != null && partSizes.ContainsKey("gate") && 2 * (halfFront - edge) >= FacilityGateWidth;
        Geometry planter = LotEdge(plan, f, site, edge, halfFront, fenced, out Polygon paved, out var driveways);
        if (paved == null || partSizes == null || partSizes.Count == 0) return plan;
        Geometry body = LocalSite(new Plan { Polygon = footprint }, f);
        if (body == null) return plan;
        Geometry walls = body.Buffer(LotWallGap, new BufferParameters { JoinStyle = JoinStyle.Mitre });
        // Nothing stands or parks within a car's length of the road in a driveway, but a stall's drive aisle may cross it and reach the road.
        // Behind a fence the road is out of reach: the lane from the gate to the first wall in its way stays clear instead.
        Geometry mouths = null;
        foreach (var driveway in driveways)
        {
            Envelope e = driveway.EnvelopeInternal;
            Geometry mouth = Rect(e.MinX, f.FrontMin - LotAisle, e.MaxX, f.FrontMax + LotStallDepth);
            if (fenced)
            {
                Geometry blocked = And(Rect(e.MinX, f.FrontMin, e.MaxX, paved.EnvelopeInternal.MaxY), walls);
                mouth = And(site, Rect(e.MinX, f.FrontMin, e.MaxX, blocked.IsEmpty ? paved.EnvelopeInternal.MaxY : blocked.EnvelopeInternal.MinY));
            }
            mouths = mouths == null ? mouth : Union(mouths, mouth);
        }
        var y = new FacilityYard { Plan = plan, F = f, Sizes = partSizes, Site = site, Env = paved.EnvelopeInternal, Edge = edge,
            Field = mouths == null ? paved : Minus(paved, mouths), Run = mouths, CarsFollowUse = true };
        y.Prepare();
        y.Take(body);
        if (fenced) LotGate(y, driveways[0].EnvelopeInternal);
        // Bays or a walk before the front only where it runs along the road-facing edge and looks onto it (it may lie back in a recess).
        Coordinate a = f.Local(footprint[0]), b = f.Local(footprint[1]);
        double front = Math.Min(a.Y, b.Y), left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X);
        if (Math.Abs(a.Y - b.Y) <= LotFrontSkew && !body.Contains(Nts.CreatePoint(new Coordinate((left + right) * .5, front - .5))))
        {
            if (y.Has("site_lorry1")) LotBay(y, seed, (left + right) * .5, front, right - left);
            else
            {
                // The walk ends beside the lane from the gate.
                if (fenced) left = Math.Max(left, driveways[0].EnvelopeInternal.MaxX);
                LotFront(y, seed, (left + right) * .5, front, right - left);
            }
        }
        y.Take(walls);
        LotRows(y, seed);
        LotEdgeStalls(y, seed, paved, fenced);
        LotPlanting(y, seed, planter, halfFront, body);
        return plan;
    }

    static BufferParameters LotRound() => new BufferParameters { JoinStyle = JoinStyle.Round, QuadrantSegments = 3 };

    // 駐車枠の白線は舗装の端まで届く。植栽帯が車路へ張り出す角だけを切り、舗装と縁石で境界を共有する。
    // 全体を一度縮めてから膨らませると、狭い敷地の細い植栽帯や出入口の脇が消えてしまう。
    static Geometry RoundLotCorners(Geometry site, Geometry paved)
    {
        if (paved.IsEmpty) return paved;
        var green = Minus(site, paved);
        bool changed = false;
        LinearRing RoundRing(LineString ring, bool hole)
        {
            var points = Oriented(ring.Coordinates, hole);
            int count = points.Length - 1;
            var result = new List<Coordinate>(points.Length);
            for (int i = 0; i < count; i++)
            {
                var a = points[(i + count - 1) % count];
                var b = points[i];
                var c = points[i + 1];
                double u = a.Distance(b), v = c.Distance(b);
                double reach = Math.Min(.85, .45 * Math.Min(u, v));
                double turn = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                // 隅切りの面が Emit の最小面積に届かないような短辺はそのまま残す。
                if (reach < .35 || turn < .7 * u * v || !paved.IsWithinDistance(Nts.CreatePoint(b), .001))
                {
                    result.Add(b);
                    continue;
                }
                // 四分円を両辺に沿って写す。短い角は少ない分割で収め、直線には頂点を足さない。
                int steps = Math.Max(2, (int)Math.Ceiling(reach / .2));
                for (int k = 0; k <= steps; k++)
                {
                    double angle = Math.PI * .5 * k / steps;
                    double x = reach * (1 - Math.Sin(angle)) / u, y = reach * (1 - Math.Cos(angle)) / v;
                    result.Add(new Coordinate(b.X + x * (a.X - b.X) + y * (c.X - b.X),
                        b.Y + x * (a.Y - b.Y) + y * (c.Y - b.Y)));
                }
                changed = true;
            }
            result.Add(result[0].Copy());
            return Nts.CreateLinearRing(result.ToArray());
        }

        var patches = new List<Polygon>();
        foreach (var patch in Polygons(green))
        {
            var holes = new LinearRing[patch.NumInteriorRings];
            for (int h = 0; h < holes.Length; h++) holes[h] = RoundRing(patch.GetInteriorRingN(h), true);
            patches.Add(Nts.CreatePolygon(RoundRing(patch.ExteriorRing, false), holes));
        }
        if (!changed) return paved;
        var rounded = Nts.CreateMultiPolygon(patches.ToArray());
        return rounded.IsValid ? Minus(site, rounded) : paved;
    }

    // 隅切りを本体と一緒に三角形分割すると、丸みの各頂点から対岸へ細長い三角形が伸び、
    // 地形に沿わせる際に交点が増える。描画用の面だけを角ごとに分け、縁石には一続きの輪郭を渡す。
    static Geometry EmitLotAsphalt(Plan plan, Frame f, Geometry site, Geometry paved, Geometry walk = null)
    {
        Geometry WithoutWalk(Geometry area) => walk == null || walk.IsEmpty ? area : Minus(area, walk);
        Geometry main = WithoutWalk(paved);
        Emit(plan, f, main, "site_asphalt", .01f);
        Geometry rounded = RoundLotCorners(site, paved);
        if (ReferenceEquals(rounded, paved)) return main;
        Geometry whole = WithoutWalk(rounded);
        Emit(plan, f, Minus(whole, main), "site_asphalt", .01f);
        return whole;
    }

    /// <summary>
    /// The planted strip around a lot, with its curb: the site outside paved, which is the site inside the edge strip joined by the
    /// driveways through the strip on the road-facing edge (one at each end of a frontage wide enough, else one over the frontage;
    /// a fenced lot has one as wide as its gate at an end of the frontage). paved is null when the site is too small to have an inside.
    /// </summary>
    static Geometry LotEdge(Plan p, Frame f, Geometry site, double edge, double halfFront, bool fenced, out Polygon paved, out List<Geometry> driveways)
    {
        driveways = new List<Geometry>();
        paved = Largest(site.Buffer(-edge, new BufferParameters { JoinStyle = JoinStyle.Mitre }));
        if (paved == null) return null;
        double lo = -halfFront + edge, hi = halfFront - edge;
        double frontLo = f.FrontMin - 1, frontHi = f.FrontMax + edge + .01;
        if (fenced) driveways.Add(Rect(lo, frontLo, lo + FacilityGateWidth, frontHi));
        else if (hi - lo >= 2 * LotDriveway + LotPlanter)
        {
            driveways.Add(Rect(lo, frontLo, lo + LotDriveway, frontHi));
            driveways.Add(Rect(hi - LotDriveway, frontLo, hi, frontHi));
        }
        else if (hi > lo) driveways.Add(Rect(lo, frontLo, hi, frontHi));
        Geometry open = paved;
        foreach (var driveway in driveways) open = Union(open, And(site, driveway));
        open = RoundLotCorners(site, open);
        Geometry planter = Minus(site, open);
        Emit(p, f, planter, "site_grass", Curb, "site_curb");
        Emit(p, f, And(planter, open.Buffer(.2, LotRound())), "site_curb", Curb + .003f);
        return planter;
    }

    /// <summary>The n-th draw's pick among the numbered parts of a series present in the model folder. Null when there are none.</summary>
    static string LotPick(FacilityYard y, string series, uint seed, int n)
    {
        int count = 0;
        while (y.Has(series + (count + 1))) count++;
        return count == 0 ? null : series + (1 + Math.Min(count - 1, (int)(Rand(seed, n) * count)));
    }

    /// <summary>
    /// Before a building front of the given width centered at s, at depth front: a raised walk with the things a shop keeps outside
    /// against the wall near the door, bollards along its edge, and parking stalls nose-in to it where a drive aisle stays
    /// clear behind them.
    /// </summary>
    static void LotFront(FacilityYard y, uint seed, double s, double front, double width)
    {
        // A front reaching into the lot's planted edge keeps its walk on the paved ground.
        width = Math.Min(width, 2 * Math.Min(s - y.Env.MinX, y.Env.MaxX - s));
        if (width < LotStallWidth || !y.Claim(s, front - LotWalk * .5, 0, 1, width, LotWalk)) return;
        const double radius = .32;
        var walk = Rect(s - width * .5 + radius, front - LotWalk + radius, s + width * .5 - radius, front - radius);
        Emit(y.Plan, y.F, walk.Buffer(radius, LotRound()), "site_paving", Curb, "site_curb");
        int slot = 0;
        for (double at = s - width * .5 + 1.2; at <= s + width * .5 - 1.2; at += 2.1, slot += 2)
        {
            string part = LotPick(y, "site_clutter", seed, 300 + slot);
            if (part == null || Math.Abs(at - s) < LotDoor || Math.Abs(at - s) > LotDoorReach || Rand(seed, 301 + slot) > .8f) continue;
            y.Add(part, at, front - y.Sizes[part].y * .5 - .08, 0, -1, false);
        }
        int stalls = (int)Math.Floor(width / LotStallWidth);
        for (int i = 0; i <= stalls; i++)
            y.Add("site_bollard", s + (i - stalls * .5) * LotStallWidth, front - LotWalk + .3, 0, -1, false);
        for (int i = 0; i < stalls; i++)
            LotStall(y, seed, s + (i - (stalls - 1) * .5) * LotStallWidth, front - LotWalk - LotStallDepth * .5, 0, 1, LotCarAtFront, 400 + i * 4);
    }

    /// <summary>
    /// The gate of a fenced lot in its driveway, which the fence opens for, and the guardhouse (site_guard) beside it,
    /// looking onto the road.
    /// </summary>
    static void LotGate(FacilityYard y, Envelope driveway)
    {
        double s = (driveway.MinX + driveway.MaxX) * .5;
        double gateT = y.F.FrontAt(s) + FacilityFenceInset;
        y.Plan.Gate = y.F.World(s, gateT);
        y.Add("gate", s, gateT, 0, -1, true);
        if (y.Sizes.TryGetValue("site_guard", out var guard))
            y.Put("site_guard", driveway.MaxX + .4 + guard.x * .5, y.F.FrontMax + y.Edge + .4 + guard.y * .5, 0, -1);
    }

    /// <summary>
    /// Before a building front of the given width centered at s, at depth front: loading bays side by side about the door, each
    /// with the largest lorry (site_lorry1… from the largest) that leaves a drive aisle clear before it, backed up to the front
    /// now and then; beside the bays, parking stalls nose-in to the front; and where neither fits, the things a works keeps
    /// outside against the wall. With docks the bays fill the front on both sides of the door instead.
    /// </summary>
    static void LotBay(FacilityYard y, uint seed, double s, double front, double width)
    {
        bool docks = y.Has("site_dock");
        var bays = new List<double>();
        if (docks)
            for (double at = LotDockDoor + LotBayWidth * .5; at + LotBayWidth * .5 <= width * .5; at += LotBayWidth) { bays.Add(-at); bays.Add(at); }
        else
        {
            int count = Math.Max(1, Math.Min(LotBays, Math.Min((int)(width / LotBaySpan), (int)(width / LotBayWidth))));
            for (int i = 0; i < count; i++) bays.Add((i - (count - 1) * .5) * LotBayWidth);
        }
        double half = docks ? width * .5 : bays.Count * LotBayWidth * .5;
        for (int i = 0; i < bays.Count; i++)
        {
            double at = s + bays[i];
            for (int n = 1; y.Has("site_lorry" + n); n++)
            {
                double depth = y.Sizes["site_lorry" + n].y + LotBayGap;
                if (!y.Claim(at, front - depth * .5, 0, 1, LotBayWidth, depth, LotAisle, true)) continue;
                foreach (int side in new[] { -1, 1 })
                    Emit(y.Plan, y.F, Strip(at + side * LotBayWidth * .5, front - depth, 0, 1, depth, .1), "site_marking", .022f);
                if (docks) y.Add("site_dock", at, front - y.Sizes["site_dock"].y * .5, 0, -1, false);
                y.Car("site_lorry" + n, at, front - LotBayGap - y.Sizes["site_lorry" + n].y * .5, 0, -1, LotLorryAtBay, Rand(seed, 500 + i));
                break;
            }
        }
        int draw = 0;
        foreach (int side in new[] { -1, 1 })
            for (double at = half + LotStallWidth; at + LotStallWidth * .5 <= width * .5 - LotWallGap; at += LotStallWidth)
                LotStall(y, seed, s + side * at, front - LotWallGap - LotStallDepth * .5, 0, 1, LotCarAtFront, 400 + (draw += 4), true);
        int slot = 0;
        for (double at = s - width * .5 + 1.2; at <= s + width * .5 - 1.2; at += 2.4, slot += 2)
        {
            string part = LotPick(y, "site_clutter", seed, 300 + slot);
            if (part == null || Math.Abs(at - s) < half + 1 || Rand(seed, 301 + slot) > LotClutterAtWall) continue;
            y.Put(part, at, front - y.Sizes[part].y * .5 - .08, 0, -1, false, true);
        }
    }

    /// <summary>
    /// One parking stall centered at (s,t), nose toward (fs,ft), if it and a drive aisle behind it are free: its two lines,
    /// a wheel stop, and now and then a parked car. onRun lets it stand in a driveway.
    /// </summary>
    static bool LotStall(FacilityYard y, uint seed, double s, double t, double fs, double ft, float occupied, int draw, bool onRun = false)
    {
        if (!y.Claim(s, t, fs, ft, LotStallWidth, LotStallDepth, LotAisle, onRun)) return false;
        double xs = ft, xt = -fs, half = LotStallWidth * .5, back = LotStallDepth * .5;
        foreach (int side in new[] { -1, 1 })
            Emit(y.Plan, y.F, Strip(s + side * xs * half - fs * back, t + side * xt * half - ft * back, fs, ft, LotStallDepth, .1), "site_marking", .022f);
        y.Add("site_stop", s + fs * (back - .7), t + ft * (back - .7), -fs, -ft, false);
        int nose = Rand(seed, draw + 1) < .7f ? 1 : -1;
        y.Car(LotPick(y, "site_car", seed, draw + 2), s - fs * .25, t - ft * .25, nose * fs, nose * ft, occupied, Rand(seed, draw));
        return true;
    }

    /// <summary>
    /// Double rows of stalls, nose to nose, across the lot wherever a run of them with a drive aisle on both sides is free. Rows keep
    /// clear of the lot's sides and rear by a stall and an aisle, which the edge stalls take.
    /// </summary>
    static void LotRows(FacilityYard y, uint seed)
    {
        var env = y.Env;
        double keep = LotStallDepth + LotAisle;
        int draw = 0;
        // t is the line where the two rows' noses meet.
        for (double t = env.MinY + keep; t + keep <= env.MaxY - LotStallDepth + 1e-6;)
        {
            var free = new List<double>();
            for (double s = env.MinX + keep + LotStallWidth * .5; s + LotStallWidth * .5 <= env.MaxX - keep + 1e-6; s += LotStallWidth)
                if (y.Free(s, t, LotStallWidth, 2 * keep)) free.Add(s);
            if (free.Count < LotRowStalls) { t += 2; continue; }
            foreach (double s in free)
                foreach (int half in new[] { -1, 1 })
                {
                    draw += 4;
                    LotStall(y, seed, s, t + half * LotStallDepth * .5, 0, -half, LotCarAtEdge, 700 + draw);
                }
            t += 2 * LotStallDepth + LotAisle;
        }
    }

    /// <summary>
    /// Parking stalls nose-in to the lot's edge wherever the edge and a drive aisle behind the stall are free. Along the road
    /// only with roadside, behind a fence; an open lot keeps its road-facing edge for coming and going.
    /// </summary>
    static void LotEdgeStalls(FacilityYard y, uint seed, Polygon paved, bool roadside)
    {
        int draw = 0;
        foreach (var d in Walk(Oriented(paved.ExteriorRing.Coordinates, false), LotStallWidth * .5, LotStallWidth))
        {
            double ns = -d.dt, nt = d.ds;
            draw += 4;
            if (!roadside && nt > .7 && d.t < y.Env.MinY + LotAisle) continue;
            LotStall(y, seed, d.s + ns * (LotStallDepth * .5 + .05), d.t + nt * (LotStallDepth * .5 + .05), -ns, -nt, LotCarAtEdge, 4000 + draw);
        }
    }

    /// <summary>
    /// In the planted strip: the sign near a front corner, broadside to the road's traffic; yard lights; shrubs, and trees where
    /// the strip is wide enough for a trunk and the crown stays clear of the building (walls).
    /// </summary>
    static void LotPlanting(FacilityYard y, uint seed, Geometry planter, double halfFront, Geometry walls = null)
    {
        var middle = Largest(y.Site.Buffer(-y.Edge * .5, new BufferParameters { JoinStyle = JoinStyle.Mitre }));
        if (middle == null || planter.IsEmpty) return;
        var planted = PreparedGeometryFactory.Prepare(planter);
        var ring = Oriented(middle.ExteriorRing.Coordinates, false);
        var standing = new List<Coordinate>();
        bool Clear(double s, double t, double gap)
        {
            if (!planted.Contains(Nts.CreatePoint(new Coordinate(s, t)))) return false;
            foreach (var other in standing) if (other.Distance(new Coordinate(s, t)) < gap) return false;
            return true;
        }
        (double s, double t, double ds, double dt)? sign = null;
        double nearest = double.MaxValue;
        foreach (var d in Walk(ring, 0, 1))
        {
            double distance = (d.s + halfFront) * (d.s + halfFront) + (d.t - LotSignDepth) * (d.t - LotSignDepth);
            if (distance >= nearest || !Clear(d.s, d.t, 0)) continue;
            nearest = distance; sign = d;
        }
        if (sign.HasValue && y.Has("site_sign"))
        {
            y.Add("site_sign", sign.Value.s, sign.Value.t, -sign.Value.dt, sign.Value.ds, true);
            standing.Add(new Coordinate(sign.Value.s, sign.Value.t));
        }
        foreach (var d in Walk(ring, 7, 19))
        {
            if (!Clear(d.s, d.t, 3)) continue;
            y.Add("site_light", d.s, d.t, -d.dt, d.ds, false);
            standing.Add(new Coordinate(d.s, d.t));
        }
        int draw = 0;
        foreach (var d in Walk(ring, 1.2, 2.4))
        {
            draw += 3;
            float lot = Rand(seed, 800 + draw);
            string part = lot < .1f && y.Edge >= 1.2 ? LotPick(y, "site_tree", seed, 801 + draw) : lot < .55f ? LotPick(y, "site_shrub", seed, 801 + draw) : null;
            if (part == null || !Clear(d.s, d.t, 1.6)) continue;
            // A shrub wider than the strip would spill over the curb; a tree's crown may.
            if (lot >= .1f && y.Sizes[part].x > y.Edge + .7) continue;
            if (walls != null && part.StartsWith("site_tree") && walls.Distance(Nts.CreatePoint(new Coordinate(d.s, d.t))) < y.Sizes[part].x * .5) continue;
            double turn = Rand(seed, 802 + draw) * Math.PI * 2;
            y.Add(part, d.s, d.t, Math.Cos(turn), Math.Sin(turn), false);
        }
    }
}
