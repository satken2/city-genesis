using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Buffer;
using UnityEngine;

/// <summary>
/// Placement plans for works whose units depend on one another (thermal and nuclear power plants, steel works, chemical plants,
/// concrete plants, sawmills and refineries). They stand on the same yard as the utility plants (OpenSpaceLayout.Facility.cs: gate, spine road, cross
/// roads), but a unit's place follows from the unit it works with, and the plan then joins the two: bays that meet edge to edge
/// into one hall, ducts, conveyors, pipes, wires, and tracks laid between the units' ports (<see cref="Span"/>), columns stacked
/// from segments (<see cref="Prop.Lift"/>), and bund walls around tanks.
/// A works keeps a set number of process units however large its site: a larger site stretches the yards (stockpiles drawn out
/// to the yard's length, longer tracks and racks) and gives the ground left over a use, as real works do: a parking lot by
/// the office whose cars come and go with the operation rate, a laydown yard of stacked materials and parked machines by
/// the workshop, and lawn with trees over the rest.
/// Where a unit's port is (an outlet's offset and height) is how the part is authored; those dimensions are the constants
/// below, given in the model's own axes (x along its Unity +X, which is Blender -X; y toward its rear).
/// Parts missing from the model folder are skipped, and a unit that needs a missing part is left out.
/// </summary>
public static partial class OpenSpaceLayout
{
    public static bool IsWorksModel(int modelType) => modelType == Constants.MODEL_THERMAL_PLANT || modelType == Constants.MODEL_NUCLEAR_PLANT
        || modelType == Constants.MODEL_STEEL_WORKS || modelType == Constants.MODEL_CHEMICAL_PLANT || modelType == Constants.MODEL_CONCRETE_PLANT
        || modelType == Constants.MODEL_SAWMILL || modelType == Constants.MODEL_OIL_REFINERY;

    const double WorksTrunk = 4.0;          // Strip beside the spine road kept for the trunk pipe rack (m).
    const double WorksRackWidth = 3.0;      // Width of the strip a pipe rack stands in (m).
    const float RackPipeLift = 5.2f;        // Height of the pipes on site_rack and site_rackbridge, where branches join them (m).
    const float BundHeight = 1.2f;          // Height of a bund wall around tanks (m).
    const double BundMargin = 2.5, BundWall = .4;  // From the tanks to the inside of their bund wall, and the wall's thickness (m).
    const float WorksCarParked = .6f;       // Chance that a car stands in a stall of a works' parking lot at full operation.
    const double WorksLawnLeast = 80;       // Least area of open ground that becomes lawn (m²).

    const int ThermalUnitsMost = 6;         // Most generating units of a thermal power plant.
    const int ThermalTanksMost = 6;         // Most fuel tanks in its tank farm.
    const int ThermalStallsPerUnit = 10;    // Parking stalls per generating unit.
    const double ThermalOutletX = 7.5;      // site_boiler: its precipitator's flue outlet, on the rear face.
    const float ThermalDuctLift = 9f;       // Height of that outlet's underside, and of the breeching on site_stack (m).
    const double ThermalStackGap = 5.0;     // Clear run between the boiler blocks and the stacks, where the fuel rack passes under the ducts (m).
    const double SwitchBayX = 5.0, SwitchBayGantryY = 5.5;  // site_switchbay: its incoming line bay beside the center, on the rear gantry.
    const float SwitchBayWireLift = 12.5f;  // Height the wires meet that gantry at (m).
    const float TransformerWireLift = 3.3f; // site_transformer: height of its terminals, where the wires leave (m).

    const int NuclearUnitsMost = 3;         // Most reactors of a nuclear power plant.
    const int NuclearStallsPerUnit = 24;    // Parking stalls per reactor.
    const double ReactorHallX = -15.0, ReactorHallRearY = 19.6;  // site_reactor: center line of its turbine hall, and the hall's rear face.
    const double ReactorTransformerX = -25.5, ReactorTransformerY = -9.0;  // site_reactor: its main transformers.
    const float ReactorWireLift = 3.3f;     // Height of those transformers' terminals (m).
    const double CoolingBasin = 26.5;       // site_cooling: radius of its basin's rim (m).
    const double NuclearTowerGap = 14.0;    // Between a reactor and its cooling tower, and between chained towers (m).

    const int SteelFurnacesMost = 3;        // Most blast furnaces of a steel works.
    const double SteelFurnacePitch = 105;   // Least run of the hot-metal line per blast furnace (m).
    const float FurnaceTopLift = 38f;       // site_furnace: height of the charging floor the conveyor lands on from the rear, over the origin (m).
    const float FurnaceGasLift = 9f;        // Height of the gas main on site_gasmain, and of the gas ports on the rear of site_furnace, site_meltshop, and site_holder (m).
    const float JunctionOutLift = 4.5f;     // site_hopper of a steel works (a junction house): height its conveyor leaves at (m).
    const double SteelTrackY = -7.0;        // site_furnace and site_meltshop: the hot-metal track along the model's X, from the origin toward the front.
    const double SteelConveyorRun = 85.0, SteelConveyorMin = 32.0;  // Longest and shortest run of the conveyor from the ore yard to a furnace top (m).
    const double SteelTrackRun = 14.0;      // Between the melt shop and the first furnace along the hot-metal line (m).
    const double SteelPileLongest = 64;     // Longest one stockpile is drawn out before the row is split into more piles (m).
    const double SteelPileAisle = 7.0;      // Between stockpile rows, where the stacker-reclaimer's track runs (m).
    const double SteelLineGap = 14.0;       // Between rolling mill lines, where a rail spur runs (m).

    const double ChemicalSlot = 9.0, ChemicalUnitDepth = 8.0;  // A process unit's slot along a pipe rack, and its depth (m).
    const int ChemicalColumnMost = 4;       // Most middle segments stacked in one column.
    const float ChemicalVessels = .5f;      // Share of the process units that are vessels rather than columns.
    const float TankerLoading = .25f;       // Operation rate above which a tank truck stands at the loading rack.

    const float PlantInletLift = 15f, PlantScrewLift = 11f;  // site_plant: height of the conveyor's inlet on its rear face, and of the cement inlets beside it (m).
    const double PlantInletY = 3.5;         // site_plant: those inlets, from the origin toward the rear.
    const float SiloOutLift = 3.5f;         // site_silo: height of its cone's outlet, where the screw conveyor starts (m).
    const float FeedOutLift = 2f;           // site_hopper of a concrete plant (a feed hopper in the ground): height its conveyor leaves at (m).
    const double ConcreteLine = 30.0;       // Frontage one batching line takes (m).
    const float ConveyorSteepest = 1.1f;    // Steepest rise over run a conveyor is laid at.
    const float MixerLoading = .3f;         // Operation rate above which a mixer truck stands under a batching tower.

    static void Works(Plan p, int modelType, uint seed, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights)
    {
        // A site too narrow for a unit beside the spine road goes without service roads.
        foreach (bool roads in new[] { true, false })
        {
            var y = OpenYard(p, seed, sizes, false, double.NaN, roads);
            if (y == null) return;
            y.Heights = heights;
            y.CarsFollowUse = true;
            bool placed = modelType == Constants.MODEL_THERMAL_PLANT ? ThermalPlant(y, seed)
                : modelType == Constants.MODEL_NUCLEAR_PLANT ? NuclearPlant(y, seed)
                : modelType == Constants.MODEL_STEEL_WORKS ? SteelWorks(y, seed)
                : modelType == Constants.MODEL_CHEMICAL_PLANT ? ChemicalPlant(y, seed)
                : modelType == Constants.MODEL_SAWMILL ? Sawmill(y)
                : modelType == Constants.MODEL_OIL_REFINERY ? OilRefinery(y, seed)
                : ConcretePlant(y, seed);
            if (placed || !y.Roads) { y.Close(); return; }
            p.Props.Clear(); p.Surfaces.Clear(); p.Spans.Clear();
        }
    }

    /// <summary>Which way along the frontage (+1 or -1 in s) the model's +X lies for a unit whose front faces the street.</summary>
    static int UnitRight(FacilityYard y)
    {
        Vector2 front = y.F.Dir(0, -1);
        return Vector2.Dot(new Vector2(front.y, -front.x), y.F.U) >= 0 ? 1 : -1;
    }

    static float PartHeight(FacilityYard y, string part) => y.Heights != null && y.Heights.TryGetValue(part, out float h) ? h : 0f;

    /// <summary>
    /// Lay a part between two points (see <see cref="Span"/>). on0 and on1 are the centers of the units the ends join, whose
    /// ground heights the ends take. A leg missing from the model folder is left out.
    /// </summary>
    static void Link(FacilityYard y, string part, double s0, double t0, float lift0, double s1, double t1, float lift1,
        (double s, double t)? on0 = null, (double s, double t)? on1 = null, string leg = null, bool unit = false, bool follow = false)
    {
        if (!y.Has(part) || (s0 - s1) * (s0 - s1) + (t0 - t1) * (t0 - t1) < .01) return;
        y.Plan.Spans.Add(new Span { Part = part, A = y.F.World(s0, t0), B = y.F.World(s1, t1), LiftA = lift0, LiftB = lift1,
            GroundA = on0.HasValue ? y.F.World(on0.Value.s, on0.Value.t) : (Vector2?)null,
            GroundB = on1.HasValue ? y.F.World(on1.Value.s, on1.Value.t) : (Vector2?)null,
            Follow = follow, Leg = y.Has(leg) ? leg : null, Unit = unit });
        // Nothing is planted or parked between the legs of a span that stands on them.
        if (y.Has(leg)) y.Take(Strip(s0, t0, s1 - s0, t1 - t0, Math.Sqrt((s0 - s1) * (s0 - s1) + (t0 - t1) * (t0 - t1)), 3));
    }

    /// <summary>
    /// A run that follows the ground on its own supports (a pipe rack, pipes on sleepers, a track). Only the stretches inside
    /// the site are laid, and nothing is planted or parked on its line afterwards.
    /// </summary>
    static void Run(FacilityYard y, string part, double s0, double t0, double s1, double t1)
    {
        if (!y.Sizes.TryGetValue(part, out var size)) return;
        var inside = y.Site.Buffer(-.3).Intersection(Nts.CreateLineString(new[] { new Coordinate(s0, t0), new Coordinate(s1, t1) }));
        for (int i = 0; i < inside.NumGeometries; i++)
        {
            if (!(inside.GetGeometryN(i) is LineString piece) || piece.NumPoints < 2) continue;
            Coordinate a = piece.GetCoordinateN(0), b = piece.GetCoordinateN(piece.NumPoints - 1);
            if (a.Distance(b) < .1) continue;
            Link(y, part, a.X, a.Y, 0, b.X, b.Y, 0, null, null, null, false, true);
            y.Take(Strip(a.X, a.Y, b.X - a.X, b.Y - a.Y, a.Distance(b), size.y));
        }
    }

    /// <summary>
    /// The point of a unit at (s,t), front toward (fs,ft), that lies x along the model's +X and rear toward its back.
    /// </summary>
    static (double s, double t) Port(FacilityYard y, double s, double t, double fs, double ft, double x, double rear)
    {
        int right = UnitRight(y);
        return (s - right * ft * x - fs * rear, t + right * fs * x - ft * rear);
    }

    /// <summary>
    /// Place a part drawn out to the given length along its X, which runs along the depth of the site (a stockpile), if the
    /// ground is free. The part keeps its authored width and height.
    /// </summary>
    static bool PutStretched(FacilityYard y, string part, double s, double t, double length)
    {
        if (!y.Sizes.TryGetValue(part, out var size) || !y.Free(s, t, size.y, length)) return false;
        y.Take(Rect(s - size.y * .5, t - length * .5, s + size.y * .5, t + length * .5));
        int count = y.Plan.Props.Count;
        y.Add(part, s, t, -1, 0, true);
        if (y.Plan.Props.Count > count) y.Plan.Props[count].Scale = new Vector3((float)(length / size.x), 1f, 1f);
        return true;
    }

    /// <summary>
    /// Buildings in a row at depth t from the spine road outward, each once, fronts to the street. Returns where the row
    /// ends along the frontage; depth is the deepest building placed.
    /// </summary>
    static double FrontRow(FacilityYard y, double t, double gap, out double depth, params string[] parts)
    {
        double cursor = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX;
        depth = 0;
        foreach (string part in parts)
        {
            if (!y.Sizes.TryGetValue(part, out var size) || !y.Put(part, cursor + size.x * .5, t + size.y * .5, 0, -1)) continue;
            cursor += size.x + gap;
            depth = Math.Max(depth, size.y);
        }
        return cursor;
    }

    /// <summary>
    /// A parking lot over a rectangle of free ground: asphalt, and stall rows in pairs that share a drive aisle. Cars come and
    /// go with the building's operation rate. False where the ground is taken or too small for a row and its aisle.
    /// </summary>
    static bool Parking(FacilityYard y, uint seed, double s0, double t0, double s1, double t1, int stream)
    {
        int stalls = (int)Math.Floor((s1 - s0 + 1e-6) / LotStallWidth);
        if (!y.Has("site_marking") || stalls < 3 || t1 - t0 < LotStallDepth + LotAisle - 1e-6) return false;
        if (!y.Free((s0 + s1) * .5, (t0 + t1) * .5, s1 - s0, t1 - t0)) return false;
        Emit(y.Plan, y.F, Rect(s0, t0, s1, t1), "site_asphalt", .014f);
        double left = (s0 + s1 - stalls * LotStallWidth) * .5;
        int draw = stream * 10000;
        for (double t = t0; t + LotStallDepth + LotAisle <= t1 + 1e-6; t += 2 * LotStallDepth + LotAisle)
        {
            bool pair = t + 2 * LotStallDepth + LotAisle <= t1 + 1e-6;
            for (int i = 0; i < stalls; i++)
            {
                double s = left + (i + .5) * LotStallWidth;
                LotStall(y, seed, s, t + LotStallDepth * .5, 0, -1, WorksCarParked, draw += 4);
                if (pair) LotStall(y, seed, s, t + LotStallDepth * 1.5 + LotAisle, 0, 1, WorksCarParked, draw += 4);
            }
        }
        y.Take(Rect(s0, t0, s1, t1));
        return true;
    }

    /// <summary>
    /// A laydown yard over the free ground of a rectangle: gravel, with stacked materials (site_clutter) and the given parked
    /// machines standing about it.
    /// </summary>
    static void Laydown(FacilityYard y, uint seed, double s0, double t0, double s1, double t1, int stream, params string[] machines)
    {
        if (s1 - s0 < 8 || t1 - t0 < 8) return;
        Geometry region = And(Rect(s0, t0, s1, t1), y.Open());
        if (region.IsEmpty || region.Area < 60) return;
        Emit(y.Plan, y.F, region, "site_gravel", .013f);
        var parts = new List<(string part, float share)>();
        foreach (string machine in machines) if (y.Has(machine)) parts.Add((machine, .2f / machines.Length));
        parts.AddRange(y.Series("site_clutter", .4f));
        y.Scatter(region, 8, seed, stream, parts);
        y.Take(region);
    }

    /// <summary>
    /// Lawn over the open ground left when everything else stands, with trees and shrubs. Strips too narrow to mow between
    /// units stay bare.
    /// </summary>
    static void Lawn(FacilityYard y, uint seed, int stream)
    {
        if (!y.Has("site_grass")) return;
        var square = new BufferParameters { JoinStyle = JoinStyle.Mitre };
        Geometry open = y.Open().Buffer(-3, square).Buffer(2, square);
        var planting = new List<(string part, float share)>(y.Series("site_tree", .22f));
        planting.AddRange(y.Series("site_shrub", .18f));
        foreach (var piece in Polygons(open))
        {
            if (piece.Area < WorksLawnLeast) continue;
            Emit(y.Plan, y.F, piece, "site_grass", .013f);
            y.Scatter(piece, 11, seed, stream, planting);
        }
    }

    /// <summary>
    /// The band behind the gate: the office by the gate and a parking lot of the given number of stalls beside it. Returns the
    /// band's depth (0 without the office part).
    /// </summary>
    static double FrontBand(FacilityYard y, uint seed, double t, int stalls)
    {
        if (!y.Sizes.TryGetValue("site_office", out var office)) return 0;
        double band = Math.Max(office.y, 2 * LotStallDepth + LotAisle), from = FrontRow(y, t, 4, out _, "site_office");
        double width = Math.Min(Math.Ceiling(stalls * .5) * LotStallWidth, y.Env.MaxX - 1 - from);
        Parking(y, seed, from, t, from + width, t + 2 * LotStallDepth + LotAisle, 1);
        return band;
    }

    /// <summary>
    /// A switchyard bay (site_switchbay) centered at s in the band at depth t, or as near along the frontage as it fits, its
    /// rear gantry toward the unit, wired from the unit's transformer terminals at (fromS, fromT).
    /// </summary>
    static void SwitchBay(FacilityYard y, double s, double t, double fromS, double fromT, float fromLift, (double s, double t) unit)
    {
        if (!y.Sizes.TryGetValue("site_switchbay", out var bay)) return;
        double at = t + bay.y * .5, placed = double.NaN;
        for (int k = 0; k <= 12 && double.IsNaN(placed); k++)
            foreach (int side in new[] { 1, -1 })
                if (double.IsNaN(placed) && y.Put("site_switchbay", s + side * k * 2.0, at, 0, -1)) placed = s + side * k * 2.0;
        if (double.IsNaN(placed)) return;
        double bayS = placed + (fromS < placed ? -1 : 1) * SwitchBayX;
        Link(y, "site_wire", fromS, fromT, fromLift, bayS, at + SwitchBayGantryY, SwitchBayWireLift, unit, (placed, at));
    }

    /// <summary>
    /// The trunk pipe rack beside the spine road, from depth t0 to t1. Over each cross road it becomes a bridge
    /// (site_rackbridge) with no supports standing on the road.
    /// </summary>
    static void Trunk(FacilityYard y, double s, double t0, double t1, List<double> roads)
    {
        if (t1 < t0) { double swap = t0; t0 = t1; t1 = swap; }
        double from = t0;
        roads.Sort();
        foreach (double road in roads)
        {
            if (road + FacilityRoad <= t0 || road >= t1) continue;
            if (road > from) Run(y, "site_rack", s, from, s, road);
            Run(y, y.Has("site_rackbridge") ? "site_rackbridge" : "site_rack", s, Math.Max(road, t0), s, Math.Min(road + FacilityRoad, t1));
            from = road + FacilityRoad;
        }
        if (t1 > from) Run(y, "site_rack", s, from, s, t1);
    }

    /// <summary>A bund wall around the rectangle of tanks (their own extent), as a raised ring.</summary>
    static void Bund(FacilityYard y, double s0, double t0, double s1, double t1)
    {
        if (!y.Has("site_dike")) return;
        Geometry inside = Rect(s0 - BundMargin, t0 - BundMargin, s1 + BundMargin, t1 + BundMargin);
        var mitre = new NetTopologySuite.Operation.Buffer.BufferParameters { JoinStyle = NetTopologySuite.Operation.Buffer.JoinStyle.Mitre };
        Emit(y.Plan, y.F, And(Minus(inside.Buffer(BundWall, mitre), inside), y.Site.Buffer(-.3)), "site_dike", BundHeight, "site_dike");
    }

    /// <summary>
    /// Where units may start along the frontage: past the spine road and, with a trunk rack (racked), past the strip kept for
    /// it beside that road. trunkS is the rack's line. The caller keeps the strip clear from the depth the rack starts at
    /// (<see cref="TrunkStrip"/>).
    /// </summary>
    static double TrunkStart(FacilityYard y, bool racked, out double trunkS)
    {
        double start = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX;
        trunkS = start + WorksTrunk * .5;
        return racked ? start + WorksTrunk : start;
    }

    static Geometry TrunkStrip(FacilityYard y, double trunkS, double from) =>
        Rect(trunkS - WorksTrunk * .5 - .5, from, trunkS + WorksTrunk * .5, y.Env.MaxY + y.Edge);

    /// <summary>A part stacked on the unit at (s,t), its origin lift above that unit's ground.</summary>
    static void Stack(FacilityYard y, string part, double s, double t, int front, float lift)
    {
        int count = y.Plan.Props.Count;
        y.Add(part, s, t, 0, front, true, (s, t));
        if (y.Plan.Props.Count > count) y.Plan.Props[count].Lift = lift;
    }

    /// <summary>
    /// Thermal power plant, from the street inward. Behind the gate, the office and the parking lot; beyond a cross road, the
    /// switchyard, one bay to a generating unit, the bays meeting edge to edge; then the power block: each unit's main
    /// transformer wired to its bay, turbine hall bays meeting edge to edge into one hall, and a boiler block against each
    /// bay's rear. Two neighboring units share a stack behind them, each block's flue ducted to it over the fuel rack.
    /// Behind another cross road stand the fuel tanks, a few to the plant, in one bund: a header along the bund feeds them and
    /// rises to the trunk rack beside the spine road, which bridges the cross road and runs along the rear of the boiler
    /// blocks. Beside the tanks stand the water treatment house with its tanks and the workshop with its laydown yard. The
    /// plant has at most ThermalUnitsMost units; wider and deeper sites leave lawn. A shallow site gives up the front band,
    /// then the switchyard, then the transformers.
    /// </summary>
    static bool ThermalPlant(FacilityYard y, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_turbine", out var hall) || !y.Sizes.TryGetValue("site_boiler", out var block)) return false;
        y.Sizes.TryGetValue("site_stack", out var stack);
        y.Sizes.TryGetValue("site_tank", out var tank);
        y.Sizes.TryGetValue("site_transformer", out var transformer);
        y.Sizes.TryGetValue("site_switchbay", out var bay);
        y.Sizes.TryGetValue("site_office", out var office);
        bool fueled = tank.x > 0 && y.Has("site_rack");
        int right = UnitRight(y);
        double start = TrunkStart(y, fueled, out double trunkS);
        int most = Math.Min(ThermalUnitsMost, (int)Math.Floor((y.Env.MaxX - start + 1e-6) / hall.x));
        if (most < 1) return false;
        double train = hall.y + block.y + (stack.y > 0 ? ThermalStackGap + stack.y : 0);
        double lead = transformer.y > 0 ? transformer.y + 1.5 : 0, yard = bay.y > 0 && lead > 0 ? bay.y + 1.5 : 0, depth = y.Env.Height;
        if (depth < lead + train) lead = yard = 0;
        else if (depth < yard + lead + train) yard = 0;
        double t = y.Env.MinY;
        var roads = new List<double>();
        if (y.Roads && yard > 0 && office.y > 0 && depth >= Math.Max(office.y, 2 * LotStallDepth + LotAisle) + 2 + FacilityRoad + 1.5 + yard + lead + train)
        {
            t += FrontBand(y, seed, t, most * ThermalStallsPerUnit) + 2;
            roads.Add(t);
            t += y.CrossRoad(t) + 1.5;
        }
        if (fueled) y.Take(TrunkStrip(y, trunkS, t));
        double bayT = t, leadT = t + yard + transformer.y * .5, hallT = t + yard + lead + hall.y * .5;
        double blockT = hallT + (hall.y + block.y) * .5, rear = blockT + block.y * .5;
        var units = new List<double>();
        for (int i = 0; i < most; i++)
        {
            double s = start + (i + .5) * hall.x;
            if (!y.Fits("site_turbine", s, hallT, 0, -1) || !y.Fits("site_boiler", s, blockT, 0, -1)) continue;
            y.Put("site_turbine", s, hallT, 0, -1);
            y.Put("site_boiler", s, blockT, 0, -1);
            units.Add(s);
            if (lead > 0 && y.Put("site_transformer", s, leadT, 0, -1) && yard > 0)
                SwitchBay(y, s, bayT, s, leadT, TransformerWireLift, (s, leadT));
        }
        if (units.Count == 0) return false;

        // Stacks: the flue outlets of two neighboring units meet at a stack midway between them.
        double stackT = rear + ThermalStackGap + stack.y * .5;
        for (int i = 0; i < units.Count && stack.y > 0; i++)
        {
            bool pair = i + 1 < units.Count && units[i + 1] - units[i] <= hall.x + 1e-6;
            double o0 = units[i] + right * ThermalOutletX, o1 = pair ? units[i + 1] + right * ThermalOutletX : o0, at = (o0 + o1) * .5;
            if (!y.Put("site_stack", at, stackT, 0, -1))
            {
                if (!pair || !y.Put("site_stack", at = o0, stackT, 0, -1)) continue;
                pair = false;
            }
            foreach (double outlet in pair ? new[] { o0, o1 } : new[] { o0 })
            {
                // The duct ends at the stack's shell rather than its center.
                double ds = at - outlet, dt = stackT - rear, length = Math.Sqrt(ds * ds + dt * dt), reach = Math.Max(0, length - stack.x * .3) / length;
                Link(y, "site_duct", outlet, rear, ThermalDuctLift, outlet + ds * reach, rear + dt * reach, ThermalDuctLift,
                    (outlet - right * ThermalOutletX, blockT), (at, stackT), "site_trestle", true);
            }
            if (pair) i++;
        }

        // The rear: fuel tanks in one bund, then the water treatment and the workshop in a row along the cross road.
        t = (stack.y > 0 ? stackT + stack.y * .5 : rear) + 2;
        double road = y.CrossRoad(t), rearT = t + road + 1.5, cursor = start + 1;
        int before = y.Plan.Props.Count;
        if (road > 0) roads.Add(t);
        double bund = BundMargin + BundWall, cell = tank.x + 4;
        int rows = fueled ? Math.Min(2, (int)Math.Floor((y.Env.MaxY - rearT - 1 - 2 * bund + 4 + 1e-6) / cell)) : 0;
        if (rows > 0)
        {
            int count = Math.Min(ThermalTanksMost, units.Count + 1), columns = Math.Min((count + rows - 1) / rows, (int)Math.Floor(((y.Env.MaxX - start) * .6 - 2 * bund + 4) / cell));
            double headerT = rearT + .5, farmT = rearT + 1 + bund, s0 = double.MaxValue, s1 = double.MinValue, t1 = farmT;
            for (int k = 0; k < Math.Min(count, rows * columns); k++)
            {
                double s = start + 1 + bund + tank.x * .5 + k / rows * cell, at = farmT + tank.y * .5 + k % rows * cell;
                if (!y.Put("site_tank", s, at, 0, -1)) continue;
                s0 = Math.Min(s0, s); s1 = Math.Max(s1, s); t1 = Math.Max(t1, at);
                if (k % rows == 0) Run(y, "site_pipe", s, headerT, s, at);
            }
            if (s1 >= s0)
            {
                Bund(y, s0 - tank.x * .5, farmT, s1 + tank.x * .5, t1 + tank.y * .5);
                Run(y, "site_pipe", trunkS + 1, headerT, s1, headerT);
                if (y.Site.Buffer(-1).Covers(Nts.CreatePoint(new Coordinate(trunkS, headerT)))) y.Add("site_riser", trunkS, headerT, 0, -1, true);
                double rackT = rear + WorksRackWidth * .5;
                Run(y, "site_rack", trunkS, rackT, units[units.Count - 1] + hall.x * .5 - 2, rackT);
                Trunk(y, trunkS, rackT, headerT, roads);
                cursor = s1 + tank.x * .5 + bund + 6;
            }
        }
        foreach (string part in new[] { "site_treatment", "site_watertank", "site_watertank", "site_workshop" })
        {
            if (!y.Sizes.TryGetValue(part, out var size) || !y.Put(part, cursor + size.x * .5, rearT + size.y * .5, 0, -1)) continue;
            if (part == "site_workshop")
                Laydown(y, seed, cursor - 4, rearT + size.y + 3, cursor + size.x + 16, rearT + size.y + 29, 2, "site_truck", "site_crane", "site_pickup");
            cursor += size.x + 3;
        }
        if (road > 0 && y.Plan.Props.Count == before) { y.DropCrossRoad(); roads.RemoveAt(roads.Count - 1); }
        Lawn(y, seed, 3);
        return true;
    }

    /// <summary>
    /// Nuclear power plant. Behind the gate, the office and the parking lot; beyond a cross road, a switchyard bay before each
    /// reactor's main transformers, wired to them. Reactor units stand side by side, at most NuclearUnitsMost, each with a
    /// cooling tower behind it at a set distance, joined by circulating-water pipes from the rear of the unit's turbine hall to
    /// the tower's basin; where the site is deep enough a second tower stands behind the first, basin piped to basin. The
    /// rest of the site is lawn. A shallow site gives up the front band, then the switchyard.
    /// </summary>
    static bool NuclearPlant(FacilityYard y, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_reactor", out var reactor) || !y.Sizes.TryGetValue("site_cooling", out var tower)) return false;
        y.Sizes.TryGetValue("site_switchbay", out var bay);
        y.Sizes.TryGetValue("site_office", out var office);
        int right = UnitRight(y);
        double start = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX, pitch = Math.Max(reactor.x, tower.x) + 8;
        int most = Math.Min(NuclearUnitsMost, (int)Math.Floor((y.Env.MaxX - start + 8 + 1e-6) / pitch));
        double block = reactor.y + NuclearTowerGap + tower.y, yard = bay.y > 0 ? bay.y + 1.5 : 0, depth = y.Env.Height, t = y.Env.MinY;
        if (depth < yard + block) yard = 0;
        if (y.Roads && yard > 0 && office.y > 0 && depth >= Math.Max(office.y, 2 * LotStallDepth + LotAisle) + 2 + FacilityRoad + 1.5 + yard + block)
        {
            t += FrontBand(y, seed, t, most * NuclearStallsPerUnit) + 2;
            t += y.CrossRoad(t) + 1.5;
        }
        double bayT = t, reactorT = t + yard + reactor.y * .5, towerT = reactorT + reactor.y * .5 + NuclearTowerGap + tower.y * .5;
        bool any = false;
        for (int i = 0; i < most; i++)
        {
            double s = start + (i + .5) * pitch - 4;
            if (!y.Fits("site_reactor", s, reactorT, 0, -1) || !y.Fits("site_cooling", s, towerT, 0, -1)) continue;
            y.Put("site_reactor", s, reactorT, 0, -1);
            y.Put("site_cooling", s, towerT, 0, -1);
            any = true;
            // The pipes run straight back from the turbine hall, so they meet the basin's rim off the tower's center line.
            double pipeS = s + right * ReactorHallX, chord = Math.Sqrt(Math.Max(0, CoolingBasin * CoolingBasin - ReactorHallX * ReactorHallX));
            Run(y, "site_cwpipe", pipeS, reactorT + ReactorHallRearY, pipeS, towerT - chord);
            double second = towerT + tower.y + NuclearTowerGap;
            if (y.Put("site_cooling", s, second, 0, -1)) Run(y, "site_cwpipe", s, towerT + CoolingBasin, s, second - CoolingBasin);
            if (yard > 0)
                SwitchBay(y, s + right * ReactorTransformerX, bayT, s + right * ReactorTransformerX, reactorT + ReactorTransformerY, ReactorWireLift, (s, reactorT));
        }
        if (any) Lawn(y, seed, 3);
        return any;
    }

    /// <summary>
    /// Steel works, in zones across the site from the far side to the gate side.
    /// The ore yard takes the far side over the whole depth: rows of stockpiles, each row split into piles drawn out evenly to
    /// fill the yard's length, a stacker-reclaimer on its track between rows, and a yard belt along the inner edge.
    /// The hot-metal line runs along the depth beside it: the melt shop nearest the street, then at most SteelFurnacesMost
    /// blast furnaces, then a gas holder. The furnaces face the gate side. To each, a conveyor climbs on trestles from a
    /// junction house on the yard belt to the furnace top; the coke battery and the sinter plant stand between the conveyors.
    /// A track passes under the furnaces' cast houses into the melt shop, with torpedo cars on it, and a gas main on its own
    /// bents runs behind the line, a bare pipe turning in to each unit's port.
    /// Rolling mill lines lie across the middle zone one behind another, bays joined end to end; the first joins onto the
    /// melt shop. Each line draws how far it reaches toward the gate, and its product yard (stacked coils and slabs under a
    /// portal crane) takes the rest. A rail spur with a rake of wagons runs before each line from the main line along the
    /// gate zone. The gate zone holds the office, the parking lot, the workshop, and the laydown yard of machines. The ground
    /// stays bare over the whole site. A narrow site gives up yard width, then the conveyor's run, then the feed.
    /// </summary>
    static bool SteelWorks(FacilityYard y, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_furnace", out var furnace)) return false;
        // The whole site is ground stained by iron dust: the roads are tracks of the same ground, and nothing is planted.
        y.RoadPart = "site_gravel";
        y.Sizes.TryGetValue("site_meltshop", out var melt);
        y.Sizes.TryGetValue("site_mill", out var mill);
        y.Sizes.TryGetValue("site_hopper", out var hopper);
        y.Sizes.TryGetValue("site_holder", out var holder);
        var piles = y.Series("site_ore", 1);
        Vector2 pile = piles.Count > 0 ? y.Sizes[piles[0].part] : default;
        bool fed = piles.Count > 0 && hopper.x > 0 && y.Has("site_conveyor");
        double s0 = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX, s1 = y.Env.MaxX, t0 = y.Env.MinY, t1 = y.Env.MaxY, width = s1 - s0;
        // Units on the hot-metal line face the gate side, so their widths run along the depth of the site.
        double gate = Math.Min(60, Math.Max(28, width * .14)), reach = furnace.y * .5 + 6;
        double run = Math.Min(SteelConveyorRun, Math.Max(SteelConveyorMin, width * .16)), yard = Math.Min(170, Math.Max(pile.y + 6, width * .28));
        double Line() => fed ? s1 - yard - 2 - hopper.x * .5 - run : s1 - furnace.y * .5 - 2;
        if (fed && Line() - reach < s0 + gate) yard = pile.y + 6;
        if (fed && Line() - reach < s0 + gate) run = SteelConveyorMin;
        if (fed && Line() - reach < s0 + gate) fed = false;
        double lineS = Line(), trackS = lineS + SteelTrackY, junctionS = lineS + run;
        if (lineS - furnace.y * .5 < s0) return false;

        // The hot-metal line: melt shop, furnaces, holder.
        var ports = new List<(double t, double rear)>();
        double cursor = t0 + 2, meltT = double.NaN;
        if (melt.x > 0 && y.Put("site_meltshop", lineS, cursor + melt.x * .5, -1, 0))
        {
            meltT = cursor + melt.x * .5;
            ports.Add((meltT, melt.y * .5));
            cursor = meltT + melt.x * .5 + SteelTrackRun;
        }
        int count = Math.Max(1, Math.Min(SteelFurnacesMost, (int)Math.Floor((t1 - cursor) / SteelFurnacePitch)));
        double spacing = count > 1 ? Math.Min(160, (t1 - cursor - furnace.x - 8) / (count - 1)) : 0;
        var furnaces = new List<double>();
        for (int k = 0; k < count; k++)
        {
            double at = cursor + furnace.x * .5 + 4 + k * spacing;
            if (!y.Put("site_furnace", lineS, at, -1, 0)) continue;
            furnaces.Add(at);
            ports.Add((at, furnace.y * .5));
        }
        if (furnaces.Count == 0) return false;
        double last = furnaces[furnaces.Count - 1], holderT = last + furnace.x * .5 + 8 + holder.x * .5;
        if (holder.x > 0 && y.Put("site_holder", lineS, holderT, -1, 0)) ports.Add((holderT, holder.y * .5));
        Run(y, "site_rail", trackS, double.IsNaN(meltT) ? furnaces[0] - furnace.x * .5 - 6 : meltT, trackS, last + furnace.x * .5 - 4);
        foreach (double at in furnaces) y.Add("site_torpedo", trackS, at, -1, 0, false);
        if (!double.IsNaN(meltT)) y.Add("site_torpedo", trackS, meltT + melt.x * .5 + SteelTrackRun * .5, -1, 0, false);
        double mainS = lineS + Math.Max(furnace.y, Math.Max(melt.y, holder.y)) * .5 + 2;
        if (ports.Count > 1 && y.Has("site_gasmain"))
        {
            Run(y, "site_gasmain", mainS, ports[0].t, mainS, ports[ports.Count - 1].t);
            foreach (var port in ports)
                Link(y, "site_gaspipe", lineS + port.rear - 1, port.t, FurnaceGasLift, mainS, port.t, FurnaceGasLift, (mainS, port.t), (mainS, port.t));
        }

        if (fed)
        {
            // Conveyors from the junction houses, and the coke battery and sinter plant in the gaps between them.
            foreach (double at in furnaces)
                if (y.Put("site_hopper", junctionS, at, -1, 0))
                    Link(y, "site_conveyor", junctionS, at, JunctionOutLift, lineS, at, FurnaceTopLift, (junctionS, at), (lineS, at), "site_trestle", true);
            double stripS = (mainS + 3 + junctionS - hopper.x * .5 - 2) * .5, from = t0 + 2;
            var plants = new Queue<string>(new[] { "site_coke", "site_sinter" });
            for (int k = 0; k <= furnaces.Count && plants.Count > 0; k++)
            {
                double to = k < furnaces.Count ? furnaces[k] - 5 : t1 - 2;
                if (y.Sizes.TryGetValue(plants.Peek(), out var size) && to - from >= size.x && y.Put(plants.Peek(), stripS, (from + to) * .5, -1, 0)) plants.Dequeue();
                if (k < furnaces.Count) from = furnaces[k] + 5;
            }
            // The ore yard: the belt along its inner edge, then stockpile rows with the reclaimers' tracks between them.
            double inner = junctionS + hopper.x * .5 + 1.5, length = t1 - t0 - 6;
            Run(y, "site_belt", inner, t0 + 3, inner, Math.Max(last, t0 + 3 + length * .5));
            int split = (int)Math.Ceiling(length / SteelPileLongest);
            double each = (length - (split - 1) * 6) / split;
            int row = 0;
            for (double s = s1 - 1 - pile.y * .5; s - pile.y * .5 >= inner + 2.5; s -= pile.y + SteelPileAisle, row++)
            {
                for (int k = 0; k < split; k++)
                    PutStretched(y, piles[(row + k) % piles.Count].part, s, t0 + 3 + each * .5 + k * (each + 6), each);
                double aisle = s - pile.y * .5 - SteelPileAisle * .5;
                if (aisle - SteelPileAisle * .5 - pile.y < inner + 2.5) break;
                Run(y, "site_rail", aisle, t0 + 3, aisle, t1 - 3);
                y.Add("site_reclaimer", aisle, t0 + 3 + length * (.15 + .7 * Rand(seed, 50 + row)), -1, 0, true);
            }
        }

        // Rolling mills between the gate zone and the hot-metal line, with the main line along the gate zone.
        double zone = s0 + gate, mainLine = zone + 3.5, millEnd = lineS - reach;
        if (mill.x > 0 && millEnd - zone - 7 >= mill.x)
        {
            Run(y, "site_rail", mainLine, t0 + 3, mainLine, t1 - 3);
            var coils = y.Series("site_coil", .5f);
            var wagons = y.Series("site_wagon", 1);
            double at = double.IsNaN(meltT) ? t0 + 2 + mill.y * .5 : meltT;
            for (int line = 0; at + mill.y * .5 <= t1 - 2 + 1e-6; line++, at += mill.y + SteelLineGap)
            {
                // The first line joins onto the melt shop; the others stop short of the cast houses and the track.
                double end = line == 0 && !double.IsNaN(meltT) ? lineS - melt.y * .5 : millEnd, room = end - zone - 7;
                int bays = Math.Max(1, (int)(Math.Floor(room / mill.x) * (line == 0 ? 1 : .5 + .5 * Rand(seed, 70 + line))));
                double edge = end;
                for (int k = 0; k < bays && y.Put("site_mill", edge - mill.x * .5, at, 0, -1); k++) edge -= mill.x;
                // The product yard takes what the line leaves toward the gate.
                if (edge - 4 - (zone + 7) >= 12)
                {
                    Geometry stock = And(Rect(zone + 7, at - mill.y * .5 + 1, edge - 4, at + mill.y * .5 - 1), y.Open());
                    if (y.Sizes.TryGetValue("site_portal", out var portal) && edge - 4 - (zone + 7) >= portal.y + 2)
                        y.Put("site_portal", (zone + 7 + edge - 4) * .5, at, -1, 0);
                    y.Scatter(stock, 7, seed, 20 + line, coils, true);
                    y.Take(stock);
                }
                // The spur before the line, with a rake of wagons behind a locomotive.
                double spurT = at - mill.y * .5 - SteelLineGap * .5;
                if (line == 0 || wagons.Count == 0) continue;
                Run(y, "site_rail", mainLine, spurT, millEnd, spurT);
                Vector2 wagon = y.Sizes[wagons[0].part];
                double head = mainLine + 8 + Rand(seed, 90 + line) * Math.Max(0, millEnd - mainLine - 16 - 6 * (wagon.x + .8));
                int rake = 3 + (int)(Rand(seed, 91 + line) * 4);
                y.Add("site_loco", head, spurT, 0, -1, false);
                for (int k = 0; k < rake; k++)
                    y.Add(wagons[(line + k / 2) % wagons.Count].part, head + (k + 1) * (wagon.x + .8) + 1, spurT, 0, -1, false);
            }
        }

        // The gate zone: office, parking lot, workshop, laydown yard.
        double front = t0, row0 = FrontRow(y, front, 4, out double officeDepth, "site_office");
        front += officeDepth > 0 ? officeDepth + 3 : 0;
        double lot = Math.Min(3, Math.Floor((t1 - front) / 60)) * (2 * LotStallDepth + LotAisle);
        if (lot > 0 && Parking(y, seed, s0 + 1, front, zone - 1.5, front + lot, 1)) front += lot + 3;
        if (y.Sizes.TryGetValue("site_workshop", out var workshop) && y.Put("site_workshop", s0 + 1 + workshop.x * .5, front + workshop.y * .5, 0, -1))
            front += workshop.y + 3;
        Laydown(y, seed, s0 + 1, front, zone - 1.5, Math.Min(t1 - 2, front + 45), 2, "site_loader", "site_truck", "site_crane", "site_pickup");
        return true;
    }

    // 構内道路のない小区画でも、門の内側には出入りの余地を残す。
    static double WorksFront(FacilityYard y) => y.Roads ? y.Env.MinY : Math.Max(y.Env.MinY, 3.5);

    // 間口の狭い区画は主設備を横向きにし、残りの設備を奥へ一列に並べる。
    static bool CompactWorks(FacilityYard y, string part, Vector2 size, params string[] rear)
    {
        if (y.Roads) return false;
        double front = WorksFront(y);
        double depth = y.ListRow(front, 0, new[] { (part, Face.Spine) });
        if (depth > 0)
        {
            double t = front + depth + 2;
            var prev = y.F.Local(y.Plan.Props[0].Position);
            foreach (string next in rear)
            {
                depth = y.ListRow(t, 0, new[] { (next, Face.Street) });
                if (depth == 0) continue;
                var at = y.F.Local(y.Plan.Props[y.Plan.Props.Count - 1].Position);
                Link(y, "site_branch", prev.X, prev.Y, RackPipeLift, at.X, at.Y, RackPipeLift);
                prev = at;
                t += depth + 2;
            }
            return true;
        }

        // 実寸で入らないときも塔や集塵機の断面を保てるよう、全軸に同じ倍率を使う。
        var pad = Largest(And(y.Field, Rect(y.Env.MinX - 1, front, y.Env.MaxX + 1, y.Env.MaxY + 1)));
        if (pad == null) return false;
        var center = pad.InteriorPoint.Coordinate;
        var env = pad.EnvelopeInternal;
        bool side = env.Height > env.Width;
        double w = side ? size.y : size.x, d = side ? size.x : size.y;
        float scale = (float)Math.Min(1, Math.Min(env.Width / w, env.Height / d));
        while (scale > .1f && (center.Y - d * scale * .5 < env.MinY - 1e-5 || !y.Free(center.X, center.Y, w * scale, d * scale))) scale *= .9f;
        if (scale <= .1f) return false;
        y.Add(part, center.X, center.Y, side ? -1 : 0, side ? 0 : -1, true);
        y.Plan.Props[0].Scale = Vector3.one * scale;
        return true;
    }

    // 原木は製材棟の奥、出荷する束は門の側。搬入デッキ側の空きにローダーを置く。
    static bool Sawmill(FacilityYard y)
    {
        if (!y.Sizes.TryGetValue("site_mill", out var mill)) return false;
        double front = WorksFront(y);
        double apron = y.Roads && y.Env.Height >= mill.y + FacilityRoad + 10 ? 8 : 0;
        double road = y.CrossRoad(front + apron);
        double t = front + apron + (road > 0 ? road + 1.5 : 0);
        bool hasLoader = y.Sizes.TryGetValue("site_loader", out var loader);
        double aisle = hasLoader ? loader.y + 2 : 3;
        double depth = y.ListRow(t, aisle, new[] { ("site_mill", Face.Street) }, "site_mill", 1);
        if (depth == 0) return CompactWorks(y, "site_mill", mill, "site_logs", "site_lumber");
        if (hasLoader)
        {
            var at = y.F.Local(y.Plan.Props[0].Position);
            int side = UnitRight(y);
            double gap = (mill.x + aisle) * .5;
            if (!y.Put("site_loader", at.X + side * gap, at.Y, -side, 0, false))
                y.Put("site_loader", at.X - side * gap, at.Y, side, 0, false);
        }
        y.Row(t, "site_logs", 1.5);
        if (apron > 0)
            y.ListRow(front, 1.5, new[] { ("site_office", Face.Yard) }, "site_lumber", 5);
        t += depth + 2;
        for (int row = 0; row < 4; row++)
        {
            double logs = y.Row(t, "site_logs", 1.5);
            if (logs == 0) break;
            t += logs + 2;
            y.SpineTo(t);
            if (row == 0 && apron == 0) t += y.Row(t, "site_lumber", 1);
        }
        return true;
    }

    // 蒸留装置・分解装置と貯油列が一本のラックを挟む。タンクには個別の防油堤が含まれる。
    static bool OilRefinery(FacilityYard y, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_main", out var main)) return false;
        bool racked = y.Has("site_rack") && y.Env.Width >= main.x + WorksTrunk;
        double start = TrunkStart(y, racked, out double trunk), end = y.Env.MaxX, front = WorksFront(y);
        double apron = y.Roads && y.Env.Height >= main.y + FacilityRoad + 36 ? 14 : 0;
        double road = y.CrossRoad(front + apron);
        double t = front + apron + (road > 0 ? road + 1.5 : 0);
        double header = t + main.y + .5 + WorksRackWidth * .5;
        racked &= header + WorksRackWidth * .5 <= y.Env.MaxY;
        double cursor = start, right = trunk;
        // 同じ深さにある設備は、奥の共通ラックへそれぞれ枝管を渡す。
        bool Process(string part)
        {
            if (!y.Sizes.TryGetValue(part, out var size)) return false;
            double at = t + main.y - size.y * .5;
            foreach (var (lo, hi) in y.Stretches(at - size.y * .5, size.y))
            {
                double s = Math.Max(lo, cursor) + size.x * .5;
                if (s + size.x * .5 > hi + 1e-6 || !y.Put(part, s, at, 0, -1)) continue;
                if (racked) Link(y, "site_branch", s, at, RackPipeLift, s, header, RackPipeLift);
                right = s + size.x * .5;
                cursor = right + 4;
                return true;
            }
            return false;
        }
        if (!Process("site_main")) return CompactWorks(y, "site_main", main, "site_tank", "site_cracker", "site_flare");
        Process("site_cracker");
        if (cursor + main.x + 20 <= end && Process("site_main")) Process("site_cracker");
        if (y.Sizes.TryGetValue("site_flare", out var flare))
        {
            cursor = Math.Max(cursor + 3, end - flare.x - 1);
            Process("site_flare");
        }

        var roads = new List<double>();
        double first = header;
        if (apron > 0)
        {
            double after = FrontRow(y, front, 5, out _, "site_loading", "site_office");
            var loading = y.Plan.Props.Find(prop => prop.Part == "site_loading");
            if (loading != null)
            {
                var at = y.F.Local(loading.Position);
                // 出荷場の中央は積込み架台。ローリーは架台の脇を間口方向に通る。
                if (y.Has("site_tanker"))
                {
                    y.Add("site_tanker", at.X, at.Y + 2.15, 1, 0, false);
                    var truck = y.Plan.Props[y.Plan.Props.Count - 1];
                    truck.Use = TankerLoading;
                    truck.Lift = .15f;
                    truck.Scale = Vector3.one * .85f;
                }
                first = front + apron - 2;
                if (racked)
                {
                    Run(y, "site_rack", trunk, first, at.X, first);
                    Link(y, "site_branch", at.X, at.Y, RackPipeLift, at.X, first, RackPipeLift);
                }
                roads.Add(front + apron);
            }
            Parking(y, seed, after, front, Math.Min(end, after + 12 * LotStallWidth), front + LotStallDepth + LotAisle, 1);
        }

        if (racked) y.Take(TrunkStrip(y, trunk, header));
        double last = header;
        for (int row = 0; row < 3; row++)
        {
            double tankFront = header + WorksRackWidth * .5 + .5;
            var tanks = new List<Coordinate>();
            double depth = y.Row(tankFront, "site_tank", 3, 0, tanks);
            if (depth == 0 && row > 0) { y.DropCrossRoad(); break; }
            if (racked)
            {
                foreach (var tank in tanks)
                {
                    Link(y, "site_branch", tank.X, tank.Y - depth * .25, RackPipeLift, tank.X, header, RackPipeLift, (tank.X, tank.Y));
                    right = Math.Max(right, tank.X);
                }
                Run(y, "site_rack", trunk, header, right, header);
                last = header;
            }
            if (depth == 0) break;
            t = tankFront + depth + 1;
            y.SpineTo(t);
            if (row == 2 || t + FacilityRoad + WorksRackWidth + depth + 3 > y.Env.MaxY || y.CrossRoad(t) == 0) break;
            roads.Add(t);
            header = t + FacilityRoad + 1 + WorksRackWidth * .5;
            right = trunk;
        }
        if (racked && last > first) Trunk(y, trunk, first, last, roads);
        Lawn(y, seed, 3);
        return true;
    }

    /// <summary>
    /// Chemical plant. Behind the gate stand the office, the loading rack where tank trucks fill, the boiler house, and the
    /// parking lot. Process streets lie across the site behind them: a pipe rack with a row of process units either side of
    /// it, every unit piped to the rack. A unit is a column stacked from segments (how many middle segments is drawn per unit)
    /// or one of the numbered vessels. Behind each street a row of tanks stands in a bund, each tank piped over the bund wall
    /// to a header rack on the street side. The trunk rack beside the spine road joins the streets' racks and the headers,
    /// bridging the cross roads. Lawn covers the open ground left over.
    /// </summary>
    static bool ChemicalPlant(FacilityYard y, uint seed)
    {
        bool racked = y.Has("site_rack");
        var vessels = y.Series("site_vessel", 1);
        bool columns = y.Has("site_column_base") && y.Has("site_column_top");
        if (!columns && vessels.Count == 0) return false;
        double start = TrunkStart(y, racked, out double trunkS), end = y.Env.MaxX, firstRack = double.NaN, lastRack = 0;
        var roads = new List<double>();
        double t = y.Env.MinY, cursor = FrontRow(y, t, 4, out double band, "site_office", "site_loading", "site_utility");
        if (y.Has("site_loading") && y.Has("site_tanker"))
            foreach (var prop in y.Plan.Props)
                if (prop.Part == "site_loading")
                {
                    Coordinate at = y.F.Local(prop.Position);
                    y.Add("site_tanker", at.X, at.Y, 0, -1, false);
                    y.Plan.Props[y.Plan.Props.Count - 1].Use = TankerLoading;
                    break;
                }
        if (band > 0 && Parking(y, seed, cursor, t, Math.Min(end - 1, cursor + 8 * LotStallWidth), t + LotStallDepth + LotAisle, 1))
            band = Math.Max(band, LotStallDepth + LotAisle);
        if (band > 0) t += band + 2;
        if (racked) y.Take(TrunkStrip(y, trunkS, t));
        float baseHeight = PartHeight(y, "site_column_base"), midHeight = PartHeight(y, "site_column_mid");
        double bund = BundMargin + BundWall;
        bool any = false;
        for (int street = 0; ; street++)
        {
            double road = y.CrossRoad(t), at = t + (road > 0 ? road + 1.5 : 0), rackT = at + ChemicalUnitDepth + 1 + WorksRackWidth * .5;
            // A street needs its rack; a row of units alone has nothing to join.
            if (racked && rackT + WorksRackWidth * .5 > y.Env.MaxY + y.Edge - .3) { if (road > 0) y.DropCrossRoad(); break; }
            if (road > 0) roads.Add(t);
            double s1 = double.MinValue;
            int index = 0;
            foreach (int side in new[] { -1, 1 })
            {
                double unitT = rackT + side * (WorksRackWidth * .5 + 1 + ChemicalUnitDepth * .5);
                for (double s = start + ChemicalSlot * .5; s + ChemicalSlot * .5 <= end + 1e-6; s += ChemicalSlot, index++)
                {
                    int key = 2000 + street * 400 + index * 2;
                    float draw = Rand(seed, key);
                    string vessel = vessels.Count > 0 && (!columns || draw < ChemicalVessels)
                        ? vessels[Math.Min(vessels.Count - 1, (int)(draw / (columns ? ChemicalVessels : 1f) * vessels.Count))].part : null;
                    // Units turn their fronts to the rack.
                    if (!y.Put(vessel ?? "site_column_base", s, unitT, 0, -side)) continue;
                    if (vessel == null)
                    {
                        int mids = y.Has("site_column_mid") ? 1 + (int)(Rand(seed, key + 1) * ChemicalColumnMost) : 0;
                        float lift = baseHeight;
                        for (int k = 0; k < mids; k++, lift += midHeight) Stack(y, "site_column_mid", s, unitT, -side, lift);
                        Stack(y, "site_column_top", s, unitT, -side, lift);
                    }
                    s1 = Math.Max(s1, s);
                    if (racked) Link(y, "site_branch", s, unitT - side * 1.0, RackPipeLift, s, rackT, RackPipeLift, (s, unitT), (s, rackT));
                }
            }
            if (s1 == double.MinValue) { if (road > 0) { y.DropCrossRoad(); roads.RemoveAt(roads.Count - 1); } break; }
            any = true;
            if (racked)
            {
                Run(y, "site_rack", trunkS, rackT, s1 + ChemicalSlot * .5, rackT);
                if (double.IsNaN(firstRack)) firstRack = rackT;
                lastRack = rackT;
            }
            t = rackT + WorksRackWidth * .5 + 1 + ChemicalUnitDepth + 1;

            // The tank row of this street in its bund, behind the header rack.
            string tank = y.Has("site_sphere") && street % 2 == 1 ? "site_sphere" : "site_tank";
            double headerT = t + WorksRackWidth * .5, tankT = headerT + WorksRackWidth * .5 + .5 + bund;
            if (!y.Sizes.TryGetValue(tank, out var size) || tankT + size.y + bund > y.Env.MaxY + y.Edge - .3) continue;
            // Tanks keep clear of the trunk rack and the site edge by the bund's width.
            y.Take(Rect(y.Env.MinX - 1, tankT, start + bund, tankT + size.y));
            y.Take(Rect(y.Env.MaxX + y.Edge - .3 - bund, tankT, y.Env.MaxX + 1, tankT + size.y));
            var placed = new List<Coordinate>();
            if (y.Row(tankT, tank, 3, 0, placed) <= 0) continue;
            double left = double.MaxValue, right = double.MinValue;
            foreach (var c in placed)
            {
                left = Math.Min(left, c.X - size.x * .5); right = Math.Max(right, c.X + size.x * .5);
                if (racked) Link(y, "site_branch", c.X, c.Y - size.y * .25, RackPipeLift, c.X, headerT, RackPipeLift, (c.X, c.Y), (c.X, headerT));
            }
            Bund(y, left, tankT, right, tankT + size.y);
            y.Take(Rect(left - bund, tankT - bund, right + bund, tankT + size.y + bund));
            if (racked)
            {
                Run(y, "site_rack", trunkS, headerT, right, headerT);
                lastRack = headerT;
            }
            t = tankT + size.y + bund + 2;
        }
        if (any && racked && lastRack > firstRack) Trunk(y, trunkS, firstRack, lastRack, roads);
        if (any) Lawn(y, seed, 3);
        return any;
    }

    /// <summary>
    /// Concrete plant. Behind the gate stand the office and the mixer trucks parked side by side. Batching lines stand side
    /// by side along the frontage. Each line's tower straddles the cross road, so the mixer trucks load driving through under
    /// it. Cement silos stand against the tower's rear, either side of the conveyor, each joined to the tower by a screw
    /// conveyor; how many follows the line's share of the site. Aggregate bays join side by side along the rear of the site
    /// with a wheel loader before them, and a conveyor climbs on trestles from the hopper before them to the tower's top;
    /// where the site is too shallow for the conveyor's slope the line goes without it.
    /// </summary>
    static bool ConcretePlant(FacilityYard y, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_plant", out var plant)) return false;
        y.Sizes.TryGetValue("site_silo", out var silo);
        y.Sizes.TryGetValue("site_hopper", out var hopper);
        y.Sizes.TryGetValue("site_mixer", out var mixer);
        var bays = y.Series("site_bay", 1);
        Vector2 bay = bays.Count > 0 ? y.Sizes[bays[0].part] : default;
        double start = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX, end = y.Env.MaxX, room = end - start;
        int lines = Math.Max(1, (int)Math.Floor(room / ConcreteLine));
        double slot = room / lines, t = y.Env.MinY, band = 0;
        // The front band takes the street side only where the conveyor still has its run behind it.
        if (y.Sizes.TryGetValue("site_office", out var office)
            && y.Env.Height >= Math.Max(office.y, mixer.x) + 2 + plant.y + silo.y + bay.y + hopper.y + PlantInletLift / ConveyorSteepest)
        {
            double cursor = FrontRow(y, t, 3, out band, "site_office");
            // Trucks off shift stand side by side, noses to the street.
            for (int k = 0; k < 2 * lines && mixer.x > 0 && y.Put("site_mixer", cursor + mixer.y * .5 + .5, t + mixer.x * .5, 1, 0, false); k++)
            {
                cursor += mixer.y + 1;
                band = Math.Max(band, mixer.x);
            }
        }
        // The tower stands astride the cross road, its front at the site's front or just behind the front band.
        double plantT = band > 0 ? t + band + 2 + FacilityRoad * .5 : t + plant.y * .5, plantRear = plantT + plant.y * .5;
        double road = y.CrossRoad(plantT - FacilityRoad * .5);
        double bayT = y.Env.MaxY - bay.y * .5;
        int silos = silo.x > 0 ? Math.Min(4, Math.Max(1, (int)Math.Round(y.Site.Area / lines / 900))) : 0;
        bool any = false;
        for (int line = 0; line < lines; line++)
        {
            double s = start + (line + .5) * slot;
            if (!y.Put("site_plant", s, plantT, 0, -1)) continue;
            any = true;
            if (mixer.x > 0)
            {
                y.Add("site_mixer", s, plantT, 0, -1, false);
                y.Plan.Props[y.Plan.Props.Count - 1].Use = MixerLoading;
            }
            // Silos flank the conveyor's path, nearest first.
            for (int k = 0; k < silos; k++)
            {
                int side = k % 2 == 0 ? -1 : 1;
                double siloS = s + side * (1.5 + silo.x * (.5 + k / 2)), siloT = plantRear + silo.y * .5;
                if (y.Put("site_silo", siloS, siloT, 0, -1))
                    Link(y, "site_screw", siloS, siloT, SiloOutLift, s + side * 2.0, plantT + PlantInletY, PlantScrewLift, (siloS, siloT), (s, plantT));
            }
            if (bays.Count == 0 || bayT - bay.y * .5 < plantRear + silo.y + 1) continue;
            int count = Math.Min(6, (int)Math.Floor((slot - 1) / bay.x));
            bool stocked = false;
            for (int k = 0; k < count; k++)
                stocked |= y.Put(bays[k % bays.Count].part, s + (k - (count - 1) * .5) * bay.x, bayT, 0, -1);
            double hopperT = bayT - bay.y * .5 - 1.5 - hopper.y * .5, run = hopperT - (plantT + PlantInletY);
            if (stocked && hopper.x > 0 && run > 0 && (PlantInletLift - FeedOutLift) / run <= ConveyorSteepest && y.Put("site_hopper", s, hopperT, 0, -1))
            {
                Link(y, "site_conveyor", s, hopperT, FeedOutLift, s, plantT + PlantInletY, PlantInletLift, (s, hopperT), (s, plantT), "site_trestle", true);
                y.Take(Strip(s, plantRear, 0, 1, hopperT - plantRear, 3));
            }
            if (stocked && y.Sizes.TryGetValue("site_loader", out var loader))
                y.Put("site_loader", s + hopper.x * .5 + 3 + loader.x * .5, bayT - bay.y * .5 - 2 - loader.y * .5, 0, -1, false);
        }
        if (!any && road > 0) y.DropCrossRoad();
        return any;
    }
}
