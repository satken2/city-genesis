using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Operation.Buffer;
using NetTopologySuite.Operation.OverlayNG;
using UnityEngine;

/// <summary>
/// Placement plans for utility plants (substation, water station, sewage plant, waste plant) and the forecourt of open pits.
/// All follow one rule. A gate opens on the road-facing edge, a spine road runs in from it along one side, and rows lie across
/// the site one behind another. A row repeats its parts at their authored size wherever they fit, so the number of units follows the
/// site size and an irregular site simply loses the units that do not fit. Each plant only lists its rows from the front, most
/// essential first: a shallow site keeps the essential rows and a deep one repeats the cycle behind a cross road. A site that takes
/// none of them gets one small unit.
/// Built in local coordinates relative to the road-facing edge (s along the edge, t inward), mirrored left/right by the seed.
/// Parts missing from the model folder are skipped.
/// </summary>
public static partial class OpenSpaceLayout
{
    public const float FacilityGateWidth = 6f;  // Fence opening at the gate (m). The gate part spans it.
    const double FacilityRoad = 6.0;            // Service road width (m).
    const double FacilityFenceInset = .3;       // Fence line inside the site edge (m), as the shared site decorations place it.
    const int MaxFacilityProps = 4000;
    const double StartStep = .25;               // First step in which a row looks further in for room (m). Each step is StartGrowth times the last.
    const double StartGrowth = 1.25;
    const double ScatterTurn = Math.PI * 25 / 180;  // Largest turn of a loose thing off the site's axes (rad).

    /// <summary>Parts the plant plans place, for resolving them from the model folder.</summary>
    public static readonly string[] FacilityParts = { "site_main", "site_garage", "site_annex", "gate", "site_asphalt", "site_gravel", "site_light", "site_pipe", "site_office",
        "site_transformer", "site_regulator", "site_switchgear", "site_gantry",
        "site_pump", "site_generator", "site_tank", "site_pctank", "site_reservoir", "site_booster",
        "site_blower", "site_digester", "site_clarifier", "site_basin",
        "site_plant", "site_shed", "site_bunker", "site_scale",
        "site_crusher", "site_conveyor", "site_rom", "site_workshop", "site_pond",
        "site_excavator", "site_truck", "site_loader", "site_pickup", "site_drill",
        "site_canopy", "site_fascia", "site_store", "site_sign", "site_fill", "site_vent", "site_air", "site_dumpster", "site_tanker",
        "site_bollard", "site_stop", "site_pad", "site_joint", "site_paving", "site_curb", "site_grass", "site_marking", "site_yellow", "lane",
        "site_turbine", "site_boiler", "site_stack", "site_duct", "site_trestle", "site_wire", "site_riser",
        "site_rack", "site_rackbridge", "site_branch", "site_dike", "site_reactor", "site_cooling", "site_cwpipe",
        "site_furnace", "site_meltshop", "site_mill", "site_hopper", "site_rail", "site_torpedo", "site_gasmain", "site_gaspipe", "site_holder",
        "site_column_base", "site_column_mid", "site_column_top", "site_sphere", "site_silo", "site_screw", "site_mixer",
        "site_switchbay", "site_watertank", "site_treatment", "site_crane", "site_reclaimer", "site_belt", "site_coke", "site_sinter",
        "site_loco", "site_portal", "site_utility", "site_loading", "site_guard", "site_dock", "site_logs", "site_lumber", "site_cracker", "site_flare",
        "site_tower", "site_bridge", "site_well", "site_panel", "site_valve", "site_filter", "site_outfall",
        "site_jetty", "site_dolphin", "site_mooring", "site_catwalk",
        "site_intake", "site_breakwater", "site_beacon", "site_armor", "site_seawall",
        "site_genset", "site_daytank",
        "site_crop", "site_ears", "site_yard", "site_garbage", "site_compactor" };
    /// <summary>Numbered parts the plant plans place: as many as are numbered consecutively from 1.</summary>
    public static readonly string[] FacilitySeries = { "site_stockpile", "site_rock", "site_heap", "site_clutter", "site_car", "site_shrub", "site_tree", "site_hut", "site_storage",
        "site_ore", "site_vessel", "site_bay", "site_wagon", "site_coil",
        "site_house", "site_machine", "site_animal", "site_bale", "site_lorry" };

    public static bool IsFacilityModel(int modelType) => modelType == Constants.MODEL_SUBSTATION
        || modelType == Constants.MODEL_WATER_STATION || modelType == Constants.MODEL_SEWAGE_PLANT || modelType == Constants.MODEL_WASTE_PLANT
        || modelType == Constants.MODEL_LANDFILL
        || modelType == Constants.MODEL_OPEN_PIT || modelType == Constants.MODEL_QUARRY || modelType == Constants.MODEL_GAS_STATION
        || modelType == Constants.MODEL_HUTS || modelType == Constants.MODEL_FARM || modelType == Constants.MODEL_EMERGENCY_SERVICES || IsWorksModel(modelType)
        || IsWaterSourceModel(modelType);

    /// <summary>A plant or mine whose machines run through the night. The other facilities are shops, homes, farms and dumps.</summary>
    internal static bool IsPlantModel(int modelType) => modelType == Constants.MODEL_SUBSTATION || modelType == Constants.MODEL_WATER_STATION
        || modelType == Constants.MODEL_SEWAGE_PLANT || modelType == Constants.MODEL_WASTE_PLANT || modelType == Constants.MODEL_OPEN_PIT
        || modelType == Constants.MODEL_QUARRY || IsWorksModel(modelType) || IsWaterSourceModel(modelType);

    /// <summary>Where the front of a building in a <see cref="FacilityYard.ListRow"/> points.</summary>
    enum Face { Street, Spine, Yard }

    sealed class FacilityYard
    {
        public Plan Plan; public Frame F;
        public IReadOnlyDictionary<string, Vector2> Sizes;
        public IReadOnlyDictionary<string, float> Heights;  // Heights of the parts above their origins, for plans that stack or join parts (works). Null elsewhere.
        public Geometry Site;
        public Geometry Field;          // Where units may stand: the site inside the edge strip, without the spine and ring roads.
        public Envelope Env;            // Extent of the site inside the edge strip.
        public bool Roads;              // False on sites too small for service roads; rows then start at the front.
        public string RoadPart = "site_asphalt";  // Material part of the service roads.
        public double Edge, GateS, RingS = double.NaN;
        public bool CarsFollowUse;      // Parked cars come and go with the building's operation rate instead of standing always.
        public Geometry Run;            // Where the clear run behind a claimed rectangle may lie besides the field. Null: the field only.
        IPreparedGeometry field, run, reach;  // reach: the field with the part of Run inside the site.
        // Rectangles of the placed units and loose props, bucketed in plan so a site littered with rocks stays quick to test.
        readonly Dictionary<long, List<Geometry>> taken = new Dictionary<long, List<Geometry>>();
        readonly List<Geometry> claimed = new List<Geometry>();  // The same rectangles in the order taken, for the open ground left over.
        Geometry covered;               // Union of the first merged rectangles of claimed.
        int merged;
        Geometry roadArea;              // The road area as last computed, with a key of the cross roads and the spine's reach it was computed for.
        double roadKey;
        // Clear runs behind the claimed rectangles, bucketed the same way. Runs may overlap each other, but nothing is claimed in one.
        readonly Dictionary<long, List<Geometry>> runs = new Dictionary<long, List<Geometry>>();
        const double TakenCell = 16;
        readonly List<double> crossRoads = new List<double>();
        double spineEnd, spineBefore;   // How far in the spine road reaches, and its value before the last cross road.

        // Rows start exactly on the field's edges, so allow for rounding when testing whether a part lies in it.
        public void Prepare(Geometry drivingArea = null)
        {
            field = PreparedGeometryFactory.Prepare(Field.Buffer(.01));
            // 車路の範囲が既知ならそれを使う。歩道を横切っても駐車枠は歩道に出さない。
            if (drivingArea != null)
            {
                run = PreparedGeometryFactory.Prepare(drivingArea.Buffer(.01));
                reach = field;
                return;
            }
            run = Run == null ? field : PreparedGeometryFactory.Prepare(Union(Field, Run).Buffer(.01));
            reach = Run == null ? field : PreparedGeometryFactory.Prepare(Union(Field, And(Run, Site)).Buffer(.01));
        }
        public bool Has(string part) => part != null && Sizes.ContainsKey(part);

        /// <summary>
        /// Place a part's authored rectangle centered at (s,t), front toward (fs,ft), if it lies in the field clear of other units.
        /// Units are combined into the building mesh; decorations (unit=false) are drawn as instanced props.
        /// onRun lets it stand in <see cref="Run"/> too, inside the site.
        /// </summary>
        public bool Put(string part, double s, double t, double fs, double ft, bool unit = true, bool onRun = false)
        {
            if (!Fits(part, s, t, fs, ft, out var box, onRun)) return false;
            Take(box);
            Add(part, s, t, fs, ft, unit);
            return true;
        }

        /// <summary>Whether <see cref="Put"/> would place the part there.</summary>
        public bool Fits(string part, double s, double t, double fs, double ft) => Fits(part, s, t, fs, ft, out _);

        bool Fits(string part, double s, double t, double fs, double ft, out Geometry box, bool onRun = false)
        {
            box = null;
            if (!Sizes.TryGetValue(part, out var size) || Plan.Props.Count >= MaxFacilityProps) return false;
            box = ParkBox(s, t, fs, ft, size.x, size.y);
            if (!(onRun ? reach : field).Covers(box)) return false;
            // Neighbors in a row may touch (gantries form one line), so only a real overlap rejects the part.
            return !Taken(ParkBox(s, t, fs, ft, size.x - .04, size.y - .04));
        }

        /// <summary>
        /// Claim a w×d rectangle of bare ground centered at (s,t), d along (fs,ft), if it lies in the field clear of the runs
        /// claimed before, and it and a clear run behind it are clear of everything placed. The clear run may also lie in
        /// <see cref="Run"/>; it stays free for other runs to share. Rectangles may touch their neighbors.
        /// onRun lets the rectangle itself lie in <see cref="Run"/> too, inside the site.
        /// </summary>
        public bool Claim(double s, double t, double fs, double ft, double w, double d, double clear = 0, bool onRun = false)
        {
            double cs = s - fs * clear * .5, ct = t - ft * clear * .5;
            var box = ParkBox(s, t, fs, ft, w, d);
            if (!(onRun ? reach : field).Covers(box) || !run.Covers(ParkBox(cs, ct, fs, ft, w, d + clear)) || Taken(ParkBox(cs, ct, fs, ft, w - .04, d + clear - .04))
                || Hit(runs, ParkBox(s, t, fs, ft, w - .04, d - .04))) return false;
            Take(box);
            if (clear > 0) Mark(runs, ParkBox(s - fs * (d + clear) * .5, t - ft * (d + clear) * .5, fs, ft, w, clear));
            return true;
        }

        /// <summary>
        /// Whether a w×d rectangle of clear run along the site's axes centered at (s,t) lies in the field or <see cref="Run"/>,
        /// clear of everything placed.
        /// </summary>
        public bool Free(double s, double t, double w, double d) =>
            run.Covers(ParkBox(s, t, 0, 1, w, d)) && !Taken(ParkBox(s, t, 0, 1, w - .04, d - .04));

        /// <summary>Keep an area clear of everything placed after.</summary>
        public void Take(Geometry box) { Mark(taken, box); claimed.Add(box); }

        /// <summary>The ground of the field that nothing stands on and no road crosses.</summary>
        public Geometry Open()
        {
            // Only the rectangles taken since the last call are merged into the covered ground.
            if (claimed.Count > merged)
            {
                // A rectangle taken whole (a parking lot) stands for everything taken inside it (its stalls).
                var fresh = new List<Geometry>();
                for (int i = merged; i < claimed.Count; i++)
                {
                    bool inside = false;
                    Envelope e = claimed[i].EnvelopeInternal;
                    for (int k = merged; k < claimed.Count && !inside; k++)
                    {
                        if (k == i || !claimed[k].IsRectangle) continue;
                        Envelope whole = claimed[k].EnvelopeInternal;
                        inside = whole.MinX <= e.MinX + 1e-6 && whole.MaxX >= e.MaxX - 1e-6 && whole.MinY <= e.MinY + 1e-6 && whole.MaxY >= e.MaxY - 1e-6
                            && (k > i || whole.Area > e.Area + 1e-6);
                    }
                    if (!inside) fresh.Add(claimed[i]);
                }
                Geometry union = NetTopologySuite.Operation.Union.UnaryUnionOp.Union(fresh);
                covered = covered == null ? union : Union(covered, union);
                merged = claimed.Count;
            }
            Geometry open = covered != null ? Minus(Field, covered) : Field;
            Geometry road = RoadArea();
            return road != null && !road.IsEmpty ? Minus(open, road) : open;
        }

        bool Taken(Geometry box) => Hit(taken, box);

        static void Mark(Dictionary<long, List<Geometry>> boxes, Geometry box)
        {
            var e = box.EnvelopeInternal;
            for (long z = (long)Math.Floor(e.MinY / TakenCell); z <= (long)Math.Floor(e.MaxY / TakenCell); z++)
                for (long x = (long)Math.Floor(e.MinX / TakenCell); x <= (long)Math.Floor(e.MaxX / TakenCell); x++)
                {
                    long key = z * 1000003 + x;
                    if (!boxes.TryGetValue(key, out var bucket)) boxes[key] = bucket = new List<Geometry>();
                    bucket.Add(box);
                }
        }

        static bool Hit(Dictionary<long, List<Geometry>> boxes, Geometry box)
        {
            var e = box.EnvelopeInternal;
            for (long z = (long)Math.Floor(e.MinY / TakenCell); z <= (long)Math.Floor(e.MaxY / TakenCell); z++)
                for (long x = (long)Math.Floor(e.MinX / TakenCell); x <= (long)Math.Floor(e.MaxX / TakenCell); x++)
                    if (boxes.TryGetValue(z * 1000003 + x, out var bucket))
                        foreach (var other in bucket)
                            if (other.EnvelopeInternal.Intersects(e) && other.Intersects(box)) return true;
            return false;
        }

        /// <summary>
        /// Place a part without the field and overlap checks (parts that stand on a road or in a gap chosen by the caller).
        /// on is the center of the unit the part is fixed to, whose ground height it takes.
        /// </summary>
        public void Add(string part, double s, double t, double fs, double ft, bool unit, (double s, double t)? on = null)
        {
            if (!Has(part) || Plan.Props.Count >= MaxFacilityProps) return;
            Plan.Props.Add(new Prop { Part = part, Position = F.World(s, t), Forward = F.Dir(fs, ft), Fitted = true, Unit = unit,
                Ground = on.HasValue ? F.World(on.Value.s, on.Value.t) : (Vector2?)null });
        }

        /// <summary>
        /// A parked car that stands with the given chance. draw (0-1) decides it, and where cars follow the building's operation
        /// rate, also how busy the building must be before this one shows: at full operation every drawn car stands.
        /// </summary>
        public void Car(string part, double s, double t, double fs, double ft, float chance, float draw)
        {
            if (draw >= chance || !Has(part) || Plan.Props.Count >= MaxFacilityProps) return;
            Add(part, s, t, fs, ft, false);
            if (CarsFollowUse) Plan.Props[Plan.Props.Count - 1].Use = Mathf.Max(draw / chance, 1e-4f);
        }

        double ListLeft => Roads ? GateS + FacilityRoad * .5 + 1.5 : Env.MinX;  // Where a ListRow starts: beside the spine road.

        /// <summary>Where along s, from left on, the band from t to t+across first has room for a length along. NaN without room.</summary>
        double Room(double t, double along, double across, double left)
        {
            foreach (var (lo, hi) in Stretches(t, across))
                if (hi - Math.Max(lo, left) + 1e-6 >= along) return Math.Max(lo, left);
            return double.NaN;
        }

        /// <summary>
        /// The shallowest depth from t on where a <see cref="ListRow"/> of the items has room for the first of them that fits at all.
        /// A frontage that is not straight leaves no width right at the site's edge. Env.MaxY, where no row fits, when none does.
        /// </summary>
        public double Start(double t, params (string part, Face face)[] items)
        {
            foreach (var (part, face) in items)
            {
                double at = Start(t, part, face == Face.Spine, ListLeft);
                if (at < Env.MaxY) return at;
            }
            return Env.MaxY;
        }

        /// <summary>The same for a <see cref="Row"/> of the part.</summary>
        public double Start(double t, string part) => Start(t, part, false, double.NegativeInfinity);

        double Start(double t, string part, bool side, double left)
        {
            if (!Sizes.TryGetValue(part, out var size)) return Env.MaxY;
            double along = side ? size.y : size.x, across = side ? size.x : size.y;
            for (double step = StartStep; t + across <= Env.MaxY + 1e-6; t += step, step *= StartGrowth)
                if (!double.IsNaN(Room(t, along, across, left))) return t;
            return Env.MaxY;
        }

        /// <summary>Place the first of the parts that fits the site at all, facing the street or turned along the site.</summary>
        public void Lone(string[] parts)
        {
            foreach (string part in parts)
                foreach (Face face in new[] { Face.Street, Face.Spine })
                    if (ListRow(Start(Env.MinY, (part, face)), 0, new[] { (part, face) }) > 0) return;
        }

        /// <summary>
        /// Row of one-off buildings at depth t: the listed parts once each in order, outward from the spine road, then filler parts
        /// while they fit (up to fillLimit), facing the street. Returns the depth taken.
        /// </summary>
        public double ListRow(double t, double gap, (string part, Face face)[] items, string filler = null, int fillLimit = 0)
        {
            double cursor = ListLeft, depth = 0;
            for (int i = 0; i < items.Length + fillLimit; i++)
            {
                string part = i < items.Length ? items[i].part : filler;
                Face face = i < items.Length ? items[i].face : Face.Street;
                if (part == null || !Sizes.TryGetValue(part, out var size)) continue;
                bool side = face == Face.Spine;
                double along = side ? size.y : size.x, across = side ? size.x : size.y, at = Room(t, along, across, cursor);
                if (double.IsNaN(at) || !Put(part, at + along * .5, t + across * .5, side ? -1 : 0, side ? 0 : face == Face.Yard ? 1 : -1)) continue;
                cursor = at + along + gap;
                depth = Math.Max(depth, across);
            }
            if (depth > 0) spineEnd = Math.Max(spineEnd, t + depth);
            return depth;
        }

        /// <summary>
        /// Row across the site at depth t: repeat the part, centered in each free stretch of the band, with the given gap between
        /// neighbors or, with pitch, one per pitch-wide slot (rows sharing a pitch line up behind each other).
        /// Returns the depth taken (0 when nothing fit); centers go to placed. face -1 turns the fronts to the street, 1 to the rear.
        /// </summary>
        public double Row(double t, string part, double gap, double pitch = 0, List<Coordinate> placed = null, double face = -1)
        {
            if (!Sizes.TryGetValue(part, out var size) || t + size.y > Env.MaxY + 1e-6) return 0;
            double depth = size.y, slot = pitch > 0 ? pitch : size.x + gap, spare = pitch > 0 ? 0 : gap;
            int count = 0;
            foreach (var (lo, hi) in Stretches(t, depth))
            {
                double width = hi - lo;
                // A stretch narrower than one slot still takes one part if the part itself fits.
                int n = Math.Max((int)Math.Floor((width + spare + 1e-6) / slot), width + 1e-6 >= size.x ? 1 : 0);
                double first = lo + (width - (n * slot - spare)) * .5 + (slot - spare) * .5;
                for (int i = 0; i < n; i++)
                {
                    double s = first + i * slot, at = t + depth * .5;
                    if (Put(part, s, at, 0, face)) { count++; placed?.Add(new Coordinate(s, at)); }
                }
            }
            return count > 0 ? depth : 0;
        }

        /// <summary>
        /// Stretches along s, left to right, where the band from t to t+depth lies wholly in the field. A slanted or notched site
        /// edge narrows a stretch to where the whole depth fits, so a part laid out within a stretch lies in the field.
        /// </summary>
        public List<(double lo, double hi)> Stretches(double t, double depth)
        {
            double left = Env.MinX - 1, right = Env.MaxX + 1;
            var cuts = new List<(double lo, double hi)>();
            foreach (var gap in Polygons(Minus(Rect(left, t, right, t + depth), Field)))
                if (gap.Area > 1e-6) cuts.Add((gap.EnvelopeInternal.MinX, gap.EnvelopeInternal.MaxX));  // Slivers of rounding along the band's edges cut nothing.
            cuts.Sort((a, b) => a.lo.CompareTo(b.lo));
            var stretches = new List<(double lo, double hi)>();
            double from = left;
            foreach (var (lo, hi) in cuts)
            {
                if (lo > from) stretches.Add((from, lo));
                from = Math.Max(from, hi);
            }
            if (from < right) stretches.Add((from, right));
            return stretches;
        }

        /// <summary>Cross road at depth t over the full width. Returns the depth taken (0 without roads or when it does not fit).</summary>
        public double CrossRoad(double t)
        {
            if (!Roads || t + FacilityRoad > Env.MaxY + Edge - 1) return 0;
            crossRoads.Add(t);
            spineBefore = spineEnd;
            spineEnd = Math.Max(spineEnd, t + FacilityRoad);
            return FacilityRoad;
        }

        /// <summary>Take back the last cross road when nothing was placed behind it.</summary>
        public void DropCrossRoad()
        {
            crossRoads.RemoveAt(crossRoads.Count - 1);
            spineEnd = spineBefore;
        }

        /// <summary>Tile the pipe part (long along its X) between two points, centered on the run. Pieces off the field are left out.</summary>
        public void PipeRun(double s0, double t0, double s1, double t1)
        {
            if (!Sizes.TryGetValue("site_pipe", out var size)) return;
            double ds = s1 - s0, dt = t1 - t0, length = Math.Sqrt(ds * ds + dt * dt);
            if (length < size.x * .5) return;
            ds /= length; dt /= length;
            int n = Math.Max(1, (int)Math.Round(length / size.x));
            for (int i = 0; i < n; i++)
            {
                double along = length * .5 + (i - (n - 1) * .5) * size.x, s = s0 + ds * along, t = t0 + dt * along;
                if (field.Covers(ParkBox(s, t, -dt, ds, size.x, size.y))) Add("site_pipe", s, t, -dt, ds, false);
            }
        }

        /// <summary>Carry the spine road in to depth t (a road that leads on past the rows).</summary>
        public void SpineTo(double t)
        {
            if (Roads) spineEnd = Math.Max(spineEnd, Math.Min(t, Env.MaxY + Edge - 1));
        }

        /// <summary>Area of the spine, cross, and ring roads laid so far. Null without roads.</summary>
        Geometry RoadArea()
        {
            if (!Roads) return null;
            // Scattering asks for the roads once per region, so the area is kept while the roads stay as they are.
            double key = spineEnd;
            foreach (double t in crossRoads) key = key * 31 + t;
            if (roadArea != null && roadKey == key) return roadArea;
            double half = FacilityRoad * .5;
            var parts = new List<Geometry> { Rect(GateS - half, -.5, GateS + half, Math.Max(spineEnd, FacilityRoad)) };
            foreach (double t in crossRoads) parts.Add(Rect(Env.MinX - Edge + 1, t, Env.MaxX + Edge - 1, t + FacilityRoad));
            if (!double.IsNaN(RingS) && crossRoads.Count >= 2)
                parts.Add(Rect(RingS - half, crossRoads[0], RingS + half, crossRoads[crossRoads.Count - 1] + FacilityRoad));
            // Dilating and eroding rounds the inside corners where roads meet.
            Geometry road = OverlayNGRobust.Union(parts).Buffer(half, Round()).Buffer(-half, Round());
            roadKey = key;
            return roadArea = And(road, Union(Site.Buffer(-1), And(Site, Rect(GateS - half, -.5, GateS + half, 2))));
        }

        /// <summary>The numbered parts of a series present in the model folder, each with an equal part of share.</summary>
        public List<(string part, float share)> Series(string name, float share)
        {
            var parts = new List<(string, float)>();
            int count = 0;
            while (Has(name + (count + 1))) count++;
            for (int n = 1; n <= count; n++) parts.Add((name + n, share / count));
            return parts;
        }

        /// <summary>
        /// Loose things over a region (rocks, heaps, clutter, parked machines, stockpiles): one draw per cell of a grid of pitch m.
        /// parts gives each part's share of the draws; the rest leave the cell empty. The part stands at a random spot that keeps it
        /// within its cell, square to the road-facing edge or across it and turned up to ScatterTurn either way, as things parked
        /// and stacked by hand are. A draw is dropped where the part's rectangle leaves the region or touches a road, a unit, or an
        /// earlier draw, so the count follows the free ground. The seed and stream fix the draws, so a site keeps its look.
        /// </summary>
        public void Scatter(Geometry region, double pitch, uint seed, int stream, List<(string part, float share)> parts, bool unit = false)
        {
            if (region == null || region.IsEmpty || parts.Count == 0) return;
            var inside = PreparedGeometryFactory.Prepare(region);
            Geometry road = RoadArea();
            var roads = road != null && !road.IsEmpty ? PreparedGeometryFactory.Prepare(road) : null;
            var e = region.EnvelopeInternal;
            int cell = stream * 100003;
            for (double t = e.MinY; t < e.MaxY; t += pitch)
                for (double s = e.MinX; s < e.MaxX; s += pitch, cell += 4)
                {
                    float draw = Rand(seed, cell);
                    string part = null;
                    foreach (var candidate in parts)
                    {
                        if (draw < candidate.share) { part = candidate.part; break; }
                        draw -= candidate.share;
                    }
                    if (part == null || !Sizes.TryGetValue(part, out var size) || Plan.Props.Count >= MaxFacilityProps) continue;
                    double room = Math.Max(pitch - Math.Max(size.x, size.y), 0), inset = (pitch - room) * .5;
                    double ps = s + inset + Rand(seed, cell + 1) * room, pt = t + inset + Rand(seed, cell + 2) * room;
                    double turn = Rand(seed, cell + 3) * 4;
                    double angle = Math.Floor(turn) * Math.PI * .5 + (turn - Math.Floor(turn) - .5) * 2 * ScatterTurn, fs = Math.Cos(angle), ft = Math.Sin(angle);
                    var box = ParkBox(ps, pt, fs, ft, size.x, size.y);
                    if (!inside.Covers(box) || (roads != null && roads.Intersects(box)) || Taken(box)) continue;
                    Take(box);
                    Add(part, ps, pt, fs, ft, unit);
                }
        }

        /// <summary>Place a loose part within a region off the field (a landfill's mound), clear of everything placed.</summary>
        public bool PutOn(IPreparedGeometry region, string part, double s, double t, double fs, double ft)
        {
            if (!Sizes.TryGetValue(part, out var size) || Plan.Props.Count >= MaxFacilityProps) return false;
            var box = ParkBox(s, t, fs, ft, size.x, size.y);
            if (!region.Covers(box) || Taken(box)) return false;
            Take(box);
            Add(part, s, t, fs, ft, false);
            return true;
        }

        /// <summary>Emit the roads, the gate, and the yard lights along the cross roads.</summary>
        public void Close()
        {
            // 門も設備として描画するため、門を追加する前に主設備の有無を判定する。
            if (!Plan.Props.Exists(p => p.Unit))
            {
                string part = Array.Find(StandaloneUnits, Sizes.ContainsKey);
                if (part != null && SingleUnit(Plan, F, Site, part, Sizes)) return;
            }
            double gateT = F.FrontAt(GateS) + FacilityFenceInset;
            Plan.Gate = F.World(GateS, gateT);
            Add("gate", GateS, gateT, 0, -1, true);
            if (!Roads) return;
            Emit(Plan, F, RoadArea(), RoadPart, .012f);
            foreach (double t in crossRoads)
                for (double s = GateS + FacilityRoad * .5 + 4; s < Env.MaxX; s += 26)
                    Put("site_light", s, t + FacilityRoad + .55, 0, -1, false);
        }
    }

    const float FrontageSameSideCos = 0.70710678f; // cos 45°。コアの _frontage_runs と同じ向き差上限。

    /// <summary>
    /// 頂点 0→1 と同じ側（向き差 45° 未満）へ連なる接道辺を 1 本の弦にまとめ、
    /// その中点を原点・弦を s 軸・内側を t 軸とした局所座標系を返す。
    /// </summary>
    static Frame FacilityFrame(Plan p, uint seed)
    {
        var poly = p.Polygon;
        int n = poly.Length;
        Vector2 d0 = (poly[1] - poly[0]).normalized;
        int first = 0, last = 0;
        if (d0.sqrMagnitude >= .5f && n > 3)
        {
            Vector2 EdgeDir(int i)
            {
                Vector2 e = poly[(i + 1) % n] - poly[i];
                return e.sqrMagnitude > 1e-8f ? e.normalized : Vector2.zero;
            }
            Vector2 prev = d0;
            while ((first + n - 1) % n != last)
            {
                int idx = (first + n - 1) % n;
                Vector2 d = EdgeDir(idx);
                if (d.sqrMagnitude < .5f) { first = idx; continue; }
                if (Vector2.Dot(d, d0) <= FrontageSameSideCos || Vector2.Dot(d, prev) <= FrontageSameSideCos) break;
                first = idx; prev = d;
            }
            prev = d0;
            while ((last + 1) % n != first)
            {
                int idx = (last + 1) % n;
                Vector2 d = EdgeDir(idx);
                if (d.sqrMagnitude < .5f) { last = idx; continue; }
                if (Vector2.Dot(d, d0) <= FrontageSameSideCos || Vector2.Dot(d, prev) <= FrontageSameSideCos) break;
                last = idx; prev = d;
            }
        }
        Vector2 start = poly[first], end = poly[(last + 1) % n];
        Vector2 u = (end - start).normalized;
        if (u.sqrMagnitude < .5f) u = d0.sqrMagnitude >= .5f ? d0 : Vector2.right;
        var f = new Frame
        {
            O = (start + end) * .5f,
            U = Rand(seed, 1) < .5f ? -u : u,
            V = new Vector2(-u.y, u.x),
            Half = Vector2.Distance(start, end) * .5,
        };
        int span = (last - first + n) % n + 1;
        var chain = new Coordinate[span + 1];
        double minT = 0, maxT = 0;
        for (int k = 0; k <= span; k++)
        {
            Coordinate c = f.Local(poly[(first + k) % n]);
            chain[k] = c;
            if (k == 0) { minT = maxT = c.Y; }
            else { minT = Math.Min(minT, c.Y); maxT = Math.Max(maxT, c.Y); }
        }
        if (chain[0].X > chain[chain.Length - 1].X) Array.Reverse(chain);
        f.Front = chain;
        f.FrontMin = minT;
        f.FrontMax = maxT;
        return f;
    }

    /// <summary>Width of the strip along the site edge that units keep out of (m): wider on larger sites.</summary>
    static double FacilityEdge(Geometry site) => Math.Max(.6, Math.Min(2.0, Math.Sqrt(site.Area) * .03));

    /// <summary>
    /// depth limits where units may stand to that far in from the road-facing edge; roads still span the whole site.
    /// roads false leaves the service roads out even where the site has room for them.
    /// </summary>
    static FacilityYard OpenYard(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes, bool ring = false, double depth = double.NaN, bool roads = true)
    {
        if (sizes == null || sizes.Count == 0) return null;
        Frame f = FacilityFrame(p, seed);
        Geometry site = LocalSite(p, f);
        if (site == null || site.Area < 12) return null;
        double edge = FacilityEdge(site);
        var inner = Largest(site.Buffer(-edge, new BufferParameters { JoinStyle = JoinStyle.Mitre }));
        if (inner == null) return null;
        var env = inner.EnvelopeInternal;
        double halfFront = f.Half;
        var yard = new FacilityYard { Plan = p, F = f, Sizes = sizes, Site = site, Env = env, Edge = edge, Field = inner,
            Roads = roads && env.Width >= 24 && env.Height >= 24 && halfFront * 2 >= FacilityRoad + 2 * edge + 2 };
        if (!double.IsNaN(depth)) yard.Field = And(yard.Field, Rect(env.MinX - 1, env.MinY - 1, env.MaxX + 1, depth));
        if (yard.Roads)
        {
            double keep = FacilityRoad * .5 + .5;
            yard.GateS = -halfFront + edge + keep;
            yard.Field = Minus(yard.Field, Rect(yard.GateS - keep, env.MinY - 1, yard.GateS + keep, env.MaxY + 1));
            if (ring)
            {
                yard.RingS = env.MaxX - FacilityRoad * .5;
                yard.Field = Minus(yard.Field, Rect(yard.RingS - keep, env.MinY - 1, env.MaxX + 1, env.MaxY + 1));
            }
        }
        yard.Prepare();
        return yard;
    }

    /// <summary>What a utility plant falls back to on a site none of its rows fit. A model folder holds only its own plant's.</summary>
    static readonly string[] SmallUnits = { "site_regulator", "site_switchgear", "site_booster", "site_digester" };

    // その施設が持つ部品のうち、単独でも用途が分かるものを優先順に一つだけ選ぶ。
    static readonly string[] StandaloneUnits = { "site_genset", "site_furnace", "site_plant", "site_pump", "site_tank" };

    static void UtilityPlant(Plan p, int modelType, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        // A site too narrow for a unit beside the spine road goes without service roads.
        foreach (bool roads in new[] { true, false })
        {
            var y = OpenYard(p, seed, sizes, modelType == Constants.MODEL_WASTE_PLANT, double.NaN, roads);
            if (y == null) return;
            if (modelType == Constants.MODEL_SUBSTATION) Substation(y);
            else if (modelType == Constants.MODEL_WATER_STATION) WaterStation(y);
            else if (modelType == Constants.MODEL_SEWAGE_PLANT) SewagePlant(y);
            else WastePlant(y);
            if (p.Props.Count == 0 && !y.Roads) y.Lone(SmallUnits);
            if (p.Props.Count > 0 || !y.Roads) { y.Close(); return; }
        }
    }

    /// <summary>
    /// Substation: control building at the gate, then banks of bays one gantry span wide. Each bay lines up a transformer, a regulator,
    /// and switchgear in front of its line gantry. The control building gives way where it would leave no room for a transformer.
    /// </summary>
    static void Substation(FacilityYard y)
    {
        const double roadGap = 1.5;
        var entry = ("site_office", Face.Spine);
        double t = y.Start(y.Env.MinY, entry), d;
        double behind = t + (y.Sizes.TryGetValue("site_office", out var office) ? office.x : 0) + 2;
        if (y.Start(behind + (y.Roads ? FacilityRoad + roadGap : 0), "site_transformer") >= y.Env.MaxY) t = y.Env.MinY;
        else if (y.ListRow(t, 2, new[] { entry }) > 0) t = behind;
        double bay = y.Sizes.TryGetValue("site_gantry", out var gantry) ? gantry.x : 0;
        var rows = new (string part, double behind)[] { ("site_transformer", 2), ("site_regulator", 1.5), ("site_switchgear", 1.5), ("site_gantry", 2) };
        while (true)
        {
            double road = y.CrossRoad(t), at = y.Start(t + (road > 0 ? road + roadGap : 0), rows[0].part), start = at;
            foreach (var row in rows)
            {
                if ((d = y.Row(at, row.part, 1.8, bay)) <= 0) break;
                at += d + row.behind;
            }
            if (at == start) { if (road > 0) y.DropCrossRoad(); break; }
            t = at;
        }
    }

    /// <summary>
    /// Water station: pump house, generator, and surge tanks at the gate; behind a cross road, a field of buried reservoirs with
    /// header pipes in the gaps between rows, joined by a trunk pipe, and one elevated tank in the far rear corner.
    /// </summary>
    static void WaterStation(FacilityYard y)
    {
        const double gap = 4;
        var entry = new[] { ("site_pump", Face.Street), ("site_generator", Face.Street), ("site_tank", Face.Street), ("site_tank", Face.Street) };
        double t = y.Start(y.Env.MinY, entry), d = y.ListRow(t, 2.5, entry);
        if (d > 0) t += d + 2;
        double road = y.CrossRoad(t);
        t += road > 0 ? road + gap : 0;
        if (y.Sizes.TryGetValue("site_pctank", out var tank))
            y.Put("site_pctank", y.Env.MaxX - tank.x * .5, y.Env.MaxY - tank.y * .5, 0, -1);
        var headers = new List<(double s0, double s1, double t)>();
        var placed = new List<Coordinate>();
        while ((d = y.Row(t = y.Start(t, "site_reservoir"), "site_reservoir", gap, 0, placed)) > 0)
        {
            double s0 = double.MaxValue, s1 = double.MinValue;
            foreach (var c in placed) { s0 = Math.Min(s0, c.X); s1 = Math.Max(s1, c.X); }
            headers.Add((s0 - d * .5, s1 + d * .5, t - gap * .5));
            placed.Clear();
            t += d + gap;
        }
        if (road > 0 && headers.Count == 0) y.DropCrossRoad();
        // The trunk runs beside the first column; headers reach it so every row is connected.
        double trunk = double.MaxValue;
        foreach (var h in headers) trunk = Math.Min(trunk, h.s0 - gap * .5);
        foreach (var h in headers) y.PipeRun(headers.Count > 1 ? trunk : h.s0, h.t, h.s1, h.t);
        if (headers.Count > 1) y.PipeRun(trunk, headers[0].t, trunk, headers[headers.Count - 1].t);
    }

    /// <summary>
    /// Sewage plant: office, blower house, and digesters at the gate; behind each cross road, a row of clarifiers and a row of
    /// reaction basins of the same width, each basin piped to the clarifier in front of it.
    /// </summary>
    static void SewagePlant(FacilityYard y)
    {
        const double gap = 4;
        var entry = new[] { ("site_office", Face.Street), ("site_blower", Face.Street) };
        double t = y.Start(y.Env.MinY, entry), d = y.ListRow(t, 2.5, entry, "site_digester", 4);
        if (d > 0) t += d + 2;
        var clarifiers = new List<Coordinate>();
        var basins = new List<Coordinate>();
        while (true)
        {
            double road = y.CrossRoad(t), at = y.Start(t + (road > 0 ? road + 2 : 0), "site_clarifier");
            clarifiers.Clear(); basins.Clear();
            double front = y.Row(at, "site_clarifier", gap, 0, clarifiers);
            if (front > 0) at += front + gap;
            double rear = front > 0 ? y.Row(at, "site_basin", gap, 0, basins) : 0;
            if (front <= 0) { if (road > 0) y.DropCrossRoad(); break; }
            if (rear > 0)
            {
                foreach (var basin in basins)
                    foreach (var clarifier in clarifiers)
                        if (Math.Abs(basin.X - clarifier.X) < .5) y.PipeRun(basin.X, at - gap, basin.X, at);
                at += rear + 2;
            }
            t = at;
        }
    }

    /// <summary>
    /// Waste plant: incinerator plants behind a cross road with a weighbridge on it, then the office, a shed, and bunkers behind them.
    /// The road behind the plants and one along the far side close the loop the collection trucks drive.
    /// </summary>
    static void WastePlant(FacilityYard y)
    {
        double t = y.Env.MinY, d;
        bool any = false;
        while (true)
        {
            double road = y.CrossRoad(t), at = y.Start(t + (road > 0 ? road + 2 : 0), "site_plant");
            if ((d = y.Row(at, "site_plant", 12)) <= 0) { if (road > 0) y.DropCrossRoad(); break; }
            if (!any && road > 0 && y.Sizes.TryGetValue("site_scale", out var scale))
                y.Add("site_scale", y.GateS + FacilityRoad + scale.x * .5, t + scale.y * .5 + .2, 0, -1, true);
            t = at + d + 2;
            any = true;
        }
        if (any && (d = y.CrossRoad(t)) > 0) t += d + 2;
        var rear = new[] { ("site_office", Face.Street), ("site_shed", Face.Street), ("site_bunker", Face.Street), ("site_bunker", Face.Street) };
        y.ListRow(y.Start(t, rear), 3, rear);
    }

    const double PitOutlet = 8.0;        // From a crusher's center to its screen tower, where the yard conveyor starts (m), as site_crusher is authored.
    const int PitPilesPerCrusher = 4;    // Most stockpiles one crusher feeds before the line starts over with another crusher.
    const double QuarryPlantSpacing = 22; // Least clear run between a quarry's plants along the frontage (m), left to stockpiles and machines. Each run draws up to 2.5 times this.

    /// <summary>
    /// Open pit: only the forecourt (OPEN_PIT_YARD_DEPTH in from the road-facing edge, which the backend leaves undug) takes units.
    /// The rock reads from the pit to the gate. A haul road on the undug strip along the pit's rim reaches the crushers' hoppers; each
    /// crusher feeds a line of stockpiles; a yard road in front of the piles leads to the gate, past the office and the workshop
    /// (doors to the yard road) on the street side. Around these, machines stand parked off any line, and rocks, spoil heaps, and
    /// site clutter lie over the free ground, the margins of the site, and the pit. Plan.Pit is the area the backend digs.
    /// </summary>
    static void OpenPit(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        double yardDepth = Constants.OPEN_PIT_YARD_DEPTH, rim = Constants.OPEN_PIT_RIM_MARGIN;
        var y = OpenYard(p, seed, sizes, false, yardDepth);
        if (y == null) return;
        y.RoadPart = "site_gravel";
        double t = y.Env.MinY, d = y.ListRow(t, 2, new[] { ("site_office", Face.Street), ("site_workshop", Face.Yard) });
        if (d > 0) t += d + 2;
        double road = y.CrossRoad(t);
        if (!PitLines(y, t + (road > 0 ? road + 2 : 0), seed) && road > 0) y.DropCrossRoad();
        y.CrossRoad(yardDepth + (rim - FacilityRoad) * .5);
        var pit = Largest(And(y.Site.Buffer(-rim), Rect(y.Env.MinX - rim, yardDepth + rim, y.Env.MaxX + rim, y.Env.MaxY + rim)));
        if (pit != null) p.Pit = ToWorld(y.F, pit.ExteriorRing.Coordinates);
        Litter(y, seed, pit, new[] { "site_truck", "site_loader", "site_pickup", "site_truck", "site_drill" });
        y.Close();
    }

    /// <summary>
    /// What lies around an excavation's units: parked machines and clutter over the free forecourt, rocks and spoil heaps there and
    /// along the margins between the site edge and the excavation, and fallen rocks in the excavation itself (heaps would sit askew
    /// on its faces). The machines take a few draws each so the commoner ones come up more often.
    /// </summary>
    static void Litter(FacilityYard y, uint seed, Polygon pit, string[] machines)
    {
        var yard = new List<(string part, float share)>();
        foreach (string machine in machines) yard.Add((machine, .3f / machines.Length));
        yard.AddRange(y.Series("site_clutter", .26f));
        yard.AddRange(y.Series("site_rock", .16f));
        yard.AddRange(y.Series("site_heap", .06f));
        y.Scatter(y.Field, 8, seed, 1, yard);
        var margins = new List<(string part, float share)>(y.Series("site_rock", .3f));
        margins.AddRange(y.Series("site_heap", .2f));
        Geometry ground = y.Site.Buffer(-1.5);
        y.Scatter(pit != null ? Minus(Minus(ground, y.Field), pit) : Minus(ground, y.Field), 9, seed, 2, margins);
        if (pit != null) y.Scatter(pit, 16, seed, 3, y.Series("site_rock", .4f));
    }

    /// <summary>
    /// Quarry: the backend cuts the hill behind the forecourt (QUARRY_YARD_DEPTH in from the road-facing edge) down to the forecourt's
    /// level, so the floor runs on from the forecourt and the spine road leads straight onto it. The forecourt is one band: the office
    /// by the gate, and crushing-and-screening plants (each with its own sorted piles) against the cut with their hoppers toward it,
    /// spaced along the frontage. A settling pond and further stockpiles take turns in the free ground between them, with the same
    /// loose machines, rocks, heaps, and clutter as an open pit. Plan.Pit is the area the backend cuts and Plan.PitFloor where its level is read.
    /// </summary>
    static void Quarry(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        double yardDepth = Constants.QUARRY_YARD_DEPTH, rim = Constants.QUARRY_RIM_MARGIN;
        var y = OpenYard(p, seed, sizes, false, yardDepth);
        if (y == null) return;
        y.RoadPart = "site_gravel";
        y.ListRow(y.Env.MinY, 2, new[] { ("site_office", Face.Street) });
        if (sizes.TryGetValue("site_plant", out var plant))
        {
            double at = yardDepth - plant.y * .5;
            foreach (var piece in Polygons(And(y.Field, Rect(y.Env.MinX - 1, yardDepth - plant.y, y.Env.MaxX + 1, yardDepth))))
            {
                var e = piece.EnvelopeInternal;
                int placed = 0;
                for (double s = e.MinX + plant.x * .5; s + plant.x * .5 <= e.MaxX + 1e-6;)
                    s += y.Put("site_plant", s, at, 0, -1) ? plant.x + QuarryPlantSpacing * (1 + 1.5 * Rand(seed, 40 + placed++)) : 2;
            }
        }
        // What the plants leave of the strip against the cut: a pond here and there, then stockpiles in a loose row.
        Geometry rear = And(y.Field, Rect(y.Env.MinX - 1, yardDepth - 12.5, y.Env.MaxX + 1, yardDepth));
        y.Scatter(rear, 30, seed, 4, new List<(string part, float share)> { ("site_pond", .5f) }, true);
        y.Scatter(rear, 11, seed, 5, y.Series("site_stockpile", .8f), true);
        y.SpineTo(yardDepth + FacilityRoad);
        var pit = Largest(And(y.Site.Buffer(-rim), Rect(y.Env.MinX - rim, yardDepth, y.Env.MaxX + rim, y.Env.MaxY + rim)));
        if (pit != null)
        {
            p.Pit = ToWorld(y.F, pit.ExteriorRing.Coordinates);
            p.PitFloor = y.F.World(0, 0);
        }
        Litter(y, seed, pit, new[] { "site_truck", "site_loader", "site_truck", "site_pickup", "site_excavator" });
        y.Close();
    }

    /// <summary>
    /// Production lines across the band at depth t: a run-of-mine pad, a crusher with its hopper to the pit, then stockpiles
    /// (each line draws how many, from 2 to PitPilesPerCrusher) one conveyor span apart on the side the crusher's screen tower is on,
    /// each joined to the one before by a span of the overhead conveyor; the numbered pile parts take turns away from the crusher.
    /// The line repeats while crushers fit.
    /// Relies on how the parts are authored: site_crusher has its hopper on the back and its screen tower PitOutlet from the origin
    /// toward model -X, on the centerline; site_conveyor is symmetric along X about its one trestle, so trestles stand between piles;
    /// a pile's peak is over its origin, below the conveyor.
    /// </summary>
    static bool PitLines(FacilityYard y, double t, uint seed)
    {
        if (!y.Sizes.TryGetValue("site_crusher", out var crusher)) return false;
        const double gap = 3;
        // The hopper (model back) faces the pit, so the tower (model -X, Unity local +X) lies to the right of the unit's front.
        Vector2 front = y.F.Dir(0, -1);
        int dir = Vector2.Dot(new Vector2(front.y, -front.x), y.F.U) >= 0 ? 1 : -1;
        double pitch = y.Sizes.TryGetValue("site_conveyor", out var conveyor) ? conveyor.x : 0;
        int kinds = 0;
        while (y.Has("site_stockpile" + (kinds + 1))) kinds++;
        bool hasRom = y.Sizes.TryGetValue("site_rom", out var rom), feeds = kinds > 0 && pitch > 0;
        double at = t + crusher.y * .5;
        bool any = false;
        int lines = 0;
        foreach (var piece in Polygons(And(y.Field, Rect(y.Env.MinX - 1, t, y.Env.MaxX + 1, t + crusher.y))))
        {
            var e = piece.EnvelopeInternal;
            double cursor = dir > 0 ? e.MinX : e.MaxX, end = dir > 0 ? e.MaxX : e.MinX;
            while ((end - cursor) * dir >= crusher.x)
            {
                // A crusher goes only where its first pile fits too. Prefer room for the pad before it; where it fits neither way
                // (a slanted site edge, the end of the band), slide along.
                double center = 0;
                bool placed = false;
                foreach (double lead in hasRom ? new[] { rom.x + gap, 0 } : new[] { 0.0 })
                {
                    center = cursor + dir * (lead + crusher.x * .5);
                    if (feeds && !y.Fits("site_stockpile1", center + dir * (PitOutlet + pitch), at, 0, -1)) continue;
                    if (!y.Put("site_crusher", center, at, 0, -1)) continue;
                    if (lead > 0) y.Put("site_rom", cursor + dir * rom.x * .5, at, 0, -1);
                    placed = true;
                    break;
                }
                if (!placed) { cursor += dir * 2; continue; }
                any = true;
                cursor = center + dir * crusher.x * .5;
                int piles = 2 + (int)(Rand(seed, 60 + lines++) * (PitPilesPerCrusher - 1));
                for (int k = 1; k <= piles && feeds; k++)
                {
                    string pile = "site_stockpile" + ((k - 1) % kinds + 1);
                    double s = center + dir * (PitOutlet + pitch * k);
                    if (!y.Put(pile, s, at, 0, -1)) break;
                    y.Add("site_conveyor", s - dir * pitch * .5, at, 0, -1, true);
                    cursor = s + dir * y.Sizes[pile].x * .5;
                }
                cursor += dir * gap;
            }
        }
        return any;
    }
}
