using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UnityEngine;

public static partial class OpenSpaceLayout
{
    // 接道辺近くまで建つターミナルでは、搭乗橋と天窓の奥行きを先に残し、車寄せの分だけ正面を後退させる。
    // 玄関と搭乗橋の採否・外周の内包判定は通常の外付け部品と揃える。
    internal static void ReserveAirportDrive(Vector2[] footprint, ExteriorStairBuilder.Layout layout)
    {
        var body = layout.Body;
        Vector2 along = (body[1] - body[0]).normalized;
        Vector2 inward = new Vector2(-along.y, along.x);
        float depth = float.MaxValue;
        for (int i = 2; i < body.Length; i++)
            depth = Mathf.Min(depth, Vector2.Dot(body[i] - body[0], inward));
        Bounds porch = layout.Entrance.Value;
        float extra = Mathf.Min(16, depth - 20);
        if (extra <= 0) return;
        porch.Encapsulate(Vector3.forward * (porch.max.z + extra));
        if (ExteriorStairBuilder.TryLayout(footprint, layout.Stairs, porch, out var result))
            layout.Body = result;
    }

    static Plan Airport(Plan plan, Vector2[] footprint, Vector2[] wall, float doorWidth, uint seed,
        IReadOnlyDictionary<string, Vector2> sizes)
    {
        // 正面の中点から道路へ向かって t、壁に沿って s。区画の道路境界が斜めでも乗降帯は玄関と平行にする。
        Vector2 u = (wall[1] - wall[0]).normalized;
        var f = new Frame { O = (wall[0] + wall[1]) * .5f, U = u, V = new Vector2(u.y, -u.x) };
        var site = LocalSite(plan, f);
        var building = LocalSite(new Plan { Polygon = wall }, f);
        if (site == null || building == null) return plan;
        var box = site.EnvelopeInternal;
        var yard = Minus(site, building);
        var front = And(yard, Rect(box.MinX - 1, 0, box.MaxX + 1, Math.Max(1, box.MaxY + 1))).Buffer(0);
        var apron = Minus(yard, front).Buffer(0);
        Emit(plan, f, apron, "floor", .018f);
        if (!apron.IsEmpty)
        {
            // 第3辺の後退が成立した場合だけ、base-stair3 の端点から搭乗橋の位置を測れる。
            var rear = new Frame { O = footprint[2], U = u, V = -f.V };
            if (footprint.Length >= 4)
            {
                rear.O = footprint[3];
                rear.U = (footprint[2] - footprint[3]).normalized;
                rear.V = new Vector2(-rear.U.y, rear.U.x);
            }
            bool bridges = footprint.Length >= 4 && wall.Length >= 4 && Vector2.Dot(footprint[2] - wall[2], rear.V) > 1f;
            var offset = rear.Local(f.O);
            var transform = new NetTopologySuite.Geometries.Utilities.AffineTransformation(
                Vector2.Dot(f.U, rear.U), Vector2.Dot(f.V, rear.U), offset.X,
                Vector2.Dot(f.U, rear.V), Vector2.Dot(f.V, rear.V), offset.Y);
            AirportApron(plan, rear, transform.Transform(apron), bridges);
        }
        if (!front.IsEmpty)
            AirportDrive(plan, f, front, Vector2.Distance(wall[0], wall[1]) * .5, doorWidth, seed, sizes);
        return plan;
    }

    static void AirportApron(Plan plan, Frame f, Geometry apron, bool bridges)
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
        if (box.MaxY < .1 || (!bridges && box.Width < 34)) return;

        for (int side = 0; side < 2; side++)
        {
            double t = 1.1 + 5.8 * side;
            Paint(Rect(box.MinX, t, box.MaxX, t + .16), "site_marking", .036f);
        }
        for (double s = box.MinX + 1; s < box.MaxX; s += 5)
            Paint(Rect(s, 3.98, s + 2.4, 4.1), "site_marking", .036f);

        // 機首を壁に向けて止める。最初の2区画を搭乗橋の蛇腹に寄せ、余地があれば同じ間隔で沖止めの区画を続ける。
        double taxi = Math.Min(52, box.MaxY - 3);
        void Guide(LineString axis)
        {
            Paint(axis.Buffer(.235, LotRound()), "site_asphalt", .048f);
            Paint(axis.Buffer(.115, LotRound()), "site_yellow", .054f);
        }
        if (taxi >= 26)
            Guide(Nts.CreateLineString(new[] { new Coordinate(box.MinX, taxi), new Coordinate(box.MaxX, taxi) }));
        if (box.MaxY > taxi + 21)
        {
            // 奥行きのある敷地は、共通誘導路から滑走路側への出口をつなぐ。
            double branch = box.MaxX - 17;
            var points = new List<Coordinate>();
            for (int j = 0; j <= 12; j++)
            {
                double a = j * Math.PI / 24;
                points.Add(new Coordinate(branch - 13 + 13 * Math.Sin(a), taxi + 13 * (1 - Math.Cos(a))));
            }
            points.Add(new Coordinate(branch, box.MaxY));
            Guide(Nts.CreateLineString(points.ToArray()));
        }
        const double pitch = 36;
        double first = bridges ? pitch * .5 - 5.8 : box.MinX + 17;
        double end = taxi >= 26 ? taxi : box.MaxY;
        double radius = taxi >= 26 ? Math.Min(13, taxi - 14) : 0;
        for (double x = first; x + 16 <= box.MaxX; x += pitch)
        {
            // 搭乗橋のない区画にも、建物側に地上支援車両の待機枠を残す。
            if (bridges && x >= first + pitch * 2)
            {
                Paint(Rect(x - 7, -11.8, x + 7, -11.62), "site_marking", .036f);
                for (int j = -2; j <= 2; j++)
                    Paint(Rect(x + j * 3.5 - .09, -11.7, x + j * 3.5 + .09, -3), "site_marking", .036f);
            }
            if (end > 9)
            {
                var points = new List<Coordinate> { new Coordinate(x, 8.3), new Coordinate(x, end - radius) };
                if (radius > 0) for (int j = 1; j <= 12; j++)
                {
                    double a = j * Math.PI / 24;
                    points.Add(new Coordinate(x + radius * (1 - Math.Cos(a)), end - radius + radius * Math.Sin(a)));
                }
                Guide(Nts.CreateLineString(points.ToArray()));
                for (int j = 0; j < 3; j++)
                {
                    double t = 8.3 + 1.6 * j;
                    Paint(Rect(x - 1.7, t, x + 1.7, t + .23), "site_yellow", .058f);
                }
            }
            double limit = Math.Min(38, end - 3);
            if (limit <= 14) continue;
            double left = Math.Max(box.MinX + .65, x - 16);
            var edge = Nts.CreateLineString(new[] { new Coordinate(left, limit), new Coordinate(left, 14),
                new Coordinate(x - 9, 7.65), new Coordinate(x + 9, 7.65), new Coordinate(x + 16, 14), new Coordinate(x + 16, limit) });
            Paint(edge.Buffer(.12, LotRound()), "site_red", .042f);
            for (int j = 0; j < 7; j++)
                Paint(Strip(x + 10 + j, 8, .9, 1, 1.05 + j * .77, .19), "site_marking", .038f);
        }
    }

    static void AirportDrive(Plan plan, Frame f, Geometry front, double half, float doorWidth,
        uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        const double curb = 6.2, roadside = curb + LaneWidth;
        var box = front.EnvelopeInternal;
        double reach = Math.Min(half, 76);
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
        double wings = Math.Min(120, half);
        for (double x = reach + 5; x < wings; x += 8)
            foreach (int sign in new[] { -1, 1 })
            {
                Put("site_tree1", x*sign, 5, beds);
                Put("site_shrub1", (x+3)*sign, 8, beds);
            }
        for (int j = 0; j < 3; j++)
        {
            double y = roadside + 3.4 + j*8;
            if (y >= end) break;
            for (double x = 6; x < wings; x += 7)
                foreach (int sign in new[] { -1, 1 })
                {
                    int k = (int)(x*sign) + 127*j;
                    Put(Rand(seed, k) < .5 ? "site_tree1" : "site_tree2", x*sign, y, beds);
                    Put("site_shrub" + (1 + (int)(Rand(seed, k+71)*2.99)), (x+3.5)*sign, y, beds);
                    if (j == 0)
                    {
                        Put("site_hedge", x*sign, y+3.25, beds);
                        Put("site_hedge", (x+2.05)*sign, y+3.25, beds);
                    }
                }
        }
    }
}
