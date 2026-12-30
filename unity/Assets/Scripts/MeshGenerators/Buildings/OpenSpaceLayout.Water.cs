using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using UnityEngine;

/// <summary>
/// Placement plans for the water sources (the waterside intake, the seawater desalination plant, and the well field) and the
/// terminals that receive crude oil from the sea, by pipeline or by ship. All read as the liquid's way from its source to the main that leaves the
/// site, joined by ground pipes (site_pipe) laid the way a works' roads are: a trunk with a branch to each row of units, a
/// valve (site_valve) where pipes meet. The waterside ones are laid out from the water's edge instead of the road.
/// Where a unit's port is (an outlet's offset and height) is how the part is authored; those dimensions are the constants
/// below. Parts missing from the model folder are skipped.
/// </summary>
public static partial class OpenSpaceLayout
{
    public static bool IsWaterSourceModel(int modelType) => IsWatersideModel(modelType)
        || modelType == Constants.MODEL_WELL_FIELD || modelType == Constants.MODEL_INLAND_OIL_TERMINAL;

    /// <summary>Whether a model type's plan is laid out from the shore its site lies on (<see cref="Shore"/>).</summary>
    public static bool IsWatersideModel(int modelType) => modelType == Constants.MODEL_WATER_INTAKE || modelType == Constants.MODEL_DESALINATION
        || modelType == Constants.MODEL_OIL_TERMINAL || modelType == Constants.MODEL_TANKER_TERMINAL || modelType == Constants.MODEL_NUCLEAR_PLANT;

    /// <summary>The shore a waterside site lies on, in the plan's coordinates.</summary>
    public sealed class Shore
    {
        public Vector2 A, B;      // Ends of the water's edge across the site, or of the line ships berth along where the plan is laid out from a berth. The water is on the left of A→B.
        public Vector2[][] Land;  // Outlines of the site's land.
        public Vector2[][] Waterlines; // 湾の入り組みや離れた岸を保つため、波打ち際には区間ごとの折れ線を使う。
    }

    const int IntakeTrainsMost = 12;         // Most intake towers of one site.
    const double IntakeTrainGap = 6.0;       // Between neighboring pump stations along the shore (m).
    const double IntakeBank = 1.0;           // From the water's edge to the pump station (m).
    const double IntakeReach = 8.0;          // How far out from the water's edge a tower stands where the site reaches that far (m).
    const double IntakeBridgeLeast = 2.0, IntakeBridgeMost = 18.0;  // Shortest and longest bridge from a tower to its pump station (m).
    const double IntakeSearch = 14.0;        // How far inland of the water's edge a pump station is looked for a place (m).
    const float TowerDeckLift = 2.6f;        // site_tower: height of its deck above the water, where the bridge lands on the rear face (m).
    const float PumpDeckLift = .5f;          // site_pump of an intake: height of its slab, where the bridge lands on the front edge (m).
    const double JettyDeckHalf = 5.0;        // site_jetty: half the depth of its deck, whose front edge is the berth. Its loading arms and fenders reach farther (m).
    const float JettyDeckLift = 4.2f;        // Height of a jetty's decks above the water: site_jetty, site_dolphin, site_mooring (m).
    const double JettyBridgeMost = 60.0;     // Longest pipe bridge from a jetty to its station on the bank (m).
    const double DolphinHalf = 2.4;          // site_dolphin: half its width. Its front face is the berth (m).
    const double BreastingReach = 28.0;      // From the middle of the berth to a breasting dolphin where the berth is long enough: a third of the length of the ships that call, to either side (m).
    const double MooringReach = 70.0, MooringBack = 14.0;  // To a mooring dolphin off the ship's bow and stern: along the berth, and inland of it (m).
    const double DolphinClear = 4.0;         // Least clear water between a jetty's platform and dolphins (m).
    const double CatwalkIn = 3.4;            // How far inland of the berth the walkway from the platform to the dolphins runs (m).
    const double IntakeHeaderGap = 2.5;      // From the rear of the pump stations to the pipe that joins their outlets (m).
    const double IntakeMainEnd = 2.0;        // From the site's inland edge to where the main goes underground (m).

    /// <summary>A waterside site in the shore's frame: s along the water's edge, t inland from it.</summary>
    sealed class Waterfront
    {
        public FacilityYard Y;         // Its field is the whole site, water included.
        public Geometry Site, Land;
        public IPreparedGeometry Bank; // The land inside its edge, where units on the bank may stand.
        public double Half;            // Half the length of the water's edge across the site.
    }

    /// <summary>
    /// Open a waterside site. The shore's line across the site is the frontage instead of the road-facing edge. Without a
    /// shore (an exhibit on dry land) the water is taken to lie behind the site, opposite the road-facing edge.
    /// The plan's heights are read at the water's surface. Null for a degenerate site.
    /// </summary>
    static Waterfront OpenWaterfront(Plan p, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights, Shore shore)
    {
        p.Waterside = true;
        if (sizes == null || sizes.Count == 0) return null;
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
        if (u.sqrMagnitude < .5f) return null;
        var f = new Frame { O = (a + b) * .5f, U = u, V = new Vector2(-u.y, u.x) };
        Geometry site = LocalSite(p, f);
        if (site == null || site.Area < 12) return null;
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
        return new Waterfront { Y = y, Site = site, Land = land, Bank = PreparedGeometryFactory.Prepare(land.Buffer(-.3)), Half = Vector2.Distance(a, b) * .5 };
    }

    /// <summary>
    /// An intake train across the water's edge at s: a tower in the water (site_tower), a bridge from its deck (site_bridge)
    /// to the pump station on the bank (site_pump), whose pumps face the water. The train finds the bank at its own place. The tower keeps inside the site: where the site holds little
    /// water it stands at the water's edge. outlet is the station's outlet (rear edge, center). False where the train finds no room.
    /// With jetty the plan is laid out from the berth (t = 0), and the loading platform (site_jetty) stands along it in place of a tower.
    /// </summary>
    static bool IntakeTrain(Waterfront w, double s, out (double s, double t) outlet, bool jetty = false)
    {
        outlet = default;
        FacilityYard y = w.Y;
        if (!y.Sizes.TryGetValue(jetty ? "site_jetty" : "site_tower", out var tower) || !y.Sizes.TryGetValue("site_pump", out var pump)) return false;
        // The site and its land along this train's line: the water's edge is where the land begins.
        if (!Longest(w.Site, s, out double siteFrom, out _)) return false;
        double edge = Longest(w.Land, s, out double landFrom, out _) ? landFrom : siteFrom;
        double rear = jetty ? 2 * JettyDeckHalf : Math.Max(edge - IntakeReach, siteFrom + .5 + tower.y);
        double towerT = jetty ? JettyDeckHalf : rear - tower.y * .5, longest = jetty ? JettyBridgeMost : IntakeBridgeMost;
        if (!jetty && !y.Fits("site_tower", s, towerT, 0, -1)) return false;
        double first = Math.Max(edge + IntakeBank, rear + IntakeBridgeLeast), last = (jetty ? first : edge) + IntakeSearch;
        for (double t = first; t <= last && t - rear <= longest; t += .5)
        {
            if (!w.Bank.Covers(Rect(s - pump.x * .5, t, s + pump.x * .5, t + pump.y)) || !y.Put("site_pump", s, t + pump.y * .5, 0, -1)) continue;
            if (jetty) Jetty(w, s);
            else y.Put("site_tower", s, towerT, 0, -1);
            Link(y, "site_bridge", s, rear - .2, jetty ? JettyDeckLift : TowerDeckLift, s, t + .2, PumpDeckLift, (s, towerT), (s, t + pump.y * .5), unit: jetty);
            outlet = (s, t + pump.y);
            return true;
        }
        return false;
    }

    /// <summary>
    /// What a ship lies against, around s on the berth (t = 0): the loading platform (site_jetty), breasting dolphins (site_dolphin)
    /// that take the ship's side either side of it, and mooring dolphins (site_mooring) for the lines from its bow and stern,
    /// joined by walkways (site_catwalk). The berth's length decides how far apart they stand; a berth too short for a pair goes
    /// without it, and none stands on land.
    /// </summary>
    static void Jetty(Waterfront w, double s)
    {
        FacilityYard y = w.Y;
        if (!y.Sizes.TryGetValue("site_jetty", out var deck)) return;
        var platform = (s, t: JettyDeckHalf);
        y.Take(Rect(s - deck.x * .5, 0, s + deck.x * .5, 2 * JettyDeckHalf));
        y.Add("site_jetty", s, JettyDeckHalf, 0, -1, true);
        bool Afloat(double a, double t) => w.Site.Covers(Nts.CreatePoint(new Coordinate(a, t))) && !w.Land.Covers(Nts.CreatePoint(new Coordinate(a, t)));
        foreach (int side in new[] { -1, 1 })
        {
            double room = w.Half - DolphinHalf - side * s;
            double breasting = Math.Min(BreastingReach, room), mooring = Math.Min(MooringReach, room);
            var near = (s: s + side * breasting, t: DolphinHalf);
            if (!y.Has("site_dolphin") || breasting < deck.x * .5 + DolphinClear + DolphinHalf || !Afloat(near.s, near.t)) continue;
            y.Add("site_dolphin", near.s, near.t, 0, -1, true);
            Link(y, "site_catwalk", s + side * deck.x * .5, CatwalkIn, JettyDeckLift, near.s - side * DolphinHalf, CatwalkIn, JettyDeckLift, platform, near, unit: true);
            var far = (s: s + side * mooring, t: MooringBack);
            if (!y.Has("site_mooring") || mooring < breasting + 2 * DolphinHalf + DolphinClear || !Afloat(far.s, far.t)) continue;
            y.Add("site_mooring", far.s, far.t, 0, -1, true);
            Link(y, "site_catwalk", near.s + side * DolphinHalf, CatwalkIn, JettyDeckLift, far.s, far.t - 1.8, JettyDeckLift, near, far, unit: true);
        }
    }

    /// <summary>
    /// Waterside intake. Intake trains (<see cref="IntakeTrain"/>) repeat along the shore, as many as the water's edge holds,
    /// so they follow a shore that bends. The stations' outlets join one pipe behind them, and a main runs inland from it to
    /// the far side of the site, where it goes underground (site_riser). A site with no room for a pump station gets the
    /// tower alone. The site keeps its terrain.
    /// </summary>
    static void WaterIntake(Plan p, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights, Shore shore)
    {
        p.Bare = true;
        Waterfront w = OpenWaterfront(p, sizes, heights, shore);
        if (w == null || !sizes.TryGetValue("site_tower", out var tower)) return;
        FacilityYard y = w.Y;
        Geometry site = w.Site;
        double half = w.Half, width = sizes.TryGetValue("site_pump", out var pump) ? pump.x : tower.x;
        int count = Math.Max(1, Math.Min(IntakeTrainsMost, (int)Math.Floor((2 * half + IntakeTrainGap) / (width + IntakeTrainGap))));
        var outlets = new List<(double s, double t)>();
        for (int i = 0; i < count; i++)
            if (IntakeTrain(w, -half + (i + .5) * (2 * half / count), out var outlet)) outlets.Add(outlet);
        if (outlets.Count == 0)
        {
            // No room for a pump station: the tower alone, at the water's edge on the shore's middle line or wherever the site holds it.
            bool on = Longest(site, 0, out double from, out _);
            double edge = on && Longest(w.Land, 0, out double landFrom, out _) ? landFrom : from;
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
        MainEnd(w, mainS, headerT);
    }

    /// <summary>The main from (s, t) inland to the far side of the site along s, and where it goes underground (site_riser).</summary>
    static void MainEnd(Waterfront w, double s, double t)
    {
        FacilityYard y = w.Y;
        double end = Longest(w.Site, s, out _, out double siteTo) ? siteTo - IntakeMainEnd : t;
        if (end > t + 1) Run(y, "site_pipe", s, t, s, end);
        double riserT = Math.Max(end, t) + (y.Sizes.TryGetValue("site_riser", out var riser) ? riser.y * .5 : 0);
        if (w.Site.Covers(Nts.CreatePoint(new Coordinate(s, riserT)))) y.Add("site_riser", s, riserT, 0, 1, false);
    }

    const double ShoreAisle = 2.0;           // From a pipe corridor's line to the units either side of it (m).
    const double ShoreUnitGap = 2.0;         // Between neighboring units along a corridor (m).
    const double ShoreTrunk = 3.0;           // Strip at the corridor's end kept for the main that leaves inland (m).
    const double ShoreOutfall = 3.0;         // Strip at the corridor's other end kept for the pipe to the outfall (m).

    /// <summary>What a <see cref="ShorePlant"/> is made of. portX is where a unit's pipes are on its rear face, from the center along the model's +X (NaN: it has none).</summary>
    sealed class ShoreRecipe
    {
        public (string part, double portX)[] Train;    // Units of one process train.
        public (string part, double portX)[] Support;  // Units the plant has one each of.
        public int TrainsMost;                         // Most trains of one plant.
        public double TrainArea;                       // Land per train (m²).
        public string Essential;                       // Unit the plant would rather keep than its intake train. Null keeps the intake train.
        public bool FillsGaps;                         // A supporting unit with no room left goes to a gap that trains on the shore side left behind them.
        public bool Jetty;                             // The plan is laid out from the line ships berth along, and its intake is a jetty (<see cref="OpenSpaceLayout.Jetty"/>).
        public bool ShoreTrains;                       // Trains with no room inland stand on the shore side of the first corridor, which runs far enough inland for them.
    }

    // Seawater desalination: membrane hall, filter, and tank to a train, with the power yard, the lime silos, and the office.
    static readonly ShoreRecipe DesalinationRecipe = new ShoreRecipe
    {
        Train = new[] { ("site_main", -2.7), ("site_filter", 0.0), ("site_tank", 0.0) },
        Support = new[] { ("site_transformer", double.NaN), ("site_silo", 0.0), ("site_office", double.NaN) },
        TrainsMost = 3, TrainArea = 1500, Essential = "site_main",
    };

    // Terminal of an undersea oil pipeline: a train is a tank. Separators, export pumps, meters, the control building, the power yard, and the flare stand beside them.
    static readonly ShoreRecipe OilTerminalRecipe = new ShoreRecipe
    {
        Train = new[] { ("site_tank", 0.0) },
        Support = new[] { ("site_main", 0.0), ("site_shed", 0.0), ("site_filter", 0.0), ("site_office", double.NaN), ("site_transformer", double.NaN), ("site_flare", 0.0) },
        TrainsMost = 8, TrainArea = 1000, ShoreTrains = true,
    };

    // Tanker berth: a train is a tank. Cargo pumps, vapor recovery, fire water, the office, and the power yard stand beside them.
    static readonly ShoreRecipe TankerTerminalRecipe = new ShoreRecipe
    {
        Train = new[] { ("site_tank", 0.0) },
        Support = new[] { ("site_shed", 0.0), ("site_filter", 0.0), ("site_silo", 0.0), ("site_office", double.NaN), ("site_transformer", double.NaN) },
        TrainsMost = 8, TrainArea = 1300, ShoreTrains = true, FillsGaps = true, Jetty = true,
    };

    /// <summary>
    /// A plant laid out from the water's edge. One intake train (<see cref="IntakeTrain"/>) brings its liquid ashore at the
    /// middle of the shore. A pipe corridor (site_pipe) runs along the shore behind the station on the bank, with units either
    /// side of it turning their rears to it, each piped to it at its rear port (site_valve where pipes meet): the process
    /// trains on the inland side, the supporting units on the shore side (one without a port turns its front to the corridor).
    /// How many trains follows the land's area. Trains with no room beside the first corridor go to further corridors inland,
    /// with units on both sides. At one end the corridor turns to the water and ends at the outfall (site_outfall) if the
    /// plant has one; at the other the main collects the corridors and runs inland to where it goes underground (site_riser).
    /// The land is the paved yard; lawn covers what is left open. Units that find no room on the land are left out, and land
    /// too shallow for the essential unit behind the station goes without the intake train: the corridor then runs along the
    /// water's edge. A jetty stands either way.
    /// </summary>
    static void ShorePlant(Plan p, ShoreRecipe recipe, uint seed, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights, Shore shore)
    {
        p.Bare = true;
        foreach (bool intake in new[] { true, false })
        {
            Waterfront w = OpenWaterfront(p, sizes, heights, shore);
            if (w == null || w.Land.IsEmpty) return;
            if (LayShorePlant(w, recipe, seed, intake) || !intake)
            {
                if (!p.Props.Exists(prop => prop.Unit) && SingleUnit(p, w.Y.F, w.Land, recipe.Train[0].part, sizes))
                    Emit(p, w.Y.F, w.Land, "floor", .012f);
                return;
            }
            p.Props.Clear(); p.Surfaces.Clear(); p.Spans.Clear();
        }
    }

    /// <summary>Lay out the plant with or without its intake train. False where the train or the essential unit found no room.</summary>
    static bool LayShorePlant(Waterfront w, ShoreRecipe recipe, uint seed, bool intake)
    {
        FacilityYard y = w.Y;
        var sizes = y.Sizes;
        Emit(y.Plan, y.F, w.Land, "floor", .012f);
        var land = w.Land.EnvelopeInternal;
        double lo = land.MinX + .3, hi = land.MaxX - .3, trunkS = lo + ShoreTrunk * .5, outfallS = hi - ShoreOutfall * .5, corridor = double.MinValue;
        double depth = 0;
        foreach (var (part, _) in recipe.Train)
            if (sizes.TryGetValue(part, out var size)) depth = Math.Max(depth, size.y);
        (double s, double t) outlet = default;
        if (intake)
        {
            // The intake at the middle of the shore, or as near along it as the train finds room.
            bool placed = false;
            for (int k = 0; k * 4.0 <= w.Half && !placed; k++)
                foreach (int side in new[] { 1, -1 })
                    if (!placed && (k > 0 || side > 0)) placed = IntakeTrain(w, side * k * 4.0, out outlet, recipe.Jetty);
            if (!placed) return false;
            corridor = outlet.t + ShoreAisle;
            if (recipe.ShoreTrains)
            {
                double edge = recipe.Jetty && Longest(w.Land, outlet.s, out double from, out _) ? from : 0;
                corridor = Math.Max(corridor, Math.Min(edge + IntakeBank + depth + ShoreAisle, land.MaxY - ShoreAisle));
                // Units also stand on the ground behind the station, clear of its pipe to the corridor.
                y.Take(Rect(outlet.s - ShoreAisle * .5, outlet.t, outlet.s + ShoreAisle * .5, corridor));
            }
        }
        else
        {
            // Along the water's edge, inland of its every bend.
            for (double s = lo; s <= hi; s += 4.0)
                if (Longest(w.Land, s, out double from, out _)) corridor = Math.Max(corridor, from + ShoreAisle);
            if (corridor == double.MinValue) return false;
            if (recipe.Jetty)
            {
                // Ships berth here even where the land has no room for the station: the bridge then lands on the corridor.
                Jetty(w, 0);
                if (corridor > 2 * JettyDeckHalf) Link(y, "site_bridge", 0, 2 * JettyDeckHalf - .2, JettyDeckLift, 0, corridor, PumpDeckLift, (0, JettyDeckHalf), unit: true);
            }
        }
        bool piped = y.Has("site_pipe");
        // Keep the lines of the main and of the pipe to the outfall clear of units.
        y.Take(Rect(lo, corridor - ShoreAisle, lo + ShoreTrunk, land.MaxY));
        if (y.Has("site_outfall")) y.Take(Rect(hi - ShoreOutfall, land.MinY - 1, hi, corridor + ShoreAisle));
        var corridors = new List<(double t, double reach)> { (corridor, intake ? outlet.s : trunkS) };
        if (intake && piped)
        {
            Run(y, "site_pipe", outlet.s, outlet.t, outlet.s, corridor);
            y.Add("site_valve", outlet.s, corridor, 1, 0, false);
        }
        // Stand a unit in the band on one side of a corridor (side -1 toward the water, 1 inland), from the cursor along the
        // shore, and pipe its rear port to the corridor. A unit without a port (portX NaN) turns its front inland instead.
        bool Stand(string part, int index, int side, ref double cursor, double portX)
        {
            if (!sizes.TryGetValue(part, out var size)) return false;
            bool ported = !double.IsNaN(portX);
            double line = corridors[index].t, t = line + side * (ShoreAisle + size.y * .5);
            int face = ported ? side : 1;
            for (double from = Math.Max(cursor, lo + ShoreTrunk); from + size.x <= hi + 1e-6; from += 1.0)
            {
                double s = from + size.x * .5;
                if (!w.Bank.Covers(Rect(from, t - size.y * .5, from + size.x, t + size.y * .5)) || !y.Put(part, s, t, 0, face)) continue;
                cursor = from + size.x + ShoreUnitGap;
                if (!ported || !piped) return true;
                var port = Port(y, s, t, 0, face, portX, size.y * .5);
                Run(y, "site_pipe", port.s, port.t, port.s, line);
                y.Add("site_valve", port.s, line, 1, 0, false);
                corridors[index] = (line, Math.Max(corridors[index].reach, port.s));
                return true;
            }
            return false;
        }
        double shoreCursor = lo, inlandCursor = lo, innerCursor = lo;
        bool essential = recipe.Essential == null;
        int trains = Math.Max(1, Math.Min(recipe.TrainsMost, (int)Math.Floor(w.Land.Area / recipe.TrainArea)));
        for (int i = 0; i < trains; i++)
            foreach (var (part, portX) in recipe.Train)
            {
                int last = corridors.Count - 1;
                bool stood = Stand(part, last, 1, ref inlandCursor, portX) || (last > 0 && Stand(part, last, -1, ref innerCursor, portX));
                // No room beside this corridor: open the next one inland, a band of units either side of it.
                double next = corridors[last].t + 2 * (ShoreAisle + depth) + ShoreUnitGap;
                if (!stood && depth > 0 && next + ShoreAisle <= land.MaxY)
                {
                    corridors.Add((next, trunkS));
                    inlandCursor = innerCursor = lo;
                    stood = Stand(part, last + 1, 1, ref inlandCursor, portX) || Stand(part, last + 1, -1, ref innerCursor, portX);
                    if (!stood) corridors.RemoveAt(last + 1);
                }
                if (!stood && intake && recipe.ShoreTrains) stood = Stand(part, 0, -1, ref shoreCursor, portX);
                essential |= stood && part == recipe.Essential;
            }
        // The supporting units stand by the pump station on the shore side, or after the trains where the plant has no intake.
        foreach (var (part, portX) in recipe.Support)
        {
            double gap = lo;
            if ((!intake || !Stand(part, 0, -1, ref shoreCursor, portX)) && !Stand(part, corridors.Count - 1, 1, ref inlandCursor, portX) && recipe.FillsGaps)
                Stand(part, 0, -1, ref gap, portX);
        }
        if (piped)
        {
            // The first corridor reaches the outfall's end; the others reach their last unit. The main collects them at the other end.
            bool outfall = Longest(w.Land, outfallS, out double bank, out _) && bank < corridor - 1 && y.Has("site_outfall");
            for (int k = 0; k < corridors.Count; k++)
            {
                double reach = k == 0 && outfall ? outfallS : corridors[k].reach;
                if (reach > trunkS + .1) Run(y, "site_pipe", trunkS, corridors[k].t, reach, corridors[k].t);
                y.Add("site_valve", trunkS, corridors[k].t, 0, 1, false);
            }
            if (outfall)
            {
                Run(y, "site_pipe", outfallS, corridor, outfallS, bank + 1);
                y.Add("site_valve", outfallS, corridor, 0, 1, false);
                y.Add("site_outfall", outfallS, bank, 0, -1, true);
            }
            if (corridors.Count > 1) Run(y, "site_pipe", trunkS, corridor, trunkS, corridors[corridors.Count - 1].t);
            MainEnd(w, trunkS, corridors[corridors.Count - 1].t);
        }
        // Lawn only over the land.
        y.Field = And(y.Field, w.Land);
        y.Prepare();
        Lawn(y, seed, 3);
        return essential;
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

    const double InlandTankerLaneOffset = 1.6;  // site_loading: drive-through lane center from origin toward front (-Y in Blender) (m).
    const float InlandTankerLift = .15f;        // site_loading: concrete pad top height where the parked tanker rests (m).

    static readonly (string part, double portX)[] InlandOilFront = { ("site_loading", 0.0), ("site_office", double.NaN), ("site_transformer", double.NaN) };
    static readonly (string part, double portX)[] InlandOilProcess = { ("site_main", 0.0), ("site_shed", 0.0), ("site_filter", 0.0), ("site_flare", 0.0) };

    /// <summary>
    /// Inland oil pipeline terminal (MODEL_INLAND_OIL_TERMINAL). Uses the land yard (gate, fence, spine road, gravel floor).
    /// Behind the gate stands the front row facing the street (tank-truck loading rack with a parked tanker, control building,
    /// power yard), with the loading rack piped to the first pipe corridor. Behind that corridor stand rows of crude oil tanks
    /// (scaling with site area up to 8 like OilTerminalRecipe) and the process units (separator, pump shed, metering, flare),
    /// each turning its rear port to a pipe corridor. A trunk pipe along the far side of the site collects the corridors and
    /// ends at the rear underground riser (site_riser), keeping the spine-road side clear for tank trucks. Open ground becomes
    /// lawn (no trees for fire safety).
    /// </summary>
    static void InlandOilTerminal(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes, IReadOnlyDictionary<string, float> heights)
    {
        // A site too narrow for units beside the spine road goes without service roads.
        foreach (bool roads in new[] { true, false })
        {
            var y = OpenYard(p, seed, sizes, false, double.NaN, roads);
            if (y == null) return;
            y.Heights = heights;
            y.CarsFollowUse = true;
            if (LayInlandOilTerminal(y, seed) || !y.Roads) { y.Close(); return; }
            p.Props.Clear(); p.Surfaces.Clear(); p.Spans.Clear();
        }
    }

    static bool LayInlandOilTerminal(FacilityYard y, uint seed)
    {
        var sizes = y.Sizes;
        double lo = y.Roads ? y.GateS + FacilityRoad * .5 + 1.5 : y.Env.MinX, hi = y.Env.MaxX;
        double front = WorksFront(y);
        bool piped = y.Has("site_pipe");
        // Keep the trunk pipe on the far side so tank trucks can enter the loading rack directly from the spine road.
        bool trunked = piped && hi - lo >= 18.0;
        double trunkS = hi - ShoreTrunk * .5, unitHi = trunked ? hi - ShoreTrunk : hi;
        if (trunked) y.Take(Rect(unitHi, y.Env.MinY - 1, hi + 1, y.Env.MaxY + 1));

        double tankDepth = sizes.TryGetValue("site_tank", out var tankSize) ? tankSize.y : 0;
        double loadDepth = sizes.TryGetValue("site_loading", out var loadSize) ? loadSize.y : 0;
        bool hasFrontRoom = y.Env.MaxY - front >= loadDepth + 2 * ShoreAisle + tankDepth - 1e-6;

        var corridors = new List<(double t, double lo, double hi)>();
        var placedFront = new HashSet<string>();
        double frontDepth = 0;
        (double s, double t)? loadingPort = null;

        void ParkTanker(double s, double t, int face)
        {
            if (!y.Has("site_tanker")) return;
            y.Add("site_tanker", s, t + face * InlandTankerLaneOffset, 1, 0, false);
            var truck = y.Plan.Props[y.Plan.Props.Count - 1];
            truck.Use = TankerLoading;
            truck.Lift = InlandTankerLift;
        }

        if (hasFrontRoom)
        {
            double cursor = lo;
            foreach (var (part, portX) in InlandOilFront)
            {
                if (!sizes.TryGetValue(part, out var size)) continue;
                for (double from = cursor; from + size.x <= unitHi + 1e-6; from += 1.0)
                {
                    double s = from + size.x * .5, t = front + size.y * .5;
                    if (!y.Put(part, s, t, 0, -1)) continue;
                    placedFront.Add(part);
                    frontDepth = Math.Max(frontDepth, size.y);
                    cursor = from + size.x + ShoreUnitGap;
                    if (part == "site_loading")
                    {
                        ParkTanker(s, t, -1);
                        if (!double.IsNaN(portX)) loadingPort = Port(y, s, t, 0, -1, portX, size.y * .5);
                    }
                    break;
                }
            }
        }

        double corridor0 = frontDepth > 0 ? front + frontDepth + ShoreAisle : front + ShoreAisle;
        corridors.Add((corridor0, double.PositiveInfinity, double.NegativeInfinity));
        if (loadingPort.HasValue && piped)
        {
            Run(y, "site_pipe", loadingPort.Value.s, loadingPort.Value.t, loadingPort.Value.s, corridor0);
            y.Add("site_valve", loadingPort.Value.s, corridor0, 1, 0, false);
            corridors[0] = (corridor0, loadingPort.Value.s, loadingPort.Value.s);
        }

        // Stand a unit on one side of a corridor (-1 street side, +1 rear side) and connect its rear port to the corridor.
        bool Stand(string part, int index, int side, ref double cursor, double portX, out double farT)
        {
            farT = 0;
            if (!sizes.TryGetValue(part, out var size)) return false;
            bool ported = !double.IsNaN(portX);
            double line = corridors[index].t, t = line + side * (ShoreAisle + size.y * .5);
            int face = ported ? side : -1;
            for (double from = Math.Max(cursor, lo); from + size.x <= unitHi + 1e-6; from += 1.0)
            {
                double s = from + size.x * .5;
                if (!y.Put(part, s, t, 0, face)) continue;
                cursor = from + size.x + ShoreUnitGap;
                farT = t + size.y * .5;
                if (part == "site_loading") ParkTanker(s, t, face);
                if (!ported || !piped) return true;
                var port = Port(y, s, t, 0, face, portX, size.y * .5);
                Run(y, "site_pipe", port.s, port.t, port.s, line);
                y.Add("site_valve", port.s, line, 1, 0, false);
                var c = corridors[index];
                corridors[index] = (line, Math.Min(c.lo, port.s), Math.Max(c.hi, port.s));
                return true;
            }
            return false;
        }

        int targetTanks = Math.Max(1, Math.Min(OilTerminalRecipe.TrainsMost, (int)Math.Floor(y.Site.Area / OilTerminalRecipe.TrainArea)));
        double backCursor = lo, innerCursor = lo, maxTankT = corridor0;
        int placedTanks = 0;
        for (int i = 0; i < targetTanks; i++)
        {
            int last = corridors.Count - 1;
            bool stood = Stand("site_tank", last, 1, ref backCursor, 0.0, out double farT)
                || (last > 0 && Stand("site_tank", last, -1, ref innerCursor, 0.0, out farT));
            if (!stood && tankDepth > 0)
            {
                double doubleNext = corridors[last].t + 2 * (ShoreAisle + tankDepth) + ShoreUnitGap;
                double singleNext = corridors[last].t + ShoreAisle + tankDepth + ShoreUnitGap + ShoreAisle;
                double next = doubleNext + ShoreAisle + tankDepth <= y.Env.MaxY + 1e-6 ? doubleNext
                    : singleNext + ShoreAisle + tankDepth <= y.Env.MaxY + 1e-6 ? singleNext : double.NaN;
                if (!double.IsNaN(next))
                {
                    corridors.Add((next, double.PositiveInfinity, double.NegativeInfinity));
                    backCursor = innerCursor = lo;
                    stood = Stand("site_tank", last + 1, 1, ref backCursor, 0.0, out farT)
                        || Stand("site_tank", last + 1, -1, ref innerCursor, 0.0, out farT);
                    if (!stood) corridors.RemoveAt(last + 1);
                }
            }
            if (stood) { placedTanks++; maxTankT = Math.Max(maxTankT, farT); }
        }

        // Open a dedicated rear corridor for the shallower process units when depth remains behind the tank rows.
        double procDepth = 0;
        foreach (var (part, _) in InlandOilProcess)
            if (sizes.TryGetValue(part, out var s)) procDepth = Math.Max(procDepth, s.y);
        int procCorridor = -1;
        double procCursor = lo;
        if (procDepth > 0 && maxTankT + 2 * ShoreAisle + procDepth <= y.Env.MaxY + 1e-6)
        {
            procCorridor = corridors.Count;
            corridors.Add((maxTankT + ShoreAisle, double.PositiveInfinity, double.NegativeInfinity));
        }

        var remaining = new List<(string part, double portX)>(InlandOilProcess);
        foreach (var item in InlandOilFront)
            if (!placedFront.Contains(item.part)) remaining.Add(item);

        double frontGap = lo;
        foreach (var (part, portX) in remaining)
        {
            if (procCorridor >= 0 && Stand(part, procCorridor, 1, ref procCursor, portX, out _)) continue;
            int lastTank = procCorridor >= 0 ? procCorridor - 1 : corridors.Count - 1;
            if (Stand(part, lastTank, 1, ref backCursor, portX, out _)) continue;
            if (lastTank > 0 && Stand(part, lastTank, -1, ref innerCursor, portX, out _)) continue;
            if (frontDepth == 0) Stand(part, 0, -1, ref frontGap, portX, out _);
        }

        corridors.RemoveAll(c => double.IsInfinity(c.lo));
        if (piped && corridors.Count > 0)
        {
            if (trunked)
            {
                foreach (var c in corridors)
                {
                    if (c.lo < trunkS - .1) Run(y, "site_pipe", c.lo, c.t, trunkS, c.t);
                    y.Add("site_valve", trunkS, c.t, 0, 1, false);
                }
                if (corridors.Count > 1)
                    Run(y, "site_pipe", trunkS, corridors[0].t, trunkS, corridors[corridors.Count - 1].t);
                double lastT = corridors[corridors.Count - 1].t;
                double riserHalf = sizes.TryGetValue("site_riser", out var riser) ? riser.y * .5 : .8;
                double riserT = Longest(y.Site, trunkS, out _, out double siteTo) ? siteTo - y.Edge - riserHalf : y.Env.MaxY - riserHalf;
                if (riserT - riserHalf > lastT + .2 && y.Site.Covers(Nts.CreatePoint(new Coordinate(trunkS, riserT))))
                {
                    Run(y, "site_pipe", trunkS, lastT, trunkS, riserT - riserHalf);
                    y.Add("site_riser", trunkS, riserT, 0, 1, false);
                }
            }
            else
            {
                foreach (var c in corridors)
                    if (c.hi > c.lo + .1) Run(y, "site_pipe", c.lo, c.t, c.hi, c.t);
            }
        }

        if (y.Plan.Props.Count == 0 && !y.Roads)
            y.Lone(new[] { "site_tank", "site_shed", "site_main", "site_office" });

        double spineReach = corridors.Count > 0 ? corridors[corridors.Count - 1].t : front + frontDepth;
        if (spineReach > front) y.SpineTo(spineReach);
        Lawn(y, seed, 3);
        return placedTanks > 0;
    }
}
