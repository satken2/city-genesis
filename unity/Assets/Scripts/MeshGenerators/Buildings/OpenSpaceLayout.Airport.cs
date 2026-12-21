using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    internal const int AirportTerminal = 1101;
    internal const string AirportPrefix = "a1101";

    const double DriveCurb = 6.2, DriveRoadside = DriveCurb + LaneWidth;

    // 正面の壁から道路側の区画端まで約22mを車寄せに使い、停車帯と通過車線は平場に収める。
    // 建物が浅くて壁を後退させられない場合も、平場に収まれば搭乗橋ごと移して通過車線と出入口を確保する。
    internal static Vector2[] AirportFootprint(Vector2[] outline, Vector2[] site, Vector2[] parcel)
    {
        if (outline == null || outline.Length < 3) return outline;
        Vector2 u = (outline[1] - outline[0]).normalized, outward = new(u.y, -u.x);
        Vector2 middle = (outline[0] + outline[1]) * .5f;
        float Gap(Vector2[] ring) => ring != null && FacingEdge(ring, middle, outward, out float d) >= 0 ? d : 0;
        const float entrance = 8;
        float shift = Mathf.Max(22 - Gap(parcel ?? site), (float)DriveRoadside + .5f - Gap(site)) - entrance;
        var bounds = InsetTerminal(outline, outward, ref shift);
        if (site == null || Mathf.Abs(shift) < .01f) return bounds;
        var shifted = Array.ConvertAll(bounds, p => p - outward * shift);
        return ContainsPolygon(site, shifted) ? shifted : bounds;
    }

    // 正面と背面の両端を同じ比率で詰め、台形でも取付辺の向きと左右の通路を保つ。
    // 両端に3.5mずつ通路を取れる間口では、背面の搭乗橋の取付部までの63mを確保する。
    static Vector2[] InsetTerminal(Vector2[] outline, Vector2 outward, ref float shift)
    {
        if (outline.Length != 4) return outline;
        float width = Vector2.Distance(outline[0], outline[1]);
        float rear = Vector2.Distance(outline[3], outline[2]);
        float span = Mathf.Min(width, rear);
        if (span <= 32f) return outline;
        float inset = Mathf.Min(.12f, 16f / span, (span - 32f) / (2 * span));
        if (rear >= 70f) inset = Mathf.Min(inset, (rear - 63f) / (2 * rear));
        var bounds = new[] {
            Vector2.Lerp(outline[0], outline[1], inset), Vector2.Lerp(outline[1], outline[0], inset),
            Vector2.Lerp(outline[2], outline[3], inset), Vector2.Lerp(outline[3], outline[2], inset)
        };
        // 玄関8m、本体20m、搭乗橋13mを残せる分だけ詰め、車寄せに不要な分は背面のエプロンに回す。
        Vector2 left = bounds[3] - bounds[0], right = bounds[2] - bounds[1];
        float dl = -Vector2.Dot(left, outward), dr = -Vector2.Dot(right, outward);
        float spare = Mathf.Clamp(Mathf.Min(dl, dr) - 41, 0, 16);
        if (spare <= 0) return bounds;
        float front = Mathf.Clamp(shift, 0, spare);
        shift -= front;
        bounds[0] += left * (front / dl);
        bounds[1] += right * (front / dr);
        bounds[2] -= right * ((spare - front) / dr);
        bounds[3] -= left * ((spare - front) / dl);
        return bounds;
    }

    static Plan Airport(Plan plan, Vector2[] footprint, Vector2[] wall, float doorWidth, uint seed,
        IReadOnlyDictionary<string, Vector2> sizes, (Vector2 a, Vector2 b)? frontage, Vector2[] parcel)
    {
        footprint = AirportFootprint(footprint, plan.Polygon, parcel);
        wall ??= footprint;
        // 正面の中点から道路へ向かって t、壁に沿って s。区画の道路境界が斜めでも乗降帯は玄関と平行にする。
        Vector2 u = (wall[1] - wall[0]).normalized;
        var f = new Frame { O = (wall[0] + wall[1]) * .5f, U = u, V = new Vector2(u.y, -u.x) };
        var site = LocalSite(plan, f);
        var building = LocalSite(new Plan { Polygon = wall }, f);
        if (site == null || building == null) return plan;
        plan.Bare = true;
        plan.Lights = new();
        var box = site.EnvelopeInternal;
        var yard = Minus(site, building);
        var front = And(yard, Rect(box.MinX - 1, 0, box.MaxX + 1, Math.Max(1, box.MaxY + 1))).Buffer(0);
        var apron = Minus(yard, front).Buffer(0);
        // 整地帯のうち、車寄せの出入口と中央歩道、滑走路から入る誘導路だけは地形に沿って区画端まで延ばす。
        var lot = parcel == null ? site : LocalSite(new Plan { Polygon = parcel }, f) ?? site;
        if (!lot.EqualsTopologically(site))
        {
            var bank = Minus(lot, site);
            var limits = lot.EnvelopeInternal;
            front = Union(front, And(bank, Rect(limits.MinX - 1, DriveRoadside + .25, limits.MaxX + 1, limits.MaxY + 1))).Buffer(0);
            if (frontage is { } gate)
            {
                var a = f.Local(gate.a);
                var b = f.Local(gate.b);
                var mid = f.Local((gate.a + gate.b) * .5f);
                double depth = site.Distance(Nts.CreatePoint(mid));
                if (depth > .01)
                {
                    // 滑走路を引いた向きにかかわらず、接続口から正面側（この座標系の +t）へ進む。
                    double direction = b.X >= a.X ? 1 : -1;
                    var link = Strip(mid.X, mid.Y, (a.Y - b.Y) * direction, Math.Abs(b.X - a.X),
                        depth + Constants.RUNWAY_FACE_TOLERANCE, Constants.RUNWAY_TAXIWAY_WIDTH_M);
                    apron = Union(apron, And(bank, link)).Buffer(0);
                }
            }
        }
        Emit(plan, f, apron, "floor", .018f);
        if (!apron.IsEmpty)
        {
            // 第3辺の後退が成立した場合だけ、base-stair3 の端点から搭乗橋の位置を測れる。
            var rear = ApronFrame(footprint);
            bool bridges = HasBridges(footprint, wall, rear);
            var offset = rear.Local(f.O);
            var transform = new NetTopologySuite.Geometries.Utilities.AffineTransformation(
                Vector2.Dot(f.U, rear.U), Vector2.Dot(f.V, rear.U), offset.X,
                Vector2.Dot(f.U, rear.V), Vector2.Dot(f.V, rear.V), offset.Y);
            var airside = And(site.Buffer(-.6, Mitre()), Rect(box.MinX - 1, box.MinY - 1, box.MaxX + 1, -.35)).Buffer(0);
            var perimeter = Minus(airside.Boundary, building.Buffer(.12, Mitre()));
            Coordinate outlet = null;
            if (frontage is { } edge)
            {
                var contact = Nts.CreateLineString(new[] { f.Local(edge.a), f.Local(edge.b) });
                perimeter = Minus(perimeter, contact.Buffer(Constants.RUNWAY_FACE_TOLERANCE + 1.5));
                outlet = rear.Local((edge.a + edge.b) * .5f);
            }
            AirportApron(plan, rear, transform.Transform(apron), transform.Transform(perimeter), bridges, sizes, outlet);
        }
        if (!front.IsEmpty)
            AirportDrive(plan, f, front, Vector2.Distance(wall[0], wall[1]) * .5, doorWidth, seed, sizes);
        // 舗装と駐機位置は平場を基準に決め、地表に植える街路樹のはみ出し判定には区画全体を使う。
        plan.Polygon = parcel ?? plan.Polygon;
        return plan;
    }

    // a1101の第3辺の端から18mと54mにある搭乗橋は、中心から横に約3mの蛇腹が機体に向く。
    // 胴体半径約2mを足した位置を機軸とし、機首から5.8m後ろの前方扉を蛇腹の中心（先端から1.4m）に合わせる。
    const double StandPitch = 36, BridgeOffset = 5, BridgeStop = -1.4 - 5.8, RemoteStop = 8.3;

    static bool HasBridges(Vector2[] footprint, Vector2[] wall, Frame rear) =>
        footprint.Length >= 4 && wall.Length >= 4 && Vector2.Dot(footprint[2] - wall[2], rear.V) > 1f;

    static bool FitsStand(Frame f, Vector2[] site, double x, double nose, double wing, double length)
    {
        double tail = nose + length;
        return ContainsPolygon(site, new[] { f.World(x-wing, nose), f.World(x+wing, nose), f.World(x+wing, tail), f.World(x-wing, tail) });
    }

    // 原点は搭乗橋を取り付ける第3辺の終点。蛇腹の先端を基準に建物側を負、滑走路側を正とする。
    static Frame ApronFrame(Vector2[] footprint)
    {
        Vector2 u = footprint.Length >= 4 ? footprint[2] - footprint[3] : footprint[1] - footprint[0];
        u.Normalize();
        return new Frame { O = footprint.Length >= 4 ? footprint[3] : footprint[2], U = u, V = new Vector2(-u.y, u.x) };
    }

    // 接続口から共通誘導路まで、半径13mの曲線と出口の直線を収める。路面の塗装と走行経路で同じ位置を使う。
    static double TaxiDepth(double depth) => Math.Min(52, depth - 15);

    // 最初の2枠が搭乗橋に対応する。翼端と尾部が収まる搭乗橋のうち接続口に近い方を使い、両方とも使えなければ沖止めにする。
    static List<Coordinate> StandApproach(Frame f, Vector2[] site, Coordinate outlet, bool bridges, out double first)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (Vector2 p in site)
        {
            double x = Vector2.Dot(p - f.O, f.U);
            min = Math.Min(min, x);
            max = Math.Max(max, x);
        }
        first = StandPitch * .5 - (bridges ? BridgeOffset : 5.8);
        if (!bridges && first < min + 16 && max - min < 70) first = (min + max) * .5;
        if (outlet == null) return null;
        double stand = 0, nearest = double.MaxValue;
        bool docked = false;
        for (double x = first; x + 16 <= max; x += StandPitch)
        {
            bool bridge = bridges && x < first + 2 * StandPitch;
            if (docked && !bridge) break;
            double delta = Math.Abs(x - outlet.X);
            if (delta >= nearest || x < min + 20 || x > max - 20) continue;
            // 駐機枠は旅客機の全幅37m、全長38.2mに余裕を持たせて共通の寸法で判定する。
            if (bridge && !FitsStand(f, site, x, BridgeStop, 20, 39)) continue;
            nearest = delta;
            stand = x;
            docked = bridge;
        }
        double straight = docked ? 19 : 32;
        if (nearest == double.MaxValue || outlet.Y <= straight) return null;
        var points = new List<Coordinate> { new(stand, docked ? BridgeStop : RemoteStop) };
        // 離れた搭乗橋へは共通誘導路を横に走り、両端の円弧で接続路と駐機線へ曲がる。
        if (docked && nearest >= Math.Min(26, outlet.Y - straight))
        {
            double sign = Math.Sign(outlet.X - stand);
            double r = Math.Min(13, (outlet.Y - straight) * .5);
            double taxi = Math.Max(straight + r, TaxiDepth(outlet.Y));
            for (int j = 0; j <= 12; j++)
            {
                double a = j * Math.PI / 24;
                points.Add(new Coordinate(stand + sign * r * (1 - Math.Cos(a)), taxi - r + r * Math.Sin(a)));
            }
            for (int j = 0; j <= 12; j++)
            {
                double a = j * Math.PI / 24;
                points.Add(new Coordinate(outlet.X - sign * r * (1 - Math.Sin(a)), taxi + r * (1 - Math.Cos(a))));
            }
            points.Add(outlet);
            return points;
        }
        if (nearest > StandPitch || nearest > outlet.Y - straight) return null;
        points.Add(new Coordinate(stand, straight));
        for (int j = 1; j <= 12; j++)
        {
            double t = j / 12.0;
            points.Add(new Coordinate(stand + (outlet.X - stand) * t * t * (3 - 2 * t), straight + (outlet.Y - straight) * t));
        }
        return points;
    }

    // 点列は駐機位置から滑走路側へ向かう。停止線は機首の位置なので、描画原点を機首の分だけ手前に置く。
    internal static Vector2[] ParkingRoute(Vector2[] footprint, Vector2[] wall, Vector2[] site, Vector2 boundary, Bounds aircraft)
    {
        var f = ApronFrame(footprint);
        var outlet = f.Local(boundary);
        var line = StandApproach(f, site, outlet, HasBridges(footprint, wall, f), out _);
        if (line == null) return null;
        double nose = line[0].Y;
        if (nose + aircraft.max.z >= line[1].Y || nose + aircraft.size.z + 1 > outlet.Y) return null;
        float wing = Mathf.Max(-aircraft.min.x, aircraft.max.x) + 1;
        if (!FitsStand(f, site, line[0].X, nose, wing, aircraft.size.z)) return null;
        foreach (Vector2 p in wall)
            if (Vector2.Dot(p - f.O, f.V) >= nose) return null;
        line[0].Y += aircraft.max.z;
        return line.ConvertAll(p => f.World(p.X, p.Y)).ToArray();
    }

    static void ApronPerimeter(Plan plan, Frame f, Geometry boundary, Geometry apron, double taxi, double exit,
        double first, bool bridges, IReadOnlyDictionary<string, Vector2> sizes)
    {
        var box = apron.EnvelopeInternal;
        // 保安柵は両脇で建物まで折り返す。誘導路と敷地境界が交わる区間では翼幅分を開口する。
        if (taxi >= 26)
            boundary = Minus(boundary, Rect(box.MinX - 1, taxi - 14, box.MaxX + 1, taxi + 14));
        else if (box.MaxY > 9)
            for (double x = first; x + 16 <= box.MaxX; x += StandPitch)
                boundary = Minus(boundary, Rect(x - 14, 8, x + 14, box.MaxY + 1));
        if (exit < box.MaxX)
            boundary = Minus(boundary, Rect(exit - 20, taxi, exit + 20, box.MaxY + 1));
        for (int i = 0; i < boundary.NumGeometries; i++)
        {
            if (boundary.GetGeometryN(i) is not LineString line) continue;
            var ring = line.Coordinates;
            for (int j = 1; j < ring.Length; j++)
            {
                if (ring[j-1].Distance(ring[j]) < .3) continue;
                plan.Spans.Add(new Span { Part = "site_fence", Follow = true,
                    A = f.World(ring[j-1].X, ring[j-1].Y), B = f.World(ring[j].X, ring[j].Y) });
            }
        }

        var placer = new Placer { Plan = plan, F = f };
        var safe = apron.Buffer(-1.2, Mitre());
        bool Put(string name, double x, double y, double dx, double dy)
            => sizes.TryGetValue(name, out var size) && placer.Put(name, x, y, dx, dy, size.x, size.y, safe);

        // 作業車通路を挟んで機体を照らす。可動橋と荷さばき口の正面を避ける。
        if (bridges)
        {
            for (double x = 0; x < box.MaxX - 2; x += StandPitch)
                Put("site_floodlight", x, -1.75, 0, 1);
        }
        else
        {
            Put("site_floodlight", box.MinX + 2.5, -1.75, 0, 1);
            Put("site_floodlight", box.MaxX - 2.5, -1.75, 0, 1);
        }

        // 倉庫はシャッターをエプロンに向ける。荷物の待機枠まで含めて置ける平場を選ぶ。
        void Cargo(double x, double y, double dx, double dy)
        {
            if (!Put("site_clutter1", x, y, dx, dy)) return;
            var bay = ParkBox(x, y, dx, dy, 7.5, 2.8);
            Emit(plan, f, bay.Boundary.Buffer(.075, LotRound()), "site_yellow", .044f);
        }
        Cargo(box.MinX + 3.4, -9, 1, 0);
        double side = box.MaxX - 5.8;
        if (bridges && side > 68 && Put("site_shed", side, -12, -1, 0))
        {
            Cargo(side + 2.3, -24, -1, 0);
            Cargo(side - 1.4, -24, -1, 0);
            Put("site_floodlight", side - 2.2, -3.6, -1, 0);
        }
        if (box.MaxY < taxi + 31 || taxi < 26) return;
        double rear = box.MaxY - 6;
        for (double x = box.MinX + 13; x + 25 < exit - 14; x += 78)
        {
            if (!Put("site_shed", x, rear, 0, -1)) continue;
            Cargo(x + 12.5, rear + 2, 0, -1);
            Cargo(x + 12.5, rear - 1.6, 0, -1);
            Cargo(x + 21, rear + 2, 0, -1);
            Put("site_floodlight", x + 18, rear - 4, 0, -1);
        }
    }

    static void AirportApron(Plan plan, Frame f, Geometry apron, Geometry perimeter, bool bridges,
        IReadOnlyDictionary<string, Vector2> sizes, Coordinate outlet)
    {
        if (apron.IsEmpty) return;
        var box = apron.EnvelopeInternal;
        void Paint(Geometry shape, string mat, float lift) =>
            Emit(plan, f, apron.Contains(shape) ? shape : And(shape, apron), mat, lift);
        // 目地の上に白い車両通行帯、赤い機材制限線、黒縁の黄の誘導線を重ねる。
        double slab = Math.Max(5.5, Math.Max(box.Width, box.Height) / 80);
        for (double s = Math.Ceiling(box.MinX / slab) * slab; s < box.MaxX; s += slab)
            Paint(Rect(s - .018, box.MinY, s + .018, box.MaxY), "site_asphalt", .024f);
        for (double t = Math.Ceiling(box.MinY / slab) * slab; t < box.MaxY; t += slab)
            Paint(Rect(box.MinX, t - .018, box.MaxX, t + .018), "site_asphalt", .024f);
        // 共通誘導路の両端を開けても奥の柵が途切れないよう、外周まで翼幅の半分を空ける。
        double taxi = TaxiDepth(outlet?.Y ?? box.MaxY);
        var approach = StandApproach(f, plan.Polygon, outlet, bridges, out double first);
        double exit = outlet != null ? outlet.X : taxi >= 26 && box.Width > 40 ? box.MaxX - 17 : box.MaxX;
        ApronPerimeter(plan, f, perimeter, apron, taxi, exit, first, bridges, sizes);
        if (box.MaxY < .1 || (!bridges && box.Width < 34)) return;

        for (int side = 0; side < 2; side++)
        {
            double t = 1.1 + 5.8 * side;
            Paint(Rect(box.MinX, t, box.MaxX, t + .16), "site_marking", .036f);
        }
        for (double s = box.MinX + 1; s < box.MaxX; s += 5)
            Paint(Rect(s, 3.98, s + 2.4, 4.1), "site_marking", .036f);

        // 機首を壁に向けて止める。最初の2区画を搭乗橋の蛇腹に寄せ、余地があれば同じ間隔で沖止めの区画を続ける。
        var inside = NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(apron);
        void InsetLight(RoadLightBatch.Kind kind, double x, double y)
        {
            if (inside.Contains(Nts.CreatePoint(new Coordinate(x, y))))
                plan.Lights.Add((kind, f.World(x, y), .105f));
        }
        void Guide(LineString axis, bool trunk = false)
        {
            Paint(axis.Buffer(.235, LotRound()), "site_asphalt", .048f);
            Paint(axis.Buffer(.115, LotRound()), "site_yellow", .054f);
            // 塗装と同じ折れ線を弧長でたどり、曲線部でも光点の間隔を揃える。
            foreach (var p in Walk(axis.Coordinates, 2.6, 5.5))
                if (trunk || taxi < 26 || Math.Abs(p.t - taxi) >= 2)
                    InsetLight(RoadLightBatch.Kind.ApronCenter, p.s, p.t);
        }
        if (taxi >= 26)
        {
            Guide(Nts.CreateLineString(new[] { new Coordinate(box.MinX, taxi), new Coordinate(box.MaxX, taxi) }), trunk: true);
            for (double x = box.MinX + 2; x < box.MaxX; x += 8)
                if (exit == box.MaxX || x < exit - 18 || x > exit + 7)
                    InsetLight(RoadLightBatch.Kind.ApronEdge, x, taxi + 6.5);
        }
        if (approach != null)
        {
            Guide(Nts.CreateLineString(approach.ToArray()));
        }
        else if (outlet != null && (outlet.Y - taxi < 13 || taxi < 26))
        {
            Guide(Nts.CreateLineString(new[] { new Coordinate(exit, Math.Max(0, taxi)), outlet }));
        }
        else if (exit < box.MaxX)
        {
            // 外周までの15mに、半径13mの曲線と出口の直線を収める。
            for (double y = taxi + 14; y < box.MaxY; y += 8)
                foreach (int side in new[] { -1, 1 })
                    InsetLight(RoadLightBatch.Kind.ApronEdge, exit + side * 7, y);
            var points = new List<Coordinate>();
            for (int j = 0; j <= 12; j++)
            {
                double a = j * Math.PI / 24;
                points.Add(new Coordinate(exit - 13 + 13 * Math.Sin(a), taxi + 13 * (1 - Math.Cos(a))));
            }
            points.Add(outlet ?? new Coordinate(exit, box.MaxY));
            Guide(Nts.CreateLineString(points.ToArray()));
        }
        double end = taxi >= 26 ? taxi : box.MaxY;
        double radius = taxi >= 26 ? Math.Min(13, taxi - 14) : 0;
        for (double x = first; x + 16 <= box.MaxX; x += StandPitch)
        {
            bool bridge = bridges && x < first + StandPitch * 2;
            double stop = bridge ? BridgeStop : RemoteStop;
            // 搭乗橋のない区画にも、建物側に地上支援車両の待機枠を残す。
            if (bridges && !bridge)
            {
                Paint(Rect(x - 7, -11.8, x + 7, -11.62), "site_marking", .036f);
                for (int j = -2; j <= 2; j++)
                    Paint(Rect(x + j * 3.5 - .09, -11.7, x + j * 3.5 + .09, -3), "site_marking", .036f);
            }
            if (end > 9)
            {
                var points = new List<Coordinate> { new Coordinate(x, stop), new Coordinate(x, end - radius) };
                if (radius > 0) for (int j = 1; j <= 12; j++)
                {
                    double a = j * Math.PI / 24;
                    points.Add(new Coordinate(x + radius * (1 - Math.Cos(a)), end - radius + radius * Math.Sin(a)));
                }
                if (approach == null || x != approach[0].X) Guide(Nts.CreateLineString(points.ToArray()));
                foreach (int side in new[] { -1, 1 })
                    InsetLight(RoadLightBatch.Kind.ApronStop, x + side * 1.6, stop + .11);
                for (int j = 0; j < 3; j++)
                {
                    double t = stop + 1.6 * j;
                    Paint(Rect(x - 1.7, t, x + 1.7, t + .23), "site_yellow", .058f);
                }
            }
            double limit = Math.Min(38, end - 3);
            if (limit <= 14) continue;
            double left = Math.Max(box.MinX + 1.2, x - 16);
            InsetLight(RoadLightBatch.Kind.ApronEdge, left, limit);
            InsetLight(RoadLightBatch.Kind.ApronEdge, x + 16, limit);
            // 搭乗橋の区画では機首が作業車通路を越えるので、機体を横切る制限線を引かず両脇を示す。
            if (bridge)
            {
                Paint(Rect(left - .12, 7.65, left + .12, limit), "site_red", .042f);
                Paint(Rect(x + 15.88, 7.65, x + 16.12, limit), "site_red", .042f);
            }
            else
            {
                var edge = Nts.CreateLineString(new[] { new Coordinate(left, limit), new Coordinate(left, 14),
                    new Coordinate(x - 9, 7.65), new Coordinate(x + 9, 7.65), new Coordinate(x + 16, 14), new Coordinate(x + 16, limit) });
                Paint(edge.Buffer(.12, LotRound()), "site_red", .042f);
            }
            for (int j = 0; j < 7; j++)
                Paint(Strip(x + 10 + j, 8, .9, 1, 1.05 + j * .77, .19), "site_marking", .038f);
        }
    }

    static void AirportDrive(Plan plan, Frame f, Geometry front, double half, float doorWidth,
        uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        const double curb = DriveCurb, roadside = DriveRoadside;
        var box = front.EnvelopeInternal;
        double reach = Math.Min(Math.Max(half, Math.Min(25, box.Width * .5 - 1)), 76);
        double end = box.MaxY + 1;
        var placer = new Placer { Plan = plan, F = f };
        bool Put(string name, double x, double y, Geometry area, double dx = 0, double dy = 1)
            => sizes.TryGetValue(name, out var size) && placer.Put(name, x, y, dx, dy, size.x, size.y, area);

        // 建物側に停車帯、外側に通過車線を置く。折返しの外角を丸め、道路側の両端を開いて一方通行にする。
        double turn = Math.Max(0, reach - 5);
        double depth = Math.Max(roadside, end);
        Geometry drive = Rect(-turn, curb, turn, roadside);
        if (turn > 10)
        {
            foreach (int sign in new[] { -1, 1 })
                drive = Union(drive, Rect(sign * turn - 3.6, curb, sign * turn + 3.6, depth + 6));
            drive = drive.Buffer(-3.4, LotRound()).Buffer(3.4, Round())
                .Buffer(5, Round()).Buffer(-5, Round());
        }
        drive = And(drive, front).Buffer(0);
        Emit(plan, f, drive, "site_asphalt", .012f);

        // 車道の端と横断部が接するときは、線だけで接した断片を除いてから次の演算に渡す。
        var crossing = Rect(-2.2, 0, 2.2, end);
        Geometry walk = And(front, Union(Rect(-reach, 0, reach, curb), crossing)).Buffer(0);
        if (doorWidth > 0)
            walk = Minus(walk, Rect(-doorWidth / 2, 0, doorWidth / 2, 6.13));
        walk = Minus(walk, drive).Buffer(0);
        Emit(plan, f, walk, "site_paving", .14f, "site_curb");
        Emit(plan, f, And(walk, drive.Buffer(.24, LotRound())), "site_curb", .145f);
        Emit(plan, f, And(walk, Rect(-reach, 5.4, reach, 5.74)), "site_tactile", .151f);
        var garden = Minus(front, Union(walk, drive)).Buffer(0);
        Emit(plan, f, And(garden, drive.Buffer(.22, LotRound())), "site_curb", .14f, "site_curb");

        void Mark(Geometry stripe, string mat = "site_marking") =>
            Emit(plan, f, drive.Contains(stripe) ? stripe : And(drive, stripe), mat, .026f);
        for (int i = -2; i <= 2; i++)
            Mark(Rect(i * .85 - .22, curb + .12, i * .85 + .22, roadside - .12));
        for (double s = -turn + 6; s < turn - 6; s += 5.5)
            if (s < -5 || s > 2.6) Mark(Rect(s, 9.4, s + 2.6, 9.55));
        for (double s = 9; s < turn - 5; s += 18)
            foreach (int sign in new[] { -1, 1 })
            {
                double x = sign * s;
                Mark(Poly(x-1.7,11.25, x+.1,11.25, x+.1,10.77, x+1.65,11.4,
                    x+.1,12.03, x+.1,11.55, x-1.7,11.55));
            }

        void ParkVehicle(string part, double x, float chance)
        {
            // 一般の駐車場と同じく、停車枠ごとに稼働率のしきい値を固定する。
            float draw = Rand(seed, (int)x);
            if (draw < chance && Put(part, x, 7.8, drive, 1, 0))
                plan.Props[plan.Props.Count - 1].Use = Mathf.Max(draw / chance, 1e-4f);
        }

        if (doorWidth > 0)
            for (int i = -2; i <= 2; i++)
                plan.Lights.Add((RoadLightBatch.Kind.SiteLamp, f.World(i * doorWidth / 5, 4.5), 4.46f));

        // 中央横断部を挟み、バス停とタクシーの列を分ける。乗り場の前は横断歩道まで一直線に通す。
        for (int i = 0; 21 + 17*i < reach; i++)
        {
            double x = -21 - 17*i;
            double bay = Math.Max(x, -turn + 5);
            if (bay > -11 || (i > 0 && bay > x + 1)) break;
            if (!Put("site_shelter", x, 3.75, walk)) continue;
            if (i == 1) ParkVehicle("site_car4", bay, 1);
            Mark(Rect(bay-7.5, 9.14, bay+7.5, 9.33), "site_yellow");
            foreach (int side in new[] { -1, 1 })
            {
                double edge = bay + side * 7.5;
                Mark(Rect(edge-.09, curb+.12, edge+.09, 9.33), "site_yellow");
                Put("site_planter", x + side*5, 3.45, walk);
            }
        }
        Put("site_taxi", 16.8, 4.6, walk);
        for (int i = 0; (i + 1) * 6.5 < turn - 6; i++)
        {
            double x = (i + 1) * 6.5;
            Mark(Rect(x-3.05, 6.5, x-2.9, 9.16));
            Mark(Rect(x-3.05, 9, x+2.9, 9.16));
            ParkVehicle("site_car" + (1 + i % 3), x, i < 4 ? 1 : .55f);
        }
        for (double x = 21; x < reach - 3; x += 8)
        {
            Put("site_bench", x, 3.45, walk);
            Put("site_planter", x+3.2, 3.45, walk);
        }
        for (double x = 15.8; x < reach - 1; x += 17)
            foreach (int side in new[] { -1, 1 }) Put("site_light", x*side, 1.5, walk);

        // 植栽帯を歩道で分け、縁石を回り込む部分と動線は空ける。
        if (garden.IsEmpty) return;
        var beds = garden.Buffer(-.45, LotRound());
        foreach (int side in new[] { -1, 1 })
            Put("site_light", 3.45 * side, roadside + 2, beds);
        // 道路の生垣は長手がローカルZ。横断歩道から左右へ、街路樹の間だけ連続させる。
        double row = roadside + 4;
        for (double x = 8; x < Math.Min(120, half); x += 10)
        {
            foreach (int sign in new[] { -1, 1 })
            {
                if (!Put("site_tree", x * sign, row, beds)) continue;
                for (int j = -1; j <= 1; j++)
                    Put("site_hedge", (x + 5 + j * 2.01) * sign, row, beds, sign, 0);
            }
        }
    }
}
