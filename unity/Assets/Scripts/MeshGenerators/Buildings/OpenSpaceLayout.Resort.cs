using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Operation.OverlayNG;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    internal const int BeachResort = 1102;
    internal const int ResortHotel = 2022;
    internal static readonly string ResortHotelPrefix = "a" + ResortHotel;

    public sealed class HotelPlan
    {
        internal Vector2[] Outline;
        internal Vector2[] Projections;
        internal string Windows;
        internal Vector2 Axis;
    }

    // 正面の後退を済ませた矩形の長辺を客室幅で刻み、対になる壁を同じ断面で曲げる。
    // 長辺が道路側なら中央に玄関の幅を残し、その区間を先頭の辺にする。
    internal static HotelPlan Hotel(Vector2[] body, int style, Vector3 center)
    {
        var plan = new HotelPlan { Outline = body, Windows = OceanWalls(body, center) };
        int longest = 0;
        for (int i = 1; i < body.Length; i++)
            if ((body[(i+1)%body.Length]-body[i]).sqrMagnitude > (body[(longest+1)%body.Length]-body[longest]).sqrMagnitude)
                longest = i;
        plan.Axis = (body[(longest+1)%body.Length]-body[longest]).normalized;
        if (body.Length != 4) return plan;
        int side = longest % 2;
        Vector2 a = body[side], b = body[side+1], c = body[side+2], d = body[(side+3)%4];
        Vector2 axis = (b-a).normalized, across = new Vector2(-axis.y,axis.x);
        float span = (b-a).magnitude, depth = Vector2.Dot(d-a,across);
        // 室奥行きと玄関の庇を確保できない細長い棟、台形などの非矩形は元の輪郭を使う。
        float bend = Mathf.Min(depth-9f, depth*.48f, span*.14f);
        if (span < 27 || bend < 1.2f || (c-a-axis*span-across*depth).sqrMagnitude > .001f ||
            (d-a-across*depth).sqrMagnitude > .001f) return plan;
        plan.Axis = axis;
        bool towardFirst = plan.Windows[side] == '2' && plan.Windows[side+2] != '2';
        float lobby = side == 0 ? 4.8f : 2.35f;
        int count = Mathf.Max(2, Mathf.RoundToInt((span*.5f-lobby)/4.7f));
        int bays = 2*count+1, n = 2*(bays+1);
        var outline = new Vector2[n];
        var normals = new Vector2[n];
        var walls = new char[n];
        int first = side == 0 ? count : n-1;
        for (int i = 0; i < n; i++)
        {
            int k = (i+first)%n;
            int j = k <= bays ? k : n-1-k;
            float u = (j <= count ? j-count : j-count-1)/(float)count;
            float x = span*.5f + (j <= count ? -lobby : lobby) + (span*.5f-lobby)*u;
            // 両翼を浜に向けた中庭、中央が海へ膨らむ弧、左右で逆にしなる棟。
            float wave = style switch
            {
                300 => 1-u*u,
                600 => .5f+.5f*u*Mathf.Abs(u)*(3-2*Mathf.Abs(u)),
                _ => u*u*(1.6f-.6f*Mathf.Abs(u))
            };
            float y = k <= bays ? bend*(towardFirst ? 1-wave : wave*.72f)
                : depth-bend*(towardFirst ? wave*.72f : 1-wave);
            outline[i] = a + axis*x + across*y;
            int edge = (side + (k < bays ? 0 : k == bays ? 1 : k < n-1 ? 2 : 3))%4;
            Vector2 tangent = (body[(edge+1)%4]-body[edge]).normalized;
            normals[i] = new Vector2(tangent.y,-tangent.x);
            walls[i] = plan.Windows[edge];
        }
        plan.Outline = outline;
        plan.Projections = normals;
        plan.Windows = new string(walls);
        return plan;
    }

    // 海岸線の空間索引で周囲の海の広がりを測る。近い海を重くし、湖・河川とマップ外を除く。
    // 底面の辺ごとに外向き法線で判定するため、斜めの海岸では隣り合う二面にも客室が並ぶ。
    internal static string OceanWalls(Vector2[] polygon, Vector3 center)
    {
        Vector2 sea = Vector2.zero;
        bool bounded = Utils.CachedTerrainManager != null && Utils.CachedTerrainManager.HasTerrainSettings;
        if (CoastlineStore.HasCoastline)
        {
            for (int i = 0; i < 32; i++)
            {
                float angle = i * (Mathf.PI / 16);
                Vector2 ray = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                for (float r = 8; r <= 1024; r *= 1.5f)
                {
                    float x = center.x + ray.x * r, z = center.z + ray.y * r;
                    if (bounded && !Utils.IsWithinCityMap(x, z)) break;
                    if (CoastlineStore.IsLand(x, z) || WaterSurfaceStore.FindAt(x, z) != null || RiverStore.FindAt(x, z) != null) continue;
                    sea += ray / r;
                    break;
                }
            }
        }
        var walls = new char[polygon.Length];
        Vector2 direction = sea.normalized;
        for (int i = 0; i < walls.Length; i++)
        {
            Vector2 edge = (polygon[(i + 1) % walls.Length] - polygon[i]).normalized;
            walls[i] = direction == Vector2.zero || Cross(direction, edge) > .2f ? '2' : '1';
        }
        return new string(walls);
    }

    // 海岸に沿って s、陸に向かって t が増える。道路の中点は園路の起点として別に保持する。
    // 棟とパラソルは Blender -Y が海側。配置幅は通常モデルのデッキ・屋根・樹冠までを含む。
    internal static Plan Beach(Vector2[] site, int appearance, float variant, float density, IReadOnlyDictionary<string, Vector2> sizes, Shore shore)
    {
        var plan = new Plan { Polygon = site, Bare = true };
        if (site == null || site.Length < 3) return plan;
        var coast = OpenWaterfront(plan, sizes, null, shore);
        if (coast == null) return plan;
        Frame f = coast.Y.F;
        Geometry land = coast.Land;
        Emit(plan, f, land, "floor", 0);
        uint seed = (uint)Mathf.RoundToInt(Mathf.Clamp01(variant) * 1000000);
        var random = new ParkRandom(seed, BeachResort);
        var surf = new List<Geometry>();
        if (shore?.Waterlines != null)
        {
            foreach (var line in shore.Waterlines)
            {
                Coordinate[] points = Array.ConvertAll(line, f.Local);
                surf.Add(Nts.CreateLineString(points));
            }
        }
        Geometry dry = land;
        if (surf.Count > 0)
        {
            Geometry water = Nts.BuildGeometry(surf);
            Emit(plan, f, And(land, water.Buffer(2.6, Round())), "site_sand", .018f);
            // 白線の幅を少しずつ変え、直線の海岸でも波頭に丸みを残す。
            var foam = new List<Geometry> { water.Buffer(.21, Round()) };
            foreach (Geometry line in surf)
            {
                var wave = new List<Coordinate>();
                foreach (var (s, t, ds, dt) in Walk(line.Coordinates, 0, .85))
                {
                    double offset = .12 + .82*ParkNoise(seed, s/6, t/6) + random.Range(-.11, .11);
                    wave.Add(new Coordinate(s-dt*Math.Sign(ds)*offset, t+Math.Abs(ds)*offset));
                }
                if (wave.Count > 1) foam.Add(Nts.CreateLineString(wave.ToArray()).Buffer(.23, 3));
            }
            Emit(plan, f, And(land, OverlayNGRobust.Union(foam)), "site_foam", .036f);
            dry = Minus(land, water.Buffer(2.9, Round()));
        }
        Polygon yard = Largest(dry);
        if (yard == null || yard.Area < 12) return plan;

        Coordinate gate = f.Local((site[0]+site[1])*.5f);
        var entry = new Envelope(gate);
        Envelope env = yard.EnvelopeInternal;
        double scale = Math.Sqrt(yard.Area);
        var room = PreparedGeometryFactory.Prepare(yard);
        var blocks = new List<Geometry>();
        var reserved = new List<Geometry>();
        var anchors = new List<Coordinate>();
        var paving = new List<Geometry>();
        var garden = new List<Geometry>();
        double X(double ratio) => env.MinX + env.Width * ratio;
        double Y(double ratio) => env.MinY + env.Height * ratio;
        double pitch = Math.Max(1.4, Math.Max(env.Width, env.Height) / 65);
        var candidates = new List<Coordinate>();
        for (double t = env.MinY + pitch*.5; t < env.MaxY; t += pitch)
            for (double s = env.MinX + pitch*.5; s < env.MaxX; s += pitch)
                if (room.Contains(Nts.CreatePoint(new Coordinate(s, t)))) candidates.Add(new Coordinate(s, t));

        // 敷地を格子で探し、実寸と玄関前の通路を確保できる候補のうち狙った位置に最も近いものを採る。
        Coordinate Find(double w, double d, double x, double y, double setback)
        {
            var target = new Coordinate(x, y);
            candidates.Sort((a, b) => a.Distance(target).CompareTo(b.Distance(target)));
            foreach (var at in candidates)
            {
                var rect = Rect(at.X-w/2, at.Y-d/2-setback, at.X+w/2, at.Y+d/2);
                if (rect.EnvelopeInternal.Distance(entry) < 2.4 || !room.Covers(rect)) continue;
                if (!reserved.Exists(g => g.Intersects(rect))) return at;
            }
            return null;
        }

        void Lodge(string name, double x, double y)
        {
            if (!sizes.TryGetValue(name, out var size)) return;
            double w = size.x, d = size.y;
            Coordinate at = Find(w+2.8, d+2.8, x, y, 2.2);
            if (at == null) return;
            double s = at.X, t = at.Y;
            blocks.Add(ParkBox(s, t, 0, -1, w, d));
            reserved.Add(ParkBox(s, t-1, 0, -1, w+2.8, d+4.8));
            anchors.Add(new Coordinate(s, t-d/2-1.65));
            paving.Add(Strip(s, t-d/2+.16, 0, -1, 2.12, name == "site_store" ? 4.8 : 2.05));
            garden.Add(ParkBox(s, t+.5, 0, -1, w, d-1).Buffer(2.25, Round()));
            // 窓のある棟は建物メッシュに含め、配置した位置ごとに点灯用の UV を割り当てる。
            plan.Props.Add(new Prop { Part = name, Position = f.World(s, t), Forward = -f.V, Fitted = true, Unit = true });
        }

        double side = random.Next() > .5 ? .32 : .68;
        Lodge("site_store", X(side), Y(.62));
        Lodge("site_hut1", X(1-side), Y(.78));
        // 泳げる広さの水面とその周囲を歩ける幅が残るときだけ、テラスにプールを組み込む。
        double r = Math.Min(10, Math.Max(3.6, scale*.079));
        Coordinate pool = Find(3.6*r+5, 2.5*r+5, X(.5), Y(.46), 0);
        if (pool != null)
        {
            Geometry basin = Pool(pool, r, appearance);
            Geometry rim = basin.Buffer(.38, Round());
            Geometry deck = rim.Buffer(1.78, Round());
            blocks.Add(rim);
            reserved.Add(deck);
            anchors.Add(new Coordinate(pool.X, basin.EnvelopeInternal.MaxY + 1.95));
            paving.Add(deck);
            Emit(plan, f, Minus(rim, basin), "site_curb", .055f);
            Emit(plan, f, basin, "site_pool", .046f);
        }
        int huts = Math.Min(15, (int)(yard.Area / 860));
        for (int i = 1; i < huts; i++)
            Lodge("site_hut1", X(random.Range(.09, .91)), Y(random.Range(.66, .93)));

        Geometry open = blocks.Count == 0 ? yard : Minus(yard, OverlayNGRobust.Union(blocks));
        Polygon walk = Largest(open);
        if (walk == null) return plan;
        // 校庭と同じ経路探索。玄関やデッキと浜への出口を結び、棟を横切る近道は作らない。
        const double inset = 1.12;
        Polygon lane = Largest(walk.Buffer(-inset, Round()));
        if (lane != null)
        {
            Coordinate beach = new Coordinate(X(.5), Y(.18));
            var clear = PreparedGeometryFactory.Prepare(lane);
            candidates.Sort((a,b) => a.Distance(beach).CompareTo(b.Distance(beach)));
            Coordinate end = candidates.Find(c => clear.Contains(Nts.CreatePoint(c)));
            if (end != null) anchors.Add(end);
            var nodes = new List<ParkNode>();
            var edges = new List<ParkEdge>();
            // ParkNetwork は接道中央を原点に取る。園路の角度は海岸基準のままにする。
            ParkNetwork(walk, lane, inset, scale, 0, 1.85, seed, sizes, nodes, edges, anchors, true, gate);
            foreach (var e in edges)
            {
                paving.Add(Nts.CreateLineString(e.Line.ToArray()).Buffer(Math.Min(2.5, e.Width)*.5, Round()));
                foreach (var c in e.Line) plan.AccessCells.Add(f.World(c.X, c.Y));
            }
        }
        Geometry paths = paving.Count == 0 ? Nts.CreatePolygon()
            : And(open, OverlayNGRobust.Union(paving).Buffer(1.25, Round()).Buffer(-1.25, Round()));
        Emit(plan, f, paths, "site_paving", .029f);
        var placer = new ParkPlacer { Plan = plan, F = f, Sizes = sizes, Site = room,
            Hard = PreparedGeometryFactory.Prepare(Union(paths, Minus(yard, open))), Objects = new ParkDiscs(4) };
        // パラソルは潮が届かない位置から、岸に沿って間を空けて並べる。
        int rows = Math.Max(1, Math.Min(4, (int)(env.Height / 24)));
        for (int i = 0; i < rows; i++)
            for (double s = env.MinX+3+i%2*2.5; s < env.MaxX; s += random.Range(4.9, 6.7))
            {
                double t = env.MinY + 4.3 + i*5.1 + random.Range(-.6,.6);
                placer.Put("site_feature1", s, t, random.Range(-.18,.18), -1, false, .38);
            }
        int trees = Math.Min(160, (int)(yard.Area / 177 * (.65 + Mathf.Clamp01(density))));
        int attempts = 10*trees;
        for (int i = 0; i < attempts && trees > 0; i++)
        {
            double s = X(random.Next()), t = Y(random.Range(.23, 1)), a = random.Range(0, Math.PI*2);
            if (!placer.Put("site_tree1", s, t, Math.Cos(a), Math.Sin(a), false, 0)) continue;
            plan.Props[plan.Props.Count-1].Scale = new Vector3(1, (float)random.Range(.78, 1.35), 1);
            if (t > Y(.37)) garden.Add(Nts.CreatePoint(new Coordinate(s, t)).Buffer(random.Range(3.2, 6.7), 5));
            trees--;
        }
        if (garden.Count > 0)
        {
            Geometry lawn = OverlayNGRobust.Union(garden).Buffer(4, Round()).Buffer(-4, Round());
            Emit(plan, f, And(yard, lawn), "site_grass", .012f);
        }
        return plan;
    }

    static Geometry Pool(Coordinate center, double r, int appearance)
    {
        if (appearance == 600)
            return Rect(center.X-1.35*r, center.Y-.52*r, center.X+1.35*r, center.Y+.52*r).Buffer(.35*r, Round());
        var ring = new Coordinate[41];
        for (int i = 0; i < 40; i++)
        {
            double a = i*Math.PI/20;
            double bend = appearance == 300 ? .22*Math.Sin(3*a) : .29*Math.Cos(2*a);
            ring[i] = new Coordinate(center.X + 1.7*r*Math.Cos(a), center.Y + r*(.88*Math.Sin(a)+bend));
        }
        ring[40] = ring[0].Copy();
        return Nts.CreatePolygon(ring);
    }
}
