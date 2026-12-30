using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Operation.Buffer;
using NetTopologySuite.Operation.Overlay;
using NetTopologySuite.Operation.OverlayNG;
using UnityEngine;

/// <summary>Ground-use placement plan. Planar geometry independent of loading order, rendering LOD, and finalized IDs.</summary>
public static partial class OpenSpaceLayout
{
    public const float CellSize = 2.5f;
    const int MaxAxis = 128;
    public const float BOUNDARY_TOLERANCE = 1e-3f; // Margin treating points on site edges as inside (m). Also used by QA tests.
    public sealed class Surface
    {
        // 敷地の配置と一緒に計算する平面の分割。地形に合わせる前の座標を通常表示と接写で共有する。
        internal List<Vector2> Points;
        internal List<int> Triangles;
        internal Func<Vector2, float> Coverage;
        public string Material;
        public Vector2[] Polygon;
        public Vector2[][] Holes;  // Inner ring (e.g. loop road around an island). Null if absent.
        public float Lift;         // Top height above ground (m).
        public string Side;        // Side (curb) material from ground to top. Null gives a flat surface without sides.
        public Vector2? Rows;      // Direction a crop's rows run. The top's UVs then run u across the rows and v along them (1 m = 1) from RowOrigin, and the distant mesh draws the top.
        public Vector2 RowOrigin;
        public float RowPitch;
        public float CropHeight;   // 土の面とは独立した株の高さ。刈り跡は 0。
        internal bool FarmYard;    // 埋立処分場の覆土も site_yard を使うので、部品名だけでは区別できない。
        internal bool FarmGround => FarmYard || Rows.HasValue;
        public float FarLift;      // Height above ground in the distant mesh (m), which reads the terrain coarsely and so needs more room than Lift. 0 leaves the surface out of it.
    }
    public class Prop
    {
        public string Part;
        public Vector2 Position;
        public Vector2 Forward;
        public Vector3 Scale = Vector3.one;  // Along the model's own axes (X width, Y height, Z depth).
        public bool Fitted;        // Placed from the actual model size, so the renderer skips its protrusion recheck.
        public bool Unit;          // A plant's building or equipment, or a civic square's flagpole: always combined into the building mesh. A plant's unit has its own distant model.
        public bool NoCollider;    // Ground cover is picked through to the parcel collider below it.
        public bool Lean;          // Tilted to the slope of the ground under it, for things lying on a hillside. Others stand upright.
        public float Use;          // Drawn only while the building's operation rate (0-1) exceeds this. 0 draws always.
        public Vector2? Ground;    // Where the ground height is read for a part fixed to another unit (that unit's position). Null reads it at Position.
        public float Lift;         // Height of the part's origin above that ground (m), for a part stacked on another.
    }
    /// <summary>
    /// A part laid between two points: a pipe rack, a conveyor, a duct, overhead wires. The part is authored along its X with the
    /// origin at mid-length on the line the span follows. It repeats end to end, stretched along X so a whole number fills the
    /// span, and each piece is sheared (not turned) to the slope, so its uprights stay upright.
    /// </summary>
    public sealed class Span
    {
        public string Part;
        public Vector2 A, B;
        public float LiftA, LiftB;        // Height of the line above the ground at each end (m).
        public Vector2? GroundA, GroundB; // Where an end's ground height is read (the unit it joins). Null reads it at the end.
        public bool Follow;               // The line keeps LiftA above the ground under each joint (a run on its own legs) instead of running straight between the ends.
        public string Leg;                // Support stood under each joint between pieces and stretched up to the line. Null stands none.
        public bool Unit;                 // Combined into the building mesh and drawn in the distant mesh, as a unit prop is.
    }
    public sealed class Plan
    {
        public Vector2[] Polygon;
        public readonly List<Surface> Surfaces = new List<Surface>();
        public readonly List<Prop> Props = new List<Prop>();
        public readonly List<Span> Spans = new List<Span>();
        internal List<(RoadLightBatch.Kind kind, Vector2 position, float height)> Lights;
        public readonly List<Vector2[]> ParkingBays = new List<Vector2[]>();
        public readonly List<Vector2> AccessCells = new List<Vector2>();
        public readonly List<BuildingRoadOpening> Openings = new List<BuildingRoadOpening>();
        public bool HasLoop;
        public bool IsPark; // 学校の校庭も競技場の部品を使うが、園内照明は公園だけに付ける。
        public Vector2? Gate;      // Center of the fence opening at a plant's gate. Null for sites without a fence.
        public Vector2[] Fence;    // Line the fence follows where part of the site is water (counterclockwise). Null follows the site's edge.
        public (Vector2 center, float radius)? TrackGate;  // Fence opening without a gate, where a depot's lead track leaves the site.
        public Vector2[] Pit;      // Area the backend digs at an open pit or quarry. Null for other sites.
        public Vector2? PitFloor;  // Where a quarry's floor level is read (the backend cuts down to the ground here). Null where the backend digs as deep as it can.
        public bool Bare;          // The site keeps its terrain: no ground panel, only a surface to click on.
        public bool Waterside;     // Heights are read at the water's surface where the plan lies over water, so units stand in the water.
        public readonly List<(Vector2 a, Vector2 b)> Lanes = new List<(Vector2, Vector2)>();  // Runs the building's lane part is tiled along.
    }
    sealed class Grid
    {
        public Vector2 U, V, Origin;
        public Vector2[] Polygon;
        public int Width, Height, Entry;
        public bool[] Inside;
        public Vector2 Point(float x, float y) => Origin + U * (x * CellSize) + V * (y * CellSize);
        public Vector2 Center(int i) => Point(i % Width + .5f, i / Width + .5f);
        public Vector2[] Box(float x, float y, float w, float h) => new[] {Point(x,y),Point(x+w,y),Point(x+w,y+h),Point(x,y+h)};
        public IEnumerable<int> Neighbors(int i)
        {
            int x=i%Width, y=i/Width;
            if (x>0) yield return i-1;
            if (x+1<Width) yield return i+1;
            if (y>0) yield return i-Width;
            if (y+1<Height) yield return i+Width;
        }
    }
    /// <summary>
    /// visualVariant2 seeds the layout. Parks also take visualVariant3 (tree density). Parks, civic squares and plants take the actual sizes
    /// (X width, Z depth) of the parts in the model folder; without sizes a park or a civic square gets its ground only and a plant nothing.
    /// Works (<see cref="IsWorksModel"/>) and farms also take the parts' heights above their origins. A waterside plan (<see cref="IsWatersideModel"/>) takes the shore it lies on.
    /// </summary>
    public static Plan Create(Vector2[] polygon, int modelType, float visualVariant2, float visualVariant3 = .5f, IReadOnlyDictionary<string, Vector2> partSizes = null,
        IReadOnlyDictionary<string, float> partHeights = null, Shore shore = null)
    {
        var plan = new Plan { Polygon = polygon };
        if (polygon == null || polygon.Length < 3) return plan;
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(visualVariant2)*1000000f);
        if (modelType == Constants.MODEL_PARK) { plan.IsPark = true; Park(plan, seed, visualVariant3, partSizes); return plan; }
        if (modelType is Constants.MODEL_SUBSTATION or Constants.MODEL_WATER_STATION or Constants.MODEL_SEWAGE_PLANT or Constants.MODEL_WASTE_PLANT)
        { UtilityPlant(plan, modelType, seed, partSizes); return plan; }
        if (modelType == Constants.MODEL_LANDFILL) { Landfill(plan, seed, partSizes); return plan; }
        if (modelType == Constants.MODEL_OPEN_PIT) { OpenPit(plan, seed, partSizes); return plan; }
        if (modelType == Constants.MODEL_QUARRY) { Quarry(plan, seed, partSizes); return plan; }
        if (modelType == Constants.MODEL_GAS_STATION) { GasStation(plan, seed, partSizes); return plan; }
        if (modelType == Constants.MODEL_HUTS) { Huts(plan, seed, partSizes); return plan; }
        if (modelType == Constants.MODEL_PLAZA) { Plaza(plan, partSizes); return plan; }
        if (modelType == Constants.MODEL_FARM) { Farm(plan, seed, partSizes, partHeights); return plan; }
        if (modelType == Constants.MODEL_EMERGENCY_SERVICES) return EmergencyServices(polygon, visualVariant2, partSizes);
        if (IsWorksModel(modelType)) { Works(plan, modelType, seed, partSizes, partHeights); return plan; }
        if (modelType == Constants.MODEL_WATER_INTAKE) { WaterIntake(plan, partSizes, partHeights, shore); return plan; }
        if (modelType == Constants.MODEL_DESALINATION) { ShorePlant(plan, DesalinationRecipe, seed, partSizes, partHeights, shore); return plan; }
        if (modelType == Constants.MODEL_OIL_TERMINAL) { ShorePlant(plan, OilTerminalRecipe, seed, partSizes, partHeights, shore); return plan; }
        if (modelType == Constants.MODEL_TANKER_TERMINAL) { ShorePlant(plan, TankerTerminalRecipe, seed, partSizes, partHeights, shore); return plan; }
        if (modelType == Constants.MODEL_NUCLEAR_PLANT) { NuclearPlant(plan, seed, partSizes, partHeights, shore); return plan; }
        if (modelType == Constants.MODEL_WELL_FIELD) { WellField(plan, seed, partSizes, partHeights); return plan; }
        if (modelType == Constants.MODEL_INLAND_OIL_TERMINAL) { InlandOilTerminal(plan, seed, partSizes, partHeights); return plan; }
        if (modelType == Constants.MODEL_PARKING)
        {
            var grid = MakeGrid(polygon);
            if (grid.Entry >= 0) Parking(plan, grid);
            if (plan.ParkingBays.Count == 0) SingleParkingBay(plan, grid);
        }
        else if (modelType == Constants.MODEL_ROTARY) Rotary(plan, seed);
        return plan;
    }

    // 通常配置が空のときだけ、接道辺に沿う外接矩形の中央と周囲の計9点を実寸で試す。
    // どこにも入らなければ、凹形でも敷地内にある点に固定し、縮尺だけを6回の二分探索で求める。
    static bool FitSingle(Geometry site, Vector2 size, out Coordinate center, out float scale)
    {
        center = null;
        scale = 1;
        if (site == null || site.IsEmpty || size.x <= 0 || size.y <= 0) return false;
        var region = PreparedGeometryFactory.Prepare(site);
        var env = site.EnvelopeInternal;
        bool FitsAt(Coordinate at, float ratio)
        {
            double w = size.x * ratio * .5, h = size.y * ratio * .5;
            return region.Covers(Rect(at.X - w, at.Y - h, at.X + w, at.Y + h));
        }
        float upper = (float)Math.Min(1, Math.Min(env.Width / size.x, env.Height / size.y));
        if (upper >= 1)
        {
            // 奥行きの浅い台形でも、手前の候補の端が接道辺を越えないよう移動量を抑える。
            double Offset(double span, float length) =>
                Math.Min(span * .25, Math.Max(0, (span - length) * .5 - BOUNDARY_TOLERANCE));
            double dx = Offset(env.Width, size.x), dy = Offset(env.Height, size.y);
            var offsets = new[] { 0, -1, 1 };
            foreach (int row in offsets)
                foreach (int col in offsets)
                {
                    center = new Coordinate(env.MinX + env.Width * .5 + col * dx, env.MinY + env.Height * .5 + row * dy);
                    if (FitsAt(center, 1)) return true;
                }
        }
        center = site.InteriorPoint.Coordinate;
        scale = 0;
        for (int i = 0; i < 6; i++)
        {
            float mid = (scale + upper) * .5f;
            if (FitsAt(center, mid)) scale = mid;
            else upper = mid;
        }
        return scale > 0;
    }

    static Prop SingleProp(Frame frame, string part, Coordinate at, float scale, bool unit = true) =>
        new Prop { Part = part, Position = frame.World(at.X, at.Y), Forward = -frame.V,
            Unit = unit, Fitted = true, Scale = Vector3.one * scale };

    // 付帯物だけ残ると主設備の置き場と重なるため、単独配置には元の配置の車路や小物を引き継がない。
    static bool SingleUnit(Plan plan, Frame frame, Geometry site, string part, IReadOnlyDictionary<string, Vector2> sizes)
    {
        if (!sizes.TryGetValue(part, out var size)
            || !FitSingle(site, size, out var center, out float scale)) return false;
        plan.Props.Clear();
        plan.Spans.Clear();
        plan.Surfaces.Clear();
        plan.Props.Add(SingleProp(frame, part, center, scale));
        return true;
    }
    static Grid MakeGrid(Vector2[] polygon)
    {
        Vector2 u=(polygon[1]-polygon[0]).normalized;
        if (u.sqrMagnitude < .5f) u=Vector2.right;
        Vector2 v=new Vector2(-u.y,u.x), front=(polygon[0]+polygon[1])*.5f;
        float minX=float.MaxValue,minY=float.MaxValue,maxX=float.MinValue,maxY=float.MinValue;
        foreach(var p in polygon)
        {
            float x=Vector2.Dot(p-front,u),y=Vector2.Dot(p-front,v);
            minX=Mathf.Min(minX,x); maxX=Mathf.Max(maxX,x); minY=Mathf.Min(minY,y); maxY=Mathf.Max(maxY,y);
        }
        // Decorate only the entrance-side 320m square of huge parcels; keep ground rendering over the full area.
        minX=Mathf.Max(minX,-MaxAxis*CellSize*.5f);
        maxX=Mathf.Min(maxX,minX+MaxAxis*CellSize);
        maxY=Mathf.Min(maxY,minY+MaxAxis*CellSize);
        var g=new Grid {U=u,V=v,Origin=front+u*minX+v*minY,Polygon=polygon,
            Width=Mathf.Max(1,Mathf.FloorToInt((maxX-minX)/CellSize+.0001f)),Height=Mathf.Max(1,Mathf.FloorToInt((maxY-minY)/CellSize+.0001f)),Entry=-1};
        g.Inside=new bool[g.Width*g.Height];
        float nearest=float.MaxValue;
        for(int i=0;i<g.Inside.Length;i++)
        {
            g.Inside[i]=ContainsPolygon(polygon,g.Box(i%g.Width,i/g.Width,1,1));
            float d=(g.Center(i)-front).sqrMagnitude;
            if(g.Inside[i] && d<nearest-.001f) {nearest=d;g.Entry=i;}
        }
        return g;
    }
    static int[] Flood(Grid g, bool[] allowed, int start)
    {
        int[] parent=new int[allowed.Length];
        for(int i=0;i<parent.Length;i++) parent[i]=-1;
        if(start<0 || !allowed[start]) return parent;
        var queue=new Queue<int>();queue.Enqueue(start);parent[start]=start;
        while(queue.Count>0)
        {
            int i=queue.Dequeue();
            foreach(int n in g.Neighbors(i)) if(allowed[n] && parent[n]<0) {parent[n]=i;queue.Enqueue(n);}
        }
        return parent;
    }
    static void Add(Plan p,string material,Vector2[] polygon,float lift=.012f)
    {
        p.Surfaces.Add(new Surface {Material=material,Polygon=polygon,Lift=lift});
    }
    static void Line(Plan p,Vector2 a,Vector2 b,float width,string material="site_marking",float lift=.025f)
    {
        Vector2 n=new Vector2(-(b-a).y,(b-a).x).normalized*width*.5f;
        var q=new[]{a-n,b-n,b+n,a+n};
        if(ContainsPolygon(p.Polygon,q)) Add(p,material,q,lift);
    }
    static void Parking(Plan p,Grid g)
    {
        int spine=Mathf.Clamp(g.Entry%g.Width-1,0,Mathf.Max(0,g.Width-2));
        var allowed=new bool[g.Inside.Length];
        for(int i=0;i<allowed.Length;i++) allowed[i]=g.Inside[i] && (i%g.Width==spine || i%g.Width==spine+1 || (i/g.Width)%6<2);
        int[] reachable=Flood(g,allowed,g.Entry);
        for(int i=0;i<reachable.Length;i++) if(reachable[i]>=0) p.AccessCells.Add(g.Center(i));
        for(int y=2;y+1<g.Height;y+=2)
        {
            if(y%6==0) continue;
            int aisle=y%6==2?y-1:y+2;
            if(aisle>=g.Height) continue;
            for(int x=0;x<g.Width;x++)
            {
                if(p.ParkingBays.Count>=512)return;
                if(x==spine || x==spine+1 || reachable[aisle*g.Width+x]<0) continue;
                if(!g.Inside[y*g.Width+x] || !g.Inside[(y+1)*g.Width+x]) continue;
                var q=g.Box(x+.06f,y+.06f,.88f,1.88f);
                if(!ContainsPolygon(p.Polygon,q)) continue;
                bool forward=y%6==2;
                AddParkingBay(p, q, forward, g.V, 1);
            }
        }
    }
    static void AddParkingBay(Plan p, Vector2[] q, bool forward, Vector2 inward, float scale)
    {
        p.ParkingBays.Add(q);
        Line(p,q[0],q[3],.10f * scale); Line(p,q[1],q[2],.10f * scale);
        Vector2 a = forward ? q[3] : q[0], b = forward ? q[2] : q[1];
        Line(p,a,b,.10f * scale);
        Vector2 nose = forward ? inward : -inward;
        p.Props.Add(new Prop { Part = "site_stop", Position = (a + b) * .5f - nose * (.24f * CellSize * scale),
            Forward = nose, Scale = Vector3.one * scale });
    }

    static void SingleParkingBay(Plan p, Grid g)
    {
        var frame = new Frame { O = g.Origin, U = g.U, V = g.V };
        if (!FitSingle(LocalSite(p, frame), new Vector2(CellSize, 2 * CellSize), out var at, out float scale)) return;
        var q = g.Box((float)at.X / CellSize - .44f * scale, (float)at.Y / CellSize - .94f * scale, .88f * scale, 1.88f * scale);
        AddParkingBay(p, q, true, g.V, scale);
    }
    static uint Hash(uint x) {unchecked {x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;return x^(x>>16);}}
    // ------------------------------------------------------------------ Station forecourt roundabout
    // Build in local coordinates relative to the road-facing edge (s=along edge, t=inward, origin=edge midpoint).
    // Use only NTS dilation/erosion/set operations so rotation/translation of the site preserves shape.
    // Left-hand traffic circulates clockwise from above. Buses stop with left doors at rear (station-side) outer boarding bays.

    static readonly GeometryFactory Nts = new GeometryFactory();
    const double LaneWidth = 7.0;      // Loop-road width (stopping strip and travel lane).
    const double AccessWidth = 7.0;    // Two-way, two-lane access.
    const double OneWayWidth = 4.8;    // One lane per side for separate entrance/exit.
    const double BayDepth = 3.0;       // Bus-bay depth extending the rear perimeter.
    const double ReturnRadius = 3.0;   // Corner rounding at access, loop road, and front road.
    const float Curb = .15f;           // Sidewalk/island curb height.

    static Geometry Union(Geometry a, Geometry b) => OverlayNGRobust.Overlay(a, b, SpatialFunction.Union);
    static Geometry Minus(Geometry a, Geometry b) => OverlayNGRobust.Overlay(a, b, SpatialFunction.Difference);
    static Geometry And(Geometry a, Geometry b) => OverlayNGRobust.Overlay(a, b, SpatialFunction.Intersection);

    static BufferParameters Round() => new BufferParameters { JoinStyle = JoinStyle.Round, QuadrantSegments = 8 };

    sealed class Frame
    {
        public Vector2 O, U, V;
        public double Half;
        public double FrontMin, FrontMax;
        // 連なる接道辺の頂点列（ローカル座標、s 昇順）。直線の接道では両端の2点。
        public Coordinate[] Front;
        public Coordinate Local(Vector2 p) => new Coordinate(Vector2.Dot(p - O, U), Vector2.Dot(p - O, V));
        public Vector2 World(double s, double t) => O + U * (float)s + V * (float)t;
        public Vector2 Dir(double s, double t) => (U * (float)s + V * (float)t).normalized;

        // 接道位置 s における道路境界の奥行き t。直線の接道では常に 0。
        public double FrontAt(double s)
        {
            if (Front == null || Front.Length < 2) return 0;
            if (s <= Front[0].X) return Front[0].Y;
            for (int i = 0; i + 1 < Front.Length; i++)
            {
                double x0 = Front[i].X, x1 = Front[i + 1].X;
                if (s <= x1 && x1 > x0 + 1e-9)
                    return Front[i].Y + (Front[i + 1].Y - Front[i].Y) * ((s - x0) / (x1 - x0));
            }
            return Front[Front.Length - 1].Y;
        }

        // 接道折れ線から道路側 (-V) へ depth だけ広げた車路領域。直線の接道では Rect(-Half, -depth, Half, 0) に一致する。
        public Geometry RoadBand(double depth)
        {
            if (Front == null || Front.Length < 2 || FrontMax - FrontMin < 1e-4)
                return Rect(-Half, -depth, Half, 0);
            var ring = new Coordinate[Front.Length * 2 + 1];
            for (int i = 0; i < Front.Length; i++)
                ring[i] = new Coordinate(Front[i].X, Front[i].Y - depth);
            for (int i = 0; i < Front.Length; i++)
                ring[Front.Length + i] = new Coordinate(Front[Front.Length - 1 - i].X, Front[Front.Length - 1 - i].Y);
            ring[ring.Length - 1] = ring[0].Copy();
            return Nts.CreatePolygon(ring).Buffer(0);
        }
    }

    static float Rand(uint seed, int k) => (Hash(seed * 0x9E3779B1u + (uint)k * 0x85EBCA77u) & 0xFFFFFF) / (float)0xFFFFFF;

    static Geometry Rect(double s0, double t0, double s1, double t1) =>
        Nts.CreatePolygon(new[] {new Coordinate(s0,t0),new Coordinate(s1,t0),new Coordinate(s1,t1),new Coordinate(s0,t1),new Coordinate(s0,t0)});

    static Geometry Poly(params double[] st)
    {
        var c = new Coordinate[st.Length / 2 + 1];
        for (int i = 0; i < st.Length / 2; i++) c[i] = new Coordinate(st[2 * i], st[2 * i + 1]);
        c[c.Length - 1] = c[0].Copy();
        return Nts.CreatePolygon(c);
    }

    /// <summary>Largest-area polygon. Null for empty/line/point-only geometry.</summary>
    static Polygon Largest(Geometry g)
    {
        Polygon best = null;
        if (g == null) return null;
        for (int i = 0; i < g.NumGeometries; i++)
            if (g.GetGeometryN(i) is Polygon poly && !poly.IsEmpty && (best == null || poly.Area > best.Area)) best = poly;
        return best;
    }

    static IEnumerable<Polygon> Polygons(Geometry g)
    {
        if (g == null) yield break;
        for (int i = 0; i < g.NumGeometries; i++)
        {
            var part = g.GetGeometryN(i);
            if (part is Polygon poly && !poly.IsEmpty) yield return poly;
            else if (part is GeometryCollection && part != g) foreach (var inner in Polygons(part)) yield return inner;
        }
    }

    static bool Fits(Geometry g, double inset) => g != null && !g.Buffer(-inset, Round()).IsEmpty;

    /// <summary>Convert an NTS surface (including holes) to a plan surface. A side material creates curb sides from ground to top.</summary>
    static void Emit(Plan p, Frame f, Geometry g, string material, float lift, string side = null)
    {
        foreach (var poly in Polygons(g))
        {
            if (poly.Area < .02) continue;
            var holes = new List<Vector2[]>();
            for (int h = 0; h < poly.NumInteriorRings; h++)
                if (Math.Abs(Area(poly.GetInteriorRingN(h).Coordinates)) > .02) holes.Add(ToWorld(f, poly.GetInteriorRingN(h).Coordinates));
            p.Surfaces.Add(new Surface {Material=material,Polygon=ToWorld(f,poly.ExteriorRing.Coordinates),
                Holes=holes.Count>0?holes.ToArray():null,Lift=lift,Side=side});
        }
    }

    static Vector2[] ToWorld(Frame f, Coordinate[] ring)
    {
        var points = new Vector2[ring.Length - 1];
        for (int i = 0; i < points.Length; i++) points[i] = f.World(ring[i].X, ring[i].Y);
        return points;
    }

    static double Area(Coordinate[] ring)
    {
        double a = 0;
        for (int i = 0; i + 1 < ring.Length; i++) a += ring[i].X * ring[i + 1].Y - ring[i + 1].X * ring[i].Y;
        return a * .5;
    }

    /// <summary>Narrow rectangle along (ds, dt) (white lines/stop lines).</summary>
    static Geometry Strip(double s, double t, double ds, double dt, double length, double width)
    {
        double n = Math.Sqrt(ds * ds + dt * dt); ds /= n; dt /= n;
        double hs = -dt * width * .5, ht = ds * width * .5;
        double s1 = s + ds * length, t1 = t + dt * length;
        return Poly(s - hs, t - ht, s1 - hs, t1 - ht, s1 + hs, t1 + ht, s + hs, t + ht);
    }

    /// <summary>Walk a ring by arc length, returning points/tangents (ring direction) every step.</summary>
    static IEnumerable<(double s, double t, double ds, double dt)> Walk(Coordinate[] ring, double start, double step)
    {
        double next = start, walked = 0;
        for (int i = 0; i + 1 < ring.Length; i++)
        {
            double ds = ring[i + 1].X - ring[i].X, dt = ring[i + 1].Y - ring[i].Y, len = Math.Sqrt(ds * ds + dt * dt);
            if (len < 1e-9) continue;
            while (next <= walked + len)
            {
                double k = (next - walked) / len;
                yield return (ring[i].X + ds * k, ring[i].Y + dt * k, ds / len, dt / len);
                next += step;
            }
            walked += len;
        }
    }

    /// <summary>Ring with normalized winding. clockwise=true is clockwise from above.</summary>
    static Coordinate[] Oriented(Coordinate[] ring, bool clockwise)
    {
        var copy = (Coordinate[])ring.Clone();
        if ((Area(copy) < 0) != clockwise) Array.Reverse(copy);
        return copy;
    }

    sealed class Placer
    {
        public Plan Plan; public Frame F;
        public readonly List<Geometry> Taken = new List<Geometry>();
        /// <summary>Place occupancy centered at (s,t), facing (fs,ft), width w (local X), depth d (forward), if inside region without overlaps.</summary>
        public bool Put(string part, double s, double t, double fs, double ft, double w, double d, Geometry region)
        {
            if (Plan.Props.Count >= 160) return false;
            double n = Math.Sqrt(fs * fs + ft * ft); fs /= n; ft /= n;
            double xs = ft, xt = -fs;
            var box = Poly(s - xs * w / 2 - fs * d / 2, t - xt * w / 2 - ft * d / 2, s + xs * w / 2 - fs * d / 2, t + xt * w / 2 - ft * d / 2,
                s + xs * w / 2 + fs * d / 2, t + xt * w / 2 + ft * d / 2, s - xs * w / 2 + fs * d / 2, t - xt * w / 2 + ft * d / 2);
            if (region == null || !region.Contains(box)) return false;
            foreach (var other in Taken) if (other.Intersects(box)) return false;
            Taken.Add(box);
            Plan.Props.Add(new Prop {Part = part, Position = F.World(s, t), Forward = F.Dir(fs, ft)});
            return true;
        }
    }

    static void Rotary(Plan p, uint seed)
    {
        Vector2 u = (p.Polygon[1] - p.Polygon[0]).normalized;
        var f = new Frame { O = (p.Polygon[0] + p.Polygon[1]) * .5f, U = u, V = new Vector2(-u.y, u.x) };
        Geometry site = LocalSite(p, f);
        if (site == null) return;
        var env = site.EnvelopeInternal;
        double halfFront = Vector2.Distance(p.Polygon[0], p.Polygon[1]) * .5;
        // 車道の幅だけ内側に寄せても島が残る寸法がなければ、周回路の形状計算を省く。
        if (Math.Min(env.Width, env.Height) <= 2 * (LaneWidth + 1.6))
        {
            RotaryFallback(p, f, site, halfFront);
            return;
        }
        // Shape variation comes from visual_variant2: left/right sidewalk widths, front/station-side plaza depths, four outer corner radii, and access positions.
        double[][] tries = {
            new[]{3.5 + 1.5 * Rand(seed, 1), 4.5 + 1.5 * Rand(seed, 2), 7.5 + 2.5 * Rand(seed, 3), 6 + 7 * Rand(seed, 4), 2.5 * Rand(seed, 8), 2.5 * Rand(seed, 9)},
            new[]{2.5, 3.5, 5.0, 5.0, 0, 0}};
        foreach (var setting in tries)
        {
            double side = setting[0], front = setting[1], rear = setting[2], radius = setting[3];
            var region = Largest(And(site.Buffer(-side, Round()),
                Rect(env.MinX + setting[4], front, env.MaxX - setting[5], env.MaxY - rear)));
            if (!Fits(region, LaneWidth + 1.6)) continue;
            // Leave projections too narrow for islands (e.g. L-shaped arms) as plazas outside the loop road.
            region = Largest(region.Buffer(-(LaneWidth + 1.6), Round()).Buffer(LaneWidth + 1.6, Round()));
            if (region == null) continue;
            Polygon outer = null;
            for (double scale = 1; scale > .1 && outer == null; scale *= .7)
            {
                var opened = Largest(RoundCorners(region, radius * scale, seed));
                if (opened != null && opened.Area > region.Area * .7 && Fits(opened, LaneWidth + 1.6)) outer = opened;
            }
            if (outer == null) continue;
            // Inset islands by loop-road width. Retain areas split by narrow necks if sufficiently large (L-site loop roads).
            double islandRound = 1.5 + 2.5 * Rand(seed, 7);
            var pieces = new List<Geometry>();
            foreach (var piece in Polygons(outer.Buffer(-LaneWidth, Round()).Buffer(-islandRound, Round()).Buffer(islandRound, Round())))
                if (piece.Area >= 8) pieces.Add(piece);
            if (pieces.Count == 0 || Largest(Nts.BuildGeometry(pieces)).Area < 10) continue;
            if (BuildRotary(p, f, site, outer, Nts.BuildGeometry(pieces), halfFront, seed)) return;
        }
        RotaryFallback(p, f, site, halfFront);
    }

    /// <summary>
    /// Round four corners with different radii (slight per-site outer-shape variation). Cut/connect rounded shapes by quadrant.
    /// Straight edges stay aligned for any radius; seams meet if radii stay below half each edge length.
    /// </summary>
    static Geometry RoundCorners(Geometry region, double radius, uint seed)
    {
        var env = region.EnvelopeInternal;
        double cs = (env.MinX + env.MaxX) * .5, ct = (env.MinY + env.MaxY) * .5;
        double limit = Math.Min(env.Width, env.Height) * .5 - .5;
        var pieces = new List<Geometry>();
        for (int q = 0; q < 4; q++)
        {
            double r = Math.Max(1.5, Math.Min(limit, radius * (.55 + .9 * Rand(seed, 20 + q))));
            var opened = region.Buffer(-r, Round()).Buffer(r, Round());
            var quadrant = Rect(q % 2 == 0 ? env.MinX - 1 : cs, q < 2 ? env.MinY - 1 : ct, q % 2 == 0 ? cs : env.MaxX + 1, q < 2 ? ct : env.MaxY + 1);
            pieces.Add(And(opened, quadrant));
        }
        return OverlayNGRobust.Union(pieces).Buffer(0);
    }

    static bool BuildRotary(Plan p, Frame f, Geometry site, Polygon outer, Geometry island, double halfFront, uint seed)
    {
        var env = outer.EnvelopeInternal;
        double tRear = env.MaxY, tFront = env.MinY;
        // Extend the rear perimeter outward 3m for bus bays, only where enough length remains for a shelter and rear walkway (4m).
        Geometry roadCore = outer;
        double bayS = 0, bayLength = 0;
        for (double length = Math.Min(26, env.Width * .75); length >= 12; length -= 2)
        {
            double sc = (env.MinX + env.MaxX) * .5;
            var bay = And(outer.Buffer(BayDepth, Round()), Rect(sc - length / 2, tRear - LaneWidth, sc + length / 2, tRear + BayDepth + 1));
            if (!site.Contains(bay.Buffer(4.2, Round()))) continue;
            roadCore = Union(outer, bay);
            bayS = sc; bayLength = length;
            break;
        }
        // Put access where the road-facing edge overlaps the loop front. Separate entry (right)/exit (left) if wide; otherwise use one two-way, two-lane access.
        double lo = Math.Max(env.MinX, -halfFront), hi = Math.Min(env.MaxX, halfFront);
        var accesses = new List<(double s, double width, bool entry, bool exit)>();
        double splitLo = lo + OneWayWidth / 2 + ReturnRadius + .5, splitHi = hi - OneWayWidth / 2 - ReturnRadius - .5;
        if (splitHi - splitLo >= 16 && Rand(seed, 6) > .45)
        {
            accesses.Add((splitHi - (splitHi - splitLo) * .1, OneWayWidth, true, false));
            accesses.Add((splitLo + (splitHi - splitLo) * .1, OneWayWidth, false, true));
        }
        else
        {
            double a0 = lo + AccessWidth / 2 + ReturnRadius + .5, a1 = hi - AccessWidth / 2 - ReturnRadius - .5;
            if (a1 < a0) return false;
            accesses.Add(((a0 + a1) * .5 + (Rand(seed, 5) - .5) * (a1 - a0) * .6, AccessWidth, true, true));
        }
        foreach (var a in accesses)
        {
            var strip = And(outer, Rect(a.s - a.width / 2, env.MinY - 1, a.s + a.width / 2, env.MaxY + 1));
            if (strip.IsEmpty) return false;
            double reach = strip.EnvelopeInternal.MinY + LaneWidth * .5;
            roadCore = Union(roadCore, Rect(a.s - a.width / 2, -2, a.s + a.width / 2, reach));
        }
        // Round loop/access corners; add quarter-circle corner fillets where access meets the front road.
        Geometry road = roadCore.Buffer(ReturnRadius, Round()).Buffer(-ReturnRadius, Round());
        foreach (var a in accesses)
            foreach (int side in new[]{-1, 1})
            {
                double edge = a.s + side * a.width / 2, r = ReturnRadius;
                var square = Rect(Math.Min(edge, edge + side * r), 0, Math.Max(edge, edge + side * r), r);
                var disk = Nts.CreatePoint(new Coordinate(edge + side * r, r)).Buffer(r, Round());
                road = Union(road, Minus(square, disk));
            }
        var roadFull = Largest(And(road, site));
        if (roadFull == null || !roadFull.Contains(island)) return false;
        var plaza = Minus(site, roadFull);
        AddRoadOpenings(p, f, roadFull, halfFront, accesses);
        p.HasLoop = true;

        // Surfaces: loop road, raised sidewalks, islands (grass/curbs), and curb-top strips.
        Emit(p, f, roadFull, "site_asphalt", .012f);
        Emit(p, f, plaza, "site_paving", Curb, "site_curb");
        Emit(p, f, island, "site_grass", Curb, "site_curb");
        Emit(p, f, And(plaza, roadFull.Buffer(.3, Round())), "site_curb", Curb + .003f);
        Emit(p, f, Minus(island, island.Buffer(-.3, Round())), "site_curb", Curb + .003f);

        // Markings: dashed lane dividers, clockwise arrows, crosswalks, stop lines, and yellow bus-bay frames.
        var lanes = Largest(outer.Buffer(-LaneWidth * .5, Round()));
        var islandHalo = island.Buffer(.5, Round());
        if (lanes != null)
            foreach (var d in Walk(Oriented(lanes.ExteriorRing.Coordinates, true), 1.5, 6))
            {
                var dash = Strip(d.s, d.t, d.ds, d.dt, 3, .15);
                if (roadFull.Contains(dash) && !islandHalo.Intersects(dash)) Emit(p, f, dash, "site_marking", .022f);
            }
        var inner = Largest(outer.Buffer(-LaneWidth * .75, Round()));
        if (inner != null)
        {
            var cw = Oriented(inner.ExteriorRing.Coordinates, true);
            double perimeter = inner.Length;
            foreach (double k in new[]{.2, .45, .7, .95})
                foreach (var d in Walk(cw, perimeter * k, perimeter))
                {
                    double ns = -d.dt, nt = d.ds;
                    double s0 = d.s - d.ds * 1.4, t0 = d.t - d.dt * 1.4, s1 = d.s + d.ds * .2, t1 = d.t + d.dt * .2, s2 = d.s + d.ds * 1.4, t2 = d.t + d.dt * 1.4;
                    var arrow = Poly(s0 + ns * .12, t0 + nt * .12, s1 + ns * .12, t1 + nt * .12, s1 + ns * .45, t1 + nt * .45, s2, t2,
                        s1 - ns * .45, t1 - nt * .45, s1 - ns * .12, t1 - nt * .12, s0 - ns * .12, t0 - nt * .12);
                    if (roadFull.Contains(arrow) && !island.Intersects(arrow)) Emit(p, f, arrow, "site_marking", .022f);
                }
        }
        double crossing = Math.Min(2.4, tFront * .45);
        var yellow = new List<Geometry>();
        foreach (var a in accesses)
        {
            for (double x = a.s - a.width / 2 + .4; x + .45 <= a.s + a.width / 2 - .35; x += .9)
                Emit(p, f, And(Rect(x, crossing - 1.5, x + .45, crossing + 1.5), roadFull), "site_marking", .022f);
            if (a.exit)
            {
                double s0 = a.entry ? a.s : a.s - a.width / 2 + .3;
                Emit(p, f, And(Rect(s0, crossing + 1.9, a.s + a.width / 2 - .3, crossing + 2.2), roadFull), "site_marking", .022f);
            }
            foreach (int side in new[]{-1, 1})
            {
                double edge = a.s + side * (a.width / 2 + .2);
                yellow.Add(Rect(Math.Min(edge, edge + side * .3), crossing - 1.5, Math.Max(edge, edge + side * .3), crossing + 1.5));
            }
        }
        if (bayLength > 0)
        {
            double s0 = bayS - bayLength / 2 + 1.5, s1 = bayS + bayLength / 2 - 1.5, t0 = tRear + .4, t1 = tRear + BayDepth - .2;
            foreach (var line in new[]{Rect(s0, t0, s1, t0 + .15), Rect(s0, t1 - .15, s1, t1), Rect(s0, t0, s0 + .15, t1), Rect(s1 - .15, t0, s1, t1)})
                Emit(p, f, And(line, roadFull), "site_yellow", .022f);
            // Tactile paving 0.6m from the boarding-bay curb.
            yellow.Add(And(Minus(roadFull.Buffer(.9, Round()), roadFull.Buffer(.6, Round())),
                Rect(bayS - bayLength / 2, tRear, bayS + bayLength / 2, tRear + BayDepth + 2)));
        }
        foreach (var tactile in yellow) Emit(p, f, And(tactile, plaza), "site_tactile", Curb + .006f);

        // Props: island clock tower/trees/lights; bay shelters/vending machines; taxi rank; outer lights/benches; plaza trees/plantings; bollards.
        var placer = new Placer {Plan = p, F = f};
        var islandSpace = island.Buffer(-.35, Round());
        var plazaSpace = plaza.Buffer(-.3, Round());
        var mainIsland = Largest(island);
        Coordinate clock = null;
        if (Fits(mainIsland, 2.6))
        {
            var c = mainIsland.Centroid.Coordinate;
            var core = mainIsland.Buffer(-2.4, Round());
            if (!core.Contains(Nts.CreatePoint(c))) c = core.InteriorPoint.Coordinate;
            if (placer.Put("site_clock", c.X, c.Y, 0, -1, 1.4, 1.4, islandSpace))
            {
                clock = c;
                Emit(p, f, And(Nts.CreatePoint(c).Buffer(2.3, Round()), mainIsland.Buffer(-.6, Round())), "site_paving", Curb + .004f);
            }
        }
        var islandEnv = island.EnvelopeInternal;
        var treeIsland = island.Buffer(-1.1, Round());
        var lampIsland = mainIsland.Buffer(-.8, Round());
        double off = 1.5 + Rand(seed, 11) * 2;
        int trees = 0;
        for (double t = islandEnv.MinY + off; t < islandEnv.MaxY && trees < 10; t += 4.6)
            for (double s = islandEnv.MinX + off; s < islandEnv.MaxX && trees < 10; s += 4.6)
            {
                if (clock != null && Math.Abs(s - clock.X) < 3.4 && Math.Abs(t - clock.Y) < 3.4) continue;
                if (Rand(seed, 100 + (int)(s * 7 + t * 131)) < .2) continue;
                if (placer.Put("site_tree", s, t, 0, -1, 2.6, 2.6, treeIsland)) trees++;
            }
        foreach (int side in new[]{-1, 1})
        {
            var edge = lampIsland.EnvelopeInternal;
            double s = side < 0 ? edge.MinX : edge.MaxX, t = (edge.MinY + edge.MaxY) * .5;
            var hit = And(lampIsland, Rect(s - side * 3, t - .3, s + side * .01, t + .3)).EnvelopeInternal;
            if (!hit.IsNull) placer.Put("site_light", side < 0 ? hit.MinX + .3 : hit.MaxX - .3, t, side, 0, 1.4, .5, islandSpace);
        }
        double rowEnd = double.NaN;
        if (bayLength > 0)
        {
            int count = Math.Max(1, (int)((bayLength - 2) / 6.6));
            double start = bayS - (count - 1) * 3.3;
            for (int i = 0; i < count; i++)
                if (placer.Put("site_shelter", start + i * 6.6, tRear + BayDepth + 1.7, 0, -1, 6.2, 2.6, plazaSpace)) rowEnd = start + i * 6.6 + 3.1;
            if (!double.IsNaN(rowEnd)) placer.Put("site_vending", rowEnd + 1.6, tRear + BayDepth + 1.9, 0, -1, 2.2, .9, plazaSpace);
            placer.Put("site_taxi", bayS - bayLength / 2 - 3.5, tRear + .9, 0, -1, .6, .5, plazaSpace);
        }
        else
        {
            placer.Put("site_shelter", (env.MinX + env.MaxX) * .5, tRear + 1.7, 0, -1, 6.2, 2.6, plazaSpace);
        }
        // Lights/benches along outer curbs. Skip site-boundary sections (front-road access).
        var curb = Oriented(roadFull.ExteriorRing.Coordinates, false);
        var boundary = site.Boundary;
        foreach (var d in Walk(curb, 4 + Rand(seed, 12) * 6, 14))
        {
            if (boundary.Distance(Nts.CreatePoint(new Coordinate(d.s, d.t))) < .5) continue;
            double ns = d.dt, nt = -d.ds;
            placer.Put("site_light", d.s + ns * .8, d.t + nt * .8, -ns, -nt, 1.4, .5, plazaSpace);
        }
        int benches = 0;
        foreach (var d in Walk(curb, 9 + Rand(seed, 13) * 4, 11))
        {
            if (benches >= 6 || boundary.Distance(Nts.CreatePoint(new Coordinate(d.s, d.t))) < 3) continue;
            if (Rand(seed, 300 + benches * 17 + (int)d.s) < .4) continue;
            double ns = d.dt, nt = -d.ds;
            if (placer.Put("site_bench", d.s + ns * 2.4, d.t + nt * 2.4, -ns, -nt, 2.0, .7, plazaSpace)) benches++;
        }
        // Plaza space: trees away from front road/loop road, plantings in remaining space.
        var treeSpace = Minus(plaza, roadFull.Buffer(2.2, Round())).Buffer(-1.3, Round());
        var plazaEnv = plaza.EnvelopeInternal;
        int plazaTrees = 0, planters = 0;
        for (double t = plazaEnv.MinY + 3; t < plazaEnv.MaxY && plazaTrees < 12; t += 6.5)
            for (double s = plazaEnv.MinX + 3; s < plazaEnv.MaxX && plazaTrees < 12; s += 6.5)
                if (Rand(seed, 500 + (int)(s * 13 + t * 71)) > .35 && placer.Put("site_tree", s, t, 0, -1, 2.6, 2.6, treeSpace)) plazaTrees++;
        var planterSpace = Minus(plaza, roadFull.Buffer(1.8, Round())).Buffer(-.8, Round());
        for (double t = plazaEnv.MinY + 1.5; t < plazaEnv.MaxY && planters < 8; t += 4.5)
            for (double s = plazaEnv.MinX + 2; s < plazaEnv.MaxX && planters < 8; s += 5)
                if (Rand(seed, 700 + (int)(s * 17 + t * 29)) > .65 && placer.Put("site_planter", s, t, 0, -1, 2.4, 1.0, planterSpace)) planters++;
        // Bollards on both sides of access (prevent sidewalk entry).
        foreach (var a in accesses)
            foreach (int side in new[]{-1, 1})
                for (int k = 0; k < 2; k++)
                    placer.Put("site_bollard", a.s + side * (a.width / 2 + ReturnRadius + .6 + k * 1.3), .7, 0, -1, .25, .25, plazaSpace);
        var roadCenter = roadFull.InteriorPoint.Coordinate;
        p.AccessCells.Add(f.World(roadCenter.X, roadCenter.Y));
        return true;
    }

    /// <summary>Sites too small for a loop use road-edge boarding bays (drop-off) and raised sidewalks.</summary>
    static void RotaryFallback(Plan p, Frame f, Geometry site, double halfFront)
    {
        var env = site.EnvelopeInternal;
        if (halfFront < AccessWidth * .5 || env.Height < 9)
        {
            if (FitSingle(site, new Vector2(6.2f, 2.6f), out var at, out float scale))
                p.Props.Add(SingleProp(f, "site_shelter", at, scale, unit: false));
            return;
        }
        double half = Math.Min(Math.Max(AccessWidth * .5, halfFront - 3), 12);
        var bay = And(site, Rect(-half, -1, half, 5));
        foreach (int side in new[]{-1, 1})
        {
            double edge = side * half, r = ReturnRadius;
            bay = Union(bay, And(Minus(Rect(Math.Min(edge, edge + side * r), 0, Math.Max(edge, edge + side * r), r),
                Nts.CreatePoint(new Coordinate(edge + side * r, r)).Buffer(r, Round())), site));
        }
        var road = Largest(bay);
        if (road == null) return;
        var plaza = Minus(site, road);
        AddRoadOpenings(p, f, road, halfFront, null);
        Emit(p, f, road, "site_asphalt", .012f);
        Emit(p, f, plaza, "site_paving", Curb, "site_curb");
        Emit(p, f, And(plaza, road.Buffer(.3, Round())), "site_curb", Curb + .003f);
        var placer = new Placer {Plan = p, F = f};
        var space = plaza.Buffer(-.3, Round());
        placer.Put("site_shelter", 0, 5 + 1.7, 0, -1, 6.2, 2.6, space);
        foreach (int side in new[]{-1, 1})
            placer.Put("site_light", side * (half - 1), 5.8, 0, -1, 1.4, .5, space);
        placer.Put("site_bench", -half * .5 - 2.5, 7.2, 0, -1, 2.0, .7, space);
        placer.Put("site_vending", half * .5 + 2.5, 7.2, 0, -1, 2.2, .9, space);
    }
    /// <summary>Actual opening is the intersection of the rounded driveway and road-facing edge; distinct from internal cells or nominal lane width.</summary>
    static void AddRoadOpenings(Plan p, Frame f, Geometry road, double halfFront,
        List<(double s, double width, bool entry, bool exit)> accesses)
    {
        var boundary = Nts.CreateLineString(new[] { new Coordinate(-halfFront, 0), new Coordinate(halfFront, 0) });
        var crossing = And(road, boundary);
        var lines = new List<LineString>();
        void Collect(Geometry geometry)
        {
            if (geometry is LineString line && line.Length > .000001) lines.Add(line);
            else if (geometry is GeometryCollection group)
                for (int i = 0; i < group.NumGeometries; i++) Collect(group.GetGeometryN(i));
        }
        Collect(crossing);
        lines.Sort((a, b) => a.EnvelopeInternal.MinX.CompareTo(b.EnvelopeInternal.MinX));
        var intervals = new List<(double lo, double hi)>();
        foreach (var line in lines)
        {
            double lo = line.EnvelopeInternal.MinX, hi = line.EnvelopeInternal.MaxX;
            if (intervals.Count > 0 && lo <= intervals[intervals.Count - 1].hi + .0001)
                intervals[intervals.Count - 1] = (intervals[intervals.Count - 1].lo, Math.Max(hi, intervals[intervals.Count - 1].hi));
            else intervals.Add((lo, hi));
        }
        foreach (var (lo, hi) in intervals)
        {
            if (hi - lo < .2) continue;
            Vector2 a = f.World(lo, 0), b = f.World(hi, 0), outward = f.World(0, 0) - f.World(0, 1);
            var apron = Largest(And(road, Rect(lo, 0, hi, BuildingRoadAccess.ApronDepth)));
            if (apron == null) continue;
            var ring = apron.ExteriorRing.Coordinates;
            var points = new Vector2[ring.Length - 1];
            for (int i = 0; i < points.Length; i++) points[i] = f.World(ring[i].X, ring[i].Y);
            string flow = "both";
            if (accesses != null)
                foreach (var access in accesses)
                    if (access.s >= lo && access.s <= hi) flow = access.entry && access.exit ? "both" : access.entry ? "entry" : "exit";
            float pavement = ModularBodyBuilder.GROUND_OFFSET + .012f;
            p.Openings.Add(new BuildingRoadOpening { A = new Vector3(a.x, pavement, a.y), B = new Vector3(b.x, pavement, b.y),
                Outward = new Vector3(outward.x, 0, outward.y).normalized, Apron = points, FollowsTerrain = true, Flow = flow });
        }
    }

    static float Cross(Vector2 a,Vector2 b) => a.x*b.y-a.y*b.x;
    static bool Intersects(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
    {
        float ab1=Cross(b-a,c-a),ab2=Cross(b-a,d-a),cd1=Cross(d-c,a-c),cd2=Cross(d-c,b-c);
        float abTolerance=.001f*(b-a).magnitude,cdTolerance=.001f*(d-c).magnitude;
        return ((ab1>abTolerance && ab2<-abTolerance)||(ab2>abTolerance && ab1<-abTolerance))
            && ((cd1>cdTolerance && cd2<-cdTolerance)||(cd2>cdTolerance && cd1<-cdTolerance));
    }
    public static bool ContainsPolygon(Vector2[] polygon,Vector2[] candidate)
    {
        for(int i=0;i<candidate.Length;i++)
        {
            Vector2 a=candidate[i],b=candidate[(i+1)%candidate.Length];
            if(!PolygonUtils.Contains(polygon,a,BOUNDARY_TOLERANCE) || !PolygonUtils.Contains(polygon,(a+b)*.5f,BOUNDARY_TOLERANCE))return false;
            for(int j=0;j<polygon.Length;j++) if(Intersects(a,b,polygon[j],polygon[(j+1)%polygon.Length]))return false;
        }
        return true;
    }
    static bool PolygonsOverlap(Vector2[] a,Vector2[] b)
    {
        foreach(var p in a)if(PolygonUtils.Contains(b,p,BOUNDARY_TOLERANCE))return true;
        foreach(var p in b)if(PolygonUtils.Contains(a,p,BOUNDARY_TOLERANCE))return true;
        for(int i=0;i<a.Length;i++)for(int j=0;j<b.Length;j++)if(Intersects(a[i],a[(i+1)%a.Length],b[j],b[(j+1)%b.Length]))return true;
        return false;
    }
}
